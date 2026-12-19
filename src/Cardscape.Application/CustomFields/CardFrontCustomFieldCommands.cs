using Cardscape.Application.Abstractions;
using Cardscape.Application.Abstractions.Persistence;
using Cardscape.Application.Abstractions.Security;
using Cardscape.Domain.Boards;
using Cardscape.Domain.Common;
using Wolverine;

namespace Cardscape.Application.CustomFields;

/// <summary>Turns showing a field's value on the board's card fronts on or off.</summary>
public sealed record SetCustomFieldShowOnCardCommand(Guid FieldId, bool ShowOnCard) : IMessage;

/// <summary>
/// The values of every field marked "show on card" for the board's cards,
/// in one call, so the board can render them on the card fronts.
/// </summary>
public sealed record ListCardFrontFieldValuesQuery(Guid BoardId) : IMessage;

public static class SetCustomFieldShowOnCardCommandHandler
{
    public static async Task<Result<CustomFieldDefinitionDto>> HandleAsync(
        SetCustomFieldShowOnCardCommand command,
        ICustomFieldDefinitionRepository definitions,
        IBoardRepository boards,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IClock clock,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is null)
        {
            return Result.Failure<CustomFieldDefinitionDto>(DomainError.Unauthenticated(
                "auth.required", "Authentication is required."));
        }

        CustomFieldDefinition? field = await definitions.GetByIdAsync(
            new CustomFieldDefinitionId(command.FieldId), cancellationToken);
        if (field is null)
        {
            return Result.Failure<CustomFieldDefinitionDto>(DomainError.NotFound(
                "custom_fields.not_found", "Field was not found."));
        }

        if (!await CustomFieldGuards.CanEditAsync(boards, field.BoardId, currentUser.Id.Value, cancellationToken))
        {
            return Result.Failure<CustomFieldDefinitionDto>(DomainError.Forbidden(
                "boards.forbidden", "You are not a member of this board."));
        }

        field.SetShowOnCard(command.ShowOnCard, clock.UtcNow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(CustomFieldDefinitionDto.FromEntity(field));
    }
}

public static class ListCardFrontFieldValuesQueryHandler
{
    public static async Task<Result<IReadOnlyList<CustomFieldValueDto>>> HandleAsync(
        ListCardFrontFieldValuesQuery query,
        ICustomFieldDefinitionRepository definitions,
        ICustomFieldValueRepository values,
        IBoardRepository boards,
        ICurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        if (currentUser.Id is null)
        {
            return Result.Failure<IReadOnlyList<CustomFieldValueDto>>(DomainError.Unauthenticated(
                "auth.required", "Authentication is required."));
        }

        // Same visibility rule as the field list itself.
        Board? board = await boards.GetWithMembersAsync(new BoardId(query.BoardId), cancellationToken);
        if (board is null || !board.IsMember(currentUser.Id.Value))
        {
            return Result.Failure<IReadOnlyList<CustomFieldValueDto>>(DomainError.Forbidden(
                "boards.forbidden", "You are not a member of this board."));
        }

        Dictionary<Guid, CustomFieldDefinition> shown = (await definitions.ListForBoardAsync(board.Id, cancellationToken))
            .Where(field => field.ShowOnCard)
            .ToDictionary(field => field.Id.Value);
        if (shown.Count == 0)
        {
            return Result.Success<IReadOnlyList<CustomFieldValueDto>>([]);
        }

        IReadOnlyList<CustomFieldValue> rows = await values.ListForBoardAsync(board.Id, cancellationToken);
        return Result.Success<IReadOnlyList<CustomFieldValueDto>>(rows
            .Where(value => !string.IsNullOrEmpty(value.ValueJson) && shown.ContainsKey(value.FieldDefinitionId.Value))
            .Select(value => CustomFieldValueDto.FromEntity(value, shown[value.FieldDefinitionId.Value]))
            .ToList());
    }
}
