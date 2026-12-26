using Croft.Shared.Contracts;

namespace Croft.Web.Services;

public sealed record Heading(int Level, string Text, string Id);

public sealed record RenderedMarkdown(string Html, IReadOnlyList<Heading> Headings);

/// <summary>What a render adds beyond the public pages' output.</summary>
public sealed record MarkdownRenderOptions
{
    /// <summary>
    /// Adds <c>data-source-line="n"</c> (the block's 1-based line in the Markdown source) to every
    /// top-level block, so the editor's Preview can follow the Markdown box's scroll position. Only
    /// the editor's Preview sets this; the public pages never do, and their HTML is unchanged.
    /// </summary>
    public bool SourceLines { get; init; }

    /// <summary>The sizes of the post's own images; the renderer adds the responsive attributes to those.</summary>
    public IReadOnlyList<PostImageDto>? Images { get; init; }

    /// <summary>Whether a banner is shown above the body: then every body image loads lazily.</summary>
    public bool HasBanner { get; init; }

    /// <summary>What a page that shows <paramref name="post"/>, hero and body, renders its Markdown with.</summary>
    public static MarkdownRenderOptions For(PostDto post) => new() { Images = post.Images, HasBanner = post.BannerImage is not null };
}

public interface IMarkdownRenderer
{
    RenderedMarkdown Render(string markdown);

    RenderedMarkdown Render(string markdown, MarkdownRenderOptions options);
}
