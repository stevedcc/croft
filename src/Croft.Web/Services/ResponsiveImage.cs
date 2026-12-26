using System.Globalization;
using Croft.Shared.Contracts;

namespace Croft.Web.Services;

/// <summary>Where an image is shown, which decides how wide the browser should expect it to be.</summary>
public enum ImageSurface { FeaturedCard, ListCard, PostHero, RelatedThumbnail, Body }

/// <summary>The attributes an image of the site gets beside <c>src</c> and <c>alt</c>; null ones are left off.</summary>
public sealed record ImageAttributes(
    string? SrcSet, string? Sizes, int? Width, int? Height, string? Loading, string? FetchPriority);

/// <summary>The only place that builds <c>srcset</c> and <c>sizes</c> (brief 22a).</summary>
public static class ResponsiveImage
{
    /// <summary>The widest original offered as a candidate of its own.</summary>
    private const int MaxOriginalWidth = 2048;

    public static ImageAttributes For(string url, ImageSizesDto? sizes, ImageSurface surface)
    {
        var priority = surface is ImageSurface.FeaturedCard or ImageSurface.PostHero ? "high" : null;
        if (sizes is null)
        {
            return new(null, null, null, null, null, priority);
        }

        // Lazy only when the size is known: without it the image would move the page when it arrives.
        var loading = surface is ImageSurface.RelatedThumbnail ? "lazy" : null;
        if (sizes.VariantWidths.Count == 0)
        {
            return new(null, null, sizes.Width, sizes.Height, loading, priority);
        }

        IEnumerable<string> candidates = sizes.VariantWidths.Select(w => string.Create(CultureInfo.InvariantCulture, $"{url}/{w}.webp {w}w"));
        if (sizes.Width <= MaxOriginalWidth)
        {
            candidates = candidates.Append(string.Create(CultureInfo.InvariantCulture, $"{url} {sizes.Width}w"));
        }

        return new(string.Join(", ", candidates), SizesFor(surface, sizes), sizes.Width, sizes.Height, loading, priority);
    }

    // The caps of the content and reading columns in px. They are in rem, and the root font grows from 16 px at 1440 px wide to
    // 19 px at 2560 px (app.css), which sizes cannot follow: rem there is always the browser's own 16 px.
    private const string ContentCap = "clamp(1280px, 1280px + (100vw - 1440px) * 3 / 14, 1520px)";
    private const string ReadingCap = "clamp(800px, 800px + (100vw - 1440px) * 3 / 20, 968px)";

    /// <summary>The CSS widths per surface, from the layout's CSS. A banner is cropped to its box, so it needs the box's height
    /// times its own ratio when that is more than the box's width.</summary>
    private static string SizesFor(ImageSurface surface, ImageSizesDto sizes)
    {
        var r = (sizes.Width / (double)sizes.Height).ToString("0.0000", CultureInfo.InvariantCulture);
        var w = sizes.Width.ToString(CultureInfo.InvariantCulture);
        return surface switch
        {
            ImageSurface.FeaturedCard => $"(max-width: 959.98px) max(100vw - 32px, min(75vw - 24px, 420px) * {r}), max(min(100vw - 56px, {ContentCap}), 420px * {r})",
            ImageSurface.ListCard => $"(max-width: 959.98px) max(34vw, 232px * {r}), max(min(34vw, 436px), 190px * {r})",
            ImageSurface.PostHero => $"(max-width: 959.98px) max(100vw - 32px, 300px * {r}), max(min(100vw - 56px, {ContentCap}), 400px * {r})",
            ImageSurface.RelatedThumbnail => $"(max-width: 959.98px) max(100vw - 32px, (56.25vw - 18px) * {r}), max(270px, 152px * {r})",
            ImageSurface.Body => $"(max-width: 959.98px) min(100vw - 32px, {w}px), min(100vw - 56px, {ReadingCap}, {w}px)",
            _ => throw new ArgumentOutOfRangeException(nameof(surface)),
        };
    }
}
