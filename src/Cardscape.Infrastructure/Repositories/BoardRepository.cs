using Cardscape.Application.Abstractions.Persistence;
using Cardscape.Domain.Boards;
using Cardscape.Domain.Workspaces;
using Cardscape.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cardscape.Infrastructure.Repositories;

public sealed class BoardRepository(CardscapeDbContext db) : RepositoryBase<Board, BoardId>(db), IBoardRepository
{
    public async Task<IReadOnlyList<Board>> ListForWorkspaceAsync(WorkspaceId workspaceId, CancellationToken ct = default)
    {
        return await Set
            .AsNoTracking()
            .Include(b => b.Stars)
            .Where(b => b.WorkspaceId == workspaceId && !b.IsDeleted)
            .OrderBy(b => b.Name)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<BoardId>> ListIdsForWorkspacesAsync(
        IReadOnlyList<WorkspaceId> workspaceIds,
        CancellationToken ct = default)
    {
        if (workspaceIds.Count == 0)
        {
            return [];
        }

        HashSet<WorkspaceId> wanted = [.. workspaceIds];
        return await Set
            .AsNoTracking()
            .Where(board => !board.IsDeleted && wanted.Contains(board.WorkspaceId))
            .Select(board => board.Id)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<BoardId>> ListIdsForMemberAsync(
        IReadOnlyList<WorkspaceId> workspaceIds,
        Guid userId,
        CancellationToken ct = default)
    {
        if (workspaceIds.Count == 0)
        {
            return [];
        }

        HashSet<WorkspaceId> wanted = [.. workspaceIds];
        return await Set
            .AsNoTracking()
            .Where(board => !board.IsDeleted
                && wanted.Contains(board.WorkspaceId)
                && board.Members.Any(member => member.UserId == userId))
            .Select(board => board.Id)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyDictionary<Guid, string>> ListNamesByIdAsync(
        IReadOnlyCollection<BoardId> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        BoardId[] wanted = [.. ids];
        var rows = await Set
            .AsNoTracking()
            .Where(board => wanted.Contains(board.Id))
            .Select(board => new { board.Id, board.Name })
            .ToListAsync(ct);
        return rows.ToDictionary(row => row.Id.Value, row => row.Name.Value);
    }

    public async Task<IReadOnlyList<Board>> ListStarredByUserAsync(Guid userId, CancellationToken ct = default)
    {
        return await Set
            .AsNoTracking()
            .Include(b => b.Stars)
            .Where(b => !b.IsDeleted && b.Stars.Any(s => s.UserId == userId))
            .OrderBy(b => b.Name)
            .ToListAsync(ct);
    }

    public async Task<Board?> GetWithMembersAsync(BoardId id, CancellationToken ct = default)
    {
        // EF Core 10 + HasConversion: EF.Property<Guid>(b, "Id") trips
        // the converter pipeline (InvalidCastException: Object must
        // implement IConvertible). b.Id == id is the safe form.
        return await Set
            .Include(b => b.Members)
            .Include(b => b.Stars)
            .FirstOrDefaultAsync(b => b.Id == id, ct);
    }

    // BETA-3-#3 — see test-results/BETA-TEST-REPORT.md.
    //
    // The previous star / unstar flow went through
    // board.Star(userId) / board.Unstar(userId) on the Board
    // aggregate, which mutated the in-memory _stars
    // collection and called SaveChangesAsync. Two
    // concurrent calls both loaded the same Board (same
    // RowVersion), both added/removed the same star, both
    // saved — the second hit DbUpdateConcurrencyException
    // (now caught as 409 by GlobalExceptionMiddleware, but
    // the state was still inconsistent: 25 toggles + 25
    // untoggles should net to "not starred" but ended up
    // "starred" because the failed attempt left the side
    // effect in place).
    //
    // The new path bypasses the Board's RowVersion entirely:
    // a direct INSERT (with a try/catch on the unique-index
    // violation) or DELETE on the board_stars table, scoped
    // to (BoardId, UserId). Both ops are idempotent at the
    // SQL level — a re-tried POST /star with the same
    // (boardId, userId) is a no-op, the response is "200
    // starred" either way, and no aggregate RowVersion is
    // touched.

    public async Task<bool> AddStarIfMissingAsync(
        BoardId boardId, Guid userId, DateTimeOffset at, CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("userId must be non-empty.", nameof(userId));
        }

        bool exists = await Db.Set<BoardStar>()
            .AsNoTracking()
            .AnyAsync(s => s.BoardId == boardId && s.UserId == userId, ct);
        if (exists)
        {
            return false;
        }

        var star = BoardStar.Create(boardId, userId, at);
        try
        {
            await Db.Set<BoardStar>().AddAsync(star, ct);
            await Db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException ex) when (DatabaseExceptionClassifier.IsUniqueConstraintViolation(ex))
        {
            // Lost a race with a concurrent INSERT: the
            // unique (BoardId, UserId) index rejected our
            // row. The other caller's row is now in place,
            // which is exactly the state we wanted. Detach
            // our entity so the DbContext stays clean for
            // the next call.
            Db.Entry(star).State = EntityState.Detached;
            return false;
        }
    }

    public async Task<bool> RemoveStarIfPresentAsync(
        BoardId boardId, Guid userId, CancellationToken ct = default)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("userId must be non-empty.", nameof(userId));
        }

        int deleted = await Db.Set<BoardStar>()
            .Where(s => s.BoardId == boardId && s.UserId == userId)
            .ExecuteDeleteAsync(ct);
        return deleted > 0;
    }
}
