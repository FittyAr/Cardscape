using Cardscape.Application.Abstractions;
using Cardscape.Application.Abstractions.Persistence;
using Cardscape.Application.Abstractions.Security;
using Cardscape.Application.Common;
using Cardscape.Domain.Activities;
using Cardscape.Domain.Cards;
using Cardscape.Domain.Common;
using Wolverine;

namespace Cardscape.Application.Lists.Commands;

/// <summary>
/// List menu "Archive all cards": archives every open card of the list
/// and returns their ids, so the client can offer to undo it.
/// </summary>
public sealed record ArchiveListCardsCommand(Guid ListId) : IMessage;

/// <summary>How "Sort by…" orders a list's cards.</summary>
public enum ListCardSort
{
    /// <summary>Title, A to Z (culture-aware, case-insensitive).</summary>
    Title = 0,
    /// <summary>Earliest due date first; cards without a date last.</summary>
    DueDate = 1,
    /// <summary>Newest card first.</summary>
    Newest = 2,
    /// <summary>Oldest card first.</summary>
    Oldest = 3,
}

/// <summary>List menu "Sort by…": rewrites the positions of the list's open cards.</summary>
public sealed record SortListCardsCommand(Guid ListId, ListCardSort Sort) : IMessage;

public static class ArchiveListCardsCommandHandler
{
    public static async Task<Result<IReadOnlyList<Guid>>> HandleAsync(
        ArchiveListCardsCommand command,
        IBoardListRepository lists,
        IBoardRepository boards,
        ICardRepository cards,
        IActivityRepository activities,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is null)
        {
            return Result.Failure<IReadOnlyList<Guid>>(DomainError.Unauthenticated(
                "auth.required", "Authentication is required."));
        }

        var guard = await MembershipGuards.EnsureCanMutateListAsync(
            lists, boards, currentUser.Id.Value, command.ListId, cancellationToken);
        if (guard.IsFailure)
        {
            return Result.Failure<IReadOnlyList<Guid>>(guard.Error);
        }

        DateTimeOffset now = clock.UtcNow;
        IReadOnlyList<Card> open = await cards.ListOpenForListForUpdateAsync(
            guard.Value.List.Id, cancellationToken);
        List<Guid> archived = [];
        foreach (Card card in open)
        {
            card.Archive(now);
            archived.Add(card.Id.Value);
            await activities.AddAsync(Activity.Record(
                guard.Value.Board.Id, card.Id.Value, currentUser.Id.Value, ActivityKind.CardArchived, now),
                cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success<IReadOnlyList<Guid>>(archived);
    }
}

public static class SortListCardsCommandHandler
{
    public static async Task<Result> HandleAsync(
        SortListCardsCommand command,
        IBoardListRepository lists,
        IBoardRepository boards,
        ICardRepository cards,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is null)
        {
            return Result.Failure(DomainError.Unauthenticated(
                "auth.required", "Authentication is required."));
        }

        if (!Enum.IsDefined(command.Sort))
        {
            return Result.Failure(DomainError.Validation(
                "lists.invalid_sort", "Unknown sort order."));
        }

        var guard = await MembershipGuards.EnsureCanMutateListAsync(
            lists, boards, currentUser.Id.Value, command.ListId, cancellationToken);
        if (guard.IsFailure)
        {
            return Result.Failure(guard.Error);
        }

        IReadOnlyList<Card> open = await cards.ListOpenForListForUpdateAsync(
            guard.Value.List.Id, cancellationToken);
        StringComparer byTitle = StringComparer.CurrentCultureIgnoreCase;
        IEnumerable<Card> ordered = command.Sort switch
        {
            ListCardSort.DueDate => open
                .OrderBy(card => card.DueDate is null)
                .ThenBy(card => card.DueDate)
                .ThenBy(card => card.Title.Value, byTitle),
            ListCardSort.Newest => open.OrderByDescending(card => card.CreatedAt),
            ListCardSort.Oldest => open.OrderBy(card => card.CreatedAt),
            _ => open.OrderBy(card => card.Title.Value, byTitle).ThenBy(card => card.CreatedAt),
        };

        DateTimeOffset now = clock.UtcNow;
        Position position = Position.Start();
        foreach (Card card in ordered)
        {
            Result moved = card.Move(card.ListId, position, now);
            if (moved.IsFailure)
            {
                return moved;
            }

            position = Position.After(position);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
