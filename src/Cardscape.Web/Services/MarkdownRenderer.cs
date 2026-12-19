using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Ganss.Xss;
using Markdig;

namespace Cardscape.Web.Services;

/// <summary>
/// Turns the Markdown of card descriptions and comments into HTML that is
/// safe to inject with <c>MarkupString</c>.
/// <para>
/// Two layers keep it safe. Markdig renders CommonMark with raw HTML
/// escaped unless the administrator allowed it (System settings → Display).
/// Whatever comes out, the allow-list sanitiser then removes scripts, event
/// handlers, frames, styles and every URL whose scheme is not http, https
/// or mailto — Markdig alone happily renders <c>[x](javascript:…)</c>.
/// </para>
/// <para>
/// Mentions are stored in the text as <c>@[Display Name](user:GUID)</c>
/// (see <see cref="MentionToken"/>). They are swapped for placeholders
/// before rendering and turned into <c>span.cs-mention</c> chips after
/// sanitising, so a crafted name can never inject markup.
/// </para>
/// </summary>
public static partial class MarkdownRenderer
{
    private static readonly MarkdownPipeline SafePipeline = Build(allowHtml: false);
    private static readonly MarkdownPipeline HtmlPipeline = Build(allowHtml: true);

    private static readonly HtmlSanitizer Sanitizer = CreateSanitizer();

    public static string ToHtml(string? markdown, bool allowHtml = false)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        List<string> mentions = [];
        string withPlaceholders = MentionPattern().Replace(markdown, match =>
        {
            mentions.Add(match.Groups["name"].Value);
            return $"⁣M{mentions.Count - 1}⁣";
        });

        string html = Markdown.ToHtml(withPlaceholders, allowHtml ? HtmlPipeline : SafePipeline);
        string safe = Sanitizer.Sanitize(html);

        if (mentions.Count == 0)
        {
            return safe;
        }

        return PlaceholderPattern().Replace(safe, match =>
        {
            int index = int.Parse(match.Groups["i"].Value, System.Globalization.CultureInfo.InvariantCulture);
            return index < mentions.Count
                ? $"<span class=\"cs-mention\">@{WebUtility.HtmlEncode(mentions[index])}</span>"
                : string.Empty;
        });
    }

    /// <summary>
    /// One line of plain text for previews and search snippets: Markdown
    /// syntax is dropped (no stray "##" or "**"), mentions become "@Name"
    /// and whitespace collapses. The result is text, so Razor encodes it.
    /// </summary>
    public static string ToPlainText(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        string withNames = MentionPattern().Replace(markdown, match => "@" + match.Groups["name"].Value);
        string text = Markdown.ToPlainText(withNames, SafePipeline);
        return WhitespacePattern().Replace(text, " ").Trim();
    }

    /// <summary>The user ids mentioned in <paramref name="markdown"/>.</summary>
    public static IReadOnlySet<Guid> MentionedUserIds(string? markdown)
    {
        HashSet<Guid> ids = [];
        if (string.IsNullOrEmpty(markdown))
        {
            return ids;
        }

        foreach (Match match in MentionPattern().Matches(markdown))
        {
            if (Guid.TryParse(match.Groups["id"].Value, out Guid id))
            {
                ids.Add(id);
            }
        }

        return ids;
    }

    private static MarkdownPipeline Build(bool allowHtml)
    {
        MarkdownPipelineBuilder builder = new MarkdownPipelineBuilder()
            .UseEmphasisExtras()
            .UsePipeTables()
            .UseTaskLists()
            .UseAutoLinks()
            .UseSoftlineBreakAsHardlineBreak();
        if (!allowHtml)
        {
            builder.DisableHtml();
        }

        return builder.Build();
    }

    private static HtmlSanitizer CreateSanitizer()
    {
        HtmlSanitizerOptions options = new()
        {
            AllowedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "p", "br", "hr", "strong", "b", "em", "i", "del", "s", "ins", "mark", "sub", "sup", "code", "pre",
                "blockquote", "ul", "ol", "li", "a", "h1", "h2", "h3", "h4", "h5", "h6", "table", "thead",
                "tbody", "tr", "th", "td", "input", "span", "div", "kbd", "details", "summary", "img",
            },
            AllowedAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "href", "title", "src", "alt", "type", "checked", "disabled", "align", "colspan", "rowspan", "start",
            },
            AllowedSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "http", "https", "mailto" },
            UriAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "href", "src" },
            AllowedCssProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        };
        HtmlSanitizer sanitizer = new(options);
        sanitizer.PostProcessNode += (_, e) =>
        {
            if (e.Node is AngleSharp.Dom.IElement element)
            {
                if (element.LocalName == "a")
                {
                    // Links leave the app: never hand them the opener.
                    element.SetAttribute("target", "_blank");
                    element.SetAttribute("rel", "noopener noreferrer nofollow");
                }
                else if (element.LocalName == "input")
                {
                    // Task-list boxes are display only.
                    element.SetAttribute("disabled", "disabled");
                }
            }
        };
        return sanitizer;
    }

    [GeneratedRegex(@"@\[(?<name>[^\]\r\n]{1,120})\]\(user:(?<id>[0-9a-fA-F-]{36})\)")]
    private static partial Regex MentionPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespacePattern();

    [GeneratedRegex("⁣M(?<i>[0-9]{1,4})⁣")]
    private static partial Regex PlaceholderPattern();
}

/// <summary>The text stored for a mention: <c>@[Display Name](user:GUID)</c>.</summary>
public static class MentionToken
{
    public static string For(Guid userId, string displayName)
    {
        StringBuilder name = new(displayName.Length);
        foreach (char c in displayName)
        {
            name.Append(c is '[' or ']' or '\r' or '\n' ? ' ' : c);
        }

        return $"@[{name.ToString().Trim()}](user:{userId})";
    }
}
