using Cardscape.Web.Services;
using Cardscape.Web.Shared;
using Radzen;

namespace Cardscape.Web.Pages;

public sealed partial class BoardDetail
{
    private async Task ToggleSnoozedAsync()
    {
        if (_togglingSnoozed) return;
        _togglingSnoozed = true;
        try
        {
            _showSnoozed = !_showSnoozed;
            await ReloadListsAndCardsAsync();
        }
        finally
        {
            _togglingSnoozed = false;
        }
    }

    private async Task ToggleStarAsync()
    {
        if (_board is null) return;
        ApiResult<BoardDto> result = _board.IsStarred
            ? await BoardsApi.UnstarAsync(BoardId)
            : await BoardsApi.StarAsync(BoardId);
        if (result.IsSuccess)
        {
            _board = result.Value;
        }
    }

    // BETA-8-UI-#17 — see test-results/r8/r8-report.md.
    // Enter on the inline TextBox fires KeyDown with key "Enter";
    // we dispatch to the same handler the submit button uses so
    // both paths converge. The @onkeydown attribute is wired in
    // the markup above (AddList form + AddCard inline).
    private async Task OnAddListKeyDownAsync(Microsoft.AspNetCore.Components.Web.KeyboardEventArgs e)
    {
        if (e.IsEnter)
        {
            await AddListAsync();
        }
        else if (e.IsEscape)
        {
            _showAddList = false;
        }
    }

    private async Task OnAddCardKeyDownAsync(Microsoft.AspNetCore.Components.Web.KeyboardEventArgs e, Guid listId)
    {
        if (e.IsEnter)
        {
            await ConfirmAddCardAsync(listId);
        }
        else if (e.IsEscape)
        {
            CloseCardComposer();
        }
    }

    private void OpenCardComposer(Guid listId)
    {
        _newCardTitle = string.Empty;
        _openAddCardFor = listId;
        _focusTarget = () => _cardComposerBox;
    }

    private void CloseCardComposer()
    {
        _newCardTitle = string.Empty;
        _openAddCardFor = null;
    }

    private void OpenCard(CardSummaryDto card) => Nav.NavigateTo($"boards/{BoardId}?card={card.Id}");

    private void OnCardKeyDown(Microsoft.AspNetCore.Components.Web.KeyboardEventArgs e, CardSummaryDto card)
    {
        if (e.IsActivation)
        {
            OpenCard(card);
        }
    }

    private async Task AddListAsync()
    {
        // Enter fires both the TextBox keydown handler and the form's
        // native submit; the guard keeps that from creating the list twice.
        if (_addingList || string.IsNullOrWhiteSpace(_addListModel.Name)) return;
        _addingList = true;
        try
        {
            ApiResult<BoardListDto> result = await ListsApi.CreateAsync(BoardId, _addListModel.Name.Trim());
            if (result.IsSuccess)
            {
                _lists = [.. (_lists ?? []), result.Value!];
                _addListModel.Name = string.Empty;
                // The composer stays open (Trello-style) so several lists
                // can be typed in a row; Escape or × closes it.
                _focusTarget = () => _listComposerBox;
            }
        }
        finally
        {
            _addingList = false;
        }
    }

    // BUG-A4-004 — see test-results/beta/reports/A4-cards-lists.md.
    // The `readonly AddListModel` was initialised once and only
    // cleared on a *successful* submit. If the user opened the
    // form, typed something, and cancelled (or the previous
    // submit failed), the next open would surface the stale
    // value because the same object is bound. Toggle resets the
    // model whenever the form transitions from hidden to visible
    // so the user always starts from a clean textbox.
    private void ToggleAddList()
    {
        if (!_showAddList)
        {
            _addListModel.Name = string.Empty;
            _focusTarget = () => _listComposerBox;
        }
        _showAddList = !_showAddList;
    }

    private async Task ConfirmAddCardAsync(Guid listId)
    {
        if (_addingCard || string.IsNullOrWhiteSpace(_newCardTitle)) return;
        _addingCard = true;
        ApiResult<CardDto> result;
        try
        {
            result = await CardsApi.CreateAsync(listId, _newCardTitle.Trim(), null);
        }
        finally
        {
            _addingCard = false;
        }
        if (result.IsSuccess)
        {
            // The composer stays open (Trello-style) so several
            // cards can be typed in a row; Escape or × closes it.
            _newCardTitle = string.Empty;
            await ReloadListsAndCardsAsync();
        }
    }

    // BUG-A4-002 — per-column context menu handlers. Each calls
    // the corresponding IListsApiClient method (added in this
    // pass) and re-fetches the board so the column reorder /
    // archive state stays in lockstep with the SignalR hub.
    private async Task PromptRenameListAsync(Guid listId, string currentName)
    {
        object? result = await DialogService.OpenAsync<RenameListDialog>(
            L["ListRenameTitle"],
            new Dictionary<string, object?> { { "CurrentName", currentName } },
            new DialogOptions { Width = "420px", Height = "auto", CloseDialogOnOverlayClick = true });

        if (result is string newName && !string.IsNullOrWhiteSpace(newName))
        {
            await RenameListAsync(listId, newName);
        }
    }

    private async Task RenameListAsync(Guid listId, string newName)
    {
        ApiResult<BoardListDto> result = await ListsApi.RenameAsync(listId, newName);
        if (result.IsSuccess)
        {
            await ReloadListsAndCardsAsync();
        }
    }

    private async Task MoveListToPositionAsync(Guid listId, double newPosition)
    {
        ApiResult<BoardListDto> result = await ListsApi.MoveAsync(listId, newPosition);
        if (result.IsSuccess)
        {
            await ReloadListsAndCardsAsync();
        }
    }

    [Microsoft.AspNetCore.Components.Inject] private NotificationService Notifications { get; set; } = default!;

    private async Task ArchiveListAsync(Guid listId)
    {
        ApiResult<BoardListDto> result = await ListsApi.ArchiveAsync(listId);
        if (result.IsSuccess)
        {
            await ReloadListsAndCardsAsync();
            Notifications.ShowUndo(L["UndoListArchived"], result.Value?.Name ?? string.Empty, async () =>
            {
                await RestoreListAsync(listId);
                await InvokeAsync(StateHasChanged);
            });
        }
    }

    private async Task RestoreListAsync(Guid listId)
    {
        ApiResult<BoardListDto> result = await ListsApi.RestoreAsync(listId);
        if (result.IsSuccess)
        {
            await ReloadListsAndCardsAsync();
        }
    }

    // BETA-6-#6 — board settings handlers. All four back the
    // settings panel above; every call already exists on
    // IBoardsApiClient, so this is just glue.
    private async Task RenameBoardAsync()
    {
        if (string.IsNullOrWhiteSpace(_renameModel.NewName)) return;
        ApiResult<BoardDto> result = await BoardsApi.RenameAsync(BoardId, _renameModel.NewName.Trim());
        if (result.IsSuccess)
        {
            _board = result.Value;
        }
    }

    // An empty description is valid: it clears the board description.
    private async Task ChangeDescriptionAsync()
    {
        ApiResult<BoardDto> result = await BoardsApi.ChangeDescriptionAsync(
            BoardId, (_descriptionModel.NewDescription ?? string.Empty).Trim());
        if (result.IsSuccess)
        {
            _board = result.Value;
        }
    }

    private async Task ChangeVisibilityAsync()
    {
        ApiResult<BoardDto> result = await BoardsApi.ChangeVisibilityAsync(BoardId, _newVisibility);
        if (result.IsSuccess)
        {
            _board = result.Value;
        }
    }

    private async Task ArchiveBoardAsync()
    {
        ApiResult<BoardDto> result = await BoardsApi.ArchiveAsync(BoardId);
        if (result.IsSuccess) _board = result.Value;
    }

    private async Task UnarchiveBoardAsync()
    {
        ApiResult<BoardDto> result = await BoardsApi.UnarchiveAsync(BoardId);
        if (result.IsSuccess) _board = result.Value;
    }

    private sealed class RenameBoardModel { public string NewName { get; set; } = string.Empty; }
    private sealed class DescriptionBoardModel { public string NewDescription { get; set; } = string.Empty; }
}
