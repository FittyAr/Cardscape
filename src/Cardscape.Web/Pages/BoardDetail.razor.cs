using Cardscape.Web.Services;
using Cardscape.Web.Services.Api;
using Cardscape.Web.Shared;
using Microsoft.AspNetCore.Components;
using Radzen;

namespace Cardscape.Web.Pages;

public sealed partial class BoardDetail
{
    [Parameter] public Guid BoardId { get; set; }

    /// <summary>
    /// <c>?card={id}</c>: the card open in the side panel over the board.
    /// Kept in the URL so the panel survives a reload, can be shared and
    /// closes with the browser's Back button. <c>/cards/{id}</c> remains
    /// the full-page view for deep links.
    /// </summary>
    [SupplyParameterFromQuery(Name = "card")] public Guid? OpenCardId { get; set; }

    private Guid? _panelCardId;

    [Inject] private NavigationManager Nav { get; set; } = default!;
    [Inject] private IWorkspacesApiClient WorkspacesApi { get; set; } = default!;

    private IReadOnlyList<KanbanColumn<CardSummaryDto>>? KanbanColumns => _lists?.Select(l =>
        new KanbanColumn<CardSummaryDto>(
            l.Id.ToString(),
            l.Name,
            IsFiltering
                ? _cardsByList.GetValueOrDefault(l.Id, []).Where(MatchesFilter).ToList()
                : _cardsByList.GetValueOrDefault(l.Id, []))
    ).ToList();

    private BoardDto? _board;
    private WorkspaceDto? _workspace;
    private IReadOnlyList<BoardListDto>? _lists;
    private Dictionary<Guid, IReadOnlyList<CardSummaryDto>> _cardsByList = [];
    private bool _showAddList;
    private bool _addingList;
    private bool _addingCard;
    private readonly AddListModel _addListModel = new();
    private bool _hubConnected;

    // BETA-6-#6 — board settings panel state.
    private bool _showSettings;
    private readonly RenameBoardModel _renameModel = new();
    private readonly DescriptionBoardModel _descriptionModel = new();
    private IReadOnlyList<VisibilityOption> VisibilityOptions =>
    [
        new("private", L["BoardsVisibilityPrivate"]),
        new("workspace", L["BoardsVisibilityWorkspace"]),
        new("public", L["BoardsVisibilityPublic"])
    ];

    private sealed record VisibilityOption(string Value, string Label);
    private string _newVisibility = "private";

    private Guid? _openAddCardFor;
    private string _newCardTitle = string.Empty;

    // P3.2 / G6b — "show snoozed" toggle. Default off so the
    // board view matches the API default (snoozed cards are
    // hidden unless the caller asks for them via
    // ?includeSnoozed=true). Flipping the button re-fetches
    // the board cards with the new flag.
    private bool _showSnoozed;
    private bool _togglingSnoozed;

    // Card aging: the board-scoped CardAging extension stores the
    // chosen mode in its ConfigJson. We fetch it once with the rest
    // of the board data and apply the opacity in the card template.
    private const BoardExtensionKind CardAgingKind = BoardExtensionKind.CardAging;
    private CardAgingMode _agingMode = CardAgingMode.Disabled;
    private DateTimeOffset _now = DateTimeOffset.UtcNow;

    private Guid _lastSubscribedBoardId;
    private bool _boardNotFound;

    protected override async Task OnParametersSetAsync()
    {
        if (!_shortcutsHooked)
        {
            _shortcutsHooked = true;
            Shortcuts.Pressed += OnShortcutAsync;
        }

        // Opening or closing a card only changes the query string: keep
        // the loaded board instead of fetching everything again.
        if (_board is not null && _lastSubscribedBoardId == BoardId && _board.Id == BoardId)
        {
            SyncCardPanel();
            return;
        }

        ApiResult<BoardDto> boardResult = await BoardsApi.GetAsync(BoardId);
        _board = boardResult.IsSuccess ? boardResult.Value : null;
        _boardNotFound = _board is null;
        if (_boardNotFound)
        {
            // Nothing else on the page can load for a board the caller
            // cannot open; stop here instead of joining its hub group,
            // and drop what was left of the previous board: its hub
            // group (its events would reload this page) and its card panel.
            DialogService.CloseSide();
            if (_lastSubscribedBoardId != Guid.Empty)
            {
                Guid previous = _lastSubscribedBoardId;
                _lastSubscribedBoardId = Guid.Empty;
                try
                {
                    await HubClient.LeaveBoardAsync(previous);
                }
                catch
                {
                    // Best effort; the connection might already be gone.
                }
            }

            return;
        }
        if (_board is not null)
        {
            ApiResult<WorkspaceDto> wsResult = await WorkspacesApi.GetAsync(_board.WorkspaceId);
            if (wsResult.IsSuccess)
            {
                _workspace = wsResult.Value;
            }
        }

        if (_lastSubscribedBoardId != BoardId)
        {
            // Navigating between boards reuses this component: drop
            // the previous board's transient UI state.
            ClearFilters();
            _showSettings = false;
            _showArchived = false;
            _renamingListId = null;
            _renamingBoard = false;
            _boardMembers = null;
        }

        await Task.WhenAll(ReloadListsAndCardsAsync(), ReloadAgingModeAsync(), ReloadLabelsAsync(), ReloadBoardMembersAsync());

        if (_lastSubscribedBoardId != BoardId)
        {
            // BETA-8-UI-#4 - see test-results/r8/r8-report.md.
            // Handlers are attached once per component; switching
            // boards only moves the hub group membership, otherwise
            // every event would fire the reload once per board visited.
            Guid previousBoardId = _lastSubscribedBoardId;
            _lastSubscribedBoardId = BoardId;
            await SubscribeToHubAsync(previousBoardId);
        }

        SyncCardPanel();
    }

    private void SyncCardPanel()
    {
        if (OpenCardId is { } cardId && cardId != Guid.Empty)
        {
            if (_panelCardId != cardId)
            {
                if (_panelCardId is not null)
                {
                    DialogService.CloseSide();
                }

                _ = ShowCardPanelAsync(cardId);
            }
        }
        else if (_panelCardId is not null)
        {
            // Back button (or a link) removed ?card=: close the panel.
            DialogService.CloseSide();
        }
    }

    private async Task ShowCardPanelAsync(Guid cardId)
    {
        _panelCardId = cardId;
        await DialogService.OpenSideAsync<CardDetail>(
            string.Empty,
            new Dictionary<string, object?>
            {
                [nameof(CardDetail.CardId)] = cardId,
                [nameof(CardDetail.BoardId)] = BoardId,
                [nameof(CardDetail.Embedded)] = true,
            },
            new SideDialogOptions
            {
                Position = DialogPosition.Right,
                Width = "min(60rem, 100vw)",
                ShowTitle = false,
                ShowMask = true,
                CloseDialogOnOverlayClick = true,
                CssClass = "cs-card-panel",
            });

        if (_panelCardId != cardId)
        {
            // Another card replaced this one; its own task owns the panel now.
            return;
        }

        _panelCardId = null;
        if (OpenCardId == cardId)
        {
            // Closed from the panel itself: drop ?card= without adding a
            // history entry, so Back does not reopen what was just closed.
            Nav.NavigateTo($"boards/{BoardId}", replace: true);
        }

        // Anything edited in the panel (title, labels, dates, checklist
        // counts…) shows on the board right away.
        await ReloadListsAndCardsAsync();
        await InvokeAsync(StateHasChanged);
    }

    private async Task SubscribeToHubAsync(Guid previousBoardId)
    {
        try
        {
            if (!_subscribedToHub)
            {
                _subscribedToHub = true;
                HubClient.CardCreated += OnHubCardCreatedAsync;
                HubClient.CardUpdated += OnHubCardUpdatedAsync;
                HubClient.CardMoved += OnHubCardMovedAsync;
                HubClient.CardCompleted += OnHubCardCompletedAsync;
                HubClient.CardReopened += OnHubCardReopenedAsync;
                HubClient.CardArchived += OnHubCardArchivedAsync;
                HubClient.CardRestored += OnHubCardRestoredAsync;
                HubClient.ListCreated += OnHubListCreatedAsync;
                HubClient.ListRenamed += OnHubListCreatedAsync;
                HubClient.ListArchived += OnHubListCreatedAsync;
                HubClient.ListRestored += OnHubListCreatedAsync;
                HubClient.CommentAdded += OnHubCommentAddedAsync;
                HubClient.LabelCreated += OnHubLabelCreatedAsync;
            }

            await HubClient.StartAsync();
            if (previousBoardId != Guid.Empty)
            {
                await HubClient.LeaveBoardAsync(previousBoardId);
            }

            await HubClient.JoinBoardAsync(BoardId);
            _hubConnected = HubClient.IsConnected;
        }
        catch
        {
            _hubConnected = false;
        }
    }

    private async Task OnHubCardCreatedAsync(CardEventPayload _)
    {
        await ReloadListsAndCardsAsync();
        await InvokeAsync(StateHasChanged);
    }

    private async Task OnHubCardUpdatedAsync(CardEventPayload _) =>
        await OnHubCardCreatedAsync(default!);

    private async Task OnHubLabelCreatedAsync(LabelEventPayload _)
    {
        await ReloadLabelsAsync();
        await InvokeAsync(StateHasChanged);
    }

    private async Task OnHubCardMovedAsync(CardMovedPayload _) =>
        await OnHubCardCreatedAsync(default!);

    private async Task OnHubCardCompletedAsync(CardEventPayload _) =>
        await OnHubCardCreatedAsync(default!);

    private async Task OnHubCardReopenedAsync(CardEventPayload _) =>
        await OnHubCardCreatedAsync(default!);

    private async Task OnHubCardArchivedAsync(CardEventPayload _) =>
        await OnHubCardCreatedAsync(default!);

    private async Task OnHubCardRestoredAsync(CardEventPayload _) =>
        await OnHubCardCreatedAsync(default!);

    private async Task OnHubListCreatedAsync(ListEventPayload _) =>
        await OnHubCardCreatedAsync(default!);

    private async Task OnHubCommentAddedAsync(CommentEventPayload _) =>
        await OnHubCardCreatedAsync(default!);

    [Inject] private KeyboardShortcuts Shortcuts { get; set; } = default!;

    private bool _shortcutsHooked;

    // "n": new card in the first list, unless a card is open on top.
    private Task OnShortcutAsync(string key)
    {
        if (key != "n" || _panelCardId is not null || _lists is not { Count: > 0 } lists || _board is null || _board.IsArchived)
        {
            return Task.CompletedTask;
        }

        return InvokeAsync(() =>
        {
            OpenCardComposer(lists[0].Id);
            StateHasChanged();
        });
    }

    public async ValueTask DisposeAsync()
    {
        Shortcuts.Pressed -= OnShortcutAsync;
        HubClient.CardCreated -= OnHubCardCreatedAsync;
        HubClient.CardUpdated -= OnHubCardUpdatedAsync;
        HubClient.CardMoved -= OnHubCardMovedAsync;
        HubClient.CardCompleted -= OnHubCardCompletedAsync;
        HubClient.CardReopened -= OnHubCardReopenedAsync;
        HubClient.CardArchived -= OnHubCardArchivedAsync;
        HubClient.CardRestored -= OnHubCardRestoredAsync;
        HubClient.ListCreated -= OnHubListCreatedAsync;
        HubClient.ListRenamed -= OnHubListCreatedAsync;
        HubClient.ListArchived -= OnHubListCreatedAsync;
        HubClient.ListRestored -= OnHubListCreatedAsync;
        HubClient.CommentAdded -= OnHubCommentAddedAsync;
        HubClient.LabelCreated -= OnHubLabelCreatedAsync;

        try
        {
            await HubClient.LeaveBoardAsync(BoardId);
        }
        catch
        {
            // Best effort; connection might already be dead.
        }

        GC.SuppressFinalize(this);
    }

    private bool _subscribedToHub;

    private async Task ReloadListsAndCardsAsync()
    {
        ApiResult<IReadOnlyList<BoardListDto>> listsResult = await ListsApi.ListForBoardAsync(BoardId);
        _lists = listsResult.IsSuccess ? listsResult.Value : [];

        // BETA-7-#12 / BETA-8-UI-#4 - see test-results/BETA-TEST-REPORT.md
        // and test-results/r8/r8-report.md.
        // The previous incarnation had two race conditions:
        //   (a) the SignalR `CardCreated` event fires after the
        //       HTTP 201 returns, so the create-card flow ends up
        //       calling ReloadListsAndCardsAsync twice (once from
        //       ConfirmAddCardAsync, once from OnHubCardCreatedAsync) and the
        //       in-place append could duplicate cards if the two
        //       reloads interleaved with Clear() in between;
        //   (b) the hub subscriptions were re-wired on every
        //       OnParametersSetAsync call, so after a hot-reload
        //       the handlers fired N times.
        // Fix: build a brand-new dictionary from the server
        // response (no in-place mutation, no chance of duplicates)
        // and gate the hub subscription so it happens exactly once
        // for the component's lifetime.
        ApiResult<IReadOnlyList<CardSummaryDto>> cardsResult = await CardsApi.ListForBoardAsync(
            BoardId, includeArchived: false, includeSnoozed: _showSnoozed);
        Dictionary<Guid, IReadOnlyList<CardSummaryDto>> next = [];
        if (cardsResult.HasValue)
        {
            HashSet<Guid> seenIds = [];
            Dictionary<Guid, List<CardSummaryDto>> grouped = [];
            foreach (CardSummaryDto card in cardsResult.Value)
            {
                if (!seenIds.Add(card.Id))
                {
                    continue;
                }

                if (!grouped.TryGetValue(card.ListId, out List<CardSummaryDto>? bucket))
                {
                    bucket = [];
                    grouped[card.ListId] = bucket;
                }

                bucket.Add(card);
            }
            foreach (KeyValuePair<Guid, List<CardSummaryDto>> kv in grouped)
            {
                // Drop positions are computed from the rendered order,
                // so it must be the persisted order.
                next[kv.Key] = kv.Value.OrderBy(card => card.Position).ToList();
            }
        }
        _cardsByList = next;
        await ReloadCardFieldValuesAsync();
    }

    // M1 — values of the "show on card" custom fields, by card.
    [Inject] private ICustomFieldsApiClient CustomFieldsApi { get; set; } = default!;

    private Dictionary<Guid, List<CustomFieldValueDto>> _cardFieldValues = [];

    private async Task ReloadCardFieldValuesAsync()
    {
        ApiResult<IReadOnlyList<CustomFieldValueDto>> values = await CustomFieldsApi.ListCardFrontValuesAsync(BoardId);
        _cardFieldValues = values.HasValue
            ? values.Value
                .GroupBy(value => value.CardId)
                .ToDictionary(group => group.Key, group => group.OrderBy(value => value.Position).ThenBy(value => value.FieldName).ToList())
            : [];
    }
}
