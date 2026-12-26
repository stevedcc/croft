using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace Croft.Api.Tests.Fixtures;

/// <summary>Images made in the test (brief 22a). Skia cannot write GIF, animated WebP or EXIF, so those bytes are assembled here.</summary>
internal static class VariantImages
{
    /// <summary>Seeded noise over gradients: photo-like, so that encoders cannot collapse it.</summary>
    public static SKBitmap Photo(int width, int height, int seed = 7)
    {
        var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque, SKColorSpace.CreateSrgb()));
        var random = new Random(seed);
        var pixels = bitmap.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var noise = random.Next(-20, 21);
                var i = (y * width + x) * 4;
                pixels[i] = Clamp(x * 255 / width + noise);
                pixels[i + 1] = Clamp(y * 255 / height + noise);
                pixels[i + 2] = Clamp(128 + noise);
                pixels[i + 3] = 255;
            }
        }

        return bitmap;

        static byte Clamp(int value) => (byte)Math.Clamp(value, 0, 255);
    }

    /// <summary>A flat diagram: blocks and thin lines in a few colours.</summary>
    public static SKBitmap Diagram(int width, int height)
    {
        var bitmap = New(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var fill = new SKPaint { Color = new SKColor(40, 90, 160) };
        using var line = new SKPaint { Color = SKColors.Black, StrokeWidth = 3, Style = SKPaintStyle.Stroke };
        for (var y = 40; y + 80 < height; y += 160)
        {
            canvas.DrawRect(SKRect.Create(40, y, width / 3f, 80), fill);
            canvas.DrawLine(40 + width / 3f, y + 40, width - 40, y + 40, line);
        }

        return bitmap;
    }

    /// <summary>A grid of 16 px squares in two flat colours, like the cells of a chart: lossless wins at every width of a 1280 px source.</summary>
    public static SKBitmap Grid(int width, int height)
    {
        var bitmap = New(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        using var blue = new SKPaint { Color = new SKColor(40, 90, 160) };
        for (var y = 0; y < height; y += 16)
        {
            for (var x = (y / 16 % 2) * 16; x < width; x += 32)
                canvas.DrawRect(SKRect.Create(x, y, 16, 16), blue);
        }

        return bitmap;
    }

    /// <summary>A two-pixel checkerboard: tiny as a PNG, but large once downscaled a little and re-encoded.</summary>
    public static SKBitmap Checkerboard(int width, int height)
    {
        var bitmap = New(width, height);
        var pixels = bitmap.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var value = ((x / 2) + (y / 2)) % 2 == 0 ? (byte)0 : (byte)255;
                var i = (y * width + x) * 4;
                pixels[i] = pixels[i + 1] = pixels[i + 2] = value;
                pixels[i + 3] = 255;
            }
        }

        return bitmap;
    }

    public static SKBitmap New(int width, int height) =>
        new(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));

    public static byte[] Png(SKBitmap bitmap) => Encode(bitmap, SKEncodedImageFormat.Png);

    public static byte[] Jpeg(SKBitmap bitmap) => Encode(bitmap, SKEncodedImageFormat.Jpeg);

    public static byte[] WebpLossless(SKBitmap bitmap)
    {
        using var data = bitmap.PeekPixels().Encode(new SKWebpEncoderOptions(SKWebpEncoderCompression.Lossless, 75))!;
        return data.ToArray();
    }

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using var data = bitmap.Encode(format, 95)!;
        return data.ToArray();
    }

    /// <summary>A JPEG with an APP1 segment saying <paramref name="orientation"/> after its SOI.</summary>
    public static byte[] JpegWithOrientation(SKBitmap bitmap, ushort orientation)
    {
        var jpeg = Jpeg(bitmap);
        var tiff = new byte[26];
        "MM"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(10), 0x0112);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(12), 3);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(18), orientation);
        var app1 = new byte[4 + 6 + tiff.Length];
        app1[0] = 0xFF;
        app1[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(app1.AsSpan(2), (ushort)(app1.Length - 2));
        "Exif\0\0"u8.CopyTo(app1.AsSpan(4));
        tiff.CopyTo(app1.AsSpan(10));
        return [.. jpeg[..2], .. app1, .. jpeg[2..]];
    }

    /// <summary>A GIF of one black colour; <paramref name="frames"/> above 1 repeats the frame, which makes it animated.</summary>
    public static byte[] Gif(int width, int height, int frames)
    {
        List<byte> gif = [.. "GIF89a"u8, .. U16(width), .. U16(height), 0x80, 0, 0, 0, 0, 0, 255, 255, 255];
        // Uncompressed LZW: a clear code before every pixel keeps every code three bits wide.
        List<byte> data = [];
        int buffer = 0, bits = 0;
        void Code(int code)
        {
            buffer |= code << bits;
            bits += 3;
            while (bits >= 8)
            {
                data.Add((byte)buffer);
                buffer >>= 8;
                bits -= 8;
            }
        }

        for (var i = 0; i < width * height; i++)
        {
            Code(4);
            Code(0);
        }

        Code(5);
        if (bits > 0)
            data.Add((byte)buffer);

        for (var frame = 0; frame < frames; frame++)
        {
            gif.AddRange([0x2C, 0, 0, 0, 0, .. U16(width), .. U16(height), 0, 2]);
            foreach (var chunk in data.Chunk(255))
                gif.AddRange([(byte)chunk.Length, .. chunk]);
            gif.Add(0);
        }

        gif.Add(0x3B);
        return [.. gif];

        static byte[] U16(int value) => [(byte)value, (byte)(value >> 8)];
    }

    /// <summary>A two-frame animated WebP: a VP8X header, an ANIM chunk and two ANMF frames around a still image's bitstream.</summary>
    public static byte[] AnimatedWebp(int width, int height)
    {
        using var frame = Diagram(width, height);
        var still = WebpLossless(frame);
        var at = IndexOf(still, "VP8L"u8);
        var bitstream = still[at..];
        byte[] vp8x = [0x02, 0, 0, 0, .. U24(width - 1), .. U24(height - 1)];
        byte[] anim = [0, 0, 0, 0, 0, 0];
        byte[] anmf = [.. U24(0), .. U24(0), .. U24(width - 1), .. U24(height - 1), .. U24(100), 0, .. bitstream];
        byte[] body = [.. "WEBP"u8, .. Chunk("VP8X", vp8x), .. Chunk("ANIM", anim), .. Chunk("ANMF", anmf), .. Chunk("ANMF", anmf)];
        return [.. "RIFF"u8, .. U32(body.Length), .. body];

        static byte[] U24(int value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16)];
        static byte[] U32(int value) => [(byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24)];
        static byte[] Chunk(string name, byte[] payload) =>
            [.. Encoding.ASCII.GetBytes(name), .. U32(payload.Length), .. payload, .. (payload.Length % 2 == 1 ? new byte[1] : [])];
    }

    public static int IndexOf(byte[] bytes, ReadOnlySpan<byte> marker) => bytes.AsSpan().IndexOf(marker);
}
