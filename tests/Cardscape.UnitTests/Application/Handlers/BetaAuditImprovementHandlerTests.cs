using Cardscape.Application.Abstractions.Persistence;
using Cardscape.Application.Cards.Commands;
using Cardscape.Application.CustomFields;
using Cardscape.Application.Lists;
using Cardscape.Application.Lists.Commands;
using Cardscape.Domain.Attachments;
using Cardscape.Domain.Boards;
using Cardscape.Domain.Cards;
using Cardscape.Domain.Common;
using Cardscape.Domain.Lists;
using Cardscape.Tests.Common.Fakes;

namespace Cardscape.UnitTests.Application.Handlers;

/// <summary>
/// List menu actions (archive all, sort, WIP limit), copy-list options,
/// image covers and "show on card" custom fields from the beta audit.
/// </summary>
public sealed class BetaAuditImprovementHandlerTests
{
    private sealed record Scenario(HandlersTestContext Ctx, Guid UserId, Board Board, BoardList List);

    private static async Task<Scenario> SeedAsync()
    {
        var ctx = new HandlersTestContext();
        var user = await ctx.SeedUserAsync();
        var workspace = await ctx.SeedWorkspaceAsync(user.Id.Value);
        var board = await ctx.SeedBoardAsync(workspace.Id, user.Id.Value);
        var list = await ctx.SeedListAsync(board.Id, "To Do");
        ctx.CurrentUser = FakeCurrentUser.AuthenticatedAs(user);
        return new Scenario(ctx, user.Id.Value, board, list);
    }

    private static async Task ActAsIntruderAsync(Scenario s)
    {
        var intruder = await s.Ctx.SeedUserAsync("intruder@example.com", "Intruder");
        s.Ctx.CurrentUser = FakeCurrentUser.AuthenticatedAs(intruder);
    }

    [Fact]
    public async Task ArchiveListCards_ArchivesOpenCards_AndReturnsTheirIds()
    {
        var s = await SeedAsync();
        var first = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "One");
        var second = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "Two");
        var already = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "Old");
        already.Archive(s.Ctx.Clock.UtcNow);

        var result = await ArchiveListCardsCommandHandler.HandleAsync(
            new ArchiveListCardsCommand(s.List.Id.Value), s.Ctx.Lists, s.Ctx.Boards, s.Ctx.Cards,
            s.Ctx.Activities, s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeEquivalentTo([first.Id.Value, second.Id.Value]);
        first.IsArchived.Should().BeTrue();
        second.IsArchived.Should().BeTrue();
    }

    [Fact]
    public async Task ArchiveListCards_AsNonMember_IsRejected()
    {
        var s = await SeedAsync();
        var card = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "One");
        await ActAsIntruderAsync(s);

        var result = await ArchiveListCardsCommandHandler.HandleAsync(
            new ArchiveListCardsCommand(s.List.Id.Value), s.Ctx.Lists, s.Ctx.Boards, s.Ctx.Cards,
            s.Ctx.Activities, s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);

        result.IsFailure.Should().BeTrue();
        card.IsArchived.Should().BeFalse();
    }

    [Fact]
    public async Task SortListCards_ByTitle_RewritesPositionsInOrder()
    {
        var s = await SeedAsync();
        var c = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "Charlie");
        var a = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "alpha");
        var b = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "Bravo");

        var result = await SortListCardsCommandHandler.HandleAsync(
            new SortListCardsCommand(s.List.Id.Value, ListCardSort.Title), s.Ctx.Lists, s.Ctx.Boards, s.Ctx.Cards,
            s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        new[] { a, b, c }.Select(card => card.Position.Value).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task SortListCards_ByDueDate_PutsUndatedCardsLast()
    {
        var s = await SeedAsync();
        DateTimeOffset now = s.Ctx.Clock.UtcNow;
        var undated = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "No date");
        var later = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "Later");
        var sooner = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "Sooner");
        later.SetDueDate(now.AddDays(5), now);
        sooner.SetDueDate(now.AddDays(1), now);

        var result = await SortListCardsCommandHandler.HandleAsync(
            new SortListCardsCommand(s.List.Id.Value, ListCardSort.DueDate), s.Ctx.Lists, s.Ctx.Boards, s.Ctx.Cards,
            s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        new[] { sooner, later, undated }.Select(card => card.Position.Value).Should().BeInAscendingOrder();
    }

    [Fact]
    public async Task SetListLimit_AsMember_SetsSoftLimit_AndNonMemberIsRejected()
    {
        var s = await SeedAsync();

        var set = await SetListLimitCommandHandler.HandleAsync(
            new SetListLimitCommand(s.List.Id.Value, 3, Soft: true), s.Ctx.Lists, s.Ctx.Boards,
            s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);
        set.IsSuccess.Should().BeTrue();
        s.List.MaxCardsSoft.Should().Be(3);

        await ActAsIntruderAsync(s);
        var denied = await SetListLimitCommandHandler.HandleAsync(
            new SetListLimitCommand(s.List.Id.Value, 9, Soft: true), s.Ctx.Lists, s.Ctx.Boards,
            s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);
        denied.IsFailure.Should().BeTrue();
        s.List.MaxCardsSoft.Should().Be(3);
    }

    [Fact]
    public async Task CopyList_WithoutCards_CreatesAnEmptyList()
    {
        var s = await SeedAsync();
        await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "One");

        var result = await CopyListCommandHandler.HandleAsync(
            new CopyListCommand(s.List.Id.Value, "Empty copy", IncludeCards: false),
            s.Ctx.Boards, s.Ctx.Lists, s.Ctx.Cards, s.Ctx.Checklists, new StubAttachments(), new MemoryStorage(),
            s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.CardCount.Should().Be(0);
    }

    [Fact]
    public async Task CopyList_WithoutLabelsAndMembers_CopiesBareCards()
    {
        var s = await SeedAsync();
        var card = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "One");
        card.Assign(s.UserId, s.Ctx.Clock.UtcNow);

        var result = await CopyListCommandHandler.HandleAsync(
            new CopyListCommand(s.List.Id.Value, null, IncludeLabelsAndMembers: false),
            s.Ctx.Boards, s.Ctx.Lists, s.Ctx.Cards, s.Ctx.Checklists, new StubAttachments(), new MemoryStorage(),
            s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var copies = await s.Ctx.Cards.ListForListAsync(new BoardListId(result.Value.Id), includeArchived: false, TestContext.Current.CancellationToken);
        copies.Should().ContainSingle().Which.Members.Should().BeEmpty();
    }

    [Fact]
    public async Task CopyList_WithAttachments_DuplicatesFilesAndCover()
    {
        var s = await SeedAsync();
        var card = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "One");
        DateTimeOffset at = s.Ctx.Clock.UtcNow;
        var image = Attachment.Create(AttachmentId.New(), card.Id, "photo.png", "image/png", 3, "orig/photo.png", s.UserId, at).Value;
        card.SetCoverImage(image.Id.Value, at);
        var attachments = new StubAttachments(image);
        var storage = new MemoryStorage();
        storage.Files["orig/photo.png"] = [1, 2, 3];

        var result = await CopyListCommandHandler.HandleAsync(
            new CopyListCommand(s.List.Id.Value, null, IncludeAttachments: true),
            s.Ctx.Boards, s.Ctx.Lists, s.Ctx.Cards, s.Ctx.Checklists, attachments, storage,
            s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var copy = (await s.Ctx.Cards.ListForListAsync(new BoardListId(result.Value.Id), includeArchived: false, TestContext.Current.CancellationToken)).Single();
        var copiedFile = (await attachments.ListForCardAsync(copy.Id.Value, TestContext.Current.CancellationToken)).Should().ContainSingle().Subject;
        copiedFile.Id.Should().NotBe(image.Id);
        copiedFile.StorageKey.Should().NotBe(image.StorageKey).And.StartWith($"cards/{copy.Id.Value:N}/");
        storage.Files[copiedFile.StorageKey].Should().Equal(1, 2, 3);
        copy.CoverAttachmentId.Should().Be(copiedFile.Id.Value);
    }

    [Fact]
    public async Task ClearCoverImageIfMatches_WorksOnArchivedCards()
    {
        var s = await SeedAsync();
        var card = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "One");
        Guid attachmentId = Guid.NewGuid();
        DateTimeOffset at = s.Ctx.Clock.UtcNow;
        card.SetCoverImage(attachmentId, at).IsSuccess.Should().BeTrue();
        card.Archive(at);

        card.ClearCoverImageIfMatches(Guid.NewGuid(), at);
        card.CoverAttachmentId.Should().Be(attachmentId);
        card.ClearCoverImageIfMatches(attachmentId, at);
        card.CoverAttachmentId.Should().BeNull();
    }

    [Fact]
    public async Task SetListLimit_KeepOther_PreservesTheHardCap()
    {
        var s = await SeedAsync();
        s.List.SetLimit(null, 5, s.Ctx.Clock.UtcNow);

        var result = await SetListLimitCommandHandler.HandleAsync(
            new SetListLimitCommand(s.List.Id.Value, 3, Soft: true, KeepOther: true), s.Ctx.Lists, s.Ctx.Boards,
            s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        s.List.MaxCardsSoft.Should().Be(3);
        s.List.MaxCardsHard.Should().Be(5);
    }

    [Fact]
    public async Task CopyList_WithAttachments_SkipsFilesMissingFromStorage()
    {
        var s = await SeedAsync();
        var card = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "One");
        DateTimeOffset at = s.Ctx.Clock.UtcNow;
        var lost = Attachment.Create(AttachmentId.New(), card.Id, "lost.pdf", "application/pdf", 3, "orig/lost.pdf", s.UserId, at).Value;
        var attachments = new StubAttachments(lost);

        var result = await CopyListCommandHandler.HandleAsync(
            new CopyListCommand(s.List.Id.Value, null, IncludeAttachments: true),
            s.Ctx.Boards, s.Ctx.Lists, s.Ctx.Cards, s.Ctx.Checklists, attachments, new MemoryStorage(),
            s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.CardCount.Should().Be(1);
    }

    [Fact]
    public async Task SetCardCoverImage_AcceptsOnlyAnImageOfTheSameCard()
    {
        var s = await SeedAsync();
        var card = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "One");
        var other = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "Two");
        DateTimeOffset at = s.Ctx.Clock.UtcNow;
        var image = Attachment.Create(AttachmentId.New(), card.Id, "photo.png", "image/png", 10, "k1", s.UserId, at).Value;
        var pdf = Attachment.Create(AttachmentId.New(), card.Id, "doc.pdf", "application/pdf", 10, "k2", s.UserId, at).Value;
        var foreign = Attachment.Create(AttachmentId.New(), other.Id, "other.png", "image/png", 10, "k3", s.UserId, at).Value;
        var attachments = new StubAttachments(image, pdf, foreign);

        Task<Result<Cardscape.Application.Cards.DTOs.CardDto>> SetAsync(Guid? id) =>
            SetCardCoverImageCommandHandler.HandleAsync(
                new SetCardCoverImageCommand(card.Id.Value, id), s.Ctx.Cards, s.Ctx.Lists, s.Ctx.Boards,
                attachments, s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);

        (await SetAsync(pdf.Id.Value)).IsFailure.Should().BeTrue();
        (await SetAsync(foreign.Id.Value)).IsFailure.Should().BeTrue();

        var set = await SetAsync(image.Id.Value);
        set.IsSuccess.Should().BeTrue();
        set.Value.CoverAttachmentId.Should().Be(image.Id.Value);

        (await SetAsync(null)).Value.CoverAttachmentId.Should().BeNull();
    }

    [Fact]
    public async Task CardFrontValues_ReturnOnlyFieldsMarkedShowOnCard()
    {
        var s = await SeedAsync();
        var card = await s.Ctx.SeedCardAsync(s.List.Id, s.UserId, "One");
        DateTimeOffset at = s.Ctx.Clock.UtcNow;
        var definitions = new InMemoryCustomFieldDefinitionRepository();
        var values = new InMemoryCustomFieldValueRepository(definitions);
        var shown = CustomFieldDefinition.Create(s.Board.Id, "Estimate", CustomFieldKind.Number, null, 0, at).Value;
        var hidden = CustomFieldDefinition.Create(s.Board.Id, "Notes", CustomFieldKind.Text, null, 1, at).Value;
        await definitions.AddAsync(shown, TestContext.Current.CancellationToken);
        await definitions.AddAsync(hidden, TestContext.Current.CancellationToken);
        await values.AddAsync(CustomFieldValue.Create(shown.Id, card.Id, "5", at).Value, TestContext.Current.CancellationToken);
        await values.AddAsync(CustomFieldValue.Create(hidden.Id, card.Id, "\"secret\"", at).Value, TestContext.Current.CancellationToken);

        var toggle = await SetCustomFieldShowOnCardCommandHandler.HandleAsync(
            new SetCustomFieldShowOnCardCommand(shown.Id.Value, true), definitions, s.Ctx.Boards,
            s.Ctx.UnitOfWork, s.Ctx.CurrentUser, s.Ctx.Clock, CancellationToken.None);
        toggle.IsSuccess.Should().BeTrue();
        toggle.Value.ShowOnCard.Should().BeTrue();

        var result = await ListCardFrontFieldValuesQueryHandler.HandleAsync(
            new ListCardFrontFieldValuesQuery(s.Board.Id.Value), definitions, values, s.Ctx.Boards,
            s.Ctx.CurrentUser, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle().Which.FieldName.Should().Be("Estimate");

        await ActAsIntruderAsync(s);
        (await ListCardFrontFieldValuesQueryHandler.HandleAsync(
            new ListCardFrontFieldValuesQuery(s.Board.Id.Value), definitions, values, s.Ctx.Boards,
            s.Ctx.CurrentUser, CancellationToken.None)).IsFailure.Should().BeTrue();
    }

    private sealed class MemoryStorage : Cardscape.Application.Abstractions.Storage.IStorageService
    {
        public Dictionary<string, byte[]> Files { get; } = [];

        public async Task<string> SaveAsync(string key, Stream content, string contentType, CancellationToken ct = default)
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, ct);
            Files[key] = buffer.ToArray();
            return key;
        }

        public Task<Stream> OpenReadAsync(string key, CancellationToken ct = default) =>
            Files.TryGetValue(key, out byte[]? bytes)
                ? Task.FromResult<Stream>(new MemoryStream(bytes))
                : throw new FileNotFoundException("Missing blob.", key);

        public Task DeleteAsync(string key, CancellationToken ct = default)
        {
            Files.Remove(key);
            return Task.CompletedTask;
        }
    }

    private sealed class StubAttachments(params Attachment[] rows) : IAttachmentRepository
    {
        private readonly Dictionary<AttachmentId, Attachment> _rows = rows.ToDictionary(row => row.Id);

        public Task<Attachment?> GetByIdAsync(AttachmentId id, CancellationToken ct = default) =>
            Task.FromResult(_rows.GetValueOrDefault(id));

        public Task<IReadOnlyList<Attachment>> ListForCardAsync(Guid cardId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Attachment>>(_rows.Values.Where(row => row.CardId.Value == cardId).ToList());

        public Task<int> CountForCardAsync(Guid cardId, CancellationToken ct = default) =>
            Task.FromResult(_rows.Values.Count(row => row.CardId.Value == cardId));

        public Task<IReadOnlyDictionary<Guid, int>> CountForCardsAsync(IReadOnlyCollection<Guid> cardIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, int>>(new Dictionary<Guid, int>());

        public Task AddAsync(Attachment aggregate, CancellationToken ct = default)
        {
            _rows[aggregate.Id] = aggregate;
            return Task.CompletedTask;
        }

        public void Remove(Attachment aggregate) => _rows.Remove(aggregate.Id);
    }
}
