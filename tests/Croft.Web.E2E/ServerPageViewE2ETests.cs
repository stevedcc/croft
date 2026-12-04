namespace Croft.Web.E2E;

/// <summary>
/// Page views are counted on the server when a post page is served: no script, no cookie. Outcomes
/// asserted: the API's own view count per post, read back from the admin analytics page.
/// </summary>
/// <remarks>
/// Every visit whose count is asserted is made in an anonymous reader context
/// (<see cref="WebTest.NewReaderContextAsync"/>), never on <c>Page</c>: <c>Page</c> is signed in as the
/// admin by <see cref="CreatePublishedPostsAsync"/> and only creates posts and reads the analytics page;
/// a visit on it would be staff, never counted. Every E2E browser is 127.0.0.1, so each test creates
/// its own posts (the API counts one view per reader per post per day).
/// A negative case uses a sentinel: after the visit under test has finished loading, a reader opens a
/// second, fresh post, and the test waits until that post shows 1. Views are forwarded first in, first
/// out, so the earlier visit has been decided by then, and its post's count is final.
/// </remarks>
[Parallelizable(ParallelScope.Fixtures)]
public class ServerPageViewE2ETests : WebTest
{
    // Googlebot Smartphone, as Google documents it (developers.google.com, "Google's common crawlers").
    private const string GooglebotSmartphone =
        "Mozilla/5.0 (Linux; Android 6.0.1; Nexus 5X Build/MMB29P) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.6778.204 Mobile Safari/537.36 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)";

    [Test]
    public async Task AnAnonymousReader_IsCountedOnce()
    {
        var (slug, postId) = (await CreatePublishedPostsAsync(1))[0];

        await using (var reader = await NewReaderContextAsync())
        {
            var page = await reader.NewPageAsync();
            var response = await page.GotoAsync($"{BaseUrl}/post/{slug}");
            Assert.That(response!.Status, Is.EqualTo(200));
        }

        await AssertTotalViewsEventuallyAsync(postId, 1);
    }

    [Test]
    public async Task AReload_DoesNotCountAgain()
    {
        // The API's same-reader-same-day rule, end to end; a reload across midnight UTC is covered by
        // its midnight grace.
        var posts = await CreatePublishedPostsAsync(2);
        var (slug, postId) = posts[0];
        var (sentinelSlug, sentinelId) = posts[1];

        await using (var reader = await NewReaderContextAsync())
        {
            var page = await reader.NewPageAsync();
            await page.GotoAsync($"{BaseUrl}/post/{slug}");
            await page.ReloadAsync();
            // The reload has finished loading before the sentinel navigation starts.
            await page.GotoAsync($"{BaseUrl}/post/{sentinelSlug}");
        }

        await AssertTotalViewsEventuallyAsync(sentinelId, 1);
        await AssertTotalViewsEventuallyAsync(postId, 1);
    }

    [Test]
    public async Task EnhancedNavigation_CountsThePostNavigatedTo()
    {
        var (slug, postId) = (await CreatePublishedPostsAsync(1))[0];

        await using (var reader = await NewReaderContextAsync())
        {
            var page = await reader.NewPageAsync();
            await page.GotoAsync(BaseUrl);
            await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await WaitForInteractiveAsync(page);
            await page.EvaluateAsync("() => { window.__viewNavMarker = 'same document'; }");

            await page.Locator($"a[href='/post/{slug}']").First.ClickAsync();
            await page.WaitForURLAsync(url => url.EndsWith($"/post/{slug}"));
            await WaitForInteractiveAsync(page);

            Assert.That(await page.EvaluateAsync<string?>("() => window.__viewNavMarker ?? null"), Is.EqualTo("same document"),
                "the navigation must have been an enhanced one (one document)");
        }

        await AssertTotalViewsEventuallyAsync(postId, 1);
    }

    [Test]
    public async Task Staff_AreNotCounted()
    {
        var posts = await CreatePublishedPostsAsync(2);
        var (slug, postId) = posts[0];
        var (sentinelSlug, sentinelId) = posts[1];

        // Page is signed in as the admin and sends a reader's agent (WebTest), so only the staff
        // check can exclude this visit.
        var visit = await Page.GotoAsync($"{BaseUrl}/post/{slug}");
        Assert.That(visit!.Status, Is.EqualTo(200));

        // The visit above has finished loading before the sentinel navigation starts.
        await using (var reader = await NewReaderContextAsync())
        {
            var page = await reader.NewPageAsync();
            await page.GotoAsync($"{BaseUrl}/post/{sentinelSlug}");
        }

        await AssertTotalViewsEventuallyAsync(sentinelId, 1);
        await AssertTotalViewsEventuallyAsync(postId, 0);
    }

    [Test]
    public async Task ABot_IsNotCounted()
    {
        var posts = await CreatePublishedPostsAsync(2);
        var (slug, postId) = posts[0];
        var (sentinelSlug, sentinelId) = posts[1];

        await using (var bot = await Browser.NewContextAsync(new BrowserNewContextOptions { UserAgent = GooglebotSmartphone }))
        {
            var page = await bot.NewPageAsync();
            var visit = await page.GotoAsync($"{BaseUrl}/post/{slug}");
            Assert.That(visit!.Status, Is.EqualTo(200));
        }

        // The bot's visit has finished loading before the sentinel navigation starts.
        await using (var reader = await NewReaderContextAsync())
        {
            var page = await reader.NewPageAsync();
            await page.GotoAsync($"{BaseUrl}/post/{sentinelSlug}");
        }

        await AssertTotalViewsEventuallyAsync(sentinelId, 1);
        await AssertTotalViewsEventuallyAsync(postId, 0);
    }

    /// <summary>Posts of the test's own, published through the admin UI; leaves <c>Page</c> signed in
    /// as the admin.</summary>
    private async Task<IReadOnlyList<(string Slug, Guid PostId)>> CreatePublishedPostsAsync(int count)
    {
        await LoginAsync("admin@example.com", "password");
        List<(string Slug, Guid PostId)> posts = [];
        for (var i = 0; i < count; i++)
        {
            posts.Add(await PublishPostThroughTheEditorAsync());
        }

        return posts;
    }

    private async Task<(string Slug, Guid PostId)> PublishPostThroughTheEditorAsync()
    {
        await OpenNewPostEditorAsync();

        var title = $"Page views E2E {Guid.NewGuid():N}";
        await Page.GetByLabel("Title", new PageGetByLabelOptions { Exact = true }).FillAsync(title);
        await Page.GetByLabel("Title", new PageGetByLabelOptions { Exact = true }).BlurAsync();
        await Page.GetByLabel("Markdown").FillAsync("Page view counting body.");
        await Page.GetByLabel("Markdown").BlurAsync();

        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Publish now" }).ClickAsync();
        await Page.WaitForURLAsync(
            url => url.StartsWith($"{BaseUrl}/admin/posts/") && url.EndsWith("/edit"),
            new PageWaitForURLOptions { Timeout = 15000 });

        var postId = PostIdFromEditorUrl();
        return (await SlugForPostAsync(postId), postId);
    }
}
