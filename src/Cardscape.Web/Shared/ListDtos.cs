namespace Cardscape.Web.Shared;

// ── Lists ───────────────────────────────────────────────
public sealed record BoardListDto(
    Guid Id,
    Guid BoardId,
    string Name,
    double Position,
    bool IsArchived,
    DateTimeOffset CreatedAt,
    int CardCount,
    int? WipLimit = null);

public sealed record CreateListRequestDto(Guid BoardId, string Name);

/// <summary>What "Copy list" copies (M8).</summary>
public sealed record CopyListChoice(string Name, bool IncludeCards, bool IncludeChecklists, bool IncludeLabelsAndMembers, bool IncludeAttachments);

/// <summary>"Sort by…" orders, matching the server's ListCardSort.</summary>
public enum ListCardSort
{
    Title = 0,
    DueDate = 1,
    Newest = 2,
    Oldest = 3,
}
