using AwesomeAssertions;
using Bunit;
using Croft.Web.Components.Pages.Admin;
using Croft.Web.Services;
using Microsoft.AspNetCore.Components.Forms;

namespace Croft.Web.Tests.Components;

/// <summary>Brief 21c (issue #176): what the editor inserts for an image.</summary>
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
}
