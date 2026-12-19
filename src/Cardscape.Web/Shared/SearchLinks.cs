using Cardscape.Web.Services.Api;

namespace Cardscape.Web.Shared;

/// <summary>Where a search hit leads, and the "Board › List" line that tells two hits apart.</summary>
public static class SearchLinks
{
    /// <summary>
    /// Card-bound hits (cards, comments, checklist items) open the card in
    /// the side panel over its board; anything else follows the server URL.
    /// </summary>
    public static string For(SearchHitDto hit)
    {
        // Activity hits keep the server URL (the board's activity page):
        // their card may be gone, and the event is what was searched for.
        if (hit.Kind != "activity" && hit.CardId is { } cardId && hit.BoardId is { } boardId)
        {
            return $"boards/{boardId}?card={cardId}";
        }

        return hit.Url.StartsWith('/') ? hit.Url[1..] : hit.Url;
    }

    /// <summary>
    /// Activity hits are indexed with the raw kind ("CardCreated") as their
    /// title; show the same localized label as the Activity page.
    /// </summary>
    public static string Title(SearchHitDto hit, Microsoft.Extensions.Localization.IStringLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(hit);
        ArgumentNullException.ThrowIfNull(localizer);
        return hit.Kind == "activity" && Enum.TryParse(hit.Title, out ActivityKind kind)
            ? localizer[ActivityPresentation.LabelKey(kind)]
            : hit.Title;
    }

    public static string? Context(SearchHitDto hit) => (hit.BoardName, hit.ListName) switch
    {
        ({ } board, { } list) => $"{board} › {list}",
        ({ } board, null) => board,
        _ => null,
    };
}
