using Cardscape.Application.CustomFields;
using Cardscape.Domain.Boards;
using Cardscape.Domain.Common;
using Wolverine;

namespace Cardscape.Api.Endpoints.CustomFields;

public static class CustomFieldEndpoints
{
    public static IEndpointRouteBuilder MapCustomFieldEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/boards/{boardId:guid}/custom-fields")
            .RequireAuthorization()
            .WithTags("Custom fields");

        group.MapGet("/", async (Guid boardId, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<IReadOnlyList<CustomFieldDefinitionDto>>>(
                new ListCustomFieldDefinitionsQuery(boardId), ct);
            return result.ToOk();
        }).Produces<CustomFieldDefinitionDto[]>();

        group.MapPost("/", async (
            Guid boardId,
            CreateFieldBody body,
            IMessageBus bus,
            CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<CustomFieldDefinitionDto>>(
                new CreateCustomFieldDefinitionCommand(
                    boardId, body.Name, (int)body.Kind, body.DropdownOptions, body.Position),
                ct);
            return result.IsSuccess
                ? Results.Created(
                    $"/api/boards/{boardId}/custom-fields/{result.Value.Id}",
                    result.Value)
                : DomainErrorResults.ToProblem(result.Error);
        }).Produces<CustomFieldDefinitionDto>(StatusCodes.Status201Created);

        group.MapPatch("/{fieldId:guid}", async (
            Guid boardId,
            Guid fieldId,
            RenameFieldBody body,
            IMessageBus bus,
            CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<CustomFieldDefinitionDto>>(
                new RenameCustomFieldDefinitionCommand(fieldId, body.NewName), ct);
            return result.ToOk();
        }).Produces<CustomFieldDefinitionDto>();

        group.MapPost("/{fieldId:guid}/show-on-card", async (
            Guid boardId,
            Guid fieldId,
            ShowOnCardBody body,
            IMessageBus bus,
            CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<CustomFieldDefinitionDto>>(
                new SetCustomFieldShowOnCardCommand(fieldId, body.ShowOnCard), ct);
            return result.ToOk();
        }).Produces<CustomFieldDefinitionDto>();

        // Values of the "show on card" fields for every card of the board.
        group.MapGet("/card-values", async (Guid boardId, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<IReadOnlyList<CustomFieldValueDto>>>(
                new ListCardFrontFieldValuesQuery(boardId), ct);
            return result.ToOk();
        }).Produces<CustomFieldValueDto[]>();

        group.MapDelete("/{fieldId:guid}", async (
            Guid boardId,
            Guid fieldId,
            IMessageBus bus,
            CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result>(
                new DeleteCustomFieldDefinitionCommand(fieldId), ct);
            return result.ToNoContent();
        }).Produces(StatusCodes.Status204NoContent);

        return app;
    }

    // Nested under /api/cards/{cardId}/custom-field-values for the value side.
    public static IEndpointRouteBuilder MapCustomFieldValueEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/cards/{cardId:guid}/custom-field-values")
            .RequireAuthorization()
            .WithTags("Custom fields");

        group.MapGet("/", async (Guid cardId, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<IReadOnlyList<CustomFieldValueDto>>>(
                new ListCustomFieldValuesForCardQuery(cardId), ct);
            return result.ToOk();
        }).Produces<CustomFieldValueDto[]>();

        group.MapPut("/{fieldId:guid}", async (
            Guid cardId,
            Guid fieldId,
            SetValueBody body,
            IMessageBus bus,
            CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<CustomFieldValueDto>>(
                new SetCustomFieldValueCommand(cardId, fieldId, body.ValueJson), ct);
            return result.ToOk();
        }).Produces<CustomFieldValueDto>();

        return app;
    }

    public sealed record CreateFieldBody(
        string Name,
        CustomFieldKind Kind,
        IReadOnlyList<string>? DropdownOptions,
        int Position = 0);

    public sealed record RenameFieldBody(string NewName);
    public sealed record ShowOnCardBody(bool ShowOnCard);

    public sealed record SetValueBody(string? ValueJson);
}
