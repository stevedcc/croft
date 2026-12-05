using AwesomeAssertions;
using Croft.Web.Analytics;
using Microsoft.Extensions.Configuration;

namespace Croft.Web.Tests.Analytics;

/// <summary>
/// Which user agents count as a reader: browser-shaped strings (<c>Mozilla/5.0 (</c> plus a
/// WebKit or Gecko engine token), minus the built-in deny tokens and the operator's own. Each row
/// names its source; the not-counted rows name every rule they fail.
/// </summary>
public class ReaderAgentTests
{
    private const string Firefox = "Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0";

    private const string AndroidChrome =
        "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36";

    private const string Chrome =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    public static TheoryData<string?, bool> Agents => new()
    {
        // Counted.
        // Firefox desktop, Mozilla's documented format (developer.mozilla.org, "Firefox user agent string reference").
        { Firefox, true },
        // Chrome desktop with the reduced UA (developer.chrome.com, "User-Agent reduction").
        { Chrome, true },
        // Edge appends Edg/ to the Chrome string (learn.microsoft.com, "Detect Microsoft Edge from your website").
        { Chrome + " Edg/131.0.0.0", true },
        // Android Chrome with the reduced UA ("Android 10; K", developer.chrome.com, "User-Agent reduction").
        { AndroidChrome, true },
        // Samsung Internet (developer.samsung.com, "Samsung Internet for Android user agent string").
        { "Mozilla/5.0 (Linux; Android 14; SM-S928B) AppleWebKit/537.36 (KHTML, like Gecko) SamsungBrowser/27.0 Chrome/125.0.0.0 Mobile Safari/537.36", true },
        // iPhone Safari (developer.apple.com, Safari's user agent on iOS 18).
        { "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1", true },
        // Firefox on iOS (WebKit, FxiOS token; developer.mozilla.org, "Firefox user agent string reference").
        { "Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) FxiOS/133.0 Mobile/15E148 Safari/605.1.15", true },
        // Pale Moon in its default Firefox-compatibility mode keeps a Gecko/20100101 slice beside
        // Goanna/ (palemoon.org/support/prefs-advanced-general, "Advanced preferences: General").
        { "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:102.0) Gecko/20100101 Goanna/6.7 Firefox/102.0 PaleMoon/33.5.0", true },

        // Not counted.
        // Mastodon's FetchLinkCardService: "#{Mastodon::Version.user_agent} Bot" (mastodon/mastodon,
        // app/services/fetch_link_card_service.rb; lib/mastodon/version.rb). Rules 1, 3.
        { "Mastodon/4.3.2 (http.rb/5.2.0; +https://mastodon.social/) Bot", false },
        // Bluesky Cardy B (bluesky-social/social-app#6521). Rules 1, 3.
        { "Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; Bluesky Cardyb/1.1; +mailto:support@bsky.app) Chrome/W.X.Y.Z Safari/537.36", false },
        // Slack (api.slack.com/robots). Rules 1, 3.
        { "Slackbot-LinkExpanding 1.0 (+https://api.slack.com/robots)", false },
        // Discord (support.discord.com, "About Discord Link Previews and the Discordbot"). Rules 2, 3.
        { "Mozilla/5.0 (compatible; Discordbot/2.0; +https://discordapp.com)", false },
        // X's card crawler (developer.x.com, "Cards: troubleshooting"; as widely logged). Rules 1, 3.
        { "Twitterbot/1.0", false },
        // Facebook (developers.facebook.com, "The Facebook Crawler"). Rule 1.
        { "facebookexternalhit/1.1 (+http://www.facebook.com/externalhit_uatext.php)", false },
        // Telegram's link preview fetcher (radar.cloudflare.com/bots/directory/telegrambot). Rules 1, 3.
        { "TelegramBot (like TwitterBot)", false },
        // WhatsApp's link preview fetcher: WhatsApp/2.x.x.x (developers.facebook.com, WhatsApp
        // Business Platform "Link previews"). Rule 1.
        { "WhatsApp/2.23.20.0", false },
        // LinkedIn's crawler (as widely logged; linkedin.com/robots.txt names LinkedInBot). Rules 1, 3.
        { "LinkedInBot/1.0 (compatible; Mozilla/5.0; Apache-HttpClient +http://www.linkedin.com)", false },
        // Googlebot desktop (developers.google.com, "Google's common crawlers"). Rules 1, 3.
        { "Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; Googlebot/2.1; +http://www.google.com/bot.html) Chrome/131.0.6778.204 Safari/537.36", false },
        // Googlebot Smartphone (developers.google.com, "Google's common crawlers"). Rule 3, through
        // both "compatible;" and "bot".
        { "Mozilla/5.0 (Linux; Android 6.0.1; Nexus 5X Build/MMB29P) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.6778.204 Mobile Safari/537.36 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)", false },
        // bingbot (bing.com/webmasters, "Which crawlers does Bing use?"). Rules 1, 3.
        { "Mozilla/5.0 AppleWebKit/537.36 (KHTML, like Gecko; compatible; bingbot/2.0; +http://www.bing.com/bingbot.htm) Chrome/131.0.0.0 Safari/537.36", false },
        // BingPreview (as widely logged). Rule 3, "preview".
        { "Mozilla/5.0 (Windows NT 6.1; WOW64) AppleWebKit/534+ (KHTML, like Gecko) BingPreview/1.0b", false },
        // Applebot, the desktop example on support.apple.com/en-us/119829 ("About Applebot", read
        // 2026-12-04). Rule 3, "bot" only.
        { "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.4 Safari/605.1.15 (Applebot/0.1; +http://www.apple.com/go/applebot)", false },
        // The composite iMessage link-preview string, as widely reported (frozen since iOS 9;
        // 24ways.org, "Microbrowsers are everywhere"). Rule 3, "bot" only.
        { "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_11_1) AppleWebKit/601.2.4 (KHTML, like Gecko) Version/9.0.1 Safari/601.2.4 facebookexternalhit/1.1 Facebot Twitterbot/1.0", false },
        // Headless Chromium (chromium.org, headless mode's default UA). Rule 3.
        { "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/131.0.0.0 Safari/537.36", false },
        // PageSpeed Insights appends Chrome-Lighthouse (developers.google.com, "Google's special-case crawlers"). Rule 3.
        { AndroidChrome + " Chrome-Lighthouse", false },
        // Tools, their default agents (curl, python-requests, k6 docs). Rule 1.
        { "curl/8.11.1", false },
        { "python-requests/2.32.3", false },
        { "k6/0.55.0 (https://k6.io/)", false },
        // No agent at all (the warm-up's plain HttpClient sends none).
        { null, false },
        { "", false },
        { "   ", false },
    };

    [Theory]
    [MemberData(nameof(Agents))]
    public void IsReader_DecidesByTheBrowserShapeAndTheDenyTokens(string? userAgent, bool expected)
    {
        ReaderAgent.IsReader(userAgent, []).Should().Be(expected, because: $"the agent is \"{userAgent}\"");
    }

    [Fact]
    public void AnOperatorToken_DropsABrowserShapedAgentThatContainsIt()
    {
        const string cubot = "Mozilla/5.0 (Android 14; Mobile; Cubot P80; rv:133.0) Gecko/133.0 Firefox/133.0";

        ReaderAgent.IsReader(cubot, ["Cubot"]).Should().BeFalse();
        ReaderAgent.IsReader(cubot, ["cubot"]).Should().BeFalse(because: "operator tokens match without regard to case");
        ReaderAgent.IsReader(cubot, []).Should().BeFalse(
            because: "\"Cubot\" contains the built-in \"bot\": a known limit that operator tokens cannot undo");

        // Cubot is dropped by "bot" anyway, so the operator token's own effect needs a model name
        // that no built-in token matches.
        const string fetcher = "Mozilla/5.0 (Android 14; Mobile; ExampleFetch P1; rv:133.0) Gecko/133.0 Firefox/133.0";

        ReaderAgent.IsReader(fetcher, []).Should().BeTrue(because: "without the operator token the string is a browser's");
        ReaderAgent.IsReader(fetcher, ["ExampleFetch"]).Should().BeFalse();
        ReaderAgent.IsReader(fetcher, ["examplefetch"]).Should().BeFalse(because: "operator tokens match without regard to case");
        ReaderAgent.IsReader(Firefox, ["ExampleFetch"]).Should().BeTrue(because: "the token drops only strings that contain it");
    }

    [Fact]
    public void TheBuiltInTokens_StillApply_WithOrWithoutOperatorTokens()
    {
        const string headless =
            "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) HeadlessChrome/131.0.0.0 Safari/537.36";

        ReaderAgent.IsReader(headless, []).Should().BeFalse();
        ReaderAgent.IsReader(headless, ["Cubot"]).Should().BeFalse(because: "operator tokens add to the built-in ones, never replace them");
    }

    [Fact]
    public void TheOptions_BindTrimmedNonBlankTokens_ThroughTheStartupCode()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Croft:Web:PageViews:ExcludedAgentTokens:0"] = "  Cubot ",
                ["Croft:Web:PageViews:ExcludedAgentTokens:1"] = "  ",
            })
            .Build();

        PageViewOptions.Read(configuration).ExcludedAgentTokens.Should().Equal("Cubot");
    }

    [Fact]
    public void TheOptions_DefaultToNoOperatorTokens()
    {
        var configuration = new ConfigurationBuilder().Build();

        PageViewOptions.Read(configuration).ExcludedAgentTokens.Should().BeEmpty();
    }
}
