using System.Data.Common;
using System.Net.Http.Headers;
using AwesomeAssertions;
using Croft.Api.Services;
using Croft.Api.Tests.Fixtures;
using Croft.Shared.Contracts;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Croft.Api.Tests;

/// <summary>
/// Brief 22a item 2: the API says how large a post's images are and which widths exist, so that the Web app can offer them.
/// Banners carry <c>Sizes</c> in lists and posts; a post carries <c>Images</c> for the ids its Markdown refers to.
/// </summary>
public class MediaSizesReadTests(PostgresDatabaseFixture fixture) : IClassFixture<PostgresDatabaseFixture>
{
    [Fact]
    public async Task Banners_CarryTheirSizes_InTheListRelatedAndThePost()
    {
        await using var factory = CreateFactory();
        var admin = factory.CreateClient().WithRole("Admin");
        var banner = await UploadAsync(admin, 700, 300);
        var post = await CreatePublishedAsync(admin, "Sizes on banners", "body", banner.Id, "sizes-tag");
        var sibling = await CreatePublishedAsync(admin, "Sizes sibling", "body", null, "sizes-tag");
        await ProcessAsync(factory);
        var anonymous = factory.CreateClient().AsAnonymous();
        var expected = new ImageSizesDto(700, 300, [320, 640]);

        var list = await anonymous.GetFromJsonAsync<PagedResult<PostSummaryDto>>("/api/posts?tagSlug=sizes-tag");
        var related = await anonymous.GetFromJsonAsync<List<PostSummaryDto>>($"/api/posts/{sibling.Slug}/related?count=3");
        var one = await anonymous.GetFromJsonAsync<PostDto>($"/api/posts/{post.Slug}");

        list!.Items.Single(p => p.Id == post.Id).Banner!.Sizes.Should().BeEquivalentTo(expected, o => o.WithStrictOrdering());
        list.Items.Single(p => p.Id == sibling.Id).Banner.Should().BeNull();
        related!.Single(p => p.Id == post.Id).Banner!.Sizes.Should().BeEquivalentTo(expected, o => o.WithStrictOrdering());
        one!.BannerImage!.Sizes.Should().BeEquivalentTo(expected, o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task TheListAndSearch_WithTagsAndBannerVariants_LogNoEfQueryWarning()
    {
        var logs = new LogCollector();
        await using var factory = CreateFactory(logs: logs);
        var admin = factory.CreateClient().WithRole("Admin");
        var banner = await UploadAsync(admin, 700, 300);
        await CreatePublishedAsync(admin, "Quietquery", "quietquery body", banner.Id, "quiet-one", "quiet-two");
        await ProcessAsync(factory);
        var anonymous = factory.CreateClient().AsAnonymous();
        logs.Clear();

        (await anonymous.GetAsync("/api/posts?tagSlug=quiet-one")).EnsureSuccessStatusCode();
        (await anonymous.GetAsync("/api/search?q=quietquery")).EnsureSuccessStatusCode();

        logs.Entries.Where(e => e.Level >= LogLevel.Warning && e.Category == "Microsoft.EntityFrameworkCore.Query")
            .Select(e => e.Message).Should().BeEmpty();
    }

    [Fact]
    public async Task APost_ListsEachOfItsMarkdownsImages_OnceInOrderOfFirstAppearance()
    {
        await using var factory = CreateFactory();
        var admin = factory.CreateClient().WithRole("Admin");
        var first = await UploadAsync(admin, 700, 300);
        var second = await UploadAsync(admin, 300, 100);
        var unprocessedLater = Guid.NewGuid();
        var markdown = $"""
            ![b]({second.Url})

            ![a]({first.Url}) and again ![a]({first.Url})

            ![gone](/api/media/{unprocessedLater}) ![elsewhere](https://example.com/picture.png)
            """;
        var post = await CreatePublishedAsync(admin, "Body images", markdown, null);
        await ProcessAsync(factory);

        var read = await factory.CreateClient().AsAnonymous().GetFromJsonAsync<PostDto>($"/api/posts/{post.Slug}");

        read!.Images.Should().BeEquivalentTo(
            [
                new PostImageDto(second.Id, new ImageSizesDto(300, 100, [])),
                new PostImageDto(first.Id, new ImageSizesDto(700, 300, [320, 640])),
            ],
            o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task ACachedPublicRead_ShowsTheVariants_AfterTheyAreMade()
    {
        await using var factory = CreateFactory();
        var admin = factory.CreateClient().WithRole("Admin");
        var banner = await UploadAsync(admin, 700, 300);
        var post = await CreatePublishedAsync(admin, "Cached then processed", $"![a]({banner.Url})", banner.Id);
        var anonymous = factory.CreateClient().AsAnonymous();

        var before = await anonymous.GetFromJsonAsync<PostDto>($"/api/posts/{post.Slug}");
        before!.BannerImage!.Sizes.Should().BeNull();
        before.Images.Should().BeEmpty();
        await ProcessAsync(factory);
        var after = await anonymous.GetFromJsonAsync<PostDto>($"/api/posts/{post.Slug}");

        after!.BannerImage!.Sizes!.VariantWidths.Should().Equal(320, 640);
        after.Images.Should().ContainSingle().Which.Id.Should().Be(banner.Id);
    }

    [Fact]
    public async Task APostRead_CostsAtMostOneMoreQuery_ForItsImages_AndNoneWithoutImages()
    {
        var recorder = new CommandCounter();
        await using var factory = CreateFactory(recorder);
        var admin = factory.CreateClient().WithRole("Admin");
        var banner = await UploadAsync(admin, 700, 300);
        var first = await UploadAsync(admin, 700, 300);
        var second = await UploadAsync(admin, 700, 300);
        var plain = await CreatePublishedAsync(admin, "Cost neither", "body", null);
        var bannerOnly = await CreatePublishedAsync(admin, "Cost banner", "body", banner.Id);
        var both = await CreatePublishedAsync(admin, "Cost both", $"![a]({first.Url}) ![b]({second.Url})", banner.Id);
        await ProcessAsync(factory);
        var anonymous = factory.CreateClient().AsAnonymous();

        async Task<int> CostAsync(string slug)
        {
            recorder.Reset();
            (await anonymous.GetAsync($"/api/posts/{slug}")).EnsureSuccessStatusCode();
            return recorder.Count;
        }

        // The count a post without any image cost before brief 22a, measured with this same test: the post and the tags' post counts
        // (a category would add its own count query).
        const int today = 2;
        (await CostAsync(plain.Slug)).Should().Be(today);
        (await CostAsync(bannerOnly.Slug)).Should().Be(today + 1);
        (await CostAsync(both.Slug)).Should().Be(today + 1, "the banner's sizes and the body images' come from one query");
    }

    private BlogApiFactory CreateFactory(DbCommandInterceptor? interceptor = null, LogCollector? logs = null)
    {
        var storage = Path.Combine(Path.GetTempPath(), $"blog-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(storage);
        // The variants are made by the explicit calls, not by the background loop at the same time.
        return new BlogApiFactory(fixture.ConnectionString, storage,
            configureServices: services =>
            {
                services.RemoveAll<IHostedService>();
                if (logs is not null)
                    services.AddSingleton<ILoggerProvider>(logs);
            }, commandInterceptor: interceptor);
    }

    private static Task ProcessAsync(BlogApiFactory factory) =>
        factory.Services.GetRequiredService<MediaVariantService>().ProcessPendingAsync();

    private static async Task<MediaAssetDto> UploadAsync(HttpClient admin, int width, int height)
    {
        using var photo = VariantImages.Photo(width, height);
        var file = new ByteArrayContent(VariantImages.Png(photo));
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        var response = await admin.PostAsync("/api/media", new MultipartFormDataContent { { file, "file", "picture.png" } });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<MediaAssetDto>())!;
    }

    private static async Task<PostDto> CreatePublishedAsync(HttpClient admin, string title, string markdown, Guid? banner, params string[] tags)
    {
        var created = await admin.PostAsJsonAsync("/api/posts",
            new CreatePostRequest(title, markdown, BannerImageId: banner, Tags: tags));
        created.EnsureSuccessStatusCode();
        var post = (await created.Content.ReadFromJsonAsync<PostDto>())!;
        (await admin.PostAsJsonAsync($"/api/posts/{post.Id}/publish", new PublishRequest(DateTime.UtcNow.AddMinutes(-1)))).EnsureSuccessStatusCode();
        return post;
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public void Reset() => Interlocked.Exchange(ref _count, 0);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _count);
            return ValueTask.FromResult(result);
        }
    }
}
