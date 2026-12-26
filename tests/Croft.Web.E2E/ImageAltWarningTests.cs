using System.Text.RegularExpressions;
using Deque.AxeCore.Commons;
using Deque.AxeCore.Playwright;

namespace Croft.Web.E2E;

/// <summary>
/// Brief 21c item 2 (issue #176): the editor's alt text warnings in a real browser: still rendered but
/// taking no space when there is nothing to say, the colours of the over-limit line, and axe with them shown.
/// </summary>
[Parallelizable(ParallelScope.Fixtures)]
public class ImageAltWarningTests : WebTest
{
    private ILocator Markdown => Page.GetByLabel("Markdown");

    private ILocator Statuses => Page.Locator(".md-alt [role=status]");

    [Test]
    public async Task WithGoodAltText_TheStatusRegionsStayRendered_AndTheEditorTakesNoSpaceForThem()
    {
        await LoginAsync("admin@example.com", "password");
        await OpenNewPostEditorAsync();

        await Markdown.FillAsync("![A red square](/favicon.ico)");

        await Expect(Page.Locator(".markdown-body img[alt='A red square']")).ToHaveCountAsync(1);
        await Expect(Statuses).ToHaveCountAsync(2);
        foreach (var status in await Statuses.AllAsync())
        {
            await Expect(status).ToHaveTextAsync(string.Empty);
        }

        // Out of the accessibility tree would be display:none or visibility:hidden, on the region or any ancestor.
        var hidden = await Page.EvaluateAsync<bool>(
            """
            () => [...document.querySelectorAll('.md-alt [role=status]')].some(status => {
                for (let element = status; element; element = element.parentElement) {
                    const style = getComputedStyle(element);
                    if (style.display === 'none' || style.visibility === 'hidden') return true;
                }
                return false; })
            """);
        Assert.That(hidden, Is.False, "the empty regions must stay in the accessibility tree");

        var below = await Page.EvaluateAsync<double>(
            "() => document.querySelector('.md-editor').getBoundingClientRect().bottom - document.querySelector('.md-editor__textarea').getBoundingClientRect().bottom");
        Assert.That(below, Is.EqualTo(0).Within(0.5), "the editor ends at the textarea: no line and no flex gap for the empty warning");
    }

    [TestCase("light")]
    [TestCase("dark")]
    public async Task WithTheWarningsShowing_TheyUseTheOverLimitColours_AndAxeFindsNothingSerious(string theme)
    {
        await Page.Context.AddInitScriptAsync($"localStorage.setItem('blog-theme', '{theme}')");
        await Page.SetViewportSizeAsync(1440, 900);
        await LoginAsync("admin@example.com", "password");
        await OpenNewPostEditorAsync();
        // A region that arrives with its text is not announced: the text must appear in the elements that are already there.
        await Expect(Statuses).ToHaveCountAsync(2);
        await Statuses.EvaluateAllAsync("statuses => statuses.forEach(status => status.dataset.wasThere = 'yes')");

        await Markdown.FillAsync("![architecture.png](/favicon.ico)\n\n![](/favicon.ico)");

        await Expect(Page.Locator(".md-alt__line")).ToHaveTextAsync(
        [
            new Regex(@"^\s*1 image needs a description \(line 1\)\.\s*$"),
            new Regex(@"^\s*1 image has no description \(line 3\)\. Leave it empty only if it is decorative\.\s*$"),
        ]);
        await Expect(Statuses).ToHaveTextAsync(["1 image needs a description", "1 image has no description"]);
        await Expect(Page.Locator(".md-alt [role=status][data-was-there]")).ToHaveCountAsync(2);
        await Expect(Page.Locator(".md-alt__icon")).ToHaveCountAsync(2);
        // A blank svg has the class too: each icon must have something drawn, in the text's colour.
        var drawn = await Page.Locator(".md-alt__icon").EvaluateAllAsync<bool[]>(
            """
            icons => icons.map(icon => {
                const box = icon.getBoundingClientRect(), drawing = icon.getBBox();
                const colour = getComputedStyle(icon.closest('.md-alt')).color;
                return box.width > 0 && box.height > 0 && drawing.width > 0 && drawing.height > 0
                    && [...icon.querySelectorAll('path:not([fill=none])')].some(path => getComputedStyle(path).fill === colour)
                    && getComputedStyle(icon).fill === colour; })
            """);
        Assert.That(drawn, Has.Length.EqualTo(2).And.All.True, "each icon is drawn, in the colour of the warning's text");

        if (theme == "dark")
        {
            await WaitForDarkPaletteAsync(Page);
        }

        // The colours of the over-limit line, resolved in the page from the same two tokens.
        await Page.WaitForFunctionAsync(
            """
            () => { const box = document.querySelector('.md-alt');
                const probe = document.createElement('div');
                probe.style.color = 'var(--text)'; probe.style.backgroundColor = 'var(--primary-container)';
                box.parentElement.appendChild(probe);
                const expected = getComputedStyle(probe), actual = getComputedStyle(box);
                const same = actual.color === expected.color && actual.backgroundColor === expected.backgroundColor
                    && expected.backgroundColor !== 'rgba(0, 0, 0, 0)';
                probe.remove();
                return same; }
            """);

        AxeResult axe = await Page.RunAxe();
        var serious = axe.Violations.Where(violation => violation.Impact is "serious" or "critical").ToList();
        Assert.That(serious, Is.Empty, string.Join("\n", serious.Select(violation =>
            $"{violation.Id}: {violation.Help} {string.Join("; ", violation.Nodes.Select(node => node.Html))}")));
    }
}
