using System.Text;
using Croft.Shared.Contracts;
using Croft.Shared.Enums;

namespace Croft.Web.E2E;

/// <summary>
/// Shared plumbing for the brief-09f tests of the static reading pages: fixtures published
/// through the API as the mock admin (never through the browser UI), a phone context with touch,
/// and a long post body. Each test class keeps its own run-keyed static fixtures; a fixture class
/// runs on one worker and therefore on one stack instance (WebTest.StackUrls).
/// </summary>
public abstract class StaticReadingTest : WebTest
{
    protected const string Sentence =
        "when I opened the solution again after three years the first thing I noticed was how much " +
        "state lived in places it had no business being";

    /// <summary>One published item: its id and slug.</summary>
    protected sealed record Published(Guid Id, string Slug);

    /// <summary>Creates and publishes a post (or page) as the mock admin.</summary>
    protected async Task<Published> PublishAsync(
        string title, string body, string[]? tags = null, Guid? categoryId = null, PostKind kind = PostKind.Post,
        Guid? bannerImageId = null, NavigationPlacement placement = NavigationPlacement.None, int navigationOrder = 0)
    {
        using var client = MockIdpApi.CreateClient();
        var token = await MockIdpApi.GetAdminAccessTokenAsync(client);
        var created = await MockIdpApi.PostJsonAsync(client, ApiUrl, "/api/posts",
            new CreatePostRequest(title, body, Tags: tags, CategoryId: categoryId, Kind: kind,
                BannerImageId: bannerImageId, NavigationPlacement: placement, NavigationOrder: navigationOrder), token);
        var id = created.RootElement.GetProperty("id").GetString()!;
        var published = await MockIdpApi.PostJsonAsync(client, ApiUrl, $"/api/posts/{id}/publish", "{}", token);
        return new Published(Guid.Parse(id), published.RootElement.GetProperty("slug").GetString()!);
    }

    /// <summary>Uploads a dark 1600x900 PNG as the mock admin and returns the media id: a post's
    /// banner. A blank page's screenshot is that image, so no image library is needed.</summary>
    protected async Task<Guid> UploadBannerAsync(string fileName)
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new() { Width = 1600, Height = 900 }
        });
        var page = await context.NewPageAsync();
        await page.SetContentAsync("<style>html, body { margin: 0; background: #1B2A3A; }</style>");
        var png = await page.ScreenshotAsync(new PageScreenshotOptions { Type = ScreenshotType.Png });
        using var client = MockIdpApi.CreateClient();
        var token = await MockIdpApi.GetAdminAccessTokenAsync(client);
        return await MockIdpApi.UploadImageAsync(client, ApiUrl, fileName, png, token);
    }

    /// <summary>Creates a category as the mock admin; returns its id and slug.</summary>
    protected async Task<(Guid Id, string Slug)> CreateCategoryAsync(string name)
    {
        using var client = MockIdpApi.CreateClient();
        var token = await MockIdpApi.GetAdminAccessTokenAsync(client);
        var created = await MockIdpApi.PostJsonAsync(client, ApiUrl, "/api/categories",
            System.Text.Json.JsonSerializer.Serialize(name), token);
        return (Guid.Parse(created.RootElement.GetProperty("id").GetString()!),
            created.RootElement.GetProperty("slug").GetString()!);
    }

    /// <summary>What <see cref="WalkReadingPagesAsync"/> opens: a post with a code block and two or
    /// more sections, its category, tag and a static page, and the run's search term. The post has a
    /// Mastodon announcement, so that its reply page exists.</summary>
    protected sealed record Walk(string PostSlug, string CategorySlug, string TagSlug, string PageSlug, string SearchTerm);

    /// <summary>Brief 23a item 3: opens every kind of reading page an anonymous visitor reaches and
    /// uses what their scripts drive (theme switch, phone menu, contents panel, highlighting), each
    /// page a step of <paramref name="probe"/>, drained before the next one loads.</summary>
    protected async Task WalkReadingPagesAsync(CspViolationProbe probe, Walk walk)
    {
        await Page.SetViewportSizeAsync(390, 844);

        async Task OpenAsync(string step, string path)
        {
            await probe.StepAsync(step);
            await Page.GotoAsync($"{BaseUrl}{path}");
            await Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
            await WaitForInteractiveAsync(Page);
        }

        await OpenAsync("home", "/");
        await Expect(Page.Locator(".post-card").First).ToBeVisibleAsync();

        await OpenAsync("post with code", $"/post/{walk.PostSlug}");
        await Expect(Page.Locator("pre code.hljs .hljs-keyword").First).ToBeAttachedAsync();

        await probe.StepAsync("phone menu and theme switch");
        var html = Page.Locator("html");
        await Page.Locator("[data-nav-toggle]:visible").First.ClickAsync();
        await Expect(html).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("nav-open"));
        await Page.Locator(".theme-switch").ClickAsync();
        await Expect(Page.Locator(".theme-switch .label")).ToHaveTextAsync("Theme: Light");
        await Page.Keyboard.PressAsync("Escape");
        await Expect(html).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("nav-open"));

        await probe.StepAsync("contents panel");
        await Page.EvaluateAsync("() => document.querySelectorAll('.markdown-body h2')[1].scrollIntoView()");
        var row = Page.Locator(".toc-inline__row");
        await Expect(row.Locator(".toc-inline__row-text")).ToHaveTextAsync("Section 2");
        await row.ClickAsync();
        await Expect(row).ToHaveAttributeAsync("aria-expanded", "true");
        await Page.Locator(".toc-inline .toc__link", new PageLocatorOptions { HasText = "Section 1" }).ClickAsync();
        await Expect(row).ToHaveAttributeAsync("aria-expanded", "false");

        await OpenAsync("category", $"/category/{walk.CategorySlug}");
        await Expect(Page.Locator(".post-card").First).ToBeVisibleAsync();
        await OpenAsync("tag", $"/tag/{walk.TagSlug}");
        await Expect(Page.Locator(".post-card").First).ToBeVisibleAsync();

        await OpenAsync("search", "/search");
        await Page.Locator("#search-field").FillAsync(walk.SearchTerm);
        await Page.Locator("#search-field").PressAsync("Enter");
        await Expect(Page.GetByText($"for '{walk.SearchTerm}'")).ToBeVisibleAsync();
        await WaitForInteractiveAsync(Page);

        await OpenAsync("static page", $"/{walk.PageSlug}");
        await OpenAsync("Mastodon reply page", $"/discussion/mastodon/reply?post={walk.PostSlug}");
        await Expect(Page.Locator("#mastodon-server, input[name='server']").First).ToBeVisibleAsync();
        await OpenAsync("not-found", $"/post/no-such-post-{walk.SearchTerm}");
        await Expect(Page.GetByText("This page has wandered off")).ToBeVisibleAsync();

        await probe.DrainAsync();
    }

    /// <summary>Gives <paramref name="post"/> a Mastodon announcement, without a thread, so that the
    /// post has a reply page.</summary>
    protected async Task LinkToMastodonAsync(Published post, string runId)
    {
        await using var db = await OpenInstanceDatabaseAsync();
        await DiscussionSeed.LinkAsync(db, post.Id, post.Slug, runId, withThreads: false);
    }

    /// <summary>Loads <paramref name="url"/> with <paramref name="element"/> added at the end of the
    /// body in the HTML the server sent, its headers (and so its policy) kept. Under enforced Trusted
    /// Types a script cannot inject a script, so a control of what the policy refuses has to be in the
    /// document.</summary>
    protected async Task<IResponse> LoadWithInsertedElementAsync(string url, string element)
    {
        var inserted = false;
        await Page.RouteAsync(url, async route =>
        {
            var response = await route.FetchAsync();
            var body = await response.TextAsync();
            var end = body.LastIndexOf("</body>", StringComparison.Ordinal);
            if (end < 0)
            {
                // Passed on as it came: the assertion below names the reason, which one in here could not.
                await route.FulfillAsync(new RouteFulfillOptions { Response = response });
                return;
            }

            inserted = true;
            // The length and encoding headers describe the original body, not the edited one.
            var headers = response.Headers
                .Where(header => header.Key is not ("content-length" or "content-encoding"))
                .ToDictionary(header => header.Key, header => header.Value);
            await route.FulfillAsync(new RouteFulfillOptions { Status = response.Status, Headers = headers, Body = body.Insert(end, element) });
        });
        var page = await Page.GotoAsync(url);
        Assert.That(inserted, Is.True, $"{url} has a </body> to insert before");
        return page!;
    }

    /// <summary>The brief's phone: 390×844 with touch.</summary>
    protected async Task<IBrowserContext> NewPhoneContextAsync() =>
        await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            HasTouch = true
        });

    /// <summary>The brief's desktop: 1440×900.</summary>
    protected async Task<IBrowserContext> NewDesktopContextAsync() =>
        await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            ViewportSize = new() { Width = 1440, Height = 900 }
        });

    /// <summary>An intro, then N h2 sections of <paramref name="repeats"/> × 26 words each (long
    /// enough to scroll and for the scroll spy to have sections to tell apart), a C# code block
    /// in section 1 and optional extra text appended to the intro.</summary>
    protected static string BodyWithSections(string runId, int sections, int repeats = 10, string intro = "")
    {
        var body = new StringBuilder();
        body.Append($"Fixture intro {runId} with enough words to start the page comfortably. {intro}\n\n");
        for (var n = 1; n <= sections; n++)
        {
            body.Append($"## Section {n}\n\n");
            if (n == 1)
            {
                body.Append("```csharp\nvar answer = 42;\nConsole.WriteLine(answer);\n```\n\n");
            }

            for (var repeat = 0; repeat < repeats; repeat++)
            {
                body.Append(Sentence).Append(". ");
            }

            body.Append("\n\n");
        }

        return body.ToString();
    }
}
