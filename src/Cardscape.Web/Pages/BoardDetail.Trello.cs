using Cardscape.Web.Services;
using Cardscape.Web.Services.Api;
using Cardscape.Web.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Radzen;

namespace Cardscape.Web.Pages;

// Trello-parity features of the board page: card filters, archived
// items, inline renames, list drag-to-reorder and quick complete.
public sealed partial class BoardDetail
{
    [Inject] private ILabelsApiClient LabelsApi { get; set; } = default!;

    // ── Filters ──────────────────────────────────────────────
    private enum DueFilter
    {
        NoDate,
        Overdue,
        DueSoon,
        DueThisWeek,
        Completed,
        Open,
    }

    private bool _showFilters;
    private string _filterText = string.Empty;
    private readonly HashSet<Guid> _filterLabels = [];
    private readonly HashSet<Guid> _filterMembers = [];
    private readonly HashSet<DueFilter> _filterDue = [];
    private IReadOnlyList<LabelDto> _boardLabels = [];

    private int ActiveFilterCount =>
        (string.IsNullOrWhiteSpace(_filterText) ? 0 : 1) + _filterLabels.Count + _filterMembers.Count + _filterDue.Count;

    private bool IsFiltering => ActiveFilterCount > 0;

    private int VisibleCardCount =>
        _cardsByList.Values.Sum(cards => cards.Count(MatchesFilter));

    private IReadOnlyList<CardSummaryMemberDto> BoardCardMembers =>
        _cardsByList.Values
            .SelectMany(cards => cards)
            .SelectMany(card => card.Members ?? [])
            .GroupBy(member => member.UserId)
            .Select(group => group.First())
            .OrderBy(member => member.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private bool MatchesFilter(CardSummaryDto card)
    {
        if (!IsFiltering)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(_filterText)
            && !card.Title.Contains(_filterText.Trim(), StringComparison.CurrentCultureIgnoreCase)
            && !(card.Labels ?? []).Any(label => label.Name.Contains(_filterText.Trim(), StringComparison.CurrentCultureIgnoreCase)))
        {
            return false;
        }

        if (_filterLabels.Count > 0 && !(card.Labels ?? []).Any(label => _filterLabels.Contains(label.Id)))
        {
            return false;
        }

        if (_filterMembers.Count > 0 && !(card.Members ?? []).Any(member => _filterMembers.Contains(member.UserId)))
        {
            return false;
        }

        return _filterDue.Count == 0 || _filterDue.Any(due => MatchesDue(card, due));
    }

    private bool MatchesDue(CardSummaryDto card, DueFilter filter) => filter switch
    {
        DueFilter.NoDate => card.DueDate is null,
        DueFilter.Overdue => !card.IsCompleted && card.DueDate is { } due && due < _now,
        DueFilter.DueSoon => !card.IsCompleted && card.DueDate is { } due && due >= _now && due - _now <= TimeSpan.FromHours(48),
        DueFilter.DueThisWeek => !card.IsCompleted && card.DueDate is { } due && IsThisWeek(due),
        DueFilter.Completed => card.IsCompleted,
        DueFilter.Open => !card.IsCompleted,
        _ => true,
    };

    // The calendar week of the user's culture (Monday in es, Sunday in en).
    private static bool IsThisWeek(DateTimeOffset due)
    {
        DateTime today = DateTime.Today;
        int offset = (7 + (today.DayOfWeek - System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek)) % 7;
        DateTime start = today.AddDays(-offset);
        DateTime day = due.LocalDateTime.Date;
        return day >= start && day < start.AddDays(7);
    }

    // ── Quick filters (one click, M7) ─────────────────────────
    [Inject] private Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider AuthState { get; set; } = default!;

    private Guid? _meId;

    private bool MyCardsOn => _meId is { } me && _filterMembers.Contains(me);

    private bool ThisWeekOn => _filterDue.Contains(DueFilter.DueThisWeek);

    private async Task ToggleMyCardsAsync()
    {
        if (_meId is null)
        {
            var state = await AuthState.GetAuthenticationStateAsync();
            string? id = state.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
            _meId = Guid.TryParse(id, out Guid parsed) ? parsed : null;
        }

        if (_meId is { } me)
        {
            Toggle(_filterMembers, me);
        }
    }

    private void ToggleThisWeek() => Toggle(_filterDue, DueFilter.DueThisWeek);

    private static void Toggle<T>(HashSet<T> set, T value)
    {
        if (!set.Remove(value))
        {
            set.Add(value);
        }
    }

    private void ClearFilters()
    {
        _filterText = string.Empty;
        _filterLabels.Clear();
        _filterMembers.Clear();
        _filterDue.Clear();
    }

    private string DueFilterLabel(DueFilter filter) => filter switch
    {
        DueFilter.NoDate => L["BoardFilterNoDate"],
        DueFilter.Overdue => L["BoardFilterOverdue"],
        DueFilter.DueSoon => L["BoardFilterDueSoon"],
        DueFilter.DueThisWeek => L["BoardFilterDueThisWeek"],
        DueFilter.Completed => L["BoardFilterCompleted"],
        _ => L["BoardFilterOpen"],
    };

    private async Task ReloadLabelsAsync()
    {
        ApiResult<IReadOnlyList<LabelDto>> result = await LabelsApi.ListForBoardAsync(BoardId);
        _boardLabels = result.IsSuccess ? result.Value ?? [] : [];
    }

    // ── Card front ───────────────────────────────────────────
    // Clicking any label strip toggles names on every card, as in Trello.
    private bool _labelsExpanded;

    private void ToggleLabelNames() => _labelsExpanded = !_labelsExpanded;

    private async Task ToggleCardCompleteAsync(CardSummaryDto card)
    {
        ApiResult<CardDto> result = card.IsCompleted
            ? await CardsApi.ReopenAsync(card.Id)
            : await CardsApi.CompleteAsync(card.Id);
        if (result.IsSuccess)
        {
            await ReloadListsAndCardsAsync();
        }
    }

    private async Task OnCompleteKeyDownAsync(KeyboardEventArgs e, CardSummaryDto card)
    {
        if (e.IsActivation)
        {
            await ToggleCardCompleteAsync(card);
        }
    }

    // ── Archived items ───────────────────────────────────────
    private bool _showArchived;
    private IReadOnlyList<CardSummaryDto> _archivedCards = [];
    private IReadOnlyList<BoardListDto> _archivedLists = [];

    private async Task ToggleArchivedAsync()
    {
        _showArchived = !_showArchived;
        if (_showArchived)
        {
            await ReloadArchivedAsync();
        }
    }

    private async Task ReloadArchivedAsync()
    {
        Task<ApiResult<IReadOnlyList<CardSummaryDto>>> cardsTask =
            CardsApi.ListForBoardAsync(BoardId, includeArchived: true, includeSnoozed: true);
        Task<ApiResult<IReadOnlyList<BoardListDto>>> listsTask =
            ListsApi.ListForBoardAsync(BoardId, includeArchived: true);
        await Task.WhenAll(cardsTask, listsTask);

        ApiResult<IReadOnlyList<CardSummaryDto>> cards = await cardsTask;
        _archivedCards = cards.IsSuccess ? (cards.Value ?? []).Where(card => card.IsArchived).ToList() : [];
        ApiResult<IReadOnlyList<BoardListDto>> lists = await listsTask;
        _archivedLists = lists.IsSuccess ? (lists.Value ?? []).Where(list => list.IsArchived).ToList() : [];
    }

    private async Task RestoreArchivedCardAsync(Guid cardId)
    {
        ApiResult<CardDto> result = await CardsApi.RestoreAsync(cardId);
        if (result.IsSuccess)
        {
            await Task.WhenAll(ReloadArchivedAsync(), ReloadListsAndCardsAsync());
        }
    }

    private async Task DeleteArchivedCardAsync(CardSummaryDto card)
    {
        if (!await DialogService.ConfirmDeleteAsync(L, L["BoardDeleteCardConfirm", card.Title], L["ActionDelete"]))
        {
            return;
        }

        ApiResult result = await CardsApi.DeleteAsync(card.Id);
        if (result.IsSuccess)
        {
            await ReloadArchivedAsync();
        }
    }

    private async Task RestoreArchivedListAsync(Guid listId)
    {
        ApiResult<BoardListDto> result = await ListsApi.RestoreAsync(listId);
        if (result.IsSuccess)
        {
            await Task.WhenAll(ReloadArchivedAsync(), ReloadListsAndCardsAsync());
        }
    }

    private string ArchivedCardListName(CardSummaryDto card) =>
        _lists?.FirstOrDefault(list => list.Id == card.ListId)?.Name
        ?? _archivedLists.FirstOrDefault(list => list.Id == card.ListId)?.Name
        ?? string.Empty;

    // ── Inline renames ───────────────────────────────────────
    private Guid? _renamingListId;
    private string _renamingListName = string.Empty;
    private bool _renamingBoard;
    private string _renamingBoardName = string.Empty;

    // Inline editors appear on a re-render, where the HTML autofocus
    // attribute does not apply; focus them once they exist.
    private Radzen.Blazor.RadzenTextBox? _listRenameBox;
    private Radzen.Blazor.RadzenTextBox? _boardRenameBox;
    private Radzen.Blazor.RadzenTextBox? _cardComposerBox;
    private Radzen.Blazor.RadzenTextBox? _listComposerBox;
    private Func<Radzen.Blazor.RadzenTextBox?>? _focusTarget;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        Radzen.Blazor.RadzenTextBox? box = _focusTarget?.Invoke();
        _focusTarget = null;
        if (box is not null)
        {
            await box.Element.FocusAsync();
        }
    }

    private void StartRenamingList(BoardListDto list)
    {
        _renamingListId = list.Id;
        _renamingListName = list.Name;
        _focusTarget = () => _listRenameBox;
    }

    private async Task CommitListRenameAsync()
    {
        if (_renamingListId is not { } listId)
        {
            return;
        }

        string name = (_renamingListName ?? string.Empty).Trim();
        BoardListDto? current = _lists?.FirstOrDefault(list => list.Id == listId);
        _renamingListId = null;
        if (name.Length > 0 && current is not null && name != current.Name)
        {
            await RenameListAsync(listId, name);
        }
    }

    private async Task OnListRenameKeyDownAsync(KeyboardEventArgs e)
    {
        if (e.IsEnter)
        {
            await CommitListRenameAsync();
        }
        else if (e.IsEscape)
        {
            _renamingListId = null;
        }
    }

    private void StartRenamingBoard()
    {
        if (_board is null)
        {
            return;
        }

        _renamingBoardName = _board.Name;
        _renamingBoard = true;
        _focusTarget = () => _boardRenameBox;
    }

    private async Task CommitBoardRenameAsync()
    {
        if (!_renamingBoard || _board is null)
        {
            return;
        }

        _renamingBoard = false;
        string name = (_renamingBoardName ?? string.Empty).Trim();
        if (name.Length == 0 || name == _board.Name)
        {
            return;
        }

        ApiResult<BoardDto> result = await BoardsApi.RenameAsync(BoardId, name);
        if (result.IsSuccess)
        {
            _board = result.Value;
        }
    }

    private async Task OnBoardRenameKeyDownAsync(KeyboardEventArgs e)
    {
        if (e.IsEnter)
        {
            await CommitBoardRenameAsync();
        }
        else if (e.IsEscape)
        {
            _renamingBoard = false;
        }
    }

    private void OnBoardTitleKeyDown(KeyboardEventArgs e)
    {
        if (e.IsEnter)
        {
            StartRenamingBoard();
        }
    }

    private void OnListTitleKeyDown(KeyboardEventArgs e, BoardListDto list)
    {
        if (e.IsEnter)
        {
            StartRenamingList(list);
        }
    }

    // ── List drag-to-reorder ─────────────────────────────────
    private Guid? _draggingListId;

    private void OnListDragStart(Guid listId)
    {
        _draggingListId = listId;
        _draggingCardId = null;
        _dropTarget = null;
    }

    private async Task<bool> TryDropListAsync(Guid targetListId)
    {
        Guid? draggedId = _draggingListId;
        _draggingListId = null;
        if (draggedId is not { } listId || _lists is null)
        {
            return draggedId is not null;
        }

        List<BoardListDto> ordered = _lists.OrderBy(list => list.Position).ToList();
        int from = ordered.FindIndex(list => list.Id == listId);
        int to = ordered.FindIndex(list => list.Id == targetListId);
        if (from < 0 || to < 0 || from == to)
        {
            return true;
        }

        BoardListDto dragged = ordered[from];
        ordered.RemoveAt(from);
        ordered.Insert(to, dragged);
        double position = CardDropPosition.Between(
            to > 0 ? ordered[to - 1].Position : null,
            to < ordered.Count - 1 ? ordered[to + 1].Position : null);

        await MoveListToPositionAsync(listId, position);
        return true;
    }

    // ── Board settings ───────────────────────────────────────
    private void ToggleSettings()
    {
        _showSettings = !_showSettings;
        if (_showSettings && _board is not null)
        {
            _renameModel.NewName = _board.Name;
            _descriptionModel.NewDescription = _board.Description;
            _newVisibility = _board.Visibility.ToString().ToLowerInvariant();
        }
    }

    // ── Board colour ─────────────────────────────────────────
    private async Task SetBoardColorAsync(string? colorName)
    {
        ApiResult<BoardDto> result = await BoardsApi.SetColorAsync(BoardId, colorName);
        if (result.HasValue)
        {
            _board = result.Value;
        }
    }

    private static async Task OnSwatchKeyAsync(KeyboardEventArgs e, Func<Task> action)
    {
        if (e.IsActivation)
        {
            await action();
        }
    }

    // ── Copy list ────────────────────────────────────────────
    private async Task PromptCopyListAsync(Guid listId, string currentName)
    {
        object? result = await DialogService.OpenAsync<CopyListDialog>(
            L["ListCopyTitle"],
            new Dictionary<string, object?>
            {
                { nameof(CopyListDialog.CurrentName), L["ListCopyDefaultName", currentName].Value },
            },
            new DialogOptions { Width = "min(440px, 95vw)", Height = "auto", CloseDialogOnOverlayClick = true });

        if (result is CopyListChoice choice)
        {
            ApiResult<BoardListDto> copy = await ListsApi.CopyAsync(listId, choice);
            if (copy.IsSuccess)
            {
                await ReloadListsAndCardsAsync();
            }
        }
    }

    // ── List menu: WIP limit, sort, archive all (M3) ──────────
    private async Task PromptWipLimitAsync(Guid listId, int? current)
    {
        object? result = await DialogService.OpenAsync<ListLimitDialog>(
            L["ListWipLimit"],
            new Dictionary<string, object?> { { nameof(ListLimitDialog.Current), current } },
            new DialogOptions { Width = "min(380px, 95vw)", Height = "auto", CloseDialogOnOverlayClick = true });

        if (result is int limit)
        {
            ApiResult<BoardListDto> set = await ListsApi.SetLimitAsync(listId, limit > 0 ? limit : null);
            if (set.IsSuccess)
            {
                await ReloadListsAndCardsAsync();
            }
            else
            {
                // e.g. a soft limit above a hard cap set by an agent.
                Notifications.Notify(new NotificationMessage
                {
                    Severity = NotificationSeverity.Error,
                    Summary = L["ListWipLimit"],
                    Detail = set.Error ?? string.Empty,
                    Duration = 6000,
                });
            }
        }
    }

    private async Task SortListAsync(Guid listId, ListCardSort sort)
    {
        ApiResult result = await ListsApi.SortAsync(listId, sort);
        if (result.IsSuccess)
        {
            await ReloadListsAndCardsAsync();
        }
    }

    private async Task ArchiveAllCardsAsync(Guid listId)
    {
        ApiResult<IReadOnlyList<Guid>> result = await ListsApi.ArchiveCardsAsync(listId);
        if (!result.IsSuccess || result.Value is not { Count: > 0 } archived)
        {
            return;
        }

        await ReloadListsAndCardsAsync();
        Notifications.ShowUndo(L["UndoCardsArchived"], L.Plural("UndoCardsArchivedCount", archived.Count), async () =>
        {
            foreach (Guid cardId in archived)
            {
                await CardsApi.RestoreAsync(cardId);
            }

            await ReloadListsAndCardsAsync();
            await InvokeAsync(StateHasChanged);
        });
    }
}
