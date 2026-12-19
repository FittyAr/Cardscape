using Cardscape.Web.Services;
using Cardscape.Web.Shared;
using Microsoft.AspNetCore.Components;
using Radzen;

namespace Cardscape.Web.Pages;

public sealed partial class CardDetail
{
    private async Task ToggleVoteAsync()
    {
        if (_togglingVote) return;
        _togglingVote = true;
        try
        {
            ApiResult<CardVoteStateDto> result = await Votes.ToggleAsync(CardId);
            CaptureCommandOutcome(result, L["CardVote"]);
            if (result.IsSuccess)
            {
                _voteState = result.Value;
            }
        }
        finally
        {
            _togglingVote = false;
        }
    }

    private async Task CompleteAsync()
    {
        if (_card is null) return;
        ApiResult<CardDto> result = await Cards.CompleteAsync(CardId);
        CaptureCommandOutcome(result, L["CardComplete"]);
        if (result.IsSuccess) _card = result.Value;
    }

    private async Task ReopenAsync()
    {
        if (_card is null) return;
        ApiResult<CardDto> result = await Cards.ReopenAsync(CardId);
        CaptureCommandOutcome(result, L["ActivityKindReopen"]);
        if (result.IsSuccess) _card = result.Value;
    }

    private async Task ToggleArchiveAsync()
    {
        if (_card is null) return;
        bool archiving = !_card.IsArchived;
        ApiResult<CardDto> result = archiving
            ? await Cards.ArchiveAsync(CardId)
            : await Cards.RestoreAsync(CardId);
        CaptureCommandOutcome(result, archiving ? L["ActivityKindArchive"] : L["ActivityKindRestore"]);
        if (!result.IsSuccess) return;

        _card = result.Value;
        if (archiving)
        {
            Notify.ShowUndo(L["UndoCardArchived"], _card!.Title, async () =>
            {
                ApiResult<CardDto> restored = await Cards.RestoreAsync(CardId);
                CaptureCommandOutcome(restored, L["ActivityKindRestore"]);
                if (restored.IsSuccess)
                {
                    _card = restored.Value;
                    await InvokeAsync(StateHasChanged);
                }
            });
        }
    }

    // BETA-6-#7 — see test-results/BETA-TEST-REPORT.md.
    // The card DELETE endpoint landed in BETA-5-#5 but the Blazor
    // client never wired a button to it. We add a red "Delete"
    // button in the card actions strip; on success we navigate
    // back to the workspace page (the CardDto does not carry the
    // board id directly, so the cheapest stable post-delete
    // landing is the workspace the user came from — the back
    // button still works for the in-board flow).

    // BETA-7-#11 — see test-results/BETA-TEST-REPORT.md.
    // The previous incarnation hard-deleted the card on
    // a single click. We gate the action on a
    // `ConfirmAsync` dialog so an accidental click on
    // the wrong button doesn't drop a card.
    private async Task DeleteCardAsync()
    {
        if (_card is null)
        {
            return;
        }

        bool confirmed = await DialogService.Confirm(
            L["DeleteCardDialogBody", _card.Title],
            L["DeleteCardDialogTitle"],
            new ConfirmOptions
            {
                OkButtonText = L["DeleteCardDialogConfirm"],
                CancelButtonText = L["DeleteCardDialogCancel"]
            }) ?? false;
        if (!confirmed)
        {
            return;
        }

        ApiResult result = await Cards.DeleteAsync(CardId);
        CaptureCommandOutcome(result, L["ActionDelete"]);
        if (result.IsSuccess)
        {
            // Back to the board the card came from (the side panel just
            // closes), or the workspaces index for a bare /cards/{id}.
            GoBackToBoard();
        }
    }

    private async Task SnoozeAsync()
    {
        if (_snoozing || _card is null) return;
        if (_snoozeUntilLocal <= DateTimeOffset.Now)
        {
            // The backend enforces this too, but failing fast
            // here keeps the user from clicking through a 400.
            _commandError = L["CardSnoozeFuture"];
            return;
        }

        _snoozing = true;
        try
        {
            ApiResult<DateTimeOffset> result = await Cards.SnoozeAsync(CardId, _snoozeUntilLocal);
            CaptureCommandOutcome(result, L["CardSnooze"]);
            if (result.IsSuccess)
            {
                // Refresh the card so the badge in the header
                // picks up the new snooze without a hard reload.
                await ReloadCardAsync();
            }
        }
        finally
        {
            _snoozing = false;
        }
    }

    private async Task UnsnoozeAsync()
    {
        if (_snoozing || _card is null) return;
        _snoozing = true;
        try
        {
            ApiResult result = await Cards.UnsnoozeAsync(CardId);
            CaptureCommandOutcome(result, L["CardUnsnooze"]);
            if (result.IsSuccess)
            {
                await ReloadCardAsync();
            }
        }
        finally
        {
            _snoozing = false;
        }
    }

    // Shared reload for snooze/unsnooze. Keeps the rest of the
    // page (comments, checklists, etc.) intact and only re-pulls
    // the card itself.
    private async Task ReloadCardAsync()
    {
        ApiResult<CardDto> refreshed = await Cards.GetAsync(CardId);
        CaptureCommandOutcome(refreshed, L["CardRefresh"]);
        if (refreshed.HasValue)
        {
            _card = refreshed.Value;
        }
    }

    private async Task AddCommentAsync()
    {
        if (string.IsNullOrWhiteSpace(_addCommentModel.Body)) return;
        _addingComment = true;
        try
        {
            ApiResult<CommentDto> result = await Comments.AddAsync(CardId, _addCommentModel.Body);
            CaptureCommandOutcome(result, L["ActivityKindComment"]);
            if (result.IsSuccess)
            {
                _comments = [.. (_comments ?? []), result.Value!];
                _addCommentModel.Body = string.Empty;
            }
        }
        finally
        {
            _addingComment = false;
        }
    }

    // P3.3 / G6c — open the "Mirror to..." dialog and, on
    // confirm, call the mirror endpoint. The dialog returns the
    // target list id; the card id is the page's [Parameter].
    private bool _mirroring;

    private async Task OpenMirrorDialogAsync()
    {
        if (_mirroring) return;

        object? result = await DialogService.OpenAsync<MirrorCardDialog>(
            L["MirrorToTitle"],
            new Dictionary<string, object?> { { "SourceCardId", CardId } },
            new DialogOptions { Width = "460px", Height = "auto", CloseDialogOnOverlayClick = true });

        if (result is not MirrorCardDialog.MirrorCardDialogResult payload)
        {
            return;
        }

        _mirroring = true;
        try
        {
            ApiResult<MirrorCardResultDto> mirrorResult =
                await Cards.MirrorToAsync(CardId, payload.TargetListId);
            if (mirrorResult.IsSuccess)
            {
                Notify.Notify(NotificationSeverity.Success, L["MirrorToTitle"],
                    L["MirrorToSuccess"]);
            }
            else
            {
                Notify.Notify(NotificationSeverity.Error, L["MirrorToTitle"],
                    mirrorResult.Error ?? L["MirrorToFailed"]);
            }
        }
        finally
        {
            _mirroring = false;
        }
    }

    private sealed class AddCommentModel
    {
        public string Body { get; set; } = string.Empty;
    }
}
