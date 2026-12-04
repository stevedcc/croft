using System.Net;
using AwesomeAssertions;
using Croft.Shared.Contracts;
using Croft.Shared.Enums;
using Croft.Web.Analytics;
using Croft.Web.Services;
using Croft.Web.Tests.Fixtures;
using Croft.Warmup.Contract;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Croft.Web.Tests.Analytics;

/// <summary>
/// Page views are counted on the server when a post page is served, cached or not, and handed to the
/// API off the request path. The factory has the k8s base's forwarded-headers setting and a peer in
/// the pod network, so each request's X-Forwarded-For chooses its reader.
/// </summary>
/// <remarks>
/// A test that expects no forward uses the sentinel post: it reads the response under test to the end,
/// GETs the sentinel as a counted reader from another client, waits for the sentinel's forward and
/// asserts that it is the only one. That works because the queue has one reader and is first in, first
/// out, and under the TestServer a response's body ends only after the whole pipeline (and so the
/// enqueue) has finished. The metrics are process-wide, so the class runs in the serialised
/// <see cref="CroftMetricsGroup"/>.
/// </remarks>
[Collection(nameof(CroftMetricsGroup))]
public sealed class ServerPageViewTests
{
    // The Firefox string from ReaderAgentTests (Mozilla's documented format).
    private const string Reader = "Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0";

    private const string IngestKey = "test-ingest-key";
    private const string PostSlug = "counted-post";
    private const string SentinelSlug = "sentinel-post";
    private const string ThirdSlug = "third-post";
    private const string PageSlug = "an-about-page";
    private const string CategorySlug = "a-category";
    private const string TagSlug = "a-tag";
    private const string ReaderAddress = "203.0.113.7";
    private const string SentinelAddress = "198.51.100.99";

    private static readonly DateTime Published = new(2026, 10, 10, 9, 0, 0, DateTimeKind.Utc);
    private static readonly Guid PostId = Guid.Parse("0193a1b2-0000-7000-8000-000000000001");
    private static readonly Guid SentinelId = Guid.Parse("0193a1b2-0000-7000-8000-000000000002");
    private static readonly Guid ThirdId = Guid.Parse("0193a1b2-0000-7000-8000-000000000003");

    // The staff session's token entry: a fixed far-future expiry, never the clock.
    private static readonly DateTimeOffset TokenExpiry = new(2100, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // Not-counted agents from ReaderAgentTests, with their sources there.
    private const string Mastodon = "Mastodon/4.3.2 (http.rb/5.2.0; +https://mastodon.social/) Bot";
    private const string CardyB =
        "Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; Bluesky Cardyb/1.1; +mailto:support@bsky.app) Chrome/W.X.Y.Z Safari/537.36";
    private const string GooglebotSmartphone =
        "Mozilla/5.0 (Linux; Android 6.0.1; Nexus 5X Build/MMB29P) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.6778.204 Mobile Safari/537.36 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)";
    private const string Curl = "curl/8.11.1";

    [Fact]
    public async Task AnAnonymousGetOfAPost_ForwardsOneView_WithItsIdReferrerVisitorKeyAndAgent()
    {
        var capture = new PageViewCapture();
        using var factory = CreateFactory(capture);
        using var client = factory.CreateClient();

        using (var response = await client.SendAsync(Get($"/post/{PostSlug}", ReaderAddress, referer: "https://mastodon.example/@a/1")))
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var view = await capture.NextAsync();
        view.Path.Should().Be(PageViewCapture.ApiPath);
        view.PostId.Should().Be(PostId);
        view.Referrer.Should().Be("https://mastodon.example/@a/1");
        view.VisitorIp.Should().Be(ReaderAddress, "the API dedupes per reader: it needs the reader's address, not the pod's");
        view.IngestKey.Should().Be(IngestKey, "the API honours X-Visitor-IP only beside the ingest key");
        view.UserAgent.Should().Be(Reader);

        // Two more posts, so every forward here comes from a page the cache has not seen:
        // ACachedPost_StillCountsForTheNextReader is the one about hits.
        using (var response = await client.SendAsync(Get($"/post/{SentinelSlug}", ReaderAddress)))
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var noReferer = await capture.NextAsync();
        noReferer.PostId.Should().Be(SentinelId);
        noReferer.Referrer.Should().BeNull("the request carried no Referer");

        using (var response = await client.SendAsync(Get($"/post/{ThirdSlug}", ReaderAddress, referer: "https://blog.test/search?q=secret#x")))
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var ownOrigin = await capture.NextAsync();
        ownOrigin.PostId.Should().Be(ThirdId);
        ownOrigin.Referrer.Should().Be("https://blog.test/search",
            "a referrer on the site's own origin is cut to its path: a search term is not needed to count a view");
    }

    [Fact]
    public async Task ACachedPost_StillCountsForTheNextReader()
    {
        var capture = new PageViewCapture();
        using var factory = CreateFactory(capture);
        using var clientA = factory.CreateClient();
        using var clientB = factory.CreateClient();

        using (var a = await clientA.SendAsync(Get($"/post/{PostSlug}", "203.0.113.10")))
        {
            a.StatusCode.Should().Be(HttpStatusCode.OK);
            await a.Content.ReadAsStringAsync();
        }

        using var b = await clientB.SendAsync(Get($"/post/{PostSlug}", "203.0.113.11"));
        b.StatusCode.Should().Be(HttpStatusCode.OK);
        await b.Content.ReadAsStringAsync();

        capture.PostReads(PostSlug).Should().Be(1, "B's page came from the output cache");
        b.Headers.Age.Should().NotBeNull("the cache sets Age on a hit");
        var first = await capture.NextAsync();
        var second = await capture.NextAsync();
        new[] { first.VisitorIp, second.VisitorIp }.Should().Equal("203.0.113.10", "203.0.113.11");
        new[] { first.PostId, second.PostId }.Should().Equal(PostId, PostId);
    }

    // The once-per-reader-per-day rule is the API's, pinned by
    // AnalyticsControllerTests.RecordPageView_SameIpSameDay_CountsOnce_NextDayTwice and the midnight
    // grace tests (AcrossMidnight_AReloadCountsOnce); the Web forwards every view.
    [Fact]
    public async Task TheSameReaderTwice_IsForwardedTwice_TheApiDedupes()
    {
        var capture = new PageViewCapture();
        using var factory = CreateFactory(capture);
        using var client = factory.CreateClient();

        for (var i = 0; i < 2; i++)
        {
            using var response = await client.SendAsync(Get($"/post/{PostSlug}", ReaderAddress));
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await capture.NextAsync()).VisitorIp.Should().Be(ReaderAddress);
        (await capture.NextAsync()).VisitorIp.Should().Be(ReaderAddress);
    }

    public static TheoryData<string, string?> NotCountedRows => new()
    {
        // The method is read on entry, before the HEAD handling turns the request into a GET.
        { "head", null },
        // An unknown slug is a 404. This is also the draft case: the API answers an anonymous reader 404
        // for a draft by slug (PostsControllerTests.Get_BySlug_HidesDraftsFromAnonymousCallers), and
        // AnalyticsControllerTests.RecordPageView_DraftPost_IsNotCounted backs it at the API.
        { "unknown-slug", null },
        // Pages that are not posts carry no post id.
        { "static-page", null },
        { "home", null },
        { "category", null },
        { "tag", null },
        { "categories", null },
        { "search", null },
        // Prefetches the browser marks as such.
        { "Sec-Purpose: prefetch", "prefetch" },
        { "Sec-Purpose: prefetch;prerender", "prefetch" },
        { "Purpose: prefetch", "prefetch" },
        { "X-Purpose: preview", "prefetch" },
        { "X-Moz: prefetch", "prefetch" },
        { "X-Moz: prerender", "prefetch" },
        // Agents that are not readers.
        { "agent: mastodon", "user_agent" },
        { "agent: cardy-b", "user_agent" },
        { "agent: googlebot-smartphone", "user_agent" },
        { "agent: curl", "user_agent" },
        { "agent: none", "user_agent" },
        // Staff.
        { "staff: Admin", "staff" },
        { "staff: Editor", "staff" },
        // Fails two checks; the first in the order decides the reason.
        { "staff: Admin with googlebot", "staff" },
    };

    [Theory]
    [MemberData(nameof(NotCountedRows))]
    public async Task NotCounted(string row, string? skipReason)
    {
        var capture = new PageViewCapture();
        using var factory = CreateFactory(capture);
        using var metrics = new MetricCapture("Croft.Web").Start();
        using var client = factory.CreateClient();
        var request = await RequestForAsync(row, factory.Services);

        using (var response = await client.SendAsync(request))
        {
            response.StatusCode.Should().Be(row == "unknown-slug" ? HttpStatusCode.NotFound : HttpStatusCode.OK);
            await response.Content.ReadAsStringAsync();
        }

        var only = await SentinelIsTheOnlyForwardAsync(factory, capture);
        only.PostId.Should().Be(SentinelId);

        var skipped = metrics.Measurements.Where(m => m.Instrument == "croft.web.page_views.skipped").ToList();
        if (skipReason is null)
        {
            skipped.Should().BeEmpty("only a 200 GET of a post page is decided at all");
        }
        else
        {
            skipped.Should().ContainSingle().Which.HasTag("reason", skipReason).Should().BeTrue(
                $"the row is skipped for {skipReason}");
        }
    }

    [Fact]
    public async Task AnEnhancedNavigationFetch_Counts()
    {
        var capture = new PageViewCapture();
        using var factory = CreateFactory(capture);
        using var client = factory.CreateClient();
        var request = Get($"/post/{PostSlug}", ReaderAddress);
        request.Headers.Accept.ParseAdd("text/html; blazor-enhanced-nav=on");

        using (var response = await client.SendAsync(request))
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await capture.NextAsync()).PostId.Should().Be(PostId);
    }

    [Fact]
    public async Task TheResponseDoesNotWaitForTheApi()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capture = new PageViewCapture
        {
            Respond = async (_, ct) =>
            {
                await release.Task.WaitAsync(ct);
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            },
        };
        using var factory = CreateFactory(capture);
        using var client = factory.CreateClient();

        try
        {
            using var response = await client.SendAsync(Get($"/post/{PostSlug}", ReaderAddress)).WaitAsync(TimeSpan.FromSeconds(10));
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            await response.Content.ReadAsStringAsync().WaitAsync(TimeSpan.FromSeconds(10));

            (await capture.NextAsync()).PostId.Should().Be(PostId, "the forward is under way, and held");
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForwardFailures_LogOneWarningUntilASuccess(bool throwInsteadOf500)
    {
        var holdSixth = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capture = new PageViewCapture
        {
            Respond = async (number, ct) =>
            {
                switch (number)
                {
                    case 3 or 5:
                        return new HttpResponseMessage(HttpStatusCode.NoContent);
                    case 6:
                        await holdSixth.Task.WaitAsync(ct);
                        return new HttpResponseMessage(HttpStatusCode.NoContent);
                    case var _ when throwInsteadOf500:
                        throw new HttpRequestException("The API could not be reached.");
                    default:
                        return new HttpResponseMessage(HttpStatusCode.InternalServerError);
                }
            },
        };
        var logs = new WarmupLogCapture();
        using var factory = CreateFactory(capture, logs);
        using var metrics = new MetricCapture("Croft.Web").Start();
        using var client = factory.CreateClient();
        const string referer = "https://mastodon.example/@a/1";

        try
        {
            for (var i = 1; i <= 6; i++)
            {
                using var response = await client.SendAsync(Get($"/post/{PostSlug}", ReaderAddress, referer));
                response.StatusCode.Should().Be(HttpStatusCode.OK);
            }

            // The forwarder has one reader and records, then logs, before it reads the next hit: once
            // the sixth (held) view reaches the API, views 1-5 are fully recorded.
            for (var i = 1; i <= 6; i++)
            {
                await capture.NextAsync();
            }

            var failed = logs.Entries.Where(e => e.EventName == "PageViewForwardFailed").ToList();
            failed.Should().HaveCount(2, "the first failure after startup and the first after a success are logged, the rest are not");
            failed.Should().AllSatisfy(e =>
            {
                e.Level.Should().Be(LogLevel.Warning);
                e.Message.Should().Contain(PostId.ToString());
                e.Message.Should().NotContain(ReaderAddress).And.NotContain("Firefox").And.NotContain("mastodon.example");
            });
            var recovered = logs.Entries.Where(e => e.EventName == "PageViewForwardRecovered").ToList();
            recovered.Select(e => e.Level).Should().Equal(LogLevel.Information, LogLevel.Information);
            recovered[0].Message.Should().Contain("after 2 failed forwards");
            recovered[1].Message.Should().Contain("after 1 failed forwards");

            var forwarded = metrics.Measurements.Where(m => m.Instrument == "croft.web.page_views.forwarded").ToList();
            forwarded.Where(m => m.HasTag("outcome", "failed")).Sum(m => m.Value).Should().Be(3);
            forwarded.Where(m => m.HasTag("outcome", "sent")).Sum(m => m.Value).Should().Be(2, "views 3 and 5; view 6 is still held");
        }
        finally
        {
            holdSixth.TrySetResult();
        }
    }

    [Fact]
    public void AFullQueue_DropsAndCounts()
    {
        using var metrics = new MetricCapture("Croft.Web").Start();
        var queue = new PageViewQueue(capacity: 2);
        var hit = new PageViewHit(PostId, ReaderAddress, Reader, null);

        queue.TryEnqueue(hit).Should().BeTrue();
        queue.TryEnqueue(hit).Should().BeTrue();
        queue.TryEnqueue(hit).Should().BeFalse("the queue is full and nothing reads it");

        metrics.Measurements.Where(m => m.Instrument == "croft.web.page_views.forwarded")
            .Should().ContainSingle().Which.HasTag("outcome", "dropped").Should().BeTrue();
    }

    private static async Task<HttpRequestMessage> RequestForAsync(string row, IServiceProvider services)
    {
        var post = $"/post/{PostSlug}";
        switch (row)
        {
            case "head":
                var head = Get(post, ReaderAddress);
                head.Method = HttpMethod.Head;
                return head;
            case "unknown-slug":
                return Get("/post/no-such-post", ReaderAddress);
            case "static-page":
                return Get($"/{PageSlug}", ReaderAddress);
            case "home":
                return Get("/", ReaderAddress);
            case "category":
                return Get($"/category/{CategorySlug}", ReaderAddress);
            case "tag":
                return Get($"/tag/{TagSlug}", ReaderAddress);
            case "categories":
                return Get("/categories", ReaderAddress);
            case "search":
                return Get("/search?q=x", ReaderAddress);
            case "agent: mastodon":
                return Get(post, ReaderAddress, agent: Mastodon);
            case "agent: cardy-b":
                return Get(post, ReaderAddress, agent: CardyB);
            case "agent: googlebot-smartphone":
                return Get(post, ReaderAddress, agent: GooglebotSmartphone);
            case "agent: curl":
                return Get(post, ReaderAddress, agent: Curl);
            case "agent: none":
                return Get(post, ReaderAddress, agent: null);
            case "staff: Admin" or "staff: Editor":
                return await StaffAsync(Get(post, ReaderAddress), services, row["staff: ".Length..]);
            case "staff: Admin with googlebot":
                return await StaffAsync(Get(post, ReaderAddress, agent: GooglebotSmartphone), services, "Admin");
            default:
                var (name, value) = row.Split(": ", 2) switch { [var n, var v] => (n, v), _ => throw new ArgumentException(row) };
                var prefetch = Get(post, ReaderAddress);
                prefetch.Headers.TryAddWithoutValidation(name, value);
                return prefetch;
        }
    }

    private static async Task<HttpRequestMessage> StaffAsync(HttpRequestMessage request, IServiceProvider services, string role)
    {
        var session = $"staff-{role}";
        await services.GetRequiredService<ITokenStore>().SetAsync(session, new TokenEntry("at-1", "rt-1", TokenExpiry));
        request.Headers.Add("Cookie", await AuthCookie.SignInAsync(services, session, role));
        return request;
    }

    /// <summary>GETs the sentinel as a counted reader from a fresh client and returns the next
    /// forward, which must be the sentinel's: then the request before it forwarded nothing.</summary>
    private static async Task<ForwardedView> SentinelIsTheOnlyForwardAsync(WebApplicationFactory<Program> factory, PageViewCapture capture)
    {
        using var other = factory.CreateClient();
        using (var response = await other.SendAsync(Get($"/post/{SentinelSlug}", SentinelAddress)))
        {
            response.StatusCode.Should().Be(HttpStatusCode.OK);
            await response.Content.ReadAsStringAsync();
        }

        var forward = await capture.NextAsync();
        forward.VisitorIp.Should().Be(SentinelAddress, "the request under test must not have been forwarded");
        capture.Forwards.TryRead(out _).Should().BeFalse("the sentinel's is the only forward");
        return forward;
    }

    private static HttpRequestMessage Get(string path, string forwardedFor, string? referer = null, string? agent = Reader)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        if (agent is not null)
        {
            request.Headers.TryAddWithoutValidation("User-Agent", agent);
        }

        if (referer is not null)
        {
            request.Headers.TryAddWithoutValidation("Referer", referer);
        }

        return request;
    }

    private static WebApplicationFactory<Program> CreateFactory(PageViewCapture capture, WarmupLogCapture? logs = null)
    {
        var api = SeededApi();
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ApiBaseUrl", "http://blog-api.test/");
            builder.UseSetting("Blog:BaseUrl", "https://blog.test/");
            builder.UseSetting("Analytics:IngestKey", IngestKey);
            builder.UseSetting("ForwardedHeaders:KnownNetworks:0", "10.42.0.0/16");
            if (logs is not null)
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            }

            builder.ConfigureServices(services =>
            {
                // The peer the test host presents (Traefik's pod network): the TestServer has no socket address.
                services.AddSingleton<IStartupFilter>(new RemoteIpStartupFilter(IPAddress.Parse("10.42.1.5")));
                services.AddHttpClient("BlogApi")
                    .ConfigurePrimaryHttpMessageHandler(() => api)
                    .AddHttpMessageHandler(() => capture);
            });
        });
    }

    private static StubBlogApiHandler SeededApi()
    {
        var category = new CategoryDto(Guid.CreateVersion7(), "A Category", CategorySlug, null, 2);
        var tag = new TagDto(Guid.CreateVersion7(), "A Tag", TagSlug, 2, CountsTowardsRelated: true);

        PostSummaryDto Summary(Guid id, string slug, string title) => new(
            id, slug, title, null, "An excerpt", "A summary", 1, PostStatus.Published, Published, Published,
            "Author", category, [tag], null, null, null);

        PostDto Detail(Guid id, string slug, string title, PostKind kind) => new(
            id, slug, title, null, "## A heading\n\nSome text.", "An excerpt", "A summary",
            PostStatus.Published, Published, Published, Published, "author-id", "Author", null, [tag], category, 1, kind);

        return new StubBlogApiHandler
        {
            Posts =
            [
                Summary(PostId, PostSlug, "Counted Post"),
                Summary(SentinelId, SentinelSlug, "Sentinel Post"),
                Summary(ThirdId, ThirdSlug, "Third Post"),
            ],
            Categories = [category],
            Tags = [tag],
            Pages = [new PageSummaryDto(Guid.CreateVersion7(), PageSlug, "About", PostStatus.Published, Published)],
            PostDetails =
            [
                Detail(PostId, PostSlug, "Counted Post", PostKind.Post),
                Detail(SentinelId, SentinelSlug, "Sentinel Post", PostKind.Post),
                Detail(ThirdId, ThirdSlug, "Third Post", PostKind.Post),
                Detail(Guid.CreateVersion7(), PageSlug, "About", PostKind.Page),
            ],
        };
    }
}
