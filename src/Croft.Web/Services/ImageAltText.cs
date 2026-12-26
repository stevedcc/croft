using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Croft.Shared.Markdown;
using Markdig;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Croft.Web.Services;

/// <summary>The Markdown an image is inserted as, and the part of it to select (offsets within <see cref="Markdown"/>).</summary>
public sealed record ImageInsertion(string Markdown, int SelectionStart, int SelectionLength);

/// <summary>What the editor's JS selects after inserting an image (offsets within the inserted Markdown).
/// An upload takes the focus only from the file input or the page body; a library pick always does.</summary>
public sealed record ImageSelection(int Start, int Length, bool FromUpload);

/// <summary>One warning line: what is wrong with how many images (the announced part), and where.</summary>
public sealed record ImageAltWarning(string Count, string Detail)
{
    public static ImageAltWarning None { get; } = new(string.Empty, string.Empty);
}

/// <summary>The warnings of a post's images, in the order the editor shows them.</summary>
public sealed record ImageAltReport(ImageAltWarning NeedsDescription, ImageAltWarning NoDescription)
{
    public static ImageAltReport None { get; } = new(ImageAltWarning.None, ImageAltWarning.None);
}

/// <summary>
/// The alt text of the editor's images (issue #176): the placeholder an image without one is inserted
/// with, how stored alt text is written into Markdown so that it renders as the same text, and which
/// images of a post the editor warns about.
/// </summary>
public static partial class ImageAltText
{
    /// <summary>Inserted, and selected, when an image has no alt text yet. It has no punctuation, so it needs no escaping.</summary>
    public const string Placeholder = "describe this image";

    // The pipeline of MarkdownRenderer (raw HTML off: with it on, an image on the line after <figure> is part of
    // the HTML block and not found). Precise source locations only add the positions the line numbers need.
    private static readonly MarkdownPipeline Pipeline = CroftMarkdown.CreateBuilder()
        .DisableHtml()
        .UsePreciseSourceLocation()
        .Build();

    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".gif", ".webp"];

    public static ImageInsertion Insertion(string url, string? storedAlt)
    {
        if (string.IsNullOrWhiteSpace(storedAlt))
        {
            return new ImageInsertion($"![{Placeholder}]({url})", "![".Length, Placeholder.Length);
        }

        var markdown = $"![{Escape(storedAlt)}]({url})";
        return new ImageInsertion(markdown, markdown.Length, 0);
    }

    /// <summary>The images in <paramref name="markdown"/> whose alt text is the placeholder or a file name, or empty.</summary>
    public static ImageAltReport Check(string markdown)
    {
        // WORKAROUND(W-112, Markdig): parsing or rendering input nested beyond its depth limit throws, and this runs during the editor's render
        try
        {
            return CheckImages(markdown);
        }
        catch (ArgumentException exception) when (exception.Message.Contains("depth limit exceeded", StringComparison.Ordinal))
        {
            return ImageAltReport.None;
        }
        // END WORKAROUND(W-112)
    }

    private static ImageAltReport CheckImages(string markdown)
    {
        List<int> needsDescription = [];
        List<int> noDescription = [];
        var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);

        var line = 1;
        var counted = 0;
        foreach (var image in Markdown.Parse(markdown, Pipeline).Descendants<LinkInline>()
                     .Where(IsShownAsImage).OrderBy(image => image.Span.Start))
        {
            // As the renderer writes it: an unsafe URL gives text, a video or audio URL a player, neither an img.
            writer.GetStringBuilder().Clear();
            renderer.Write(image);
            var html = writer.ToString();
            if (!html.StartsWith("<img ", StringComparison.Ordinal))
            {
                continue;
            }

            // "\r\n", "\n" and a lone "\r" each end a line.
            var between = markdown.AsSpan(counted, image.Span.Start - counted);
            line += between.Count('\n') + between.Count('\r') - between.Count("\r\n");
            counted = image.Span.Start;

            var alt = WebUtility.HtmlDecode(AltAttribute().Match(html).Groups[1].Value).Trim();
            if (alt.Length == 0)
            {
                noDescription.Add(line);
            }
            else if (alt == Placeholder || IsFileName(alt))
            {
                needsDescription.Add(line);
            }
        }

        if (needsDescription.Count == 0 && noDescription.Count == 0)
        {
            return ImageAltReport.None;
        }

        return new ImageAltReport(
            Warning(needsDescription, "needs a description", "need a description", string.Empty, string.Empty),
            Warning(noDescription, "has no description", "have no description",
                " Leave it empty only if it is decorative.", " Leave them empty only if they are decorative."));
    }

    /// <summary>An image inside another image's alt text, or inside a link with an unsafe URL, is only text there.</summary>
    private static bool IsShownAsImage(LinkInline link)
    {
        if (!link.IsImage)
        {
            return false;
        }

        for (var parent = link.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is LinkInline outer && (outer.IsImage || !SafeLinkExtension.IsSafeUrl(outer.Url)))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>A bare image file name; a sentence that mentions one has spaces.</summary>
    private static bool IsFileName(string alt) =>
        !alt.Any(char.IsWhiteSpace) && ImageExtensions.Any(extension => alt.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>"2 images need a description" and " (lines 12, 40).": the count is of images, each line is listed once.</summary>
    private static ImageAltWarning Warning(List<int> imageLines, string one, string many, string oneAdvice, string manyAdvice)
    {
        var images = imageLines.Count;
        if (images == 0)
        {
            return ImageAltWarning.None;
        }

        var lines = imageLines.Distinct().ToList();
        return new ImageAltWarning(
            FormattableString.Invariant($"{images} {(images == 1 ? "image " + one : "images " + many)}"),
            FormattableString.Invariant($" ({(lines.Count == 1 ? "line" : "lines")} {string.Join(", ", lines)}).{(images == 1 ? oneAdvice : manyAdvice)}"));
    }

    /// <summary>The alt attribute of an img element; its value is HTML-encoded, so it holds no quote.</summary>
    [GeneratedRegex(" alt=\"([^\"]*)\"")]
    private static partial Regex AltAttribute();

    /// <summary>One line, every ASCII punctuation character backslash-escaped (Markdown then reads each one literally).</summary>
    private static string Escape(string alt)
    {
        var escaped = new StringBuilder(alt.Length * 2);
        foreach (var character in LineBreaks().Replace(alt, " "))
        {
            if (char.IsAscii(character) && (char.IsPunctuation(character) || char.IsSymbol(character)))
            {
                escaped.Append('\\');
            }

            escaped.Append(character);
        }

        return escaped.ToString();
    }

    /// <summary>A run of line breaks, blank lines included, with the spaces around them.</summary>
    [GeneratedRegex(@"[ \t]*(?:[\r\n][ \t]*)+")]
    private static partial Regex LineBreaks();
}
