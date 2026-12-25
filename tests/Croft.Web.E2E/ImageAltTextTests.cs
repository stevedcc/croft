using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Croft.Shared.Contracts;

namespace Croft.Web.E2E;

/// <summary>
/// Brief 21c item 1 (issue #176): an inserted image asks for its alt text. Without stored alt text the
/// editor inserts a placeholder and selects it, so typing replaces it; the textarea keeps the focus
/// after the library dialog, and an upload takes it only from the file input or the page body.
/// </summary>
[Parallelizable(ParallelScope.Fixtures)]
public class ImageAltTextTests : WebTest
{
    private const string Placeholder = "describe this image";

    private static readonly string TestImage = Path.Combine(AppContext.BaseDirectory, "test-image.png");

    private ILocator Markdown => Page.GetByLabel("Markdown");

    private ILocator TitleField => Page.GetByLabel("Title", new PageGetByLabelOptions { Exact = true });

    private ILocator FileInput => Page.GetByLabel("Upload inline image");

    [Test]
    public async Task UploadedImage_HasThePlaceholderSelected_AndWhatIsTypedIsTheAltOfThePublishedImage()
    {
        await NewPostAsync("before after");
        await PutCaretAsync(7);
        await FileInput.FocusAsync();

        await FileInput.SetInputFilesAsync(TestImage);

        await ExpectValueAsync(new Regex($@"^before !\[{Placeholder}\]\(/api/media/[0-9a-f-]{{36}}\)after$"));
        await Expect(Markdown).ToBeFocusedAsync();
        await ExpectSelectionAsync(9, 9 + Placeholder.Length);

        var alt = $"A red square {Guid.NewGuid():N}";
        await Page.Keyboard.TypeAsync(alt);

        await AssertPublishedImageHasAltAsync(alt);
    }

    [Test]
    public async Task UploadWithNothingFocused_TakesTheFocus_AndSelectsThePlaceholder()
    {
        await NewPostAsync("text ");
        await PutCaretAsync(5);
        await Markdown.BlurAsync();

        await FileInput.SetInputFilesAsync(TestImage);

        await Expect(Markdown).ToBeFocusedAsync();
        await ExpectSelectionAsync(7, 7 + Placeholder.Length);
    }

    [Test]
    public async Task UploadWhileTheAuthorIsInAnotherField_LeavesTheFocusThere()
    {
        await NewPostAsync("text ");
        await PutCaretAsync(5);
        await TitleField.FocusAsync();

        await FileInput.SetInputFilesAsync(TestImage);

        await ExpectValueAsync(new Regex($@"^text !\[{Placeholder}\]"));
        await Expect(TitleField).ToBeFocusedAsync();
        await ExpectSelectionAsync(7, 7 + Placeholder.Length);
    }

    [Test]
    public async Task UploadWhileTheAuthorIsInTheTextarea_PutsTheCaretAfterTheImage_SelectingNothing()
    {
        await NewPostAsync("text ");
        await PutCaretAsync(5);

        await FileInput.SetInputFilesAsync(TestImage);

        await ExpectValueAsync(new Regex($@"^text !\[{Placeholder}\]"));
        await Expect(Markdown).ToBeFocusedAsync();
        var length = (await Markdown.InputValueAsync()).Length;
        await ExpectSelectionAsync(length, length);
    }

    [Test]
    public async Task LibraryImageWithoutAltText_HasThePlaceholderSelected_AndWhatIsTypedIsTheAltOfThePublishedImage()
    {
        var name = await SeedLibraryImageAsync(altText: null);
        await NewPostAsync("before after");
        await PutCaretAsync(7);

        await PickFromLibraryAsync(name);

        await Expect(Markdown).ToBeFocusedAsync();
        await ExpectValueAsync(new Regex($@"^before !\[{Placeholder}\]\(/api/media/[0-9a-f-]{{36}}\)after$"));
        await ExpectSelectionAsync(9, 9 + Placeholder.Length);

        var alt = $"A library picture {Guid.NewGuid():N}";
        await Page.Keyboard.TypeAsync(alt);

        await AssertPublishedImageHasAltAsync(alt);
    }

    [Test]
    public async Task LibraryImageWithAltText_IsInsertedWithIt_AndTheTextareaHasTheFocusAfterTheImage()
    {
        var name = await SeedLibraryImageAsync(altText: "Stored [alt] text");
        await NewPostAsync("before after");
        await PutCaretAsync(7);

        await PickFromLibraryAsync(name);

        await Expect(Markdown).ToBeFocusedAsync();
        await ExpectValueAsync(new Regex(@"^before !\[Stored \\\[alt\\\] text\]\(/api/media/[0-9a-f-]{36}\)after$"));
        var caret = (await Markdown.InputValueAsync()).Length - "after".Length;
        await ExpectSelectionAsync(caret, caret);
        await AssertPublishedImageHasAltAsync("Stored [alt] text");
    }

    [Test]
    public async Task CancellingTheLibraryDialog_LeavesTheFocusInTheTextarea_WithItsCaret()
    {
        await NewPostAsync("before after");
        await PutCaretAsync(7);
        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Insert from library" }).ClickAsync();
        var dialog = Page.Locator(".mud-dialog");

        await dialog.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Cancel" }).ClickAsync();

        await Expect(dialog).ToHaveCountAsync(0);
        await Expect(Markdown).ToBeFocusedAsync();
        await ExpectSelectionAsync(7, 7);
        await Expect(Markdown).ToHaveValueAsync("before after");
    }

    [Test]
    public async Task BoldButton_StillReplacesTheSelection_AndPutsTheCaretAfterIt()
    {
        await NewPostAsync("a word c");
        await Markdown.EvaluateAsync("el => { el.focus(); el.setSelectionRange(2, 6); }");

        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Bold" }).ClickAsync();

        await Expect(Markdown).ToHaveValueAsync("a **bold** c");
        await ExpectSelectionAsync(10, 10);
    }

    private async Task NewPostAsync(string body)
    {
        await LoginAsync("admin@example.com", "password");
        await OpenNewPostEditorAsync();
        await TitleField.FillAsync($"Alt text {Guid.NewGuid():N}");
        await TitleField.BlurAsync();
        await Markdown.FillAsync(body);
    }

    private async Task PutCaretAsync(int position) =>
        await Markdown.EvaluateAsync("(el, at) => { el.focus(); el.setSelectionRange(at, at); }", position);

    private Task ExpectValueAsync(Regex value) => Expect(Markdown).ToHaveValueAsync(value);

    private async Task ExpectSelectionAsync(int start, int end)
    {
        await Page.WaitForFunctionAsync(
            "([start, end]) => { const t = document.querySelector('.md-editor__textarea'); return t.selectionStart === start && t.selectionEnd === end; }",
            new[] { start, end }, new PageWaitForFunctionOptions { Timeout = 5000 });
    }

    /// <summary>An image in the global library, uploaded through the API under a name of its own.</summary>
    private async Task<string> SeedLibraryImageAsync(string? altText)
    {
        var name = $"alt-{Guid.NewGuid():N}.png";
        using var client = MockIdpApi.CreateClient();
        var token = await MockIdpApi.GetAdminAccessTokenAsync(client);
        var id = await MockIdpApi.UploadImageAsync(client, ApiUrl, name, await File.ReadAllBytesAsync(TestImage), token);
        if (altText is not null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"{ApiUrl}/api/media/{id}")
            {
                Content = JsonContent.Create(new UpdateMediaRequest(altText)),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request);
            response.EnsureSuccessStatusCode();
        }

        return name;
    }

    /// <summary>Picks the image through the dialog and returns once the picker is gone from the DOM.</summary>
    private async Task PickFromLibraryAsync(string name)
    {
        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Insert from library" }).ClickAsync();
        var dialog = Page.Locator(".mud-dialog");
        // The filter is applied by an event, and one sent while the dialog is still mounting is dropped: wait for the listing first.
        await Expect(dialog.Locator(".media-tile").First).ToBeVisibleAsync();
        var search = dialog.GetByRole(AriaRole.Textbox, new LocatorGetByRoleOptions { Name = "Search filenames" });
        await search.FillAsync(name);
        await search.PressAsync("Enter");

        await dialog.Locator(".media-tile", new LocatorLocatorOptions { HasText = name }).Locator(".media-tile__pick").ClickAsync();

        await Expect(dialog).ToHaveCountAsync(0);
    }

    private async Task AssertPublishedImageHasAltAsync(string alt)
    {
        await Page.GetByRole(AriaRole.Button, new PageGetByRoleOptions { Name = "Publish now" }).ClickAsync();
        await Page.WaitForURLAsync(
            url => url.StartsWith($"{BaseUrl}/admin/posts/") && url.EndsWith("/edit"),
            new PageWaitForURLOptions { Timeout = 15000 });
        var slug = await SlugForPostAsync(PostIdFromEditorUrl());

        await Page.GotoAsync($"{BaseUrl}/post/{slug}");

        var image = Page.Locator(".markdown-body img");
        await Expect(image).ToHaveAttributeAsync("alt", alt);
        await AssertImageLoadsAsync(image);
    }
}
