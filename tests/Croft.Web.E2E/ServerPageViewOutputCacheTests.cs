namespace Croft.Web.E2E;

/// <summary>
/// A post page answered from the Web pod's output cache is still a counted view: the count is taken
/// outside the cache. Runs only on instances with the output cache on (dev/run-e2e.sh --output-cache,
/// which the plain dev/run-e2e.sh also does after the main suite).
/// </summary>
[Parallelizable(ParallelScope.Fixtures)]
[Category("OutputCache")]
public class ServerPageViewOutputCacheTests : StaticReadingTest
{
    // Headless Chromium's own agent: not a reader, so the visit that fills the cache is not counted.
    private const string HeadlessChromium =
        "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/131.0.0.0 Safari/537.36";

    private static readonly string RunId = Guid.NewGuid().ToString("N")[..12];

    [SetUp]
    public void RequireTheCacheOn()
    {
        if (Environment.GetEnvironmentVariable("E2E_OUTPUT_CACHE") != "on")
        {
            Assert.Ignore("needs instances with the output cache on: dev/run-e2e.sh --output-cache");
        }
    }

    [Test]
    public async Task ACachedPost_IsCounted()
    {
        var post = await PublishAsync($"Counted from the cache {RunId}", "## A section\n\nA body worth caching.");
        var url = $"{BaseUrl}/post/{post.Slug}";

        // A browser, not an HttpClient, fills the entry: the cache key includes the negotiated
        // encoding, and a client that sends no Accept-Encoding would fill a different entry.
        await using (var warm = await Browser.NewContextAsync(new BrowserNewContextOptions { UserAgent = HeadlessChromium }))
        {
            var page = await warm.NewPageAsync();
            var filled = await page.GotoAsync(url);
            Assert.That(filled!.Status, Is.EqualTo(200));
        }

        await using (var reader = await NewReaderContextAsync())
        {
            var page = await reader.NewPageAsync();
            var hit = await page.GotoAsync(url);
            Assert.That(hit!.Status, Is.EqualTo(200));
            Assert.That(await hit.HeaderValueAsync("age"), Is.Not.Null, "the reader's page must come from the cache (Age marks a hit)");
        }

        // PublishAsync publishes through the API and never signs Page in.
        await LoginAsync(Page, "admin@example.com", "password");
        await AssertTotalViewsEventuallyAsync(post.Id, 1);
    }
}
