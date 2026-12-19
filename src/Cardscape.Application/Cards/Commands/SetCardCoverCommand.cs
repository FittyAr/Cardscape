using Cardscape.Application.Abstractions;
using Cardscape.Application.Abstractions.Persistence;
using Cardscape.Application.Abstractions.Security;
using Cardscape.Application.Cards.DTOs;
using Cardscape.Application.Common;
using Cardscape.Domain.Cards;
using Cardscape.Domain.Common;
using Wolverine;
using static Cardscape.Domain.Cards.Errors.CardErrors;

namespace Cardscape.Application.Cards.Commands;

public sealed record SetCardCoverCommand(Guid CardId, string? ColorName) : IMessage;

public static class SetCardCoverCommandHandler
{
    public static async Task<Result<CardDto>> HandleAsync(
        SetCardCoverCommand command,
        ICardRepository cards,
        IBoardListRepository lists,
        IBoardRepository boards,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is null)
        {
            return Result.Failure<CardDto>(DomainError.Unauthenticated(
                "auth.required", "Authentication is required."));
        }

        Card? card = await cards.GetByIdAsync(new CardId(command.CardId), cancellationToken);
        if (card is null)
        {
            return Result.Failure<CardDto>(NotFound);
        }

        var guard = await MembershipGuards.EnsureCanMutateCardAsync(
            card, lists, boards, currentUser.Id.Value, cancellationToken);
        if (guard.IsFailure)
        {
            return Result.Failure<CardDto>(guard.Error);
        }

        Color? cover = null;
        if (!string.IsNullOrWhiteSpace(command.ColorName)
            && !string.Equals(command.ColorName, "none", StringComparison.OrdinalIgnoreCase))
        {
            cover = Color.Palette.ByName(command.ColorName);
            if (cover is null)
            {
                return Result.Failure<CardDto>(DomainError.Validation(
                    "cards.cover_invalid",
                    $"Cover color '{command.ColorName}' is not a known palette colour."));
            }
        }

        var result = card.SetCoverColor(cover, clock.UtcNow);
        if (result.IsFailure)
        {
            return Result.Failure<CardDto>(result.Error);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(card.MapToDto());
    }
}

/// <summary>
/// "Use as cover": shows one of the card's image attachments on the card
/// front. A null <see cref="AttachmentId"/> removes the image cover.
/// </summary>
public sealed record SetCardCoverImageCommand(Guid CardId, Guid? AttachmentId) : IMessage;

public static class SetCardCoverImageCommandHandler
{
    /// <summary>Largest image accepted as a cover (matches the Web client's thumbnail limit).</summary>
    public const long MaxCoverBytes = 8 * 1024 * 1024;

    public static async Task<Result<CardDto>> HandleAsync(
        SetCardCoverImageCommand command,
        ICardRepository cards,
        IBoardListRepository lists,
        IBoardRepository boards,
        IAttachmentRepository attachments,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is null)
        {
            return Result.Failure<CardDto>(DomainError.Unauthenticated(
                "auth.required", "Authentication is required."));
        }

        Card? card = await cards.GetByIdAsync(new CardId(command.CardId), cancellationToken);
        if (card is null)
        {
            return Result.Failure<CardDto>(NotFound);
        }

        var guard = await MembershipGuards.EnsureCanMutateCardAsync(
            card, lists, boards, currentUser.Id.Value, cancellationToken);
        if (guard.IsFailure)
        {
            return Result.Failure<CardDto>(guard.Error);
        }

        if (command.AttachmentId is { } attachmentId)
        {
            var attachment = await attachments.GetByIdAsync(
                new Domain.Attachments.AttachmentId(attachmentId), cancellationToken);
            if (attachment is null || attachment.CardId.Value != card.Id.Value)
            {
                return Result.Failure<CardDto>(DomainError.NotFound(
                    "attachments.not_found", "Attachment was not found on this card."));
            }

            if (!attachment.MimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return Result.Failure<CardDto>(DomainError.Validation(
                    "cards.cover_not_image", "Only an image attachment can be the card cover."));
            }

            // Every board visit downloads the cover of each card: keep it small.
            if (attachment.SizeBytes > MaxCoverBytes)
            {
                return Result.Failure<CardDto>(DomainError.Validation(
                    "cards.cover_too_large", "The cover image must be 8 MB or smaller."));
            }
        }

        var result = card.SetCoverImage(command.AttachmentId, clock.UtcNow);
        if (result.IsFailure)
        {
            return Result.Failure<CardDto>(result.Error);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(card.MapToDto());
    }
}
