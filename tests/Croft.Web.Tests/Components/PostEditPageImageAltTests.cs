using AwesomeAssertions;
using Bunit;
using Croft.Shared.Contracts;
using Croft.Shared.Enums;
using Croft.Web.Components.Admin;
using Croft.Web.Components.Pages.Admin;
using Croft.Web.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace Croft.Web.Tests.Components;

/// <summary>Brief 21c (issue #176): what the editor inserts for an image, and what it warns about.</summary>
public class PostEditPageImageAltTests : BlogBunitContext
{
    [Fact]
    public async Task AnUploadWithoutAltText_InsertsThePlaceholder_WithItSelected_NotTheFileName()
    {
        JSInterop.Setup<string?>("blogEditor.insertAtCursor", _ => true).SetResult("done");
        var cut = Render<PostEditPage>();
        var input = cut.FindComponents<InputFile>().Single(i => i.Markup.Contains("md-inline-upload", StringComparison.Ordinal));

        await cut.InvokeAsync(() => input.Instance.OnChange.InvokeAsync(
            new InputFileChangeEventArgs([new FakeBrowserFile("architecture.png")])));

        await cut.WaitForAssertionAsync(() => JSInterop.Invocations["blogEditor.insertAtCursor"].Should().ContainSingle());
        var insert = JSInterop.Invocations["blogEditor.insertAtCursor"].Single();
        insert.Arguments[1].As<string>().Should().MatchRegex(@"^!\[describe this image\]\(/api/media/[0-9a-f-]{36}\)$");
        insert.Arguments[2].Should().Be(new ImageSelection(2, ImageAltText.Placeholder.Length, FromUpload: true));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6_250)]
    public async Task TheWarningFollowsThePreviewsDebounce_NotTheKeystrokes(int paragraphs)
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.Zero));
        Services.AddSingleton<TimeProvider>(clock);
        var cut = Render<PostEditPage>();
        var body = string.Concat(Enumerable.Repeat("Some *text* with a [link](/x).\n\n", paragraphs));

        const string Image = "![a.png](/a)";
        for (var length = Image.Length - 3; length <= Image.Length; length++)
        {
            cut.Find("textarea[aria-label='Markdown']").Input(body + Image[..length]);
        }

        await cut.WaitForAssertionAsync(() => cut.FindComponent<PostEditorForm>().Instance.Model
            .MarkdownContent.Should().Be(body + Image));
        Counts(cut).Should().Equal(["", ""], "nothing is checked while the typing goes on");

        await clock.AdvanceAsync(TimeSpan.FromMilliseconds(150), expectTimers: 4);

        await cut.WaitForAssertionAsync(() => Counts(cut).Should().Equal("1 image needs a description", ""));
    }

    [Fact]
    public async Task AnExistingPostWithAFileNameAsAltText_ShowsTheWarningOnLoad()
    {
        var api = Services.GetRequiredService<FakeBlogApiClient>();
        var id = Guid.CreateVersion7();
        var now = new DateTime(2026, 10, 20, 9, 0, 0, DateTimeKind.Utc);
        api.PostsById[id] = new PostDto(id, "a-post", "A post", null, "Intro.\n\n![architecture.png](/a)\n![](/b)", null, null,
            PostStatus.Published, now, now, now, "author-id", "Author", null, [], null, 1);

        var cut = Render<PostEditPage>(p => p.Add(x => x.Id, id));

        await cut.WaitForAssertionAsync(() =>
            cut.FindAll(".md-alt__line").Select(line => line.TextContent.Trim()).Should().Equal(
                "1 image needs a description (line 3).",
                "1 image has no description (line 4). Leave it empty only if it is decorative."));
    }

    [Fact]
    public async Task WithTheFeedbackTabOpen_TooDeeplyNestedText_LeavesThePageRendered_AndACorrectionWarnsAgain()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 10, 20, 9, 0, 0, TimeSpan.Zero));
        Services.AddSingleton<TimeProvider>(clock);
        Services.GetRequiredService<NavigationManager>().NavigateTo("admin/posts/new?tab=feedback");
        var cut = Render<PostEditPage>();
        cut.FindAll(".markdown-body").Should().BeEmpty("the Preview, which parses the same text, is not the open tab");

        async Task TypeAsync(string text, int timers, params string[] counts)
        {
            cut.Find("textarea[aria-label='Markdown']").Input(text);
            await clock.AdvanceAsync(TimeSpan.FromMilliseconds(150), expectTimers: timers);
            await cut.WaitForAssertionAsync(() => Counts(cut).Should().Equal(counts));
        }

        await TypeAsync("![a.png](/a)", 1, "1 image needs a description", "");
        await TypeAsync(new string('>', 200) + " ![a.png](/a)", 2, "", "");
        await TypeAsync("> ![a.png](/a)", 3, "1 image needs a description", "");
    }

    private static List<string> Counts(IRenderedComponent<PostEditPage> cut) =>
        [.. cut.FindAll(".md-alt [role=status]").Select(status => status.TextContent)];
}
