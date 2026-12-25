using System.Text;
using System.Text.RegularExpressions;

namespace Croft.Web.Services;

/// <summary>The Markdown an image is inserted as, and the part of it to select (offsets within <see cref="Markdown"/>).</summary>
public sealed record ImageInsertion(string Markdown, int SelectionStart, int SelectionLength);

/// <summary>What the editor's JS selects after inserting an image (offsets within the inserted Markdown).
/// An upload takes the focus only from the file input or the page body; a library pick always does.</summary>
public sealed record ImageSelection(int Start, int Length, bool FromUpload);

/// <summary>
/// The alt text of the editor's images (issue #176): the placeholder an image without one is inserted
/// with, and how stored alt text is written into Markdown so that it renders as the same text.
/// </summary>
public static partial class ImageAltText
{
    /// <summary>Inserted, and selected, when an image has no alt text yet. It has no punctuation, so it needs no escaping.</summary>
    public const string Placeholder = "describe this image";

    public static ImageInsertion Insertion(string url, string? storedAlt)
    {
        if (string.IsNullOrWhiteSpace(storedAlt))
        {
            return new ImageInsertion($"![{Placeholder}]({url})", "![".Length, Placeholder.Length);
        }

        var markdown = $"![{Escape(storedAlt)}]({url})";
        return new ImageInsertion(markdown, markdown.Length, 0);
    }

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
