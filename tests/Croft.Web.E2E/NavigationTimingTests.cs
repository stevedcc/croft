using System.Globalization;
using System.Text;

namespace Croft.Web.E2E;

/// <summary>
/// Brief 23a item 5: what a click on a link between reading pages costs, measured the same way on
/// an enhanced navigation and on a full page load. From the click to the second animation frame
/// after the target's h1 is in the document and the path is the target's. It does not wait for a
/// first-contentful-paint entry: an enhanced navigation has one from before the click, so only a new
/// document would pay for the wait. A new document's paint entry is reported beside it. Opt-in:
/// <c>dev/run-e2e.sh --navigation-timing [--web-dir &lt;folder&gt;]</c> serves a Release publish of the Web app with its output cache on. The limit
/// is a comparison of two runs, so the test reports the figures and asserts only that every run
/// measured what it says it did.
/// </summary>
[Category("NavigationTiming")]
public class NavigationTimingTests : StaticReadingTest
{
    private const int Runs = 9;
    private static readonly TimeSpan OneWayLatency = TimeSpan.FromMilliseconds(20);

    private const string StartAndStop = """
        (() => {
            const now = () => String(performance.timeOrigin + performance.now());
            addEventListener('click', event => {
                if (event.target.closest?.('a')) { sessionStorage.setItem('navStart', now()); }
            }, true);
            const check = () => {
                const path = sessionStorage.getItem('navPath');
                if (path && sessionStorage.getItem('navStart') && location.pathname === path
                    && [...document.querySelectorAll('h1')].some(h => h.textContent.trim() === sessionStorage.getItem('navHeading'))) {
                    requestAnimationFrame(() => requestAnimationFrame(() => sessionStorage.setItem('navEnd', now())));
                    return;
                }
                requestAnimationFrame(check);
            };
            requestAnimationFrame(check);
        })();
        """;

    private sealed record Transition(string Name, string From, string To, string Heading);

    [Test]
    public async Task FromAClickToTheTargetPageOnScreen()
    {
        Assert.That(Environment.GetEnvironmentVariable("E2E_NAVIGATION_TIMING"), Is.Not.Null.And.Not.Empty,
            "run this through dev/run-e2e.sh --navigation-timing, which serves a published Web app");
        var category = await CreateCategoryAsync("Navigation timing");
        var post = await PublishAsync("Navigation timing post", BodyWithSections("navigation-timing", 4), ["navigation"], category.Id);
        var postPath = $"/post/{post.Slug}";
        var categoryPath = $"/category/{category.Slug}";

        await using var proxy = new LatencyProxy(new Uri(BaseUrl).Port, OneWayLatency);
        var proxied = await GoesThroughAsync(proxy);
        var report = new StringBuilder();
        var latency = proxied
            ? string.Create(CultureInfo.InvariantCulture, $"{OneWayLatency.TotalMilliseconds} ms latency each way")
            : "NO added latency: localhost did not go through the proxy";
        report.AppendLine(CultureInfo.InvariantCulture,
            $"{Browser.BrowserType.Name}; web app {Environment.GetEnvironmentVariable("E2E_NAVIGATION_TIMING")}; {latency}");

        Transition[] transitions =
        [
            new("home -> post", "/", postPath, "Navigation timing post"),
            new("post -> category", postPath, categoryPath, await HeadingOfAsync(categoryPath)),
        ];
        foreach (var viewport in new ViewportSize[] { new() { Width = 1280, Height = 900 }, new() { Width = 390, Height = 844 } })
        {
            foreach (var transition in transitions)
            {
                var times = new List<double>(Runs);
                var newDocuments = 0;
                var paints = new List<double>(Runs);
                for (var run = 0; run <= Runs; run++)
                {
                    var (milliseconds, paint, views) = await MeasureAsync(transition, viewport, proxied ? proxy : null);
                    if (run == 0)
                    {
                        // Discarded: it fills the server's output cache. Its requests are reported.
                        report.AppendLine(CultureInfo.InvariantCulture, $"{viewport.Width}x{viewport.Height} {transition.Name}: {views}");
                        continue;
                    }

                    times.Add(milliseconds);
                    if (paint is { } painted)
                    {
                        newDocuments++;
                        paints.Add(painted);
                    }
                }

                Assert.That(times, Has.All.GreaterThan(0));
                Assert.That(newDocuments, Is.Zero.Or.EqualTo(Runs), "every run of a transition measures the same kind of navigation");
                times.Sort();
                paints.Sort();
                var paintReport = paints.Count == Runs
                    ? string.Create(CultureInfo.InvariantCulture, $"; first contentful paint {paints[Runs / 2]:F1} ms")
                    : "";
                report.AppendLine(CultureInfo.InvariantCulture,
                    $"{viewport.Width}x{viewport.Height} {transition.Name}: median {times[Runs / 2]:F1} ms "
                    + $"(min {times[0]:F1}, max {times[^1]:F1}, n={Runs}, new document in {newDocuments}){paintReport}");
            }
        }

        TestContext.Progress.WriteLine(report.ToString());
    }

    private async Task<(double Milliseconds, double? Paint, string Views)> MeasureAsync(
        Transition transition, ViewportSize viewport, LatencyProxy? proxy)
    {
        await using var context = await NewMeasuringContextAsync(viewport, proxy);
        await context.AddInitScriptAsync(StartAndStop);
        var page = await context.NewPageAsync();

        var (requests, bytes) = (proxy?.Requests ?? 0, proxy?.ResponseBytes ?? 0);
        await page.GotoAsync($"{BaseUrl}{transition.From}");
        await SettleAsync(page);
        var (firstRequests, firstBytes) = ((proxy?.Requests ?? 0) - requests, (proxy?.ResponseBytes ?? 0) - bytes);

        (requests, bytes) = (proxy?.Requests ?? 0, proxy?.ResponseBytes ?? 0);
        await page.EvaluateAsync(
            "([path, heading]) => { window.__navDocument = true; sessionStorage.setItem('navPath', path); sessionStorage.setItem('navHeading', heading); }",
            new[] { transition.To, transition.Heading });
        await page.Locator($"main a[href='{transition.To}']").First.ClickAsync();
        await page.WaitForFunctionAsync("() => sessionStorage.getItem('navEnd') !== null");
        var milliseconds = await page.EvaluateAsync<double>("() => sessionStorage.getItem('navEnd') - sessionStorage.getItem('navStart')");
        var newDocument = await page.EvaluateAsync<bool>("() => window.__navDocument !== true");
        await SettleAsync(page);
        double? paint = newDocument
            ? await page.EvaluateAsync<double>("() => performance.timeOrigin + performance.getEntriesByName('first-contentful-paint')[0].startTime - sessionStorage.getItem('navStart')")
            : null;
        var views = proxy is null
            ? "requests not counted"
            : string.Create(CultureInfo.InvariantCulture,
                $"first view {firstRequests} requests / {firstBytes} B, second view {proxy.Requests - requests} requests / {proxy.ResponseBytes - bytes} B");
        return (milliseconds, paint, views);
    }

    private static async Task SettleAsync(IPage page)
    {
        await page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await WaitForInteractiveAsync(page);
        await page.EvaluateAsync("() => document.fonts.ready.then(() => true)");
    }

    private Task<IBrowserContext> NewMeasuringContextAsync(ViewportSize viewport, LatencyProxy? proxy)
    {
        var options = ContextOptions();
        options.ViewportSize = viewport;
        // <-loopback>: Chromium otherwise sends nothing for localhost through a proxy.
        options.Proxy = proxy is null ? null : new Proxy { Server = proxy.Url, Bypass = "<-loopback>" };
        return Browser.NewContextAsync(options);
    }

    private async Task<bool> GoesThroughAsync(LatencyProxy proxy)
    {
        await using var context = await NewMeasuringContextAsync(new ViewportSize { Width = 1280, Height = 900 }, proxy);
        var page = await context.NewPageAsync();
        await page.GotoAsync(BaseUrl);
        return proxy.Requests > 0;
    }

    private async Task<string> HeadingOfAsync(string path)
    {
        await Page.GotoAsync($"{BaseUrl}{path}");
        return (await Page.Locator("h1").First.TextContentAsync())!.Trim();
    }
}
