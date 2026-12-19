using Cardscape.Application.Abstractions;
using Cardscape.Application.Abstractions.Persistence;
using Cardscape.Application.Abstractions.Security;
using Cardscape.Application.Abstractions.Storage;
using Cardscape.Application.Cards.Common;
using Cardscape.Application.Common;
using Cardscape.Application.Lists.DTOs;
using Cardscape.Domain.Attachments;
using Cardscape.Domain.Cards;
using Cardscape.Domain.Common;
using Cardscape.Domain.Lists;
using Wolverine;

namespace Cardscape.Application.Lists.Commands;

/// <summary>
/// Trello-style "Copy list": creates a new list right after the source
/// and copies every non-archived card into it (see
/// <see cref="CardCopier"/> for what a card copy carries).
/// <see cref="Name"/> defaults to the source list name. The flags pick
/// what is copied: without <see cref="IncludeCards"/> the new list is
/// empty; checklists and labels/members can be left out per card, and
/// <see cref="IncludeAttachments"/> duplicates each attachment's file
/// under the new card. Comments always stay with the original cards.
/// </summary>
public sealed record CopyListCommand(
    Guid ListId,
    string? Name,
    bool IncludeCards = true,
    bool IncludeChecklists = true,
    bool IncludeLabelsAndMembers = true,
    bool IncludeAttachments = false) : IMessage;

public static class CopyListCommandHandler
{
    public static async Task<Result<BoardListDto>> HandleAsync(
        CopyListCommand command,
        IBoardRepository boards,
        IBoardListRepository lists,
        ICardRepository cards,
        IChecklistRepository checklists,
        IAttachmentRepository attachments,
        IStorageService storage,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is null)
        {
            return Result.Failure<BoardListDto>(DomainError.Unauthenticated(
                "auth.required", "Authentication is required."));
        }

        var guard = await MembershipGuards.EnsureCanMutateListAsync(
            lists, boards, currentUser.Id.Value, command.ListId, cancellationToken);
        if (guard.IsFailure)
        {
            return Result.Failure<BoardListDto>(guard.Error);
        }

        BoardList source = guard.Value.List;
        Result<ListName> name = string.IsNullOrWhiteSpace(command.Name)
            ? Result.Success(source.Name)
            : ListName.Create(command.Name);
        if (name.IsFailure)
        {
            return Result.Failure<BoardListDto>(name.Error);
        }

        // Slot the copy between the source and the next list, as Trello does.
        IReadOnlyList<BoardList> boardLists = await lists.ListForBoardAsync(
            source.BoardId, includeArchived: true, cancellationToken);
        BoardList? next = boardLists
            .Where(list => list.Id.Value != source.Id.Value && list.Position.Value > source.Position.Value)
            .MinBy(list => list.Position.Value);
        Position position = next is null
            ? Position.After(source.Position)
            : Position.Between(source.Position, next.Position);

        DateTimeOffset now = clock.UtcNow;
        Result<BoardList> created = BoardList.Create(
            BoardListId.New(), source.BoardId, name.Value, position, currentUser.Id.Value, now);
        if (created.IsFailure)
        {
            return Result.Failure<BoardListDto>(created.Error);
        }

        await lists.AddAsync(created.Value, cancellationToken);

        IReadOnlyList<Card> sourceCards = command.IncludeCards
            ? await cards.ListForListAsync(source.Id, includeArchived: false, cancellationToken)
            : [];
        var copyOptions = new CardCopier.Options(command.IncludeChecklists, command.IncludeLabelsAndMembers);
        int copied = 0;
        // Files written for copied attachments; removed again if the copy fails.
        List<string> savedKeys = [];
        try
        {
            foreach (Card card in sourceCards.OrderBy(c => c.Position.Value).ThenBy(c => c.CreatedAt))
            {
                Result<Card> copy = await CardCopier.CopyAsync(
                    card, created.Value.Id, card.Title, card.Position, currentUser.Id.Value, now,
                    cards, checklists, cancellationToken, copyOptions);
                if (copy.IsFailure)
                {
                    await DeleteSavedAsync(storage, savedKeys);
                    return Result.Failure<BoardListDto>(copy.Error);
                }

                if (command.IncludeAttachments)
                {
                    await CopyAttachmentsAsync(
                        card, copy.Value, attachments, storage, savedKeys, currentUser.Id.Value, now, cancellationToken);
                }

                copied++;
            }

            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await DeleteSavedAsync(storage, savedKeys);
            throw;
        }

        return Result.Success(BoardListDto.FromEntity(created.Value, copied));
    }

    private static async Task CopyAttachmentsAsync(
        Card source,
        Card target,
        IAttachmentRepository attachments,
        IStorageService storage,
        List<string> savedKeys,
        Guid actorId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Attachment> files = await attachments.ListForCardAsync(source.Id.Value, cancellationToken);
        foreach (Attachment file in files)
        {
            string key = $"cards/{target.Id.Value:N}/{Guid.NewGuid():N}/{file.FileName}";
            Result<Attachment> created = Attachment.Create(
                AttachmentId.New(), target.Id, file.FileName, file.MimeType, file.SizeBytes, key, actorId, now);
            if (created.IsFailure)
            {
                continue;
            }

            try
            {
                await using Stream content = await storage.OpenReadAsync(file.StorageKey, cancellationToken);
                await storage.SaveAsync(key, content, file.MimeType, cancellationToken);
            }
            catch (IOException)
            {
                // The source file is gone (FileNotFoundException and friends):
                // copy the card without it rather than fail the whole list.
                await DeleteSavedAsync(storage, [key]);
                continue;
            }

            savedKeys.Add(key);
            await attachments.AddAsync(created.Value, cancellationToken);
            if (source.CoverAttachmentId == file.Id.Value)
            {
                _ = target.SetCoverImage(created.Value.Id.Value, now);
            }
        }
    }

    private static async Task DeleteSavedAsync(IStorageService storage, List<string> keys)
    {
        foreach (string key in keys)
        {
            try
            {
                await storage.DeleteAsync(key, CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort: an orphaned file is harmless, the row was never saved.
            }
        }
    }
}
