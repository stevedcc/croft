using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Json;
using Croft.Shared.Contracts;

namespace Croft.Web.E2E;

/// <summary>
/// Brief 22a item 4: what the browser does with a post's images. Which width it downloads is read from the network, never from
/// the markup; the body image must wait until the reader is near it, and nothing may shift when it arrives.
/// </summary>
[Parallelizable(ParallelScope.Fixtures)]
public class ResponsiveImageTests : WebTest
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record Seeded(string Slug, Guid Banner, Guid Body);

    // The featured card and the hero are cropped from 2.33:1 art, so the phone needs more pixels than its width: 1280, not 960.
    [TestCase(412, 823, 1.75f, 1280, 960)]
    [TestCase(1350, 940, 1f, 1280, 960)]
    public async Task TheBrowser_DownloadsTheWidthTheSurfaceNeeds_AndNothingShifts(int width, int height, float dpr, int bannerWidth, int bodyWidth)
    {
        var post = await SeedAsync();
        // One scope for the whole visit: a wrong width on the home page must not hide what the post page does.
        using var all = Assert.EnterMultipleScope();

        var options = ContextOptions();
        options.ViewportSize = new ViewportSize { Width = width, Height = height };
        options.DeviceScaleFactor = dpr;

        await using (var home = await Browser.NewContextAsync(options))
        {
            var page = await home.NewPageAsync();
            var requested = RecordMediaRequests(page, post);
            await page.GotoAsync(BaseUrl);
            var card = page.Locator($".post-card--featured a[href='/post/{post.Slug}'] img");
            var natural = await NaturalWidthAsync(card);
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            TestContext.Progress.WriteLine($"{width}px home: requested {string.Join(' ', requested)}");

            Assert.That(natural, Is.GreaterThan(0), "the featured image loaded");
            Assert.That(requested, Is.EqualTo((string[])[$"/api/media/{post.Banner}/{bannerWidth}.webp"]), "the featured card's image");
        }

        await using var context = await Browser.NewContextAsync(options);
        var reader = await context.NewPageAsync();
        await reader.AddInitScriptAsync(ShiftObserver);
        var requests = RecordMediaRequests(reader, post);
        // The body image is held back until the reader has reached it, so a layout that reserved no room for it must shift then.
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await reader.RouteAsync($"**/api/media/{post.Body}**", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });

        await reader.GotoAsync($"{BaseUrl}/post/{post.Slug}", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        var hero = await NaturalWidthAsync(reader.Locator(".post-hero img"));
        if (!requests.Any(r => r.Contains(post.Body.ToString(), StringComparison.Ordinal)))
        {
            await reader.WaitForLoadStateAsync(LoadState.NetworkIdle);
        }

        var beforeScrolling = requests.ToArray();
        var body = reader.Locator(".markdown-body img[alt='chart']");
        await body.EvaluateAsync("img => img.scrollIntoView({ block: 'center', behavior: 'instant' })");
        await Expect(reader.GetByText("The paragraph after the chart.")).ToBeInViewportAsync();
        release.SetResult();
        var bodyNatural = await NaturalWidthAsync(body);
        var shifts = await reader.EvaluateAsync<string[]>(
            "() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(() => done(window.__contentShifts()))))");
        TestContext.Progress.WriteLine(
            $"{width}px post: before scrolling {string.Join(' ', beforeScrolling)}; all {string.Join(' ', requests)}; layout shifts [{string.Join("; ", shifts)}]");

        Assert.That(hero, Is.GreaterThan(0), "the hero image loaded");
        Assert.That(bodyNatural, Is.GreaterThan(0), "the body image loaded");
        Assert.That(beforeScrolling, Is.EqualTo((string[])[$"/api/media/{post.Banner}/{bannerWidth}.webp"]),
            "the hero only: the body image waits for the reader");
        Assert.That(requests, Is.EqualTo((string[])[$"/api/media/{post.Banner}/{bannerWidth}.webp", $"/api/media/{post.Body}/{bodyWidth}.webp"]),
            "one download each, never the original");
        Assert.That(shifts, Is.Empty, "no image, or anything after one, moved");
    }

    /// <summary>Collects layout shifts whose sources are a media image, hold one, or come after one in the document.</summary>
    private const string ShiftObserver = """
        (() => {
            const entries = [];
            const observer = new PerformanceObserver(list => entries.push(...list.getEntries()));
            observer.observe({ type: 'layout-shift', buffered: true });
            window.__contentShifts = () => {
                entries.push(...observer.takeRecords());
                const images = [...document.querySelectorAll('img[src*="/api/media/"]')];
                const involved = node => node && images.some(img =>
                    node === img || node.contains(img) || (img.compareDocumentPosition(node) & Node.DOCUMENT_POSITION_FOLLOWING));
                return entries
                    .filter(e => e.sources.some(s => involved(s.node)))
                    .map(e => e.value.toFixed(4) + ' ' + e.sources.map(s => s.node?.nodeName + '.' + (s.node?.className ?? '')).join(','));
            };
        })()
        """;

    /// <summary>The paths of this post's media that the page asked for, in order.</summary>
    private static List<string> RecordMediaRequests(IPage page, Seeded post)
    {
        var requested = new List<string>();
        page.Request += (_, request) =>
        {
            var path = new Uri(request.Url).AbsolutePath;
            if (path.Contains(post.Banner.ToString(), StringComparison.Ordinal) || path.Contains(post.Body.ToString(), StringComparison.Ordinal))
            {
                requested.Add(path);
            }
        };
        return requested;
    }

    /// <summary>Waits until the image has loaded (a broken one never gets a natural width) and returns it.</summary>
    private async Task<int> NaturalWidthAsync(ILocator image)
    {
        await Expect(image).ToHaveJSPropertyAsync("complete", true);
        return await image.EvaluateAsync<int>("img => img.naturalWidth");
    }

    /// <summary>A published post, newest so that the home page features it, with a 2400 x 1030 banner and a 2400 x 1500 image far down
    /// its body; returns once the API reports the variants.</summary>
    private async Task<Seeded> SeedAsync()
    {
        using var client = MockIdpApi.CreateClient();
        var token = await MockIdpApi.GetAdminAccessTokenAsync(client);
        var banner = await MockIdpApi.UploadImageAsync(client, ApiUrl, "responsive-banner.png", Png(2400, 1030), token);
        var body = await MockIdpApi.UploadImageAsync(client, ApiUrl, "responsive-chart.png", Png(2400, 1500), token);
        // Far past Chromium's lazy-loading margin (1250 px, 2500 on a slow connection).
        var filler = string.Join("\n\n", Enumerable.Range(1, 150).Select(i => $"Paragraph {i} of the text that comes before the chart."));
        var markdown = $"{filler}\n\n![chart](/api/media/{body})\n\nThe paragraph after the chart.\n\n{filler}";
        using var created = await MockIdpApi.PostJsonAsync(client, ApiUrl, "/api/posts",
            new CreatePostRequest($"Responsive images {Guid.NewGuid():N}", markdown, BannerImageId: banner), token);
        var id = created.RootElement.GetProperty("id").GetGuid();
        var slug = created.RootElement.GetProperty("slug").GetString()!;
        using var published = await MockIdpApi.PostJsonAsync(client, ApiUrl, $"/api/posts/{id}/publish",
            new PublishRequest(DateTime.UtcNow.AddSeconds(-1)), token);

        await Poll.UntilAsync(TimeSpan.FromSeconds(120), async () =>
        {
            var post = JsonSerializer.Deserialize<PostDto>(await client.GetStringAsync($"{ApiUrl}/api/posts/{slug}"), JsonOptions)!;
            return post.BannerImage?.Sizes is { VariantWidths.Count: > 0 } && post.Images is [{ Sizes.VariantWidths.Count: > 0 }];
        }, $"the variants of both images of {slug}", pollMs: 500);

        return new Seeded(slug, banner, body);
    }

    /// <summary>A gradient with a little noise, like a photograph: a PNG of a few megabytes whose WebP copies are far smaller.</summary>
    internal static byte[] Png(int width, int height)
    {
        var random = new Random(width * height);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + width * 3];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var noise = random.Next(4);
                    row[1 + x * 3] = (byte)(x * 200 / width + noise);
                    row[2 + x * 3] = (byte)(y * 200 / height + noise);
                    row[3 + x * 3] = (byte)(120 + noise);
                }

                zlib.Write(row);
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8; // bits per channel
        header[9] = 2; // RGB

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream png, string type, byte[] data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        png.Write(number);
        var typed = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type, typed);
        data.CopyTo(typed, 4);
        png.Write(typed);
        var crc = 0xFFFFFFFFu;
        foreach (var b in typed)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc);
        png.Write(number);
    }
}
