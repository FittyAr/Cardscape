using Cardscape.Application.Lists;
using Cardscape.Application.Lists.Commands;
using Cardscape.Application.Lists.DTOs;
using Cardscape.Application.Lists.Queries;
using Cardscape.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Wolverine;

namespace Cardscape.Api.Endpoints.Lists;

public static class ListEndpoints
{
    public static IEndpointRouteBuilder MapListEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/lists").RequireAuthorization().WithTags("Lists");

        // BETA-5-#8 — see test-results/BETA-TEST-REPORT.md.
        //
        // The endpoint previously bound `includeArchived` as a
        // required parameter, so every call had to send
        // `?boardId=...&includeArchived=...` even though the
        // field has a sensible default (`false`). The
        // ListListsForBoardQuery record has
        // `IncludeArchived = false` baked in; binding the
        // endpoint parameter to a default-valued local and
        // forwarding keeps the same handler signature while
        // making the parameter optional at the HTTP layer.
        group.MapGet("/", async (
            Guid boardId,
            [FromQuery] bool? includeArchived,
            IMessageBus bus,
            CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<IReadOnlyList<BoardListDto>>>(
                new ListListsForBoardQuery(boardId, includeArchived ?? false), ct);
            return result.ToOk();
        }).Produces<BoardListDto[]>();

        group.MapGet("/{listId:guid}", async (Guid listId, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<BoardListDto>>(new GetListQuery(listId), ct);
            return result.ToOk();
        }).Produces<BoardListDto>();

        group.MapPost("/", async (CreateListBody body, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<BoardListDto>>(new CreateListCommand(body.BoardId, body.Name), ct);
            return result.ToCreated(created => $"/api/lists/{created.Id}");
        }).Produces<BoardListDto>(StatusCodes.Status201Created);

        group.MapPost("/{listId:guid}/rename", async (Guid listId, RenameBody body, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<BoardListDto>>(new RenameListCommand(listId, body.Name), ct);
            return result.ToOk();
        }).Produces<BoardListDto>();

        group.MapPost("/{listId:guid}/move", async (Guid listId, MoveBody body, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<BoardListDto>>(new MoveListCommand(listId, body.Position), ct);
            return result.ToOk();
        }).Produces<BoardListDto>();

        // Trello-style copy: a new list right after the source with copies
        // of its non-archived cards. Name defaults to the source name.
        group.MapPost("/{listId:guid}/copy", async (Guid listId, CopyBody body, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<BoardListDto>>(new CopyListCommand(
                listId, body.Name, body.IncludeCards ?? true, body.IncludeChecklists ?? true, body.IncludeLabelsAndMembers ?? true,
                body.IncludeAttachments ?? false), ct);
            return result.ToCreated(created => $"/api/lists/{created.Id}");
        }).Produces<BoardListDto>(StatusCodes.Status201Created);

        group.MapPost("/{listId:guid}/archive", async (Guid listId, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<BoardListDto>>(new ArchiveListCommand(listId), ct);
            return result.ToOk();
        }).Produces<BoardListDto>();

        // Soft WIP limit: the column turns red past it; null clears it.
        // A hard cap set elsewhere (MCP) is kept.
        group.MapPost("/{listId:guid}/limit", async (Guid listId, LimitBody body, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result>(new SetListLimitCommand(listId, body.Limit, Soft: true, KeepOther: true), ct);
            if (result.IsFailure)
            {
                return result.ToNoContent();
            }

            var list = await bus.InvokeAsync<Result<BoardListDto>>(new GetListQuery(listId), ct);
            return list.ToOk();
        }).Produces<BoardListDto>();

        // "Archive all cards": returns the archived card ids for undo.
        group.MapPost("/{listId:guid}/archive-cards", async (Guid listId, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<IReadOnlyList<Guid>>>(new ArchiveListCardsCommand(listId), ct);
            return result.ToOk();
        }).Produces<IReadOnlyList<Guid>>();

        group.MapPost("/{listId:guid}/sort", async (Guid listId, SortBody body, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result>(new SortListCardsCommand(listId, body.Sort), ct);
            return result.ToNoContent();
        }).Produces(StatusCodes.Status204NoContent);

        group.MapPost("/{listId:guid}/restore", async (Guid listId, IMessageBus bus, CancellationToken ct) =>
        {
            var result = await bus.InvokeAsync<Result<BoardListDto>>(new RestoreListCommand(listId), ct);
            return result.ToOk();
        }).Produces<BoardListDto>();

        return app;
    }

    public sealed record CreateListBody(Guid BoardId, string Name);
    public sealed record RenameBody(string Name);
    public sealed record MoveBody(double Position);
    public sealed record CopyBody(string? Name, bool? IncludeCards = null, bool? IncludeChecklists = null, bool? IncludeLabelsAndMembers = null, bool? IncludeAttachments = null);
    public sealed record LimitBody(int? Limit);
    public sealed record SortBody(ListCardSort Sort);
}
