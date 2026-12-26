using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Headers;
using AwesomeAssertions;
using Croft.Api.Data;
using Croft.Api.Models;
using Croft.Api.Services;
using Croft.Api.Tests.Fixtures;
using Croft.Shared.Contracts;
using Croft.Shared.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using SkiaSharp;

namespace Croft.Api.Tests;

/// <summary>
/// Brief 22a item 1: the variants of an uploaded image, made by <see cref="MediaVariantService"/> and served at
/// <c>/api/media/{id}/{width}.webp</c>. Each test has a database and a storage folder of its own, because the service
/// takes every unprocessed row it finds.
/// </summary>
public class MediaVariantTests(PostgresDatabaseFixture fixture) : IClassFixture<PostgresDatabaseFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 10, 24, 8, 0, 0, TimeSpan.Zero);
    private static readonly int[] AllWidths = [320, 640, 960, 1280, 1600, 2048];

    private ScratchDatabase _database = null!;
    private readonly List<string> _storageFolders = [];

    public async ValueTask InitializeAsync() => _database = await ScratchDatabase.CreateAsync(fixture.ConnectionString);

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        await _database.DisposeAsync();
        foreach (var folder in _storageFolders)
            Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task APhotoLikePng_GetsTheSixWidths_EachSmallerThanTheOriginal()
    {
        await using var world = CreateWorld();
        using var photo = VariantImages.Photo(2400, 1030);
        var original = VariantImages.Png(photo);
        var id = await world.SeedAsync(original, ".png");

        await world.ProcessAsync();

        var asset = await world.AssetAsync(id);
        (asset.Width, asset.Height).Should().Be((2400, 1030));
        asset.VariantsProcessedAt.Should().Be(Now.UtcDateTime);
        asset.Variants.Select(v => v.Width).Order().Should().Equal(AllWidths);
        foreach (var variant in asset.Variants)
        {
            var expectedHeight = (int)Math.Round(variant.Width * 1030d / 2400, MidpointRounding.AwayFromZero);
            variant.Height.Should().Be(expectedHeight);
            var bytes = world.Read(variant.FilePath);
            variant.FilePath.Should().StartWith($"variants/{id:N}/");
            using var codec = SKCodec.Create(new MemoryStream(bytes));
            codec.EncodedFormat.Should().Be(SKEncodedImageFormat.Webp);
            (codec.Info.Width, codec.Info.Height).Should().Be((variant.Width, expectedHeight));
            VariantImages.IndexOf(bytes, "ICCP"u8).Should().BeNegative("an sRGB variant carries no profile: it is the default and costs bytes");
            bytes.Length.Should().BeLessThan(original.Length);
        }
    }

    [Theory]
    [InlineData(700, new[] { 320, 640 })]
    [InlineData(300, new int[0])]
    public async Task ASmallImage_GetsOnlyTheWidthsBelowItsOwn_AndIsProcessed(int width, int[] expected)
    {
        await using var world = CreateWorld();
        using var photo = VariantImages.Photo(width, 200);
        var id = await world.SeedAsync(VariantImages.Png(photo), ".png");

        await world.ProcessAsync();

        var asset = await world.AssetAsync(id);
        (asset.Width, asset.Height).Should().Be((width, 200));
        asset.VariantsProcessedAt.Should().NotBeNull();
        asset.Variants.Select(v => v.Width).Order().Should().Equal(expected);
    }

    [Fact]
    public async Task AVariantThatIsNotSmallerThanTheOriginal_IsNotStored()
    {
        await using var world = CreateWorld();
        using var board = VariantImages.Checkerboard(2400, 100);
        var original = VariantImages.Png(board);
        var id = await world.SeedAsync(original, ".png");
        using var data = SKData.CreateCopy(original);
        using var source = ImageVariants.Decode(data)!;
        var smaller = ImageVariants.Targets(2400, 100)
            .Where(size =>
            {
                using var bitmap = ImageVariants.Resize(source, size);
                return ImageVariants.Encode(bitmap, SKEncodedImageFormat.Png).Length < original.Length;
            })
            .Select(size => size.Width)
            .ToList();
        smaller.Count.Should().BeInRange(1, 5, "the fixture must have both kept and rejected widths");

        await world.ProcessAsync();

        (await world.AssetAsync(id)).Variants.Select(v => v.Width).Order().Should().Equal(smaller);
    }

    [Theory]
    [InlineData("diagram", "VP8L")]
    [InlineData("noise", "VP8 ")]
    public async Task APngSource_StoresTheSmallerOfTheLosslessAndTheLossy90Encoding(string content, string chunk)
    {
        await using var world = CreateWorld();
        using var picture = content == "diagram" ? VariantImages.Grid(1280, 800) : VariantImages.Photo(1200, 800);
        var original = VariantImages.Png(picture);
        var id = await world.SeedAsync(original, ".png");

        await world.ProcessAsync();

        using var data = SKData.CreateCopy(original);
        using var source = ImageVariants.Decode(data)!;
        var variants = (await world.AssetAsync(id)).Variants;
        variants.Should().NotBeEmpty();
        foreach (var variant in variants)
        {
            using var bitmap = ImageVariants.Resize(source, new SKSizeI(variant.Width, variant.Height));
            var lossless = ImageVariants.EncodeLossless(bitmap);
            var lossy = ImageVariants.EncodeLossy(bitmap, 90);
            var bytes = world.Read(variant.FilePath);
            bytes.Should().Equal(lossless.Length <= lossy.Length ? lossless : lossy);
            VariantImages.IndexOf(bytes, System.Text.Encoding.ASCII.GetBytes(chunk)).Should().BeGreaterThan(0, $"{variant.Width} should be {chunk}");
        }
    }

    [Fact]
    public async Task AJpegSource_StoresTheQuality82Encoding()
    {
        await using var world = CreateWorld();
        using var photo = VariantImages.Photo(1200, 800);
        var original = VariantImages.Jpeg(photo);
        var id = await world.SeedAsync(original, ".jpg");

        await world.ProcessAsync();

        using var data = SKData.CreateCopy(original);
        using var source = ImageVariants.Decode(data)!;
        var variants = (await world.AssetAsync(id)).Variants;
        variants.Should().NotBeEmpty();
        foreach (var variant in variants)
        {
            using var bitmap = ImageVariants.Resize(source, new SKSizeI(variant.Width, variant.Height));
            world.Read(variant.FilePath).Should().Equal(ImageVariants.EncodeLossy(bitmap, 82));
        }
    }

    [Fact]
    public async Task ADisplayP3Source_IsConvertedToSrgb()
    {
        await using var world = CreateWorld();
        var p3 = SKColorSpace.CreateRgb(SKColorSpaceTransferFn.Srgb, SKColorSpaceXyz.DisplayP3);
        using var patch = new SKBitmap(new SKImageInfo(700, 100, SKColorType.Rgba8888, SKAlphaType.Opaque, p3));
        var pixels = patch.GetPixelSpan();
        for (var i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = 180;
            pixels[i + 1] = 120;
            pixels[i + 2] = 90;
            pixels[i + 3] = 255;
        }

        var original = VariantImages.Png(patch);
        VariantImages.IndexOf(original, "iCCP"u8).Should().BeGreaterThan(0, "the fixture must carry its wide-gamut profile");
        var id = await world.SeedAsync(original, ".png");

        await world.ProcessAsync();

        // Display P3 (180, 120, 90) in sRGB, by the published linear P3 to sRGB matrix.
        static double Linear(int v) => v / 255d <= 0.04045 ? v / 255d / 12.92 : Math.Pow((v / 255d + 0.055) / 1.055, 2.4);
        static double Encoded(double v) => 255 * (v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055);
        var (r, g, b) = (Linear(180), Linear(120), Linear(90));
        var expected = new[]
        {
            Encoded(1.2249401 * r - 0.2249402 * g),
            Encoded(-0.0420569 * r + 1.0420571 * g),
            Encoded(-0.0196376 * r - 0.0786361 * g + 1.0982735 * b),
        };
        var variant = (await world.AssetAsync(id)).Variants.Single(v => v.Width == 320);
        using var decoded = SKBitmap.Decode(world.Read(variant.FilePath));
        var colour = decoded.GetPixel(100, 20);
        ((double)colour.Red).Should().BeApproximately(expected[0], 3);
        ((double)colour.Green).Should().BeApproximately(expected[1], 3);
        ((double)colour.Blue).Should().BeApproximately(expected[2], 3);
    }

    [Theory]
    [InlineData(4000, 4000, true)]
    [InlineData(4001, 4000, false)]
    public async Task AtMostSixteenMillionPixels_AreProcessed(int width, int height, bool processed)
    {
        await using var world = CreateWorld();
        using var picture = VariantImages.Diagram(width, height);
        var id = await world.SeedAsync(VariantImages.Png(picture), ".png");

        await world.ProcessAsync();

        var asset = await world.AssetAsync(id);
        (asset.Width, asset.Height).Should().Be((width, height));
        asset.VariantsProcessedAt.Should().NotBeNull();
        if (processed)
            asset.Variants.Select(v => v.Width).Order().Should().Equal(AllWidths);
        else
            asset.Variants.Should().BeEmpty();
    }

    [Fact]
    public async Task ATallScreenshot_IsLossyOverFourMillionPixels_AndNeverOverEightMillion()
    {
        await using var world = CreateWorld();
        using var picture = VariantImages.Diagram(2400, 6600);
        var id = await world.SeedAsync(VariantImages.Png(picture), ".png");

        await world.ProcessAsync();

        var variants = (await world.AssetAsync(id)).Variants;
        variants.Select(v => v.Width).Order().Should().Equal([320, 640, 960, 1280, 1600], "2048 x 5632 is over 8,000,000 pixels");
        var lossless = variants.ToDictionary(v => v.Width, v => VariantImages.IndexOf(world.Read(v.FilePath), "VP8L"u8) > 0);
        variants.Where(v => (long)v.Width * v.Height > 4_000_000).Select(v => lossless[v.Width]).Should().Equal(false, false);
        variants.Where(v => (long)v.Width * v.Height <= 4_000_000).Select(v => lossless[v.Width]).Should().Contain(true, "lossless wins on a flat diagram where it is tried");
    }

    [Fact]
    public async Task AnExifRotatedJpeg_IsRecordedAndScaledUpright()
    {
        await using var world = CreateWorld();
        using var picture = VariantImages.New(800, 600);
        using (var canvas = new SKCanvas(picture))
        {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(SKRect.Create(0, 0, 200, 200), red);
        }

        var id = await world.SeedAsync(VariantImages.JpegWithOrientation(picture, 6), ".jpg");

        await world.ProcessAsync();

        var asset = await world.AssetAsync(id);
        (asset.Width, asset.Height).Should().Be((600, 800));
        var variant = asset.Variants.Single(v => v.Width == 320);
        variant.Height.Should().Be(427);
        using var decoded = SKBitmap.Decode(world.Read(variant.FilePath));
        // Orientation 6 turns the stored top-left corner into the upright top-right corner.
        decoded.GetPixel(300, 20).Red.Should().BeGreaterThan(200);
        decoded.GetPixel(300, 20).Blue.Should().BeLessThan(60);
        decoded.GetPixel(20, 20).Blue.Should().BeGreaterThan(200);
    }

    [Fact]
    public async Task ATransparentPng_KeepsItsAlpha()
    {
        await using var world = CreateWorld();
        using var picture = VariantImages.New(1000, 600);
        using (var canvas = new SKCanvas(picture))
        {
            canvas.Clear(SKColors.Transparent);
            using var half = new SKPaint { Color = new SKColor(200, 30, 30, 128), BlendMode = SKBlendMode.Src };
            canvas.DrawRect(SKRect.Create(500, 0, 500, 600), half);
        }

        var id = await world.SeedAsync(VariantImages.Png(picture), ".png");

        await world.ProcessAsync();

        var variant = (await world.AssetAsync(id)).Variants.Single(v => v.Width == 640);
        using var decoded = SKBitmap.Decode(world.Read(variant.FilePath));
        decoded.GetPixel(100, 100).Alpha.Should().Be(0);
        ((int)decoded.GetPixel(500, 100).Alpha).Should().BeInRange(124, 132);
    }

    public static TheoryData<string> NoVariantCases => ["static gif", "animated gif", "animated webp", "5000x4000", "corrupt"];

    [Theory]
    [MemberData(nameof(NoVariantCases))]
    public async Task AnImageWithoutVariants_IsProcessedAtOnce_AndTheQueueGoesOn(string kind)
    {
        await using var world = CreateWorld();
        var (bytes, extension, size) = kind switch
        {
            "static gif" => (VariantImages.Gif(700, 700, 1), ".gif", (700, 700)),
            "animated gif" => (VariantImages.Gif(700, 700, 2), ".gif", (700, 700)),
            "animated webp" => (VariantImages.AnimatedWebp(700, 500), ".webp", (700, 500)),
            "5000x4000" => (Png(VariantImages.Diagram(5000, 4000)), ".png", (5000, 4000)),
            _ => (CorruptPng(), ".png", (0, 0)),
        };
        var id = await world.SeedAsync(bytes, extension, uploadedAt: Now.AddMinutes(-2).UtcDateTime);
        using var next = VariantImages.Photo(700, 200);
        var nextId = await world.SeedAsync(VariantImages.Png(next), ".png", uploadedAt: Now.AddMinutes(-1).UtcDateTime);

        await world.ProcessAsync();

        var asset = await world.AssetAsync(id);
        asset.VariantsProcessedAt.Should().NotBeNull();
        asset.VariantAttempts.Should().Be(1);
        asset.Variants.Should().BeEmpty();
        if (size == (0, 0))
            (asset.Width, asset.Height).Should().Be((null, null));
        else
            (asset.Width, asset.Height).Should().Be(size);
        (await world.AssetAsync(nextId)).Variants.Should().HaveCount(2);

        static byte[] CorruptPng() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8];

        static byte[] Png(SKBitmap bitmap)
        {
            using (bitmap)
                return VariantImages.Png(bitmap);
        }
    }

    [Fact]
    public async Task AMissingFile_IsProcessedOnTheFirstAttempt()
    {
        await using var world = CreateWorld();
        var id = await world.SeedRowAsync("global/gone.png");

        await world.ProcessAsync();

        var asset = await world.AssetAsync(id);
        asset.VariantsProcessedAt.Should().NotBeNull();
        asset.VariantAttempts.Should().Be(1);
        asset.Width.Should().BeNull();
    }

    [Fact]
    public async Task AnIOExceptionWhileReading_LeavesTheAssetForALaterAttempt()
    {
        var failures = 1;
        await using var world = CreateWorld(storage => storage.OnOpenRead = _ =>
        {
            if (failures-- > 0)
                throw new IOException("simulated read failure");
        });
        using var photo = VariantImages.Photo(700, 200);
        var id = await world.SeedAsync(VariantImages.Png(photo), ".png");

        await world.ProcessAsync();
        var first = await world.AssetAsync(id);
        first.VariantsProcessedAt.Should().BeNull();
        first.VariantAttempts.Should().Be(1);

        await world.ProcessAsync();
        (await world.AssetAsync(id)).VariantAttempts.Should().Be(1, "the claim is still fresh");

        world.Time.Advance(TimeSpan.FromMinutes(11));
        await world.ProcessAsync();
        var second = await world.AssetAsync(id);
        second.VariantsProcessedAt.Should().NotBeNull();
        second.VariantAttempts.Should().Be(2);
        second.Variants.Should().HaveCount(2);
    }

    [Fact]
    public async Task AnAssetWithThreeAttempts_IsNotClaimedAgain_AndAnAbandonedClaimIsTakenAfterTenMinutes()
    {
        await using var world = CreateWorld();
        using var photo = VariantImages.Photo(700, 200);
        var bytes = VariantImages.Png(photo);
        var spent = await world.SeedAsync(bytes, ".png", change: asset => asset.VariantAttempts = 3);
        var claimed = await world.SeedAsync(bytes, ".png", change: asset =>
        {
            asset.VariantAttempts = 1;
            asset.VariantsClaimedAt = Now.AddMinutes(-9).UtcDateTime;
        });

        await world.ProcessAsync();
        (await world.AssetAsync(claimed)).VariantsProcessedAt.Should().BeNull("the claim is nine minutes old");

        world.Time.Advance(TimeSpan.FromMinutes(2));
        await world.ProcessAsync();

        (await world.AssetAsync(claimed)).VariantsProcessedAt.Should().NotBeNull();
        var untouched = await world.AssetAsync(spent);
        untouched.VariantsProcessedAt.Should().BeNull();
        untouched.VariantAttempts.Should().Be(3);
    }

    [Fact]
    public async Task TwoServicesRunningAtOnce_ProcessEachAssetOnce()
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var folder = NewStorageFolder();
        await using var first = CreateWorld(storage => storage.BeforeSave = async _ =>
        {
            held.TrySetResult();
            await release.Task;
        }, folder);
        await using var second = CreateWorld(folder: folder);
        using var photo = VariantImages.Photo(700, 200);
        var bytes = VariantImages.Png(photo);
        var ids = new List<Guid>();
        for (var i = 0; i < 4; i++)
            ids.Add(await first.SeedAsync(bytes, ".png", uploadedAt: Now.AddMinutes(i - 10).UtcDateTime));

        var holding = first.ProcessAsync();
        await held.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await second.ProcessAsync();

        var others = ids.Skip(1).ToList();
        foreach (var id in others)
            (await second.AssetAsync(id)).VariantsProcessedAt.Should().NotBeNull("the second instance takes what the first has not claimed");
        (await second.AssetAsync(ids[0])).VariantsProcessedAt.Should().BeNull("the first holds it");

        release.SetResult();
        await holding;

        foreach (var id in ids)
        {
            var asset = await first.AssetAsync(id);
            asset.VariantAttempts.Should().Be(1);
            asset.Variants.Should().HaveCount(2);
        }

        first.VariantFiles().Should().HaveCount(8, "no asset was written twice");
    }

    [Fact]
    public async Task ADraftsVariant_IsAsGuardedAsItsOriginal_AndPublicAfterPublishing()
    {
        await using var world = CreateWorld();
        var admin = world.Factory.CreateClient().WithRole("Admin");
        var post = await CreatePostAsync(admin, "Variant access");
        using var photo = VariantImages.Photo(700, 200);
        var asset = await UploadAsync(admin, VariantImages.Png(photo), post.Id);
        await world.ProcessAsync();
        var url = $"/api/media/{asset.Id}/640.webp";
        var anonymous = world.Factory.CreateClient().AsAnonymous();

        (await anonymous.GetAsync(asset.Url)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await anonymous.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await world.Factory.CreateClient().GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Forbidden, "signed in without a role");
        var editor = await world.Factory.CreateClient().WithRole("Editor").GetAsync(url);
        editor.StatusCode.Should().Be(HttpStatusCode.OK);
        editor.Headers.CacheControl!.NoStore.Should().BeTrue();

        (await admin.PostAsJsonAsync($"/api/posts/{post.Id}/publish", new PublishRequest())).EnsureSuccessStatusCode();

        var published = await anonymous.GetAsync(url);
        published.StatusCode.Should().Be(HttpStatusCode.OK);
        published.Headers.CacheControl!.ToString().Should().Be("public, max-age=86400");
        published.Headers.GetValues("X-Content-Type-Options").Should().Equal("nosniff");
        published.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
        var asStored = (await world.AssetAsync(asset.Id)).Variants.Single(v => v.Width == 640);
        (await published.Content.ReadAsByteArrayAsync()).Should().Equal(world.Read(asStored.FilePath));
    }

    [Fact]
    public async Task AnUnknownWidth_IsNotFound_NeverTheOriginal()
    {
        await using var world = CreateWorld();
        var admin = world.Factory.CreateClient().WithRole("Admin");
        using var photo = VariantImages.Photo(700, 200);
        var asset = await UploadAsync(admin, VariantImages.Png(photo));
        await world.ProcessAsync();
        var anonymous = world.Factory.CreateClient().AsAnonymous();

        (await anonymous.GetAsync($"/api/media/{asset.Id}/640.webp")).StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var width in new[] { 100, 700, 960 })
            (await anonymous.GetAsync($"/api/media/{asset.Id}/{width}.webp")).StatusCode.Should().Be(HttpStatusCode.NotFound, $"no {width} variant exists");
        (await anonymous.GetAsync($"/api/media/{Guid.NewGuid()}/640.webp")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(640, HttpStatusCode.OK)]
    [InlineData(960, HttpStatusCode.NotFound)]
    public async Task AVariantTheReplicaDoesNotHaveYet_IsLookedForOnceOnThePrimary(int width, HttpStatusCode expected)
    {
        var replica = new LaggingReplica();
        var host = new NpgsqlConnectionStringBuilder(_database.ConnectionString).Host!;
        await using var world = CreateWorld(
            settings: new Dictionary<string, string?> { ["Database:ReadHost"] = host, ["Croft:Api:Cache:PrimaryAfterInvalidation"] = "00:00:00" },
            interceptor: replica);
        var admin = world.Factory.CreateClient().WithRole("Admin");
        using var photo = VariantImages.Photo(700, 200);
        var asset = await UploadAsync(admin, VariantImages.Png(photo));
        await world.ProcessAsync();
        replica.Reset();

        var response = await world.Factory.CreateClient().AsAnonymous().GetAsync($"/api/media/{asset.Id}/{width}.webp");

        response.StatusCode.Should().Be(expected);
        replica.ReplicaReads.Should().Be(1, "the anonymous request asks the replica first");
        replica.PrimaryReads.Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Deleting_AnAsset_OrItsPost_RemovesEveryVariantFileAndRow(bool deletePost)
    {
        await using var world = CreateWorld();
        var admin = world.Factory.CreateClient().WithRole("Admin");
        var post = await CreatePostAsync(admin, "Deleted with variants");
        using var photo = VariantImages.Photo(2400, 300);
        var asset = await UploadAsync(admin, VariantImages.Png(photo), post.Id);
        await world.ProcessAsync();
        world.VariantFiles().Should().HaveCount(6);

        var delete = await admin.DeleteAsync(deletePost ? $"/api/posts/{post.Id}" : $"/api/media/{asset.Id}");

        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        world.Files().Should().BeEmpty();
        await using var db = _database.CreateContext();
        (await db.MediaVariants.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ADeleteDuringProcessing_LeavesNoFiles(bool deletePost, bool beforeTheSave)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saves = 0;
        async Task HoldAsync()
        {
            held.TrySetResult();
            await release.Task;
        }

        await using var world = CreateWorld(storage =>
        {
            // While writing: before the first variant file. Before the save: after the last of the two variant files.
            if (beforeTheSave)
                storage.AfterSave = async path => { if (path.StartsWith("variants/", StringComparison.Ordinal) && ++saves == 2) await HoldAsync(); };
            else
                storage.BeforeSave = async path => { if (path.StartsWith("variants/", StringComparison.Ordinal) && ++saves == 1) await HoldAsync(); };
        });
        var admin = world.Factory.CreateClient().WithRole("Admin");
        var post = await CreatePostAsync(admin, "Deleted while processing");
        using var photo = VariantImages.Photo(700, 200);
        var asset = await UploadAsync(admin, VariantImages.Png(photo), post.Id);

        var processing = world.ProcessAsync();
        await held.Task.WaitAsync(TimeSpan.FromSeconds(30));
        (await admin.DeleteAsync(deletePost ? $"/api/posts/{post.Id}" : $"/api/media/{asset.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        release.SetResult();
        await processing;

        world.Files().Should().BeEmpty();
        await using var db = _database.CreateContext();
        (await db.MediaVariants.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ExistingRows_AreBackfilledAtStart()
    {
        await using var world = CreateWorld(runService: true);
        using var photo = VariantImages.Photo(700, 200);
        var id = await world.SeedAsync(VariantImages.Png(photo), ".png", start: false);

        _ = world.Factory.CreateClient();
        await world.Saved.WaitAsync(TimeSpan.FromSeconds(30));

        (await world.AssetAsync(id)).Variants.Should().HaveCount(2);
    }

    [Fact]
    public async Task AnUpload_IsProcessedByTheNudge_NotByTheTick()
    {
        await using var world = CreateWorld(runService: true);
        var admin = world.Factory.CreateClient().WithRole("Admin");
        // The service has done its first pass and sleeps on the clock, which is never advanced.
        await world.Time.WaitUntilSleepingAsync(TimeSpan.FromSeconds(30));
        using var photo = VariantImages.Photo(700, 200);

        var asset = await UploadAsync(admin, VariantImages.Png(photo));
        await world.Saved.WaitAsync(TimeSpan.FromSeconds(30));

        (await world.AssetAsync(asset.Id)).Variants.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommitThatThrows_DeletesOnlyTheFilesThatNoRowReferences(bool applied)
    {
        var commit = new FailingCommit(applied);
        await using var world = CreateWorld(
            storage => storage.AfterSave = path => { commit.ArmAfterVariant(path); return Task.CompletedTask; },
            transactions: commit);
        using var photo = VariantImages.Photo(700, 200);
        var id = await world.SeedAsync(VariantImages.Png(photo), ".png");

        await world.ProcessAsync();

        commit.Thrown.Should().BeTrue("the save's commit is the one that fails");
        var asset = await world.AssetAsync(id);
        asset.Variants.Should().HaveCount(applied ? 2 : 0);
        world.VariantFiles().Should().HaveCount(applied ? 2 : 0, "a row never points at a deleted file, and a file without a row goes");
        if (applied)
        {
            var response = await world.Factory.CreateClient().AsAnonymous().GetAsync($"/api/media/{id}/640.webp");
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task ACommitThatThrows_WhenTheRowsCannotBeReadEither_KeepsTheFiles()
    {
        var commit = new FailingCommit(applied: false);
        var reads = new FailingVariantReads(() => commit.Thrown);
        await using var world = CreateWorld(
            storage => storage.AfterSave = path => { commit.ArmAfterVariant(path); return Task.CompletedTask; },
            interceptor: reads, transactions: commit);
        using var photo = VariantImages.Photo(700, 200);
        await world.SeedAsync(VariantImages.Png(photo), ".png");

        await world.ProcessAsync();

        reads.Thrown.Should().BeTrue("the rows are looked for once the commit has failed");
        world.VariantFiles().Should().HaveCount(2, "an orphan is harmless, a row without its file is not");
    }

    private enum Holder { CommitsTheRows, DeletesTheAsset, OutlivesTheLook }

    [Theory]
    [InlineData(nameof(Holder.CommitsTheRows), 2)]
    [InlineData(nameof(Holder.DeletesTheAsset), 0)]
    [InlineData(nameof(Holder.OutlivesTheLook), 2)]
    public async Task ACommitThatThrows_IsLookedIntoOnlyOnceTheAssetRowIsFree(string outcome, int filesLeft)
    {
        // Stands for the save still being applied by the server: another connection takes the asset's row lock the moment
        // the save gives it up, so the look for the rows comes while it is held.
        var holderDoes = Enum.Parse<Holder>(outcome);
        var id = Guid.Empty;
        var written = new List<string>();
        await using var holder = new NpgsqlConnection(_database.ConnectionString);
        await holder.OpenAsync(TestContext.Current.CancellationToken);
        NpgsqlTransaction? held = null;
        Task? locking = null;
        var queued = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commit = new FailingCommit(applied: false)
        {
            BeforeThrowing = async () =>
            {
                held = await holder.BeginTransactionAsync();
                locking = ExecuteAsync(holder, $"SELECT 1 FROM \"MediaAssets\" WHERE \"Id\" = '{id}' FOR UPDATE");
                await WaitForALockWaiterAsync(locking);
                queued.SetResult();
            },
        };
        await using var world = CreateWorld(
            storage => storage.AfterSave = path =>
            {
                written.Add(path);
                commit.ArmAfterVariant(path);
                return Task.CompletedTask;
            },
            transactions: commit);
        if (holderDoes == Holder.OutlivesTheLook)
            world.Factory.Services.GetRequiredService<MediaVariantService>().LookTimeout = TimeSpan.FromSeconds(1);
        using var photo = VariantImages.Photo(700, 200);
        id = await world.SeedAsync(VariantImages.Png(photo), ".png");

        var processing = world.ProcessAsync();
        await queued.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await locking!.WaitAsync(TimeSpan.FromSeconds(30));
        if (holderDoes == Holder.DeletesTheAsset)
        {
            await ExecuteAsync(holder, $"DELETE FROM \"MediaAssets\" WHERE \"Id\" = '{id}'");
        }
        else
        {
            var width = 320;
            foreach (var path in written)
            {
                await ExecuteAsync(holder, $"INSERT INTO \"MediaVariants\" (\"MediaAssetId\", \"Width\", \"Height\", \"FilePath\") VALUES ('{id}', {width}, 1, '{path}')");
                width *= 2;
            }
        }

        if (holderDoes == Holder.OutlivesTheLook)
        {
            await processing.WaitAsync(TimeSpan.FromSeconds(20));
        }
        else
        {
            await WaitForALockWaiterAsync(processing);
            world.VariantFiles().Should().HaveCount(2, "nothing is deleted while the interrupted save may still commit");
        }

        await held!.CommitAsync(TestContext.Current.CancellationToken);
        await processing.WaitAsync(TimeSpan.FromSeconds(30));

        world.VariantFiles().Should().HaveCount(filesLeft);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Returns once a backend of this test's database waits for a lock, or <paramref name="orUntil"/> is over.</summary>
    private async Task WaitForALockWaiterAsync(Task orUntil)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await using var connection = new NpgsqlConnection(_database.ConnectionString);
        await connection.OpenAsync(deadline.Token);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'", connection);
        while (!orUntil.IsCompleted && (long)(await command.ExecuteScalarAsync(deadline.Token))! == 0)
            deadline.Token.ThrowIfCancellationRequested();
    }

    [Fact]
    public async Task AFailingInvalidationAfterTheSave_KeepsTheVariants()
    {
        await using var world = CreateWorld();
        using var photo = VariantImages.Photo(700, 200);
        var id = await world.SeedAsync(VariantImages.Png(photo), ".png");
        world.Faults.FailInvalidation = true;

        await world.ProcessAsync();

        (await world.AssetAsync(id)).Variants.Should().HaveCount(2);
        world.VariantFiles().Should().HaveCount(2);
        var response = await world.Factory.CreateClient().AsAnonymous().GetAsync($"/api/media/{id}/640.webp");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailingInvalidationAfterADelete_StillDeletesTheFiles_AndAnswersNoContent(bool deletePost)
    {
        await using var world = CreateWorld();
        var admin = world.Factory.CreateClient().WithRole("Admin");
        var post = await CreatePostAsync(admin, "Deleted while the cache fails");
        using var photo = VariantImages.Photo(700, 200);
        var asset = await UploadAsync(admin, VariantImages.Png(photo), post.Id);
        await world.ProcessAsync();
        world.Faults.FailInvalidation = true;

        var delete = await admin.DeleteAsync(deletePost ? $"/api/posts/{post.Id}" : $"/api/media/{asset.Id}");

        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        world.Files().Should().BeEmpty();
    }

    private string NewStorageFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"blog-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        _storageFolders.Add(folder);
        return folder;
    }

    private World CreateWorld(
        Action<HookedStorage>? hooks = null, string? folder = null, bool runService = false,
        Dictionary<string, string?>? settings = null, DbCommandInterceptor? interceptor = null,
        DbTransactionInterceptor? transactions = null)
    {
        folder ??= NewStorageFolder();
        var storage = new HookedStorage(new LocalFileStorage(folder));
        hooks?.Invoke(storage);
        var time = new FakeTimerTimeProvider(Now);
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var faults = new NotifierFaults();
        var factory = new BlogApiFactory(_database.ConnectionString, folder, settings,
            services =>
            {
                services.RemoveAll<IHostedService>();
                if (runService)
                    services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<MediaVariantService>());
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(time);
                services.RemoveAll<IFileStorage>();
                services.AddSingleton<IFileStorage>(storage);
                services.RemoveAll<ICacheNotifier>();
                services.AddSingleton<CacheNotifier>();
                services.AddSingleton<ICacheNotifier>(sp => new SignallingNotifier(sp.GetRequiredService<CacheNotifier>(), saved, faults));
                if (transactions is not null)
                    services.ConfigureDbContext<BlogDbContext>(options => options.AddInterceptors(transactions));
            },
            interceptor);
        return new World(factory, _database, folder, time, saved.Task, faults);
    }

    private static async Task<PostDto> CreatePostAsync(HttpClient admin, string title)
    {
        var response = await admin.PostAsJsonAsync("/api/posts", new CreatePostRequest(title, "body"));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PostDto>())!;
    }

    private static async Task<MediaAssetDto> UploadAsync(HttpClient admin, byte[] bytes, Guid? postId = null)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        var content = new MultipartFormDataContent { { file, "file", "picture.png" } };
        if (postId is { } id)
        {
            content.Add(new StringContent(id.ToString()), "postId");
            content.Add(new StringContent("PostSpecific"), "scope");
        }

        var response = await admin.PostAsync("/api/media", content);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MediaAssetDto>())!;
    }

    private sealed class World(BlogApiFactory factory, ScratchDatabase database, string folder, FakeTimerTimeProvider time, Task saved, NotifierFaults faults) : IAsyncDisposable
    {
        public NotifierFaults Faults => faults;
        public BlogApiFactory Factory => factory;
        public FakeTimerTimeProvider Time => time;

        /// <summary>Completes when the service has saved an asset and cleared this instance's cache.</summary>
        public Task Saved => saved;

        public Task ProcessAsync() => factory.Services.GetRequiredService<MediaVariantService>().ProcessPendingAsync();

        public async Task<Guid> SeedAsync(
            byte[] bytes, string extension, DateTime? uploadedAt = null, Action<MediaAsset>? change = null, bool start = true)
        {
            var path = $"global/{Guid.NewGuid():N}{extension}";
            var full = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            await File.WriteAllBytesAsync(full, bytes);
            return await SeedRowAsync(path, uploadedAt, change);
        }

        public async Task<Guid> SeedRowAsync(string path, DateTime? uploadedAt = null, Action<MediaAsset>? change = null)
        {
            var asset = new MediaAsset
            {
                FileName = Path.GetFileName(path),
                OriginalName = Path.GetFileName(path),
                ContentType = "image/png",
                FilePath = path,
                UploadedAt = uploadedAt ?? Now.AddMinutes(-1).UtcDateTime,
                UploadedBy = "seed",
                Scope = MediaAssetScope.Global,
            };
            change?.Invoke(asset);
            await using var db = database.CreateContext();
            db.MediaAssets.Add(asset);
            await db.SaveChangesAsync();
            return asset.Id;
        }

        public async Task<MediaAsset> AssetAsync(Guid id)
        {
            await using var db = database.CreateContext();
            return await db.MediaAssets.Include(a => a.Variants).SingleAsync(a => a.Id == id);
        }

        public byte[] Read(string path) => File.ReadAllBytes(Path.Combine(folder, path));

        public IReadOnlyList<string> Files() => [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)];

        public IReadOnlyList<string> VariantFiles() =>
            [.. Files().Where(path => path.Contains($"{Path.DirectorySeparatorChar}variants{Path.DirectorySeparatorChar}", StringComparison.Ordinal))];

        public ValueTask DisposeAsync() => factory.DisposeAsync();
    }

    private sealed class HookedStorage(IFileStorage inner) : IFileStorage
    {
        public Func<string, Task>? BeforeSave { get; set; }
        public Func<string, Task>? AfterSave { get; set; }
        public Action<string>? OnOpenRead { get; set; }

        public async Task<string> SaveAsync(Stream data, string fileName, string contentType, string storagePath, CancellationToken ct = default)
        {
            if (BeforeSave is not null)
                await BeforeSave(storagePath + "/");
            var path = await inner.SaveAsync(data, fileName, contentType, storagePath, ct);
            if (AfterSave is not null)
                await AfterSave(path);
            return path;
        }

        public Stream OpenRead(string relativePath)
        {
            OnOpenRead?.Invoke(relativePath);
            return inner.OpenRead(relativePath);
        }

        public void Delete(string relativePath) => inner.Delete(relativePath);
    }

    private sealed class SignallingNotifier(ICacheNotifier inner, TaskCompletionSource saved, NotifierFaults faults) : ICacheNotifier
    {
        public Task SaveAndNotifyAsync(BlogDbContext db, CacheGroup changed, CancellationToken ct = default) => inner.SaveAndNotifyAsync(db, changed, ct);

        public Task NotifyAsync(DbContext db, CacheGroup changed, CancellationToken ct = default) => inner.NotifyAsync(db, changed, ct);

        public async Task InvalidateLocalAsync(CacheGroup changed)
        {
            if (faults.FailInvalidation)
                throw new InvalidOperationException("simulated invalidation failure");

            await inner.InvalidateLocalAsync(changed);
            saved.TrySetResult();
        }
    }

    private sealed class NotifierFaults
    {
        public bool FailInvalidation { get; set; }
    }

    /// <summary>Fails the first commit after a variant file was written, either before it reaches the database or after.</summary>
    private sealed class FailingCommit(bool applied) : DbTransactionInterceptor
    {
        private volatile bool _armed;

        public bool Thrown { get; private set; }

        /// <summary>Runs while the save's transaction is still open, just before the failure.</summary>
        public Func<Task>? BeforeThrowing { get; init; }

        public void ArmAfterVariant(string path) => _armed |= path.StartsWith("variants/", StringComparison.Ordinal);

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (!applied)
                await ThrowIfArmedAsync();
            return result;
        }

        public override async Task TransactionCommittedAsync(
            DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            if (applied)
                await ThrowIfArmedAsync();
        }

        private async Task ThrowIfArmedAsync()
        {
            if (!_armed || Thrown)
                return;

            Thrown = true;
            if (BeforeThrowing is not null)
                await BeforeThrowing();
            throw new IOException("simulated commit failure");
        }
    }

    /// <summary>Fails every read of the variant rows once <paramref name="broken"/> says so.</summary>
    private sealed class FailingVariantReads(Func<bool> broken) : DbCommandInterceptor
    {
        public bool Thrown { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!broken() || !command.CommandText.Contains("\"MediaVariants\"", StringComparison.Ordinal))
                return ValueTask.FromResult(result);

            Thrown = true;
            throw new IOException("simulated read failure");
        }
    }

    /// <summary>A read replica that has not replayed the variant rows yet: every read of them there returns nothing.</summary>
    private sealed class LaggingReplica : DbCommandInterceptor
    {
        private int _replica;
        private int _primary;

        public int ReplicaReads => Volatile.Read(ref _replica);
        public int PrimaryReads => Volatile.Read(ref _primary);

        public void Reset()
        {
            Interlocked.Exchange(ref _replica, 0);
            Interlocked.Exchange(ref _primary, 0);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.Contains("\"MediaVariants\"", StringComparison.Ordinal))
                return ValueTask.FromResult(result);

            if (new NpgsqlConnectionStringBuilder(command.Connection!.ConnectionString).ApplicationName == "croft-api-read")
            {
                Interlocked.Increment(ref _replica);
                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(new DataTable().CreateDataReader()));
            }

            Interlocked.Increment(ref _primary);
            return ValueTask.FromResult(result);
        }
    }
}
