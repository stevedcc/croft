using Croft.Shared.Enums;

namespace Croft.Web.E2E;

/// <summary>
/// Brief 23a item 3: Trusted Types are enforced on the static documents
/// (<c>require-trusted-types-for 'script'; trusted-types 'none'</c> in Content-Security-Policy):
/// they load no blazor.web.js any more, and the site's own scripts use no sink. Using every reading
/// page raises no violation of any disposition, and a write to a sink throws. Any engine
/// (<c>BROWSER=…</c>); Category=Csp.
/// </summary>
[Parallelizable(ParallelScope.Fixtures)]
[Category("Csp")]
public class TrustedTypesTests : StaticReadingTest
{
    private static readonly SemaphoreSlim DataGate = new(1, 1);
    private static readonly string RunId = Guid.NewGuid().ToString("N")[..12];

    private static bool _dataReady;
    private static string _postSlug = string.Empty;
    private static string _categorySlug = string.Empty;
    private static string _tagSlug = string.Empty;
    private static string _pageSlug = string.Empty;

    [Test]
    public async Task TheEnforcedPolicyCarriesTrustedTypes_AndThereIsNoReportOnlyHeader()
    {
        await using var response = await Page.APIRequest.GetAsync(BaseUrl);
        var headers = response.Headers;
        Assert.That(headers["content-security-policy"], Does.Contain("require-trusted-types-for 'script'; trusted-types 'none'"));
        Assert.That(headers.Keys, Has.None.EqualTo("content-security-policy-report-only"));
    }

    [Test]
    public async Task APostWithCode_LoadsWithZeroTrustedTypesViolations_AndTheCodeIsStillHighlighted()
    {
        await EnsureFixturesAsync();
        var probe = await CspViolationProbe.AttachAsync(Page);

        await probe.StepAsync("post with a code block");
        await Page.GotoAsync($"{BaseUrl}/post/{_postSlug}");
        await Page.WaitForLoadStateAsync(LoadState.NetworkIdle);
        await WaitForInteractiveAsync(Page);
        await Expect(Page.Locator("pre code.hljs .hljs-keyword").First).ToBeAttachedAsync();
        Assert.That(await Page.Locator("pre code.hljs").First.TextContentAsync(), Does.Contain("var answer = 42;"),
            "the highlighted block still holds the code as text");

        await probe.DrainAsync();
        var trustedTypes = TrustedTypesViolations(probe);
        Assert.That(trustedTypes, Is.Empty,
            $"loading a post must not touch a Trusted Types sink; got: {string.Join("; ", trustedTypes)}");
    }

    [Test]
    public async Task UsingEveryReadingPage_RaisesNoTrustedTypesViolation()
    {
        await EnsureFixturesAsync();
        var probe = await CspViolationProbe.AttachAsync(Page);

        await WalkReadingPagesAsync(probe, new Walk(_postSlug, _categorySlug, _tagSlug, _pageSlug, RunId));

        var trustedTypes = TrustedTypesViolations(probe);
        Assert.That(trustedTypes, Is.Empty, $"no sink on any reading page; got: {string.Join("; ", trustedTypes)}");
        Assert.That(probe.Violations, Is.Empty, CspViolationProbe.FormatFindings(probe.Violations, probe.ConsoleErrors));
        Assert.That(probe.ConsoleErrors, Is.Empty, CspViolationProbe.FormatFindings(probe.Violations, probe.ConsoleErrors));
    }

    [Test]
    public async Task AWriteToASink_OnAReadingPage_Throws()
    {
        await Page.GotoAsync(BaseUrl);
        await WaitForInteractiveAsync(Page);
        if (Browser.BrowserType.Name is not ("chromium" or "firefox")
            && await Page.EvaluateAsync<bool>("() => window.trustedTypes === undefined"))
        {
            Assert.Ignore($"{Browser.BrowserType.Name} has no Trusted Types, so it enforces none.");
        }

        var outcome = await Page.EvaluateAsync<string>(
            "() => { try { document.body.innerHTML = '<b>x</b>'; return 'written'; } catch (error) { return error.constructor.name; } }");

        Assert.That(outcome, Is.EqualTo("TypeError"));
    }

    private static List<CspViolation> TrustedTypesViolations(CspViolationProbe probe) =>
        [.. probe.Violations.Concat(probe.TrustedTypesReports).Where(v => v.Directive == "require-trusted-types-for")];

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

            var category = await CreateCategoryAsync($"Tt Cat {RunId}");
            _categorySlug = category.Slug;
            _tagSlug = $"tt{RunId}";
            var post = await PublishAsync($"Tt Post {RunId}", BodyWithSections(RunId, 4), [_tagSlug], category.Id);
            _postSlug = post.Slug;
            await LinkToMastodonAsync(post, RunId);
            _pageSlug = (await PublishAsync($"Tt Page {RunId}", $"Pagemarker {RunId} waits.", kind: PostKind.Page)).Slug;
            _dataReady = true;
        }
        finally
        {
            DataGate.Release();
        }
    }
}
