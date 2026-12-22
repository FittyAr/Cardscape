using System.Security.Cryptography;
using System.Text;
using Cardscape.Application.Abstractions;
using Cardscape.Application.Abstractions.Authentication;
using Cardscape.Application.Abstractions.Integrations;
using Cardscape.Application.Abstractions.Persistence;
using Cardscape.Application.Abstractions.Security;
using Cardscape.Domain.Activities;
using Cardscape.Domain.Authentication.Totp;
using Cardscape.Domain.Authentication.Totp.Errors;
using Cardscape.Domain.Boards;
using Cardscape.Domain.Cards;
using Cardscape.Domain.Checklists;
using Cardscape.Domain.Comments;
using Cardscape.Domain.Common;
using Cardscape.Domain.Idempotency;
using Cardscape.Domain.Integrations.GoogleCalendar;
using Cardscape.Domain.Labels;
using Cardscape.Domain.Lists;
using Cardscape.Domain.Members;
using Cardscape.Domain.Recurrence;
using Cardscape.Domain.Voting;
using Cardscape.Domain.Workspaces;
using OtpNet;

namespace Cardscape.Tests.Common.Fakes;

/// <summary>Deterministic clock. Pin the time in tests so the asserted
/// values don't drift with the wall clock.</summary>
public sealed class FakeClock(DateTimeOffset? start = null) : IClock
{
    public DateTimeOffset UtcNow { get; set; } = start ?? new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public void Advance(TimeSpan by) => UtcNow = UtcNow.Add(by);
}

/// <summary>No-op unit of work. Records call count for assertions.</summary>
public sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCallCount { get; private set; }

    public Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        SaveChangesCallCount++;
        return Task.FromResult(SaveChangesCallCount);
    }
}

/// <summary>Test double for <see cref="IDeploymentRegion"/>. Default
/// region is <see cref="Region.Unspecified"/> (no gating); tests
/// can set <see cref="Region"/> directly to assert the cross-region
/// write guard.</summary>
public sealed class FakeDeploymentRegion : IDeploymentRegion
{
    public Region Region { get; set; } = Region.Unspecified;
}

/// <summary>Deterministic password hasher. The hash is <c>v1.{plaintext}</c>
/// so tests can both create and verify.</summary>
public sealed class FakePasswordHasher : IPasswordHasher
{
    public PasswordHash Hash(string plaintext) =>
        PasswordHash.FromHashed($"{PasswordHash.VersionPrefix}.{plaintext}").Value;

    public bool Verify(string plaintext, PasswordHash hash) =>
        hash.Value == $"{PasswordHash.VersionPrefix}.{plaintext}";
}

/// <summary>Predictable token service. Tokens are the user id encoded
/// as base64. Tracks issued tokens for
/// assertions.</summary>
public sealed class FakeTokenService : ITokenService
{
    public List<(User User, IReadOnlyCollection<string> Roles)> AccessTokensIssued { get; } = [];

    public string IssueAccessToken(User user, IReadOnlyCollection<string> roles)
    {
        AccessTokensIssued.Add((user, roles));
        return Convert.ToBase64String(user.Id.Value.ToByteArray());
    }
}

/// <summary>Settable current user. The handler reads from this in
/// every test scenario.</summary>
public sealed class FakeCurrentUser : ICurrentUser
{
    public bool IsAuthenticated { get; set; }
    public UserId? Id { get; set; }
    public string? Email { get; set; }
    public string? DisplayName { get; set; }
    public IReadOnlyCollection<string> Roles { get; set; } = [];
    public Dictionary<string, string> ExtraClaims { get; } = [];

    public string? FindFirst(string claimType) =>
        ExtraClaims.TryGetValue(claimType, out string? value) ? value : null;

    public static FakeCurrentUser Anonymous() => new() { IsAuthenticated = false };

    public static FakeCurrentUser AuthenticatedAs(User user, params string[] roles) => new()
    {
        IsAuthenticated = true,
        Id = user.Id,
        Email = user.Email.Value,
        DisplayName = user.DisplayName.Value,
        Roles = roles
    };
}

/// <summary>Generic in-memory implementation of <see cref="IRepository{T, TId}"/>.
/// Backed by a <see cref="Dictionary{TKey, TValue}"/>; safe for
/// single-threaded tests.</summary>
public abstract class InMemoryRepositoryBase<T, TId> : IRepository<T, TId>
    where T : Entity<TId>
    where TId : notnull
{
    protected Dictionary<TId, T> Store { get; } = [];

    public IReadOnlyCollection<T> All => Store.Values.ToList();

    public Task<T?> GetByIdAsync(TId id, CancellationToken ct = default) =>
        Task.FromResult(Store.GetValueOrDefault(id));

    public Task AddAsync(T aggregate, CancellationToken ct = default)
    {
        Store[aggregate.Id] = aggregate;
        return Task.CompletedTask;
    }

    public void Remove(T aggregate) => Store.Remove(aggregate.Id);
}

/// <summary>In-memory <see cref="IUserRepository"/>. Supports
/// <see cref="FindByEmailAsync"/> with case-insensitive match.</summary>
public sealed class InMemoryUserRepository : InMemoryRepositoryBase<User, UserId>, IUserRepository
{
    public Task<User?> FindByEmailAsync(string email, CancellationToken ct = default)
    {
        var normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
        return Task.FromResult(Store.Values.FirstOrDefault(u =>
            string.Equals(u.Email.Value, normalized, StringComparison.OrdinalIgnoreCase)));
    }

    public Task<User?> FindByEmailVerificationTokenHashAsync(string tokenHash, CancellationToken ct = default) =>
        Task.FromResult(Store.Values.FirstOrDefault(u => u.EmailVerificationTokenHash == tokenHash));

    public Task<IReadOnlyList<User>> ListByIdsAsync(
        IReadOnlyList<UserId> ids, CancellationToken ct = default)
    {
        HashSet<UserId> idSet = [.. ids];
        IReadOnlyList<User> matches = Store.Values
            .Where(u => idSet.Contains(u.Id))
            .ToList();
        return Task.FromResult(matches);
    }

    public Task<User?> FindWorkspaceUserAsync(
        WorkspaceId workspaceId,
        UserId userId,
        CancellationToken ct = default) =>
        Task.FromResult<User?>(null);

    public Task<IReadOnlyList<User>> ListWorkspaceUsersAsync(
        WorkspaceId workspaceId,
        string? normalizedEmail,
        int skip,
        int take,
        CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<User>>([]);

    public Task<IReadOnlyList<WorkspaceMember>> ListWorkspaceMembersAsync(
        WorkspaceId workspaceId, CancellationToken ct = default)
    {
        // The in-memory workspace list is held on the
        // WorkspaceRepository; for the SCIM tests we just
        // look up the workspace and return its member
        // collection. Tests that need full coverage seed
        // both repositories.
        IReadOnlyList<WorkspaceMember> empty = [];
        return Task.FromResult(empty);
    }

    public Task<IReadOnlyList<User>> ListForAdministrationAsync(
        UserStatusFilter status, CancellationToken ct = default)
    {
        IReadOnlyList<User> rows = Store.Values
            .Where(user => status switch
            {
                UserStatusFilter.Active => user.IsActive && !user.IsDeleted && !user.IsAnonymised,
                UserStatusFilter.Deactivated => !user.IsActive && !user.IsDeleted && !user.IsAnonymised,
                UserStatusFilter.Deleted => user.IsDeleted || user.IsAnonymised,
                _ => true
            })
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<int> CountActiveAdminsAsync(CancellationToken ct = default) =>
        Task.FromResult(Store.Values.Count(user =>
            user.IsAdmin && user.IsActive && !user.IsDeleted && !user.IsAnonymised));

    public Task<bool> AnyAsync(CancellationToken ct = default) =>
        Task.FromResult(Store.Count > 0);
}

/// <summary>In-memory <see cref="IWorkspaceRepository"/>.</summary>
public sealed class InMemoryWorkspaceRepository : InMemoryRepositoryBase<Workspace, WorkspaceId>, IWorkspaceRepository
{
    public Task<IReadOnlyList<Workspace>> ListForUserAsync(Guid userId, CancellationToken ct = default)
    {
        IReadOnlyList<Workspace> rows = Store.Values
            .Where(w => w.Members.Any(m => m.UserId == userId))
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<Workspace>> ListByIdsAsync(
        IReadOnlyList<WorkspaceId> ids,
        CancellationToken ct = default)
    {
        HashSet<WorkspaceId> wanted = [.. ids];
        IReadOnlyList<Workspace> rows = Store.Values
            .Where(workspace => wanted.Contains(workspace.Id))
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<bool> AnyForUserRequiresTwoFactorAsync(Guid userId, CancellationToken ct = default) =>
        Task.FromResult(Store.Values.Any(
            workspace => !workspace.IsDeleted
                && workspace.RequireTwoFactor
                && workspace.Members.Any(member => member.UserId == userId)));

    public Task<Workspace?> GetWithMembersAsync(WorkspaceId id, CancellationToken ct = default) =>
        GetByIdAsync(id, ct);
}

/// <summary>In-memory <see cref="IBoardRepository"/>.</summary>
public sealed class InMemoryBoardRepository : InMemoryRepositoryBase<Board, BoardId>, IBoardRepository
{
    public Task<IReadOnlyList<Board>> ListForWorkspaceAsync(WorkspaceId workspaceId, CancellationToken ct = default)
    {
        IReadOnlyList<Board> rows = Store.Values
            .Where(b => b.WorkspaceId.Value == workspaceId.Value)
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<BoardId>> ListIdsForWorkspacesAsync(
        IReadOnlyList<WorkspaceId> workspaceIds,
        CancellationToken ct = default)
    {
        HashSet<WorkspaceId> wanted = [.. workspaceIds];
        IReadOnlyList<BoardId> rows = Store.Values
            .Where(board => !board.IsDeleted && wanted.Contains(board.WorkspaceId))
            .Select(board => board.Id)
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<BoardId>> ListIdsForMemberAsync(
        IReadOnlyList<WorkspaceId> workspaceIds,
        Guid userId,
        CancellationToken ct = default)
    {
        HashSet<WorkspaceId> wanted = [.. workspaceIds];
        IReadOnlyList<BoardId> rows = Store.Values
            .Where(board => !board.IsDeleted && wanted.Contains(board.WorkspaceId) && board.IsMember(userId))
            .Select(board => board.Id)
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyDictionary<Guid, string>> ListNamesByIdAsync(
        IReadOnlyCollection<BoardId> ids, CancellationToken ct = default)
    {
        IReadOnlyDictionary<Guid, string> names = Store.Values
            .Where(board => ids.Contains(board.Id))
            .ToDictionary(board => board.Id.Value, board => board.Name.Value);
        return Task.FromResult(names);
    }

    public Task<IReadOnlyList<Board>> ListStarredByUserAsync(Guid userId, CancellationToken ct = default)
    {
        IReadOnlyList<Board> rows = Store.Values
            .Where(b => b.Stars.Any(s => s.UserId == userId))
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<Board?> GetWithMembersAsync(BoardId id, CancellationToken ct = default) =>
        GetByIdAsync(id, ct);

    // BETA-3-#3 — see test-results/BETA-TEST-REPORT.md. The
    // in-memory fake mirrors the production behaviour: toggle
    // the star directly on the aggregate so we don't go through
    // the Board's RowVersion. The aggregate's Star/Unstar methods
    // already do an existence check so the "missing/already there"
    // distinction is preserved.
    public Task<bool> AddStarIfMissingAsync(
        BoardId boardId, Guid userId, DateTimeOffset at, CancellationToken ct = default)
    {
        var board = Store.Values.FirstOrDefault(b => b.Id.Value == boardId.Value);
        if (board is null)
        {
            return Task.FromResult(false);
        }

        if (board.IsStarredBy(userId))
        {
            return Task.FromResult(false);
        }

        board.Star(userId, at);
        return Task.FromResult(true);
    }

    public Task<bool> RemoveStarIfPresentAsync(
        BoardId boardId, Guid userId, CancellationToken ct = default)
    {
        var board = Store.Values.FirstOrDefault(b => b.Id.Value == boardId.Value);
        if (board is null)
        {
            return Task.FromResult(false);
        }

        if (!board.IsStarredBy(userId))
        {
            return Task.FromResult(false);
        }

        board.Unstar(userId, at: DateTimeOffset.UtcNow);
        return Task.FromResult(true);
    }
}

/// <summary>In-memory <see cref="ICardRepository"/>.</summary>
public sealed class InMemoryCardRepository : InMemoryRepositoryBase<Card, CardId>, ICardRepository
{
    public Task<IReadOnlyList<Card>> ListForBoardAsync(BoardId boardId, bool includeArchived, CancellationToken ct = default)
    {
        IReadOnlyList<Card> rows = Store.Values
            .Where(c => !c.IsDeleted && (!c.IsArchived || includeArchived))
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<Card>> ListForListAsync(BoardListId listId, bool includeArchived, CancellationToken ct = default)
    {
        IReadOnlyList<Card> rows = Store.Values
            .Where(c => c.ListId.Value == listId.Value && (!c.IsArchived || includeArchived))
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<Card>> ListOpenForListForUpdateAsync(BoardListId listId, CancellationToken ct = default) =>
        ListForListAsync(listId, includeArchived: false, ct);

    // This fake holds no lists, so it knows no list names.
    public Task<IReadOnlyDictionary<Guid, string>> ListListNamesByCardIdAsync(
        IReadOnlyCollection<CardId> ids, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>());

    public Task<IReadOnlyList<CalendarCardReadModel>> ListCalendarEntriesAsync(
        Guid userId,
        BoardId? boardId,
        DateTimeOffset from,
        DateTimeOffset rangeEnd,
        CancellationToken ct = default)
    {
        IReadOnlyList<CalendarCardReadModel> rows = Store.Values
            .Where(c => c.DueDate is not null
                        && c.DueDate.Value >= from
                        && c.DueDate.Value < rangeEnd)
            .Select(c => new CalendarCardReadModel(
                c.Id.Value,
                c.ListId.Value,
                string.Empty,
                boardId?.Value ?? Guid.Empty,
                string.Empty,
                c.Title.Value,
                c.DueDate!.Value,
                c.IsCompleted))
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<Card?> GetWithDetailsAsync(CardId id, CancellationToken ct = default) =>
        GetByIdAsync(id, ct);
}

/// <summary>In-memory <see cref="IBoardListRepository"/>.</summary>
public sealed class InMemoryBoardListRepository : InMemoryRepositoryBase<BoardList, BoardListId>, IBoardListRepository
{
    public Task<IReadOnlyList<BoardList>> ListForBoardAsync(BoardId boardId, bool includeArchived, CancellationToken ct = default)
    {
        IReadOnlyList<BoardList> rows = Store.Values
            .Where(l => l.BoardId.Value == boardId.Value && (!l.IsArchived || includeArchived))
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<BoardId?> GetBoardIdAsync(BoardListId listId, CancellationToken ct = default)
    {
        BoardId? boardId = Store.GetValueOrDefault(listId)?.BoardId;
        return Task.FromResult(boardId);
    }

    public Task<Position> GetNextPositionAsync(BoardId boardId, CancellationToken ct = default)
    {
        double? maximum = Store.Values
            .Where(list => list.BoardId == boardId)
            .Select(list => (double?)list.Position.Value)
            .Max();
        return Task.FromResult(maximum is double value
            ? Position.After(Position.From(value))
            : Position.Start());
    }

    public Task<IReadOnlyDictionary<Guid, Guid>> ListBoardIdsByListIdAsync(CancellationToken ct = default)
    {
        IReadOnlyDictionary<Guid, Guid> map = Store.Values
            .ToDictionary(l => l.Id.Value, l => l.BoardId.Value);
        return Task.FromResult(map);
    }

    // BUG-A6-007 — the in-memory fakes must implement the new
    // list-name lookup the planner now uses (see
    // IBoardListRepository.ListNamesByIdAsync). Mirrors the
    // SQL-backed implementation in BoardListRepository.
    public Task<IReadOnlyDictionary<Guid, string>> ListNamesByIdAsync(CancellationToken ct = default)
    {
        IReadOnlyDictionary<Guid, string> map = Store.Values
            .ToDictionary(l => l.Id.Value, l => l.Name.Value);
        return Task.FromResult(map);
    }
}

/// <summary>In-memory <see cref="ILabelRepository"/>.</summary>
public sealed class InMemoryLabelRepository : InMemoryRepositoryBase<Label, LabelId>, ILabelRepository
{
    public Task<IReadOnlyList<Label>> ListForBoardAsync(BoardId boardId, CancellationToken ct = default)
    {
        IReadOnlyList<Label> rows = Store.Values
            .Where(l => l.BoardId.Value == boardId.Value)
            .ToList();
        return Task.FromResult(rows);
    }
}

/// <summary>In-memory <see cref="IBoardExtensionRepository"/>.</summary>
public sealed class InMemoryBoardExtensionRepository
    : InMemoryRepositoryBase<BoardExtension, BoardExtensionId>, IBoardExtensionRepository
{
    public Task<IReadOnlyList<BoardExtension>> ListForBoardAsync(
        BoardId boardId, CancellationToken ct = default)
    {
        IReadOnlyList<BoardExtension> rows = Store.Values
            .Where(e => e.BoardId.Value == boardId.Value)
            .OrderBy(e => (int)e.Kind)
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<BoardExtension?> GetByBoardAndKindAsync(
        BoardId boardId, ExtensionKind kind, CancellationToken ct = default)
    {
        BoardExtension? match = Store.Values
            .FirstOrDefault(e => e.BoardId.Value == boardId.Value && e.Kind == kind);
        return Task.FromResult(match);
    }
}

/// <summary>In-memory <see cref="ICustomFieldDefinitionRepository"/>.</summary>
public sealed class InMemoryCustomFieldDefinitionRepository
    : InMemoryRepositoryBase<CustomFieldDefinition, CustomFieldDefinitionId>, ICustomFieldDefinitionRepository
{
    public Task<IReadOnlyList<CustomFieldDefinition>> ListForBoardAsync(
        BoardId boardId, CancellationToken ct = default)
    {
        IReadOnlyList<CustomFieldDefinition> rows = Store.Values
            .Where(d => d.BoardId.Value == boardId.Value)
            .OrderBy(d => d.Position)
            .ToList();
        return Task.FromResult(rows);
    }
}

/// <summary>In-memory <see cref="ICustomFieldValueRepository"/>.</summary>
public sealed class InMemoryCustomFieldValueRepository(
    InMemoryCustomFieldDefinitionRepository definitions)
    : InMemoryRepositoryBase<CustomFieldValue, CustomFieldValueId>, ICustomFieldValueRepository
{
    public Task<IReadOnlyList<CustomFieldValue>> ListForCardAsync(
        CardId cardId, CancellationToken ct = default)
    {
        IReadOnlyList<CustomFieldValue> rows = Store.Values
            .Where(v => v.CardId.Value == cardId.Value)
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<CustomFieldValue>> ListForFieldAsync(
        CustomFieldDefinitionId fieldId, CancellationToken ct = default)
    {
        IReadOnlyList<CustomFieldValue> rows = Store.Values
            .Where(value => value.FieldDefinitionId == fieldId)
            .ToList();
        return Task.FromResult(rows);
    }

    public async Task<IReadOnlyList<CustomFieldValue>> ListForBoardAsync(
        BoardId boardId, CancellationToken ct = default)
    {
        IReadOnlyList<CustomFieldDefinition> fields =
            await definitions.ListForBoardAsync(boardId, ct);
        HashSet<Guid> fieldIds = fields.Select(f => f.Id.Value).ToHashSet();
        IReadOnlyList<CustomFieldValue> rows = Store.Values
            .Where(v => fieldIds.Contains(v.FieldDefinitionId.Value))
            .ToList();
        return rows;
    }

    public Task<CustomFieldValue?> GetByFieldAndCardAsync(
        CustomFieldDefinitionId fieldId, CardId cardId, CancellationToken ct = default)
    {
        CustomFieldValue? match = Store.Values
            .FirstOrDefault(v =>
                v.FieldDefinitionId.Value == fieldId.Value &&
                v.CardId.Value == cardId.Value);
        return Task.FromResult(match);
    }
}

/// <summary>In-memory <see cref="IActivityRepository"/>. Mirrors
/// the EF Core repo's cursor-paginated contract: filter by
/// board/card, sort by <c>OccurredAt</c> descending, then
/// <c>Id</c> descending as a tie-breaker, take the requested
/// limit.</summary>
public sealed class InMemoryActivityRepository
    : InMemoryRepositoryBase<Activity, ActivityId>, IActivityRepository
{
    public Task<IReadOnlyList<Activity>> ListForBoardAsync(
        BoardId boardId,
        int limit,
        DateTimeOffset? beforeOccurredAt,
        Guid? beforeId,
        CancellationToken ct = default)
    {
        IReadOnlyList<Activity> rows = Store.Values
            .Where(a => a.BoardId.Value == boardId.Value
                        && PassesCursor(a, beforeOccurredAt, beforeId))
            .OrderByDescending(a => a.OccurredAt)
            .ThenByDescending(a => a.Id.Value)
            .Take(limit)
            .ToList();
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<Activity>> ListForCardAsync(
        CardId cardId,
        int limit,
        DateTimeOffset? beforeOccurredAt,
        Guid? beforeId,
        CancellationToken ct = default)
    {
        IReadOnlyList<Activity> rows = Store.Values
            .Where(a => a.CardId == cardId.Value
                        && PassesCursor(a, beforeOccurredAt, beforeId))
            .OrderByDescending(a => a.OccurredAt)
            .ThenByDescending(a => a.Id.Value)
            .Take(limit)
            .ToList();
        return Task.FromResult(rows);
    }

    private static bool PassesCursor(
        Activity a, DateTimeOffset? beforeOccurredAt, Guid? beforeId)
    {
        if (beforeOccurredAt is not { } cursorTime || beforeId is not { } cursorId)
        {
            return true;
        }

        if (a.OccurredAt < cursorTime)
        {
            return true;
        }

        if (a.OccurredAt > cursorTime)
        {
            return false;
        }

        return a.Id.Value.CompareTo(cursorId) < 0;
    }
}

public sealed class InMemoryCardVoteRepository
    : InMemoryRepositoryBase<CardVote, CardVoteId>, ICardVoteRepository
{
    public Task<int> CountForCardAsync(CardId cardId, CancellationToken ct = default) =>
        Task.FromResult(Store.Values.Count(v => v.CardId.Value == cardId.Value));

    public Task<bool> HasVotedAsync(CardId cardId, Guid userId, CancellationToken ct = default) =>
        Task.FromResult(Store.Values.Any(v => v.CardId.Value == cardId.Value && v.UserId == userId));

    public Task<IReadOnlyList<CardVote>> ListForCardAsync(CardId cardId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CardVote>>(
            Store.Values.Where(v => v.CardId.Value == cardId.Value).OrderBy(v => v.VotedAt).ToList());

    // BETA-3-#2 — see test-results/BETA-TEST-REPORT.md. The in-memory
    // fake mirrors the production ToggleAsync: delete-then-insert in
    // a single step (in-memory transactions are implicit), then
    // re-read state for the response DTO.
    public Task<VoteToggleResult> ToggleAsync(
        CardId cardId, Guid userId, DateTimeOffset at, CancellationToken ct = default)
    {
        var existing = Store.Values
            .FirstOrDefault(v => v.CardId.Value == cardId.Value && v.UserId == userId);
        bool nowVoted;
        if (existing is not null)
        {
            Store.Remove(existing.Id);
            nowVoted = false;
        }
        else
        {
            var createResult = CardVote.Create(new CardVoteId(Guid.NewGuid()), cardId, userId, at);
            if (createResult.IsSuccess)
            {
                Store[createResult.Value.Id] = createResult.Value;
                nowVoted = true;
            }
            else
            {
                nowVoted = false;
            }
        }

        int count = Store.Values.Count(v => v.CardId.Value == cardId.Value);
        return Task.FromResult(new VoteToggleResult(nowVoted, count));
    }
}

public sealed class InMemoryChecklistRepository
    : InMemoryRepositoryBase<Checklist, ChecklistId>, IChecklistRepository
{
    public Task<int> CountForCardAsync(Guid cardId, CancellationToken ct = default) =>
        Task.FromResult(Store.Values.Count(checklist =>
            checklist.CardId.Value == cardId && !checklist.IsDeleted));

    public Task<IReadOnlyList<Checklist>> ListForCardAsync(Guid cardId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Checklist>>(
            Store.Values.Where(c => c.CardId.Value == cardId && !c.IsDeleted)
                .OrderBy(c => c.CreatedAt).ToList());

    public Task<IReadOnlyDictionary<Guid, ChecklistProgressReadModel>> ListProgressForCardsAsync(
        IReadOnlyCollection<Guid> cardIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, ChecklistProgressReadModel>>(
            Store.Values
                .Where(c => cardIds.Contains(c.CardId.Value) && !c.IsDeleted)
                .GroupBy(c => c.CardId.Value)
                .Select(g => (g.Key, Progress: new ChecklistProgressReadModel(
                    g.Sum(c => c.Items.Count(i => i.IsCompleted)),
                    g.Sum(c => c.Items.Count))))
                .Where(e => e.Progress.Total > 0)
                .ToDictionary(e => e.Key, e => e.Progress));
}

public sealed class InMemoryChecklistItemRepository
    : InMemoryRepositoryBase<ChecklistItem, ChecklistItemId>, IChecklistItemRepository
{
    public Task<IReadOnlyList<ChecklistItem>> ListForChecklistAsync(Guid checklistId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<ChecklistItem>>(
            Store.Values.Where(i => i.ChecklistId.Value == checklistId)
                .OrderBy(i => i.Position.Value).ToList());
}

public sealed class InMemoryCardRecurrenceRepository
    : InMemoryRepositoryBase<CardRecurrence, CardRecurrenceId>, ICardRecurrenceRepository
{
    public Task<bool> ExistsForCardAsync(CardId cardId, CancellationToken ct = default) =>
        Task.FromResult(Store.Values.Any(r => r.CardId.Value == cardId.Value));

    public Task<CardRecurrence?> GetForCardAsync(CardId cardId, CancellationToken ct = default) =>
        Task.FromResult(Store.Values.FirstOrDefault(r => r.CardId.Value == cardId.Value));

    public Task<IReadOnlyList<CardRecurrence>> ListDueAsync(
        DateTimeOffset now, int limit, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CardRecurrence>>(
            Store.Values.Where(r => r.IsActive && r.NextOccurrenceAt <= now)
                .OrderBy(r => r.NextOccurrenceAt).Take(limit).ToList());
}

/// <summary>
/// In-memory <see cref="ITotpCredentialRepository"/>. The
/// <c>EncryptedSecret</c> column is treated as the cleartext
/// base32 secret because the <see cref="IdentitySecretProtector"/>
/// test double below is the identity function. The default
/// <see cref="ITotpService"/> test double (FakeTotpService)
/// uses the same convention.
/// </summary>
public sealed class InMemoryTotpCredentialRepository
    : InMemoryRepositoryBase<TotpCredential, TotpCredentialId>, ITotpCredentialRepository
{
    public Task<TotpCredential?> FindForUserAsync(UserId userId, CancellationToken ct = default) =>
        Task.FromResult(Store.Values.FirstOrDefault(c => c.UserId == userId));

    public Task<bool> AreActiveForAllUsersAsync(
        IReadOnlyCollection<UserId> userIds,
        CancellationToken ct = default)
    {
        bool allActive = userIds
            .Distinct()
            .All(userId => Store.Values.Any(credential =>
                credential.UserId == userId && credential.IsActive));
        return Task.FromResult(allActive);
    }
}

/// <summary>
/// In-memory <see cref="IIdempotencyKeyStore"/>. The dictionary
/// is keyed by <c>(OwnerId, Key.Value)</c> so two retries of
/// the same logical request from the same user collapse to a
/// single entry, matching the EF Core unique index in
/// production. Safe for single-threaded tests.
/// </summary>
public sealed class InMemoryIdempotencyKeyStore : IIdempotencyKeyStore
{
    private readonly Dictionary<(UserId, string), IdempotencyKey> _store = [];
    private readonly Lock _gate = new();

    public int Count { get { lock (_gate) return _store.Count; } }

    public IReadOnlyCollection<IdempotencyKey> All
    {
        get { lock (_gate) return _store.Values.ToArray(); }
    }

    public Task<IdempotencyKey?> FindAsync(
        UserId ownerId,
        IdempotencyKeyValue key,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            _store.TryGetValue((ownerId, key.Value), out var existing);
            return Task.FromResult(existing);
        }
    }

    public Task<bool> TryReserveAsync(
        IdempotencyKey reservation,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            var key = (reservation.OwnerId, reservation.Key.Value);
            if (_store.ContainsKey(key)) return Task.FromResult(false);
            _store.Add(key, reservation);
            return Task.FromResult(true);
        }
    }

    public Task<bool> CompleteReservationAsync(
        IdempotencyKeyId id,
        int responseStatusCode,
        string responseJson,
        DateTimeOffset completedAt,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            KeyValuePair<(UserId, string), IdempotencyKey> entry = _store
                .SingleOrDefault(pair => pair.Value.Id == id && pair.Value.IsPending);
            if (entry.Value is null) return Task.FromResult(false);
            Result completed = entry.Value.Complete(
                responseStatusCode, responseJson, completedAt);
            return Task.FromResult(completed.IsSuccess);
        }
    }

    public Task ReleaseAsync(IdempotencyKeyId id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            (UserId, string)? key = _store
                .Where(pair => pair.Value.Id == id)
                .Select(pair => ((UserId, string)?)pair.Key)
                .SingleOrDefault();
            if (key is not null) _store.Remove(key.Value);
            return Task.CompletedTask;
        }
    }
}

/// <summary>
/// Identity-function <see cref="ISecretProtector"/>. The TOTP
/// secret in the fake repository is stored as the cleartext
/// base32 string; the service unprotects it back to the same
/// string. Production wires <c>DataProtectionSecretProtector</c>.
/// </summary>
public sealed class IdentitySecretProtector : ISecretProtector
{
    public string Protect(string plaintext) => plaintext;
    public string Unprotect(string protectedValue) => protectedValue;
}

/// <summary>
/// Test double for <see cref="ITotpService"/>. The "secret" used
/// for verification is the cleartext stored in the credential's
/// <c>EncryptedSecret</c> column (the fake protector is the
/// identity). Verifying advances the credential's
/// <see cref="TotpCredential.LastUsedCounter"/> exactly the way
/// the production service does.
/// </summary>
public sealed class FakeTotpService(
    ITotpCredentialRepository credentials,
    ISecretProtector protector,
    IClock clock,
    IUnitOfWork unitOfWork) : ITotpService
{
    public async Task<Result<TotpEnrollment>> EnrollAsync(UserId userId, CancellationToken ct)
    {
        var existing = await credentials.FindForUserAsync(userId, ct);
        if (existing?.IsActive == true)
        {
            return Result.Failure<TotpEnrollment>(TotpErrors.AlreadyEnrolled);
        }

        if (existing is not null)
        {
            credentials.Remove(existing);
            await unitOfWork.SaveChangesAsync(ct);
        }

        byte[] secretBytes = KeyGeneration.GenerateRandomKey(20);
        string base32Secret = Base32Encoding.ToString(secretBytes);

        var recoveryCodes = new List<string>(TotpCredential.RecoveryCodeCount);
        var hashedLines = new List<string>(TotpCredential.RecoveryCodeCount);
        for (int i = 0; i < TotpCredential.RecoveryCodeCount; i++)
        {
            byte[] codeBytes = RandomNumberGenerator.GetBytes(TotpCredential.RecoveryCodeLength);
            recoveryCodes.Add(Convert.ToBase64String(codeBytes)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_')
                [..TotpCredential.RecoveryCodeLength]);
            hashedLines.Add(Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(recoveryCodes[^1]))).ToLowerInvariant());
        }

        var enrollResult = TotpCredential.Enroll(
            userId, protector.Protect(base32Secret),
            string.Join('\n', hashedLines), clock.UtcNow);
        if (enrollResult.IsFailure)
        {
            return Result.Failure<TotpEnrollment>(enrollResult.Error);
        }

        await credentials.AddAsync(enrollResult.Value, ct);
        await unitOfWork.SaveChangesAsync(ct);

        string accountLabel = Uri.EscapeDataString(userId.Value.ToString());
        string otpauth = $"otpauth://totp/Cardscape:{accountLabel}?secret={base32Secret}&issuer=Cardscape";
        return Result.Success(new TotpEnrollment(
            enrollResult.Value.Id, base32Secret, otpauth, recoveryCodes));
    }

    public async Task<Result> ConfirmEnrollmentAsync(UserId userId, string code, CancellationToken ct)
    {
        var credential = await credentials.FindForUserAsync(userId, ct);
        if (credential is null || credential.IsDeleted || credential.ConfirmedAt.HasValue)
        {
            return Result.Failure(TotpErrors.NotPendingEnrollment);
        }

        string cleartextSecret = protector.Unprotect(credential.EncryptedSecret);
        var totp = new Totp(Base32Encoding.ToBytes(cleartextSecret));
        if (string.IsNullOrWhiteSpace(code)
            || !totp.VerifyTotp(code.Trim(), out long matchedStep, VerificationWindow.RfcSpecifiedNetworkDelay))
        {
            return Result.Failure(TotpErrors.InvalidCode);
        }

        credential.Confirm(matchedStep, clock.UtcNow);
        await unitOfWork.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result<long>> VerifyAsync(UserId userId, string code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length is < 6 or > 10)
        {
            return Result.Failure<long>(TotpErrors.InvalidCode);
        }

        var credential = await credentials.FindForUserAsync(userId, ct);
        if (credential?.IsActive != true)
        {
            return Result.Failure<long>(TotpErrors.NotEnrolled);
        }

        string cleartextSecret = protector.Unprotect(credential.EncryptedSecret);
        var totp = new Totp(Base32Encoding.ToBytes(cleartextSecret));

        if (!totp.VerifyTotp(code.Trim(), out long matchedStep, VerificationWindow.RfcSpecifiedNetworkDelay))
        {
            return Result.Failure<long>(TotpErrors.InvalidCode);
        }

        if (matchedStep <= credential.LastUsedCounter)
        {
            return Result.Failure<long>(TotpErrors.InvalidCode);
        }

        credential.RecordVerification(matchedStep, clock.UtcNow);
        await unitOfWork.SaveChangesAsync(ct);
        return Result.Success(matchedStep);
    }

    public async Task<Result> ConsumeRecoveryCodeAsync(UserId userId, string code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return Result.Failure(TotpErrors.InvalidRecoveryCode);
        }

        var credential = await credentials.FindForUserAsync(userId, ct);
        if (credential?.IsActive != true)
        {
            return Result.Failure(TotpErrors.NotEnrolled);
        }

        string submittedHash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim()))).ToLowerInvariant();
        if (!credential.TryConsumeRecoveryCode(submittedHash, clock.UtcNow))
        {
            return Result.Failure(TotpErrors.InvalidRecoveryCode);
        }

        await unitOfWork.SaveChangesAsync(ct);
        return Result.Success();
    }

    public async Task<Result> DisableAsync(UserId userId, string code, CancellationToken ct)
    {
        var totpResult = await VerifyAsync(userId, code, ct);
        if (totpResult.IsSuccess)
        {
            var cred = await credentials.FindForUserAsync(userId, ct);
            cred?.Disable(clock.UtcNow);
            await unitOfWork.SaveChangesAsync(ct);
            return Result.Success();
        }

        var recoveryResult = await ConsumeRecoveryCodeAsync(userId, code, ct);
        if (recoveryResult.IsSuccess)
        {
            var cred = await credentials.FindForUserAsync(userId, ct);
            cred?.Disable(clock.UtcNow);
            await unitOfWork.SaveChangesAsync(ct);
            return Result.Success();
        }

        return Result.Failure(TotpErrors.InvalidCode);
    }

    public async Task<TotpStatus> GetStatusAsync(UserId userId, CancellationToken ct)
    {
        var credential = await credentials.FindForUserAsync(userId, ct);
        if (credential is null || credential.IsDeleted)
        {
            return new TotpStatus(false, false, null, 0);
        }

        if (!credential.IsActive)
        {
            return new TotpStatus(false, true, null, 0);
        }

        int remaining = credential.RemainingRecoveryCodes;
        return new TotpStatus(true, false, credential.ConfirmedAt, remaining);
    }
}

/// <summary>
/// In-memory <see cref="IPendingTotpLoginStore"/>. Mirrors the
/// production behaviour: <c>Mint</c> produces a 32-byte
/// base64 token bound to a <see cref="UserId"/> with a 5-minute
/// TTL; <c>Consume</c> is one-shot (TryRemove) and returns
/// <c>null</c> for unknown / expired / already-consumed tokens.
/// </summary>
public sealed class InMemoryPendingTotpLoginStore : IPendingTotpLoginStore
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (UserId UserId, DateTimeOffset ExpiresAt)> _entries = new(System.StringComparer.Ordinal);

    public string Mint(UserId userId)
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        string token = Convert.ToBase64String(bytes);
        _entries[token] = (userId, DateTimeOffset.UtcNow.AddMinutes(5));
        return token;
    }

    public UserId? Consume(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }
        if (!_entries.TryRemove(token, out var entry))
        {
            return null;
        }
        if (entry.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            return null;
        }
        return entry.UserId;
    }
}

/// <summary>In-memory <see cref="IGoogleCalendarConnectionRepository"/>.</summary>
public sealed class InMemoryGoogleCalendarConnectionRepository : IGoogleCalendarConnectionRepository
{
    private readonly Dictionary<GoogleCalendarConnectionId, GoogleCalendarConnection> _byId = [];
    private readonly Dictionary<Guid, GoogleCalendarConnection> _byUser = [];

    public IReadOnlyCollection<GoogleCalendarConnection> All => _byId.Values.ToList();

    public Task<GoogleCalendarConnection?> FindByUserAsync(Guid userId, CancellationToken ct = default) =>
        Task.FromResult(_byUser.GetValueOrDefault(userId));

    public Task<GoogleCalendarConnection?> FindByIdAsync(GoogleCalendarConnectionId id, CancellationToken ct = default) =>
        Task.FromResult(_byId.GetValueOrDefault(id));

    public Task AddAsync(GoogleCalendarConnection connection, CancellationToken ct = default)
    {
        _byId[connection.Id] = connection;
        _byUser[connection.UserId] = connection;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<GoogleCalendarConnection>> ListActiveForWorkspaceAsync(
        WorkspaceId workspaceId, CancellationToken ct = default)
    {
        IReadOnlyList<GoogleCalendarConnection> rows = _byId.Values
            .Where(c => c.WorkspaceId == workspaceId && c.IsActive)
            .ToList();
        return Task.FromResult(rows);
    }

    public Task UpdateAsync(GoogleCalendarConnection connection, CancellationToken ct = default)
    {
        _byId[connection.Id] = connection;
        _byUser[connection.UserId] = connection;
        return Task.CompletedTask;
    }
}

/// <summary>Stub <see cref="IGoogleCalendarSyncService"/>.</summary>
public sealed class FakeGoogleCalendarSyncService : IGoogleCalendarSyncService
{
    public List<(Guid UserId, Guid CardId, string CardTitle, string? CardDescription, DateTimeOffset? DueDate)> PushCalls { get; } = [];
    public Result<string>? NextPushResult { get; set; }

    public Task<Result<string>> PushCardDueDateAsync(
        Guid userId, Guid cardId, string cardTitle, string? cardDescription,
        DateTimeOffset? dueDate, CancellationToken ct = default)
    {
        PushCalls.Add((userId, cardId, cardTitle, cardDescription, dueDate));
        return Task.FromResult(NextPushResult ?? Result.Success(string.Empty));
    }
}

public sealed class InMemoryCommentRepository
    : InMemoryRepositoryBase<Comment, CommentId>, ICommentRepository
{
    public Task<int> CountForCardAsync(CardId cardId, CancellationToken ct = default) =>
        Task.FromResult(Store.Values.Count(comment =>
            comment.CardId == cardId && !comment.IsDeleted));

    public Task<IReadOnlyList<Comment>> ListForCardAsync(CardId cardId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Comment>>(
            Store.Values.Where(c => c.CardId.Value == cardId.Value).OrderBy(c => c.CreatedAt).ToList());

    public Task<IReadOnlyDictionary<Guid, int>> CountForCardsAsync(
        IReadOnlyCollection<Guid> cardIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyDictionary<Guid, int>>(
            Store.Values
                .Where(c => cardIds.Contains(c.CardId.Value) && !c.IsDeleted)
                .GroupBy(c => c.CardId.Value)
                .ToDictionary(g => g.Key, g => g.Count()));
}
