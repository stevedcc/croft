namespace Croft.Web.Analytics;

/// <summary>
/// Decides whether a user agent is a reader's browser, so that its page view counts. An
/// allow-list of browser-shaped strings minus a short deny list: a pure allow-list can't work,
/// because Googlebot Smartphone, Applebot and the composite iMessage-preview string copy a real
/// Chrome or Safari string and append their own token.
/// </summary>
/// <remarks>
/// <para>A string counts when it starts with <c>Mozilla/5.0 (</c>, contains <c>AppleWebKit/</c>
/// (Chrome, Edge, Safari) or <c>Gecko/</c> (Firefox), and contains none of the built-in tokens or
/// the operator's (case-insensitive). A null, empty or whitespace agent is not a reader: the Web
/// warm-up's plain <see cref="HttpClient"/> sends none.</para>
/// <para>Known limits. Browsers dropped: phones whose model name contains "bot" (Cubot, Fossibot),
/// IE11 (<c>like Gecko</c> with no slash), Opera Mini's <c>Opera/9.80 … Presto/</c>, and text
/// browsers (Lynx, w3m). Operator tokens can only exclude, so these can never be counted back in.
/// (Pale Moon is counted: in its default Firefox-compatibility mode its string keeps
/// <c>Gecko/20100101</c> beside <c>Goanna/</c>; its opt-in native mode drops the Gecko slice and is
/// not counted.)
/// Fetchers counted: any that sends a stock browser string with no token, which the user agent
/// alone cannot exclude. That includes new headless Chrome with a stock agent, Playwright with
/// <c>channel: "chromium"</c>, scanners that impersonate browsers, and on-device link previews
/// (current iMessage builds) that may use the platform's plain browser string. (Signal-Android
/// sends <c>Signal-Android/&lt;version&gt; Android/&lt;sdk&gt;</c> and is not counted.)</para>
/// </remarks>
internal static class ReaderAgent
{
    private static readonly string[] DenyTokens =
        ["bot", "crawl", "spider", "compatible;", "headless", "lighthouse", "preview"];

    /// <summary>Whether <paramref name="userAgent"/> is a reader's browser.</summary>
    /// <param name="userAgent">The request's <c>User-Agent</c>, as sent.</param>
    /// <param name="extraTokens">The operator's tokens (<see cref="PageViewOptions.ExcludedAgentTokens"/>);
    /// they add to the built-in ones.</param>
    public static bool IsReader(string? userAgent, IReadOnlyList<string> extraTokens)
    {
        ArgumentNullException.ThrowIfNull(extraTokens);

        if (string.IsNullOrWhiteSpace(userAgent)
            || !userAgent.StartsWith("Mozilla/5.0 (", StringComparison.Ordinal)
            || !(userAgent.Contains("AppleWebKit/", StringComparison.Ordinal) || userAgent.Contains("Gecko/", StringComparison.Ordinal)))
        {
            return false;
        }

        return !DenyTokens.Any(token => userAgent.Contains(token, StringComparison.OrdinalIgnoreCase))
            && !extraTokens.Any(token => userAgent.Contains(token, StringComparison.OrdinalIgnoreCase));
    }
}
