using AwesomeAssertions;
using Croft.Web.Services;

namespace Croft.Web.Tests;

/// <summary>Brief 21c item 2 (issue #176): which images the editor warns about, and the lines it says.</summary>
public class ImageAltTextCheckTests
{
    [Theory]
    [InlineData("")]
    [InlineData("No images, [a link](/x.png).")]
    [InlineData("![A red square](/a)")]
    [InlineData("![See diagram.png for details](/a)")]
    [InlineData("![Describe this image](/a)")]
    [InlineData("![diagram.svg](/a)")]
    [InlineData("![photo.png.bak](/a)")]
    [InlineData("```\n![a.png](/a)\n![](/a)\n```")]
    [InlineData("    ![a.png](/a)")]
    [InlineData("Write `![](/a)` for an image.")]
    public void NothingToSay(string markdown) => ImageAltText.Check(markdown).Should().Be(ImageAltReport.None);

    [Theory]
    [InlineData("![describe this image](/a)")]
    [InlineData("![  describe this image  ](/a)")]
    [InlineData("![architecture.png](/a)")]
    [InlineData("![IMG_1.JPG](/a)")]
    [InlineData("![a.jpeg](/a)")]
    [InlineData("![a.Gif](/a)")]
    [InlineData("![a.webp](/a)")]
    [InlineData("![architecture\\.png](/a)")]
    public void APlaceholderOrAFileName_NeedsADescription(string markdown)
    {
        var report = ImageAltText.Check(markdown);

        Line(report.NeedsDescription).Should().Be("1 image needs a description (line 1).");
        report.NoDescription.Should().Be(ImageAltWarning.None);
    }

    [Theory]
    [InlineData("![](/a)")]
    [InlineData("![   ](/a)")]
    public void EmptyAltText_HasNoDescription(string markdown)
    {
        var report = ImageAltText.Check(markdown);

        Line(report.NoDescription).Should().Be("1 image has no description (line 1). Leave it empty only if it is decorative.");
        report.NeedsDescription.Should().Be(ImageAltWarning.None);
    }

    [Theory]
    [InlineData("<figure>\n![a.png](/a)\n</figure>", 2)]
    [InlineData("![a.png][ref]\n\n[ref]: /a", 1)]
    [InlineData("\n[![a.png](/a)](/b)", 2)]
    [InlineData("```\ncode\n```\n\n> quoted\n> ![a.png](/a)", 6)]
    [InlineData("- one\n- two\n\n  more ![a.png](/a)", 4)]
    [InlineData("| a | b |\n|---|---|\n| x | ![a.png](/a) |", 3)]
    [InlineData("one\r\ntwo\r\n![a.png](/a)", 3)]
    [InlineData("A note[^1].\n\n[^1]: ![a.png](/a)\n\nLast.", 3)]
    [InlineData("\n![a ![b.png](/b) thing.png](/a)\n![x.png](/a)", 3)]
    [InlineData("intro\n\n+---------------+-----+\n| a             | b   |\n+===============+=====+\n| ![a.png](/a)  | x   |\n+---------------+-----+", 6)]
    [InlineData("intro\n\n> [!NOTE]\n> ![a.png](/a)", 4)]
    [InlineData("intro\n\nTerm\n:   ![a.png](/a)", 4)]
    [InlineData("intro\n\n:::note\n![a.png](/a)\n:::", 4)]
    [InlineData("intro\n\n^^^\n![a.png](/a)\n^^^ caption", 4)]
    [InlineData("intro\n\n^^ ![a.png](/a)", 3)]
    [InlineData("intro\n\n## ![a.png](/a)", 3)]
    [InlineData("intro\n\n- [ ] ![a.png](/a)", 3)]
    [InlineData("*[HTML]: Hyper Text\n\nHTML ![a.png](/a)", 3)]
    [InlineData("intro\n\n\t\n- item\n\n\t![a.png](/a)", 6)]
    [InlineData("one\rtwo\r![a.png](/a)", 3)]
    [InlineData("one\r\ntwo\rthree\n![a.png](/a)", 4)]
    public void AnImageIsFoundWhereverItIs_OnItsOwnLine(string markdown, int line) =>
        Line(ImageAltText.Check(markdown).NeedsDescription).Should().Be($"1 image needs a description (line {line}).");

    [Fact]
    public void SeveralImages_AreCounted_AndEachLineIsListedOnce()
    {
        var markdown = string.Join('\n', Enumerable.Range(1, 40).Select(line => line switch
        {
            7 or 9 => "![](/a)",
            12 or 40 => "![a.png](/a)",
            _ => "text",
        }).Select(text => text + "\n"));
        // Each entry is followed by an empty line: the n-th is on line 2n - 1.
        var report = ImageAltText.Check(markdown);

        Line(report.NeedsDescription).Should().Be("2 images need a description (lines 23, 79).");
        Line(report.NoDescription).Should().Be("2 images have no description (lines 13, 17). Leave them empty only if they are decorative.");
        Line(ImageAltText.Check("![a.png](/a) ![b.png](/b)").NeedsDescription).Should().Be("2 images need a description (line 1).");
    }

    [Fact]
    public void A200000CharacterPost_IsChecked_WithTheRightLine()
    {
        var markdown = string.Concat(Enumerable.Repeat("Some *text* with a [link](/x).\n\n", 6_250)) + "![a.png](/a)";

        markdown.Length.Should().BeGreaterThan(200_000);
        Line(ImageAltText.Check(markdown).NeedsDescription).Should().Be("1 image needs a description (line 12501).");
    }

    // Markdig refuses input nested beyond its depth limit with an ArgumentException; the check runs during render,
    // where that would end the circuit. The first shape throws in the parse, the second only when the alt text is rendered.
    [Fact]
    public void TooDeeplyNestedBlocks_SayNothing_InsteadOfThrowing() =>
        ImageAltText.Check(new string('>', 200) + " ![](/a)").Should().Be(ImageAltReport.None);

    [Fact]
    public void TooDeeplyNestedAltText_SaysNothing_InsteadOfThrowing() =>
        ImageAltText.Check("![" + string.Concat(Enumerable.Repeat("*a **b ", 130)) + string.Concat(Enumerable.Repeat(" b** a*", 130)) + "](/a)")
            .Should().Be(ImageAltReport.None);

    private static string Line(ImageAltWarning warning) => warning.Count + warning.Detail;
}
