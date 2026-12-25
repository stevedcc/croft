using SkiaSharp;

namespace Croft.Api.Services;

/// <summary>What an image's header says: the upright size, the source format, and whether variants are made for it at all.</summary>
internal sealed record ImageHeader(int Width, int Height, SKEncodedImageFormat Format, bool Eligible);

/// <summary>The decoding, resizing and encoding of image variants (brief 22a): Skia's synchronous work, with no database and no storage.</summary>
internal static class ImageVariants
{
    private static readonly int[] Widths = [320, 640, 960, 1280, 1600, 2048];

    /// <summary>A source above this many pixels is not decoded: at 4 bytes a pixel it is 61 MiB, and an upright copy is as much again.</summary>
    private const long MaxSourcePixels = 16_000_000;

    private const int MaxSourceSide = 16_383;

    /// <summary>A variant above this many pixels (a very tall image) is not made.</summary>
    private const long MaxTargetPixels = 8_000_000;

    /// <summary>The lossless WebP encoder needs about 32 bytes a pixel, so above this only the lossy pass runs.</summary>
    private const long MaxLosslessPixels = 4_000_000;

    private const int LossyQuality = 82;
    private const int PngLossyQuality = 90;

    /// <summary>For lossless WebP the quality number is the effort, not the fidelity.</summary>
    private const int LosslessEffort = 75;

    /// <summary>Null when Skia cannot read the header.</summary>
    public static ImageHeader? ReadHeader(SKData data)
    {
        using var codec = SKCodec.Create(data);
        if (codec is null)
            return null;

        var (width, height) = UprightSize(codec);
        if (width <= 0 || height <= 0)
            return null;

        var eligible = codec.EncodedFormat != SKEncodedImageFormat.Gif
            && codec.FrameCount <= 1
            && (long)width * height <= MaxSourcePixels
            && width <= MaxSourceSide && height <= MaxSourceSide;
        return new ImageHeader(width, height, codec.EncodedFormat, eligible);
    }

    /// <summary>
    /// The image decoded upright into sRGB, or null when Skia cannot decode it. Only one full-size copy is alive when this
    /// returns. Call it only for an <see cref="ImageHeader.Eligible"/> image: the size is checked there, before any decoding.
    /// </summary>
    public static SKImage? Decode(SKData data)
    {
        using var codec = SKCodec.Create(data);
        if (codec is null)
            return null;

        var alpha = codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        // A destination colour space makes Skia convert the source's profile (Display P3 and the like) into sRGB.
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, alpha, SKColorSpace.CreateSrgb());
        var bitmap = new SKBitmap(info);
        try
        {
            if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
                return null;

            // WORKAROUND(W-108, SkiaSharp): decoding ignores the EXIF orientation (SKCodec.EncodedOrigin), so the picture is turned here
            if (codec.EncodedOrigin != SKEncodedOrigin.TopLeft)
            {
                var upright = Turn(bitmap, codec.EncodedOrigin);
                bitmap.Dispose();
                bitmap = upright;
            }
            // END WORKAROUND(W-108)

            bitmap.SetImmutable();
            // The image shares the bitmap's pixels (an immutable bitmap is not copied) and holds its own reference to them.
            return SKImage.FromBitmap(bitmap);
        }
        finally
        {
            bitmap.Dispose();
        }
    }

    /// <summary>The variant sizes of an upright image: the widths strictly below its own, without the very tall ones.</summary>
    public static IReadOnlyList<SKSizeI> Targets(int width, int height) =>
    [
        .. Widths
            .Where(target => target < width)
            .Select(target => new SKSizeI(target, Math.Max(1, (int)Math.Round((double)target * height / width, MidpointRounding.AwayFromZero))))
            .Where(size => (long)size.Width * size.Height <= MaxTargetPixels),
    ];

    /// <summary>Downscales with mipmapped linear sampling: a cubic filter reads only a few pixels around each point, so at large
    /// ratios it drops thin lines and fine text.</summary>
    public static SKBitmap Resize(SKImage source, SKSizeI size)
    {
        var bitmap = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, source.AlphaType, SKColorSpace.CreateSrgb()));
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
        canvas.DrawImage(source, SKRect.Create(0, 0, size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        return bitmap;
    }

    public static byte[] EncodeLossy(SKBitmap bitmap, int quality) => Encode(bitmap, SKWebpEncoderCompression.Lossy, quality);

    public static byte[] EncodeLossless(SKBitmap bitmap) => Encode(bitmap, SKWebpEncoderCompression.Lossless, LosslessEffort);

    /// <summary>A JPEG or WebP source gives lossy; a PNG source (diagrams, screenshots) gives the smaller of lossless and lossy.</summary>
    public static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat source)
    {
        if (source != SKEncodedImageFormat.Png)
            return EncodeLossy(bitmap, LossyQuality);

        var lossy = EncodeLossy(bitmap, PngLossyQuality);
        if ((long)bitmap.Width * bitmap.Height > MaxLosslessPixels)
            return lossy;

        var lossless = EncodeLossless(bitmap);
        return lossless.Length <= lossy.Length ? lossless : lossy;
    }

    private static byte[] Encode(SKBitmap bitmap, SKWebpEncoderCompression compression, int quality)
    {
        using var pixels = bitmap.PeekPixels();
        // WORKAROUND(W-109, SkiaSharp): the WebP encoder writes an ICC profile (about 600 bytes) even for sRGB, so the pixels are untagged
        // The pixels are sRGB already, which is what a WebP without a profile means.
        using var untagged = pixels.WithColorSpace(null!);
        // END WORKAROUND(W-109)
        using var encoded = untagged.Encode(new SKWebpEncoderOptions(compression, quality))
            ?? throw new InvalidOperationException("The WebP encoder failed.");
        return encoded.ToArray();
    }

    private static (int Width, int Height) UprightSize(SKCodec codec) =>
        codec.EncodedOrigin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom
            ? (codec.Info.Height, codec.Info.Width)
            : (codec.Info.Width, codec.Info.Height);

    // WORKAROUND(W-108, SkiaSharp): the matrix that SKEncodedOrigin stands for, which SkiaSharp does not expose
    private static SKBitmap Turn(SKBitmap raw, SKEncodedOrigin origin)
    {
        var swaps = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var (width, height) = swaps ? (raw.Height, raw.Width) : (raw.Width, raw.Height);
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, width, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, width, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, height, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, width, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, width, -1, 0, height, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, height, 0, 0, 1),
            _ => SKMatrix.Identity,
        };

        var upright = new SKBitmap(new SKImageInfo(width, height, raw.ColorType, raw.AlphaType, raw.ColorSpace));
        using var canvas = new SKCanvas(upright);
        using var paint = new SKPaint { BlendMode = SKBlendMode.Src };
        canvas.SetMatrix(matrix);
        canvas.DrawBitmap(raw, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), paint);
        return upright;
    }
    // END WORKAROUND(W-108)
}
