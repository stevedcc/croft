using System.Net;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Croft.Web.Services;

namespace Croft.Web.Tests;

/// <summary>
/// Brief 21c: the check builds its own pipeline, so this pins it to the real renderer. For each sample the
/// warnings are those of the <c>img</c> elements <see cref="MarkdownRenderer"/> writes. The samples use every
/// extension of <c>CroftMarkdown</c>, and raw HTML.
/// </summary>
public class ImageAltTextRendererParityTests
{
    private const string Images = "![](/a) ![a.png](/a) ![good](/a)";

    [Theory]
    [InlineData(Images)]
    [InlineData("> [!NOTE]\n> " + Images)]
    [InlineData("*[HTML]: Hyper Text\n\nHTML " + Images)]
    [InlineData("## " + Images)]
    [InlineData("\"\"" + Images + "\"\"")]
    [InlineData(":::note\n" + Images + "\n:::")]
    [InlineData("Term\n:   " + Images)]
    [InlineData("~~" + Images + "~~ ==" + Images + "== ++" + Images + "++ ^" + Images + "^")]
    [InlineData("^^^\n" + Images + "\n^^^ " + Images)]
    [InlineData("^^ " + Images)]
    [InlineData("A note[^1].\n\n[^1]: " + Images)]
    [InlineData("[^unused]: " + Images + "\n\nText.")]
    [InlineData("+-----------------------------------+\n| " + Images + "   |\n+-----------------------------------+")]
    [InlineData("$" + Images + "$\n\n$$\n" + Images + "\n$$")]
    [InlineData("![](/a.mp4) ![a.png](/b.webm) ![](/c.mp3)")]
    [InlineData("![](https://www.youtube.com/watch?v=abc) ![a.png](https://vimeo.com/1234)")]
    [InlineData("| a |\n|---|\n| " + Images + " |")]
    [InlineData("a. " + Images + "\nb. two")]
    [InlineData("- [ ] " + Images)]
    [InlineData("```mermaid\n" + Images + "\n```\n\n```nomnoml\n" + Images + "\n```")]
    [InlineData("www.example.com " + Images)]
    [InlineData("![](javascript:alert(1)) ![a.png](data:image/png;base64,AAAA)")]
    [InlineData("[" + Images + "](javascript:alert(1))")]
    [InlineData("[" + Images + "](/x)")]
    [InlineData("![an ![](/b) image](/a)")]
    [InlineData("<img src=x> <img src=x alt=a.png>\n\n" + Images)]
    [InlineData("<figure>\n" + Images + "\n</figure>")]
    [InlineData("<div>\n![](/a)\n</div>")]
    public void TheCheckReportsTheImagesTheRendererWrites(string markdown)
    {
        var alts = Regex.Matches(new MarkdownRenderer().Render(markdown).Html, "<img [^>]*?alt=\"([^\"]*)\"")
            .Select(match => WebUtility.HtmlDecode(match.Groups[1].Value).Trim())
            .ToList();
        var expected = (NeedsDescription: alts.Count(alt => alt is "a.png" or "describe this image"), NoDescription: alts.Count(alt => alt.Length == 0));

        var report = ImageAltText.Check(markdown);

        (NeedsDescription: CountOf(report.NeedsDescription), NoDescription: CountOf(report.NoDescription)).Should().Be(expected);
    }

    private static int CountOf(ImageAltWarning warning) =>
        warning == ImageAltWarning.None ? 0 : int.Parse(warning.Count.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
}
