using System.Globalization;
using Cardscape.Web.Services;
using Cardscape.Web.Services.Api;
using Cardscape.Web.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Radzen;

namespace Cardscape.Web.Pages;

public sealed partial class CardDetail
{
    [Parameter] public Guid CardId { get; set; }

    // BETA-A2-005: the second `@page` template
    // `/cards/{CardId:guid}/{BoardId:guid}` is used by BoardDetail.razor
    // to scope the deep link to the originating board. The parameter
    // is read by `BackToBoardHref` so the trimmer keeps the setter;
    // see BUG-A4-001 — without a reader the IL trimmer silently
    // drops the property from the CardDetail type metadata and Blazor's
    // router then throws "does not have a property matching the name
    // 'BoardId'" the moment a deep link is opened. The getter is the
    // back link the user actually clicks.
    [Parameter] public Guid BoardId { get; set; }

    // BUG-A4-001 — keeps the BoardId property alive through trimming
    // and provides the back-to-board link the deep-link template exists
    // for. Returns the workspaces index when the user opened the card
    // via /cards/{id} (no BoardId in the URL) so the link is always
    // safe to render.
    private string BackToBoardHref =>
        BoardId == Guid.Empty ? "workspaces" : $"boards/{BoardId}";

    /// <summary>
    /// True when the card is shown in the side panel over its board
    /// (BoardDetail opens it for <c>?card=</c>) instead of as a page.
    /// </summary>
    [Parameter] public bool Embedded { get; set; }

    private bool _asideExpanded;

    /// <summary>The administrator's choice for narrow screens (System settings → Display).</summary>
    private string MobileLayoutClass => Instance.Current.MobileCardLayout switch
    {
        Cardscape.Contracts.Settings.MobileCardLayout.ActionsFirst => "is-actions-first",
        Cardscape.Contracts.Settings.MobileCardLayout.ActionsCollapsed => "is-actions-collapsed",
        _ => "is-content-first",
    };

    private string FullPageHref => BoardId == Guid.Empty ? $"cards/{CardId}" : $"cards/{CardId}/{BoardId}";

    private void GoBackToBoard()
    {
        if (Embedded)
        {
            DialogService.CloseSide();
            return;
        }

        Nav.NavigateTo(BackToBoardHref);
    }

    private CardDto? _card;
    private string? _commandError;
    private bool _notFound;
    private bool _editingTitle;
    private string _editingTitleValue = string.Empty;
    private CancellationTokenSource? _titleCts;
    private IReadOnlyList<CommentDto>? _comments;
    private string? _commentsError;
    private IReadOnlyList<CustomFieldValueDto>? _fieldValues;
    private string? _fieldValuesError;
    private IReadOnlyList<ActivityDto>? _recentActivity;
    private string? _activityError;
    private CardVoteStateDto? _voteState;
    private string? _voteError;
    private IReadOnlyList<ChecklistDto>? _checklists;
    private string? _checklistsError;
    private string _newChecklistTitle = string.Empty;
    private string _newChecklistItemText = string.Empty;
    private CardRecurrenceDto? _recurrence;
    private string? _recurrenceError;
    private int _recurrenceIntervalDays = 7;
    private bool _addingComment;
    private bool _togglingVote;
    private bool _aiBusy;

    /// <summary>The assistant actions are offered only while the administrator keeps AI enabled.</summary>
    private bool AiEnabled => Instance.Current.AiEnabled;
    private bool _snoozing;
    private string? _aiGeneratedDescription;
    private string? _aiSummary;
    // BUG-A5-002 — attachments list / upload / download state.
    private IReadOnlyList<AttachmentDto>? _attachments;
    private string? _attachmentsError;
    private bool _uploadingAttachment;
    private IReadOnlyList<AiOwnerSuggestionDto>? _aiSuggestedOwners;
    private readonly AddCommentModel _addCommentModel = new();

    // P3.2 / G6b — default the snooze picker to "tomorrow 9am"
    // so the common case is one click. The backend rejects
    // values that are not strictly in the future, so the date
    // is computed off the local clock each time the user opens
    // the page (kept in @code so the same default persists
    // across re-renders within the same session). Named
    // `snoozeUntilLocal` to avoid clashing with the
    // `CardDto.SnoozeUntil` property in the markup.
    private DateTimeOffset _snoozeUntilLocal = DateTimeOffset.Now.AddDays(1)
        .Date.AddHours(9);

    private static string CardDateTimeFormat =>
        $"{CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern} HH:mm";

    // P3.4 / MetadataList adapters — translate the card projection
    // into the IReadOnlyList<MetadataListItem> shape that the
    // <MetadataList> shared component expects. Members, labels and
    // the due date render in the header (Trello-style) instead.
    private IReadOnlyList<MetadataListItem> CardMetaItems => _card is null
        ? Array.Empty<MetadataListItem>()
        :
        [
            MetadataListItem.Text(L["CardCreated"], _card.CreatedAt.LocalDateTime.ToString("g", CultureInfo.CurrentCulture)),
            // BUG-A5-003 — see test-results/beta/reports/A5-card-extras.md.
            // The header now surfaces comment / attachment /
            // checklist counts alongside the existing member /
            // label counts so the user can see at a glance which
            // cards carry attachments or open discussions.
            MetadataListItem.Text(L["CardComments"], (_comments?.Count ?? _card.CommentCount).ToString(CultureInfo.CurrentCulture)),
            MetadataListItem.Text(L["CardAttachments"], (_attachments?.Count ?? _card.AttachmentCount).ToString(CultureInfo.CurrentCulture)),
            MetadataListItem.Text(L["CardChecklists"], (_checklists?.Count ?? _card.ChecklistCount).ToString(CultureInfo.CurrentCulture))
        ];

    private IReadOnlyList<MetadataListItem> CustomFieldItems => _fieldValues is null
        ? Array.Empty<MetadataListItem>()
        : _fieldValues
            .Select(v => MetadataListItem.Text(
                string.IsNullOrWhiteSpace(v.FieldName) ? FieldKindLabel(v.Kind) : v.FieldName,
                FormatFieldValue(v)))
            .ToList();

    private async Task ReloadChecklistsAsync()
    {
        ApiResult<IReadOnlyList<ChecklistDto>> checklistsResult =
            await Checklists.ListForCardAsync(CardId);
        _checklists = checklistsResult.IsSuccess ? checklistsResult.Value : null;
        _checklistsError = checklistsResult.IsSuccess
            ? null
            : checklistsResult.Error ?? L["CardSectionLoadFailed", L["CardChecklists"]];
    }

    protected override async Task OnParametersSetAsync()
    {
        if (!_shortcutsHooked)
        {
            _shortcutsHooked = true;
            Shortcuts.Pressed += OnShortcutAsync;
        }

        await Instance.GetAsync();
        ApiResult<CardDto> cardResult = await Cards.GetAsync(CardId);
        if (cardResult.IsSuccess)
        {
            _card = cardResult.Value;
            _notFound = false;
        }
        else
        {
            // Treat both 404 (not found) and 403 (not a member) as
            // "not found" for the page — we do not want to leak the
            // difference to a deep-linked user who has no business
            // knowing the card exists. BETA-8-UI-#5.
            _card = null;
            _notFound = true;
            return;
        }

        Task<ApiResult<IReadOnlyList<CommentDto>>> commentsTask = Comments.ListForCardAsync(CardId);
        Task<ApiResult<IReadOnlyList<CustomFieldValueDto>>> valuesTask = CustomFields.ListValuesForCardAsync(CardId);
        Task<ApiResult<ActivityPageDto>> activityTask = Activities.ListForCardAsync(CardId, cursor: null, limit: 20);
        Task<ApiResult<CardVoteStateDto>> voteTask = Votes.GetStateAsync(CardId);
        Task<ApiResult<IReadOnlyList<ChecklistDto>>> checklistsTask = Checklists.ListForCardAsync(CardId);
        Task<ApiResult<CardRecurrenceDto?>> recurrenceTask = Recurrence.GetAsync(CardId);
        Task<ApiResult<IReadOnlyList<AttachmentDto>>> attachmentsTask = Attachments.ListAsync(CardId);
        Task boardContextTask = LoadBoardContextAsync();
        _openPanel = CardPanel.None;

        await Task.WhenAll(commentsTask, valuesTask, activityTask, voteTask,
            checklistsTask, recurrenceTask, attachmentsTask, boardContextTask);

        ApiResult<IReadOnlyList<CommentDto>> commentsResult = await commentsTask;
        (_comments, _commentsError) = CollectionOutcome(commentsResult, L["CardComments"]);
        ApiResult<IReadOnlyList<CustomFieldValueDto>> valuesResult = await valuesTask;
        (_fieldValues, _fieldValuesError) = CollectionOutcome(valuesResult, L["CustomFieldsTitle"]);
        ApiResult<ActivityPageDto> activityResult = await activityTask;
        _recentActivity = activityResult.IsSuccess ? activityResult.Value?.Items ?? [] : null;
        _activityError = ErrorOutcome(activityResult, L["ActivityTitle"]);
        ApiResult<CardVoteStateDto> voteResult = await voteTask;
        _voteState = voteResult.IsSuccess ? voteResult.Value : null;
        _voteError = ErrorOutcome(voteResult, L["CardVotesLabel"]);
        ApiResult<IReadOnlyList<ChecklistDto>> checklistsResult = await checklistsTask;
        (_checklists, _checklistsError) = CollectionOutcome(checklistsResult, L["CardChecklists"]);
        ApiResult<CardRecurrenceDto?> recurrenceResult = await recurrenceTask;
        _recurrence = recurrenceResult.IsSuccess ? recurrenceResult.Value : null;
        _recurrenceError = ErrorOutcome(recurrenceResult, L["CardRecurrence"]);
        ApiResult<IReadOnlyList<AttachmentDto>> attachmentsResult = await attachmentsTask;
        (_attachments, _attachmentsError) = CollectionOutcome(attachmentsResult, L["CardAttachments"]);
    }

    private (IReadOnlyList<T>? Value, string? Error) CollectionOutcome<T>(
        ApiResult<IReadOnlyList<T>> result,
        string section) => result.IsSuccess
            ? (result.Value ?? [], null)
            : (null, result.Error ?? L["CardSectionLoadFailed", section]);

    private string? ErrorOutcome<T>(ApiResult<T> result, string section) =>
        result.IsSuccess ? null : result.Error ?? L["CardSectionLoadFailed", section];

    // The inline alert sits above the title and can be scrolled out
    // of view when the failing control is further down the page, so
    // every failure is also raised as a toast.
    private void NotifyCommandError(string action)
    {
        if (_commandError is not null)
        {
            Notify.Notify(NotificationSeverity.Error, action, _commandError, TimeSpan.FromSeconds(8));
        }
    }

    private void CaptureCommandOutcome(ApiResult result, string action)
    {
        _commandError = result.IsSuccess ? null : result.Error ?? L["CardActionFailed", action];
        if (result.IsSuccess)
        {
            _ = RefreshActivityAsync();
        }
        else
        {
            NotifyCommandError(action);
        }
    }

    private void CaptureCommandOutcome<T>(ApiResult<T> result, string action)
    {
        _commandError = result.IsSuccess ? null : result.Error ?? L["CardActionFailed", action];
        if (result.IsSuccess)
        {
            _ = RefreshActivityAsync();
        }
        else
        {
            NotifyCommandError(action);
        }
    }

    /// <summary>The activity panel was only read on load, so a change made
    /// on this page (description, checklist, comment...) did not show up in
    /// it until a full reload. Refetch it after every successful command.</summary>
    private async Task RefreshActivityAsync()
    {
        try
        {
            ApiResult<ActivityPageDto> result = await Activities.ListForCardAsync(CardId, cursor: null, limit: 20);
            if (result.IsSuccess)
            {
                _recentActivity = result.Value?.Items ?? [];
                await InvokeAsync(StateHasChanged);
            }
        }
        catch (ObjectDisposedException)
        {
            // The page was left before the refresh came back.
        }
    }

    private void StartEditingTitle()
    {
        if (_card is null)
        {
            return;
        }
        _editingTitleValue = _card.Title;
        _editingTitle = true;
        _focusTitle = true;
    }

    // BETA-8-UI-#15 - manual description editor. The state lives
    // on the page so a Cancel does not lose the original value
    // until the user clicks Edit again.
    private bool _editingDescription;
    private string _editingDescriptionValue = string.Empty;
    private bool _savingDescription;
    private MarkdownEditor? _descriptionEditor;
    private bool _focusDescription;

    private void StartEditingDescription()
    {
        if (_card is null)
        {
            return;
        }
        _editingDescriptionValue = _card.Description ?? string.Empty;
        _editingDescription = true;
        _focusDescription = true;
    }

    private async Task SaveDescriptionAsync()
    {
        if (!_editingDescription || _card is null || _savingDescription)
        {
            return;
        }
        _savingDescription = true;
        try
        {
            // BUG-A4-005 — read the value through the form's
            // Data slot instead of the @bind-Value field. The form
            // commits the value on submit, so by the time this
            // handler runs the Data parameter is guaranteed to
            // reflect what the user typed, even if the click
            // happened before the textarea blurred.
            string value = _editingDescriptionValue ?? string.Empty;
            ApiResult<CardDto> result = await Cards.ChangeDescriptionAsync(
                CardId, value);
            CaptureCommandOutcome(result, L["DescriptionSave"]);
            if (result.HasValue)
            {
                _card = result.Value;
            }
            _editingDescription = false;
        }
        finally
        {
            _savingDescription = false;
        }
    }

    private async Task HandleTitleKeyDownAsync(KeyboardEventArgs args)
    {
        if (args.IsEnter)
        {
            await SaveTitleAsync();
        }
        else if (args.IsEscape)
        {
            _editingTitle = false;
        }
    }

    private async Task SaveTitleAsync()
    {
        if (!_editingTitle || _card is null)
        {
            return;
        }
        string newTitle = (_editingTitleValue ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(newTitle) || newTitle == _card.Title)
        {
            _editingTitle = false;
            return;
        }
        _titleCts?.Cancel();
        _titleCts?.Dispose();
        _titleCts = new CancellationTokenSource();
        ApiResult<CardDto> result = await Cards.RenameAsync(CardId, newTitle, _titleCts.Token);
        CaptureCommandOutcome(result, L["CardEditTitle"]);
        if (result.HasValue)
        {
            _card = result.Value;
        }
        _editingTitle = false;
    }

    [Inject] private KeyboardShortcuts Shortcuts { get; set; } = default!;

    private bool _shortcutsHooked;

    // "e": edit the description of the card on screen.
    private Task OnShortcutAsync(string key)
    {
        if (key != "e" || _card is null || _editingDescription)
        {
            return Task.CompletedTask;
        }

        return InvokeAsync(() =>
        {
            StartEditingDescription();
            StateHasChanged();
        });
    }

    public void Dispose()
    {
        Shortcuts.Pressed -= OnShortcutAsync;
        _titleCts?.Cancel();
        _titleCts?.Dispose();
        _titleCts = null;
        GC.SuppressFinalize(this);
    }
}
