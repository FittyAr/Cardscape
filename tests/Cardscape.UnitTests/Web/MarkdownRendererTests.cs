using Cardscape.Application.Comments;
using Cardscape.Web.Services;

namespace Cardscape.UnitTests.Web;

public sealed class MarkdownRendererTests
{
    [Fact]
    public void RendersCommonMark()
    {
        string html = MarkdownRenderer.ToHtml("## Goal\n\n- **one**\n- [x] done");

        html.Should().Contain("<h2").And.Contain("<strong>one</strong>").And.Contain("type=\"checkbox\"");
    }

    [Fact]
    public void EscapesRawHtml_WhenHtmlIsNotAllowed()
    {
        string html = MarkdownRenderer.ToHtml("<b>bold</b> <script>alert(1)</script>");

        html.Should().NotContain("<b>").And.NotContain("<script");
        html.Should().Contain("&lt;b&gt;");
    }

    [Fact]
    public void SanitisesRawHtml_WhenHtmlIsAllowed()
    {
        string html = MarkdownRenderer.ToHtml(
            "<b onclick=\"steal()\">bold</b><script>alert(1)</script><iframe src=\"https://x\"></iframe>", allowHtml: true);

        html.Should().Contain("<b>bold</b>");
        html.Should().NotContain("onclick").And.NotContain("<script").And.NotContain("<iframe");
    }

    [Theory]
    [InlineData("[click](javascript:alert(1))")]
    [InlineData("[click](data:text/html;base64,PHNjcmlwdD4=)")]
    [InlineData("![x](javascript:alert(1))")]
    public void DropsUnsafeUrls(string markdown) =>
        MarkdownRenderer.ToHtml(markdown, allowHtml: true).Should().NotContain("javascript:").And.NotContain("data:");

    [Fact]
    public void ExternalLinks_OpenInANewTab_WithoutOpener()
    {
        string html = MarkdownRenderer.ToHtml("[docs](https://example.com)");

        html.Should().Contain("href=\"https://example.com\"")
            .And.Contain("target=\"_blank\"")
            .And.Contain("noopener");
    }

    [Fact]
    public void Mentions_BecomeEncodedChips()
    {
        Guid id = Guid.NewGuid();
        string token = MentionToken.For(id, "Ana <img src=x onerror=alert(1)>");

        string html = MarkdownRenderer.ToHtml($"Hola {token}, mirá esto");

        html.Should().Contain("<span class=\"cs-mention\">@Ana &lt;img src=x onerror=alert(1)&gt;</span>");
        html.Should().NotContain("<img");
        MarkdownRenderer.MentionedUserIds($"x {token}").Should().Equal(id);
        MarkdownRenderer.ToPlainText(token).Should().Be("@Ana <img src=x onerror=alert(1)>");
    }

    [Fact]
    public void MentionInsideAnAttribute_CannotBreakOutOfIt()
    {
        string token = MentionToken.For(Guid.NewGuid(), "Bob");
        string markdown = $"[x](https://example.com \"{token}<img src=x onerror=alert(document.cookie)>\")";

        string html = MarkdownRenderer.ToHtml(markdown);

        // The payload stays text inside the title: no element is created.
        html.Should().NotContain("<img").And.NotContain("<span");
        html.Should().Contain("title=\"@Bob&lt;img src=x onerror=alert(document.cookie)&gt;\"");
    }

    [Fact]
    public void LiteralPlaceholderCharacters_AreIgnored()
    {
        string html = MarkdownRenderer.ToHtml($"hola \u2063M0\u2063 y {MentionToken.For(Guid.NewGuid(), "Ana")}");

        html.Should().Contain("hola M0 y <span class=\"cs-mention\">@Ana</span>");
    }

    [Fact]
    public void Images_BecomeLinks_SoTheyDoNotLoadFromOutsideHosts()
    {
        string html = MarkdownRenderer.ToHtml("![logo](https://tracker.example/p.gif)");

        html.Should().NotContain("<img");
        html.Should().Contain("href=\"https://tracker.example/p.gif\"").And.Contain("logo");
    }

    [Fact]
    public void ToPlainText_DropsMarkdownSyntaxAndCollapsesLines()
    {
        string text = MarkdownRenderer.ToPlainText("## Objetivo\n\nPublicar la **versión 1.2** con [docs](https://example.com) y `código`.");

        text.Should().Be("Objetivo Publicar la versión 1.2 con docs y código.");
    }

    [Fact]
    public void ServerAndClient_ParseTheSameMentionToken()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        string body = $"{MentionToken.For(first, "Ana [López]")} y {MentionToken.For(second, "Bruno")} y {MentionToken.For(first, "Ana")}";

        CommentMentions.Parse(body).Should().Equal(first, second);
        MarkdownRenderer.MentionedUserIds(body).Should().BeEquivalentTo([first, second]);
    }
}
