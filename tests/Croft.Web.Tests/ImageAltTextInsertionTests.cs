using System.Net;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Croft.Web.Services;

namespace Croft.Web.Tests;

/// <summary>
/// Brief 21c item 1 (issue #176): what the editor inserts for an image. The stored alt text must come
/// out of the real renderer as the same text; without any, a placeholder is inserted and selected.
/// </summary>
public class ImageAltTextInsertionTests
{
    private const string Url = "/api/media/0193a1b2-0000-7000-8000-000000000001";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    [InlineData("\r\n\r\n")]
    public void WithoutStoredAltText_InsertsThePlaceholder_Selected(string? stored)
    {
        var insertion = ImageAltText.Insertion(Url, stored);

        insertion.Markdown.Should().Be($"![describe this image]({Url})");
        insertion.Markdown.Substring(insertion.SelectionStart, insertion.SelectionLength).Should().Be("describe this image");
    }

    [Fact]
    public void WithStoredAltText_InsertsIt_AndPutsTheCaretAfterTheImage()
    {
        var insertion = ImageAltText.Insertion(Url, "A red square");

        insertion.Markdown.Should().Be($"![A red square]({Url})");
        insertion.SelectionStart.Should().Be(insertion.Markdown.Length);
        insertion.SelectionLength.Should().Be(0);
    }

    [Theory]
    [InlineData("a ] b")]
    [InlineData("a \\* b")]
    [InlineData("the `x` flag")]
    [InlineData("a*b*c")]
    [InlineData("a _b_ c")]
    [InlineData("a <b> c")]
    [InlineData("Tom &amp; Jerry")]
    [InlineData("x ~~y~~ z")]
    [InlineData("an ![nested](u) image")]
    [InlineData("See www.example.com, http://example.com or a@example.com")]
    [InlineData("!\"#$%&'()*+,-./:;<=>?@[\\]^_`{|}~")]
    public void StoredAltText_ComesOutOfTheRealRendererUnchanged(string stored) =>
        RenderedAlt(ImageAltText.Insertion(Url, stored).Markdown).Should().Be(stored);

    [Theory]
    [InlineData("line1\n\nline2")]
    [InlineData("line1\r\nline2")]
    [InlineData("line1\r\n\r\n\r\nline2")]
    [InlineData("line1 \n \t\n line2")]
    public void LineBreaksInStoredAltText_BecomeOneSpace(string stored) =>
        RenderedAlt(ImageAltText.Insertion(Url, stored).Markdown).Should().Be("line1 line2");

    private static string RenderedAlt(string markdown)
    {
        var html = new MarkdownRenderer().Render(markdown).Html;
        var images = Regex.Matches(html, "<img [^>]*alt=\"([^\"]*)\"");
        images.Should().ContainSingle($"one image is rendered from {markdown}: {html}");
        return WebUtility.HtmlDecode(images[0].Groups[1].Value);
    }
}
