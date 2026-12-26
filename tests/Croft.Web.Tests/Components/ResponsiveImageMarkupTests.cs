using System.Globalization;
using Croft.Shared.Contracts;
using Croft.Shared.Enums;
using Croft.Web.Components;
using Croft.Web.Components.Pages;
using Croft.Web.Components.Pages.Editor;
using Croft.Web.Services;
using AwesomeAssertions;
using Bunit;
using Microsoft.Extensions.DependencyInjection;

namespace Croft.Web.Tests.Components;

/// <summary>
/// Brief 22a item 3: the markup that lets the browser pick a variant. The expected <c>srcset</c> and <c>sizes</c> strings are written
/// out in full: they are the contract with the browser, one per surface.
/// </summary>
public class ResponsiveImageMarkupTests : BlogBunitContext
{
    private static readonly Guid Banner = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Chart = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime When = new(2026, 10, 2, 9, 0, 0, DateTimeKind.Utc);
    private static readonly string Url = $"/api/media/{Banner}";

    // 2400 x 1030: wider than 2048, so the original is not offered.
    private static readonly ImageSizesDto Wide = new(2400, 1030, [320, 640, 960, 1280, 1600, 2048]);

    private static string WideSrcSet => string.Join(", ", Wide.VariantWidths.Select(w => $"{Url}/{w}.webp {w}w"));

    [Theory]
    [InlineData(ImageSurface.FeaturedCard,
        "(max-width: 959.98px) max(100vw - 32px, min(75vw - 24px, 420px) * 2.3301), max(min(100vw - 56px, clamp(1280px, 1280px + (100vw - 1440px) * 3 / 14, 1520px)), 420px * 2.3301)", null, "high")]
    [InlineData(ImageSurface.ListCard,
        "(max-width: 959.98px) max(34vw, 232px * 2.3301), max(min(34vw, 436px), 190px * 2.3301)", null, null)]
    [InlineData(ImageSurface.PostHero,
        "(max-width: 959.98px) max(100vw - 32px, 300px * 2.3301), max(min(100vw - 56px, clamp(1280px, 1280px + (100vw - 1440px) * 3 / 14, 1520px)), 400px * 2.3301)", null, "high")]
    [InlineData(ImageSurface.RelatedThumbnail,
        "(max-width: 959.98px) max(100vw - 32px, (56.25vw - 18px) * 2.3301), max(270px, 152px * 2.3301)", "lazy", null)]
    public void EachBannerSurface_OffersTheVariants_WithItsOwnSizes(ImageSurface surface, string sizes, string? loading, string? priority)
    {
        var img = RenderBanner(surface, Wide).Find("img");

        img.GetAttribute("src").Should().Be(Url, "the original stays the source for old browsers");
        img.GetAttribute("srcset").Should().Be(WideSrcSet);
        img.GetAttribute("sizes").Should().Be(sizes);
        img.GetAttribute("width").Should().Be("2400");
        img.GetAttribute("height").Should().Be("1030");
        img.GetAttribute("loading").Should().Be(loading);
        img.GetAttribute("fetchpriority").Should().Be(priority);
    }

    [Fact]
    public void TheOriginal_IsOffered_WhenItIsAtMost2048Wide()
    {
        var img = RenderBanner(ImageSurface.PostHero, new ImageSizesDto(2048, 1000, [320, 640])).Find("img");

        img.GetAttribute("srcset").Should().Be($"{Url}/320.webp 320w, {Url}/640.webp 640w, {Url} 2048w");
    }

    [Fact]
    public void TheRatio_IsWrittenWithAPoint_UnderAGermanCulture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            RenderBanner(ImageSurface.PostHero, Wide).Find("img").GetAttribute("sizes").Should().Contain("300px * 2.3301)");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void WithoutVariants_ThereIsNoSrcSet_ButTheSizeStays()
    {
        var img = RenderBanner(ImageSurface.RelatedThumbnail, new ImageSizesDto(300, 200, [])).Find("img");

        img.HasAttribute("srcset").Should().BeFalse();
        img.HasAttribute("sizes").Should().BeFalse();
        img.GetAttribute("width").Should().Be("300");
        img.GetAttribute("height").Should().Be("200");
        img.GetAttribute("loading").Should().Be("lazy");
    }

    [Fact]
    public void WithUnknownSizes_NothingIsAdded_AndAThumbnailIsNotLazy()
    {
        var thumbnail = RenderBanner(ImageSurface.RelatedThumbnail, null).Find("img");
        var hero = RenderBanner(ImageSurface.PostHero, null).Find("img");

        foreach (var attribute in (string[])["srcset", "sizes", "width", "height", "loading"])
        {
            thumbnail.HasAttribute(attribute).Should().BeFalse(attribute);
        }

        hero.GetAttribute("fetchpriority").Should().Be("high", "the hero is still the page's main image");
    }

    [Fact]
    public void TheCards_AndTheThumbnail_UseTheirSurfaces()
    {
        var summary = new PostSummaryDto(Guid.NewGuid(), "one", "One", null, null, "Summary.", 5, PostStatus.Published, When, When,
            "An Author", null, [], new BannerRefDto(Url, null, Wide), null, null);

        var featured = Render<PostCard>(p => p.Add(x => x.Post, summary).Add(x => x.Variant, PostCardVariant.Featured)).Find("img");
        var list = Render<PostCard>(p => p.Add(x => x.Post, summary).Add(x => x.Variant, PostCardVariant.List)).Find("img");
        var related = Render<RelatedPosts>(p => p.Add(x => x.Items, (IReadOnlyList<PostSummaryDto>)[summary])).Find("img");

        featured.GetAttribute("sizes").Should().Contain("420px * 2.3301");
        list.GetAttribute("sizes").Should().Contain("190px * 2.3301");
        related.GetAttribute("sizes").Should().Contain("152px * 2.3301");
    }

    [Fact]
    public void ABodyImage_GetsTheVariants_TheSizes_AndIsLazyUnderABanner()
    {
        var html = Render($"![Chart]({ChartUrl} \"A title\")\n\n[![linked]({ChartUrl})](https://example.com)", hasBanner: true,
            new PostImageDto(Chart, new ImageSizesDto(1000, 500, [320, 640])));

        var images = html.QuerySelectorAll("img");
        images.Should().HaveCount(2);
        foreach (var img in images)
        {
            img.GetAttribute("src").Should().Be(ChartUrl);
            img.GetAttribute("srcset").Should().Be($"{ChartUrl}/320.webp 320w, {ChartUrl}/640.webp 640w, {ChartUrl} 1000w");
            img.GetAttribute("sizes").Should().Be("(max-width: 959.98px) min(100vw - 32px, 1000px), min(100vw - 56px, clamp(800px, 800px + (100vw - 1440px) * 3 / 20, 968px), 1000px)");
            img.GetAttribute("width").Should().Be("1000");
            img.GetAttribute("height").Should().Be("500");
            img.GetAttribute("loading").Should().Be("lazy");
        }

        images[0].GetAttribute("alt").Should().Be("Chart");
        images[0].GetAttribute("title").Should().Be("A title");
        html.QuerySelector("a img")!.GetAttribute("alt").Should().Be("linked");
    }

    [Fact]
    public void WithoutABanner_TheFirstOwnImageStaysEager()
    {
        var second = Guid.NewGuid();
        var html = Render($"![outside](https://example.com/a.png)\n\n![a]({ChartUrl})\n\n![b](/api/media/{second})", hasBanner: false,
            new PostImageDto(Chart, new ImageSizesDto(1000, 500, [320])), new PostImageDto(second, new ImageSizesDto(200, 100, [])));

        var images = html.QuerySelectorAll("img");
        images.Select(i => i.GetAttribute("loading")).Should().Equal(null, null, "lazy");
        images[2].HasAttribute("srcset").Should().BeFalse("no variants");
        images[2].GetAttribute("width").Should().Be("200");
    }

    [Fact]
    public void WithoutABanner_AFirstOwnImageOfUnknownSize_StaysEager_AndTheNextKnownOneIsLazy()
    {
        var html = Render($"![new](/api/media/{Guid.NewGuid()})\n\n![a]({ChartUrl})", hasBanner: false,
            new PostImageDto(Chart, new ImageSizesDto(1000, 500, [320])));

        var images = html.QuerySelectorAll("img");
        images.Select(i => i.GetAttribute("loading")).Should().Equal(null, "lazy");
    }

    [Theory]
    [InlineData("https://example.com/api/media/22222222-2222-2222-2222-222222222222")]
    [InlineData("/api/media/22222222-2222-2222-2222-222222222222?x=1")]
    [InlineData("/api/media/33333333-3333-3333-3333-333333333333")]
    public void AnImage_ThatIsNotExactlyAnOwnImageOfKnownSize_IsLeftAlone(string url)
    {
        var html = Render($"![a]({url})", hasBanner: true, new PostImageDto(Chart, new ImageSizesDto(1000, 500, [320])));

        var img = html.QuerySelector("img")!;
        img.Attributes.Select(a => a.Name).Should().BeEquivalentTo("src", "alt");
    }

    [Fact]
    public async Task ThePostPage_PassesThePostsImages_AndTheHeroItsSizes()
    {
        var post = Post(PostKind.Post, withBanner: true);
        Setup(api => api.PostsById[post.Id] = post);

        var cut = Render<Post>(p => p.Add(x => x.Slug, post.Slug));
        await cut.WaitForAssertionAsync(() => cut.Find(".markdown-body img"));

        cut.Find(".post-hero img").GetAttribute("sizes").Should().Contain("400px * 2.3301");
        var body = cut.Find(".markdown-body img");
        body.GetAttribute("srcset").Should().Contain($"{ChartUrl}/320.webp 320w");
        body.GetAttribute("loading").Should().Be("lazy", "the post has a banner");
    }

    [Fact]
    public async Task AStaticPage_PassesItsImages_AndKeepsTheFirstEager()
    {
        var page = Post(PostKind.Page, withBanner: false);
        Setup(api => api.Pages.Add(page));

        var cut = Render<StaticPage>(p => p.Add(x => x.Slug, page.Slug));
        await cut.WaitForAssertionAsync(() => cut.Find(".markdown-body img"));

        var body = cut.Find(".markdown-body img");
        body.GetAttribute("width").Should().Be("1000");
        body.HasAttribute("loading").Should().BeFalse();
    }

    [Fact]
    public async Task TheDraftReview_PassesThePostsImages()
    {
        var post = Post(PostKind.Post, withBanner: false) with { Status = PostStatus.Draft };
        Setup(api => api.PostsById[post.Id] = post);

        var cut = Render<DraftReviewPage>(p => p.Add(x => x.Slug, post.Slug));
        await cut.WaitForAssertionAsync(() => cut.Find(".markdown-body img"));

        cut.Find(".markdown-body img").GetAttribute("width").Should().Be("1000");
    }

    private static string ChartUrl => $"/api/media/{Chart}";

    private IRenderedComponent<BannerOrFallback> RenderBanner(ImageSurface surface, ImageSizesDto? sizes) =>
        Render<BannerOrFallback>(p => p.Add(x => x.Banner, new BannerRefDto(Url, "alt", sizes)).Add(x => x.Surface, surface));

    private static AngleSharp.Dom.IElement Render(string markdown, bool hasBanner, params PostImageDto[] images)
    {
        var html = new MarkdownRenderer().Render(markdown, new MarkdownRenderOptions { Images = images, HasBanner = hasBanner }).Html;
        return new AngleSharp.Html.Parser.HtmlParser().ParseDocument(html).Body!;
    }

    private void Setup(Action<FakeBlogApiClient> seed)
    {
        var api = new FakeBlogApiClient();
        seed(api);
        Services.AddSingleton<IBlogApiClient>(api);
        Services.AddSingleton<IMarkdownRenderer>(new MarkdownRenderer());
    }

    private static PostDto Post(PostKind kind, bool withBanner) => new(
        Guid.CreateVersion7(), "responsive", "Responsive", null, $"![chart]({ChartUrl})", null, null, PostStatus.Published, When, When, When,
        "author-id", "Alice Author",
        withBanner ? new MediaAssetDto(Banner, "b.png", "b.png", "image/png", Url, MediaAssetScope.Global, null, null, Wide) : null,
        [], null, 1, Kind: kind, Images: [new PostImageDto(Chart, new ImageSizesDto(1000, 500, [320]))]);
}
