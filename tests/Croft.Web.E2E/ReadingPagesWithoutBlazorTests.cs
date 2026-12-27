using Croft.Shared.Enums;

namespace Croft.Web.E2E;

/// <summary>
/// Brief 23a item 1: the static documents (the reading pages, the Mastodon reply page, the not-found
/// and error pages) load no <c>blazor.web.js</c>: they request nothing under <c>/_framework/</c>, a
/// link between reading pages loads a new document, and a document the browser restores from its
/// back/forward cache shows the theme and sidebar state saved since it was left.
/// </summary>
[Parallelizable(ParallelScope.Fixtures)]
public class ReadingPagesWithoutBlazorTests : StaticReadingTest
{
    private static readonly SemaphoreSlim DataGate = new(1, 1);
    private static readonly string RunId = Guid.NewGuid().ToString("N")[..12];

    private static bool _dataReady;
    private static string _postSlug = string.Empty;
    private static string _postTitle = string.Empty;
    private static string _categoryName = string.Empty;
    private static string _categorySlug = string.Empty;
    private static string _tagSlug = string.Empty;
    private static string _pageSlug = string.Empty;

    [Test]
    public async Task StaticDocuments_RequestNothingUnderTheFrameworkFolder()
    {
        await EnsureFixturesAsync();
        (string Path, int Status)[] documents =
        [
            ("/", 200), ($"/post/{_postSlug}", 200), ($"/category/{_categorySlug}", 200), ($"/tag/{_tagSlug}", 200),
            ("/categories", 200), ($"/{_pageSlug}", 200), ($"/search?q={RunId}", 200),
            ($"/discussion/mastodon/reply?post={_postSlug}", 200),
            ("/not-found", 200), ($"/post/missing-{RunId}", 404), ($"/no/such/{RunId}", 404), ("/Error", 200),
        ];
        foreach (var (path, status) in documents)
        {
            using var requests = EventLog.RequestUrls(Page);
            var response = await Page.GotoAsync($"{BaseUrl}{path}");
            Assert.That(response!.Status, Is.EqualTo(status), path);
            await Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await WaitForInteractiveAsync(Page);
            requests.Stop();

            var seen = requests.Snapshot();
            Assert.That(seen, Has.Some.Contain("/js/static-glue"), $"{path}: the log is live and the page's own script loaded.");
            Assert.That(seen.Where(url => url.Contains("/_framework/", StringComparison.Ordinal)), Is.Empty,
                $"{path} must request nothing under /_framework/.");
        }
    }

    [Test]
    public async Task AnAdminPage_StillLoadsBlazorWebJs()
    {
        if (Browser.BrowserType.Name == "webkit")
        {
            Assert.Ignore("WebKit cannot sign in over plain http://localhost (Secure correlation cookie).");
        }

        await LoginAsync("admin@example.com", "password");
        using var requests = EventLog.RequestUrls(Page);
        await Page.GotoAsync($"{BaseUrl}/admin/posts");
        await WaitForInteractiveAsync(Page);
        requests.Stop();

        Assert.That(requests.Snapshot(), Has.Some.Contain("/_framework/blazor.web"));
    }

    [TestCase(1440, 900)]
    [TestCase(390, 844)]
    public async Task ALinkBetweenReadingPages_LoadsANewDocument(int width, int height)
    {
        await EnsureFixturesAsync();
        await using var context = width < 960 ? await NewPhoneContextAsync() : await NewDesktopContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync(BaseUrl);
        await WaitForInteractiveAsync(page);

        await page.EvaluateAsync("() => { window.__docMarker = 'home'; }");
        await page.Locator($"main a[href='/post/{_postSlug}']").First.ClickAsync();
        await Expect(page).ToHaveURLAsync($"{BaseUrl}/post/{_postSlug}");
        await Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = _postTitle, Level = 1 })).ToBeVisibleAsync();
        await WaitForInteractiveAsync(page);
        Assert.That(await page.EvaluateAsync<string?>("() => window.__docMarker ?? null"), Is.Null,
            "the post must be a new document.");

        await page.EvaluateAsync("() => { window.__docMarker = 'post'; }");
        await page.Locator($"main a[href='/category/{_categorySlug}']").First.ClickAsync();
        await Expect(page).ToHaveURLAsync($"{BaseUrl}/category/{_categorySlug}");
        await Expect(page.GetByRole(AriaRole.Heading, new PageGetByRoleOptions { Name = _categoryName, Level = 1 })).ToBeVisibleAsync();
        await WaitForInteractiveAsync(page);
        Assert.That(await page.EvaluateAsync<string?>("() => window.__docMarker ?? null"), Is.Null,
            "the category page must be a new document.");
    }

    /// <summary>A real restore cannot be driven (Playwright starts Chromium with the back/forward
    /// cache off), so the event it fires is dispatched.</summary>
    [Test]
    public async Task ARestoreFromTheBackForwardCache_ShowsTheSavedThemeAndSidebar()
    {
        await using var context = await NewDesktopContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync(BaseUrl);
        await WaitForInteractiveAsync(page);
        var html = page.Locator("html");
        await Expect(html).Not.ToHaveAttributeAsync("data-theme", "dark");

        // Stored only after the load: stored before it, the theme bootstrap would apply both.
        await page.EvaluateAsync(
            """
            () => {
                localStorage.setItem('blog-theme', 'dark');
                localStorage.setItem('blog-sidebar', 'collapsed');
                window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
            }
            """);

        await Expect(html).ToHaveAttributeAsync("data-theme", "dark");
        await Expect(html).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("sidebar-collapsed"));
        await Expect(page.Locator(".theme-switch .theme-switch__icon--dark")).ToBeVisibleAsync();
        await Expect(page.Locator(".theme-switch .label")).ToHaveTextAsync("Theme: Dark");
    }

    /// <summary>Brief 23a item 2: the import map sends the modules' plain paths to their
    /// fingerprinted ones, so a later page load revalidates nothing.</summary>
    [Test]
    public async Task APostWithCode_RequestsItsModulesAndTheHighlightTheme_OnlyByFingerprintedUrl()
    {
        await EnsureFixturesAsync();
        using var requests = EventLog.RequestUrls(Page);
        using var errors = EventLog.ConsoleTexts(Page, "error");

        await Page.GotoAsync($"{BaseUrl}/post/{_postSlug}");
        await WaitForInteractiveAsync(Page);
        await Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await Expect(Page.Locator(".markdown-body pre code.hljs span.hljs-keyword").First).ToBeAttachedAsync();
        await Page.WaitForFunctionAsync("() => document.querySelector('link[data-highlight-theme]')?.sheet != null");
        requests.Stop();
        errors.Stop();

        var paths = requests.Snapshot().Select(url => new Uri(url).AbsolutePath)
            .Where(path => path.StartsWith("/js/shell", StringComparison.Ordinal) || path.StartsWith("/js/post", StringComparison.Ordinal)
                || path.StartsWith("/lib/highlightjs/", StringComparison.Ordinal) || path.Contains("highlight-theme", StringComparison.Ordinal))
            .ToList();
        Assert.That(paths, Has.All.Match(@"\.[a-z0-9]{10}\.(js|css)$"), "every one of them by its fingerprinted name");
        Assert.That(paths.Count(path => path.StartsWith("/js/shell.", StringComparison.Ordinal)), Is.EqualTo(1), "shell.js is fetched once");
        Assert.That(paths.Count(path => path.StartsWith("/js/post.", StringComparison.Ordinal)), Is.EqualTo(1));
        Assert.That(paths.Count(path => path.StartsWith("/lib/highlightjs/", StringComparison.Ordinal)), Is.EqualTo(10), "the core and nine languages");
        Assert.That(paths.Count(path => path.StartsWith("/css/highlight-theme.", StringComparison.Ordinal)), Is.EqualTo(1));
        Assert.That(errors.Snapshot(), Is.Empty);
    }

    private async Task EnsureFixturesAsync()
    {
        if (_dataReady)
        {
            return;
        }

        await DataGate.WaitAsync();
        try
        {
            if (_dataReady)
            {
                return;
            }

            _categoryName = $"Plain Cat {RunId}";
            var category = await CreateCategoryAsync(_categoryName);
            _categorySlug = category.Slug;
            _tagSlug = $"plain{RunId}";
            _postTitle = $"Plain Post {RunId}";
            var post = await PublishAsync(_postTitle, BodyWithSections(RunId, 3), [_tagSlug], category.Id);
            _postSlug = post.Slug;
            var page = await PublishAsync($"Plain About {RunId}", $"Pagemarker {RunId} waits.", kind: PostKind.Page);
            _pageSlug = page.Slug;
            await using (var db = await OpenInstanceDatabaseAsync())
            {
                // The reply page exists only for a post with a Mastodon announcement.
                await DiscussionSeed.LinkAsync(db, post.Id, post.Slug, RunId);
            }

            _dataReady = true;
        }
        finally
        {
            DataGate.Release();
        }
    }
}
