using Croft.Web.Options;
using Croft.Web.Telemetry;
using Microsoft.Extensions.Options;

namespace Croft.Web.Analytics;

/// <summary>
/// Counts a page view when a post page is served, from the output cache or not, with no script and no
/// cookie. It runs <c>next</c> first and decides afterwards, when routing, authentication and the page
/// (or the cache) have run, so the user and the status code are final. An exception from <c>next</c>
/// propagates untouched to the exception handler, and nothing is counted.
/// </summary>
/// <remarks>
/// <para>It sits outside the output cache, so cache hits pass through it (the page itself does not run
/// on a hit; the post id comes from the <see cref="PageViewHeader"/> the cache replays), and outside
/// the HEAD handling, so it sees the real method.</para>
/// <para>The checks, in order; the first that fails decides:
/// the method read on entry is GET; the status is 200; the <see cref="PageViewHeader"/> parses as a
/// post id (none of these three records anything); the user is not staff (Admin or Editor; a
/// signed-in user with no role counts); the request is not a prefetch or prerender the browser marked
/// (<c>Sec-Purpose</c> or <c>Purpose</c> containing <c>prefetch</c>, <c>X-Purpose</c> containing
/// <c>preview</c>, <c>X-Moz</c> containing <c>prefetch</c> or <c>prerender</c>); the agent is a
/// reader's (<see cref="ReaderAgent"/>). The last three record
/// <c>croft.web.page_views.skipped</c> with reason staff, prefetch or user_agent.</para>
/// <para>Prerender undercounts: a page prerendered and opened later is not counted. Croft emits no
/// Speculation Rules today; whatever adopts them must revisit this.</para>
/// <para>Do Not Track and Global Privacy Control are not acted on (an owner decision; the privacy text
/// says so).</para>
/// <para>The reader's address is <c>Connection.RemoteIpAddress</c> after the forwarded-headers pass.
/// When it is null the view carries no address and the API falls back to its socket peer, the Web pod.
/// Per-reader counting depends on the documented ingress chain (a layer-4 balancer speaking PROXY
/// protocol to Traefik, which writes X-Forwarded-For): a layer-7 balancer that appends its own address
/// would collapse the counts to one per post per day.</para>
/// <para>The referrer is the request's <c>Referer</c>; one on the site's own origin (the scheme, host
/// and port of <c>Blog:BaseUrl</c>) is cut to scheme, host and path, so a search term in
/// <c>/search?q=…</c> is not kept. Cross-origin referrers are kept as sent.</para>
/// </remarks>
internal sealed class PageViewCountingMiddleware(
    RequestDelegate next,
    PageViewQueue queue,
    PageViewOptions options,
    IOptions<BlogOptions> blogOptions)
{
    private readonly Uri? _siteOrigin =
        Uri.TryCreate(blogOptions.Value.BaseUrl, UriKind.Absolute, out var origin) ? origin : null;

    public async Task InvokeAsync(HttpContext context)
    {
        var isGet = HttpMethods.IsGet(context.Request.Method);

        await next(context);

        if (!isGet
            || context.Response.StatusCode != StatusCodes.Status200OK
            || !Guid.TryParse(context.Response.Headers[PageViewHeader.Name], out var postId))
        {
            return;
        }

        if (context.User.IsInRole("Admin") || context.User.IsInRole("Editor"))
        {
            WebMetrics.PageViewSkippedStaff();
            return;
        }

        var headers = context.Request.Headers;
        if (IsPrefetch(headers))
        {
            WebMetrics.PageViewSkippedPrefetch();
            return;
        }

        var userAgent = headers.UserAgent.Count == 0 ? null : headers.UserAgent.ToString();
        if (!ReaderAgent.IsReader(userAgent, options.ExcludedAgentTokens))
        {
            WebMetrics.PageViewSkippedUserAgent();
            return;
        }

        queue.TryEnqueue(new PageViewHit(
            postId,
            context.Connection.RemoteIpAddress?.ToString(),
            userAgent,
            Referrer(headers.Referer.Count == 0 ? null : headers.Referer.ToString())));
    }

    private static bool IsPrefetch(IHeaderDictionary headers) =>
        Contains(headers, "Sec-Purpose", "prefetch")
        || Contains(headers, "Purpose", "prefetch")
        || Contains(headers, "X-Purpose", "preview")
        || Contains(headers, "X-Moz", "prefetch")
        || Contains(headers, "X-Moz", "prerender");

    private static bool Contains(IHeaderDictionary headers, string name, string token) =>
        headers.TryGetValue(name, out var values) && values.ToString().Contains(token, StringComparison.OrdinalIgnoreCase);

    private string? Referrer(string? referer)
    {
        if (string.IsNullOrEmpty(referer))
        {
            return null;
        }

        return _siteOrigin is not null
            && Uri.TryCreate(referer, UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, _siteOrigin.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Host, _siteOrigin.Host, StringComparison.OrdinalIgnoreCase)
            && uri.Port == _siteOrigin.Port
                ? uri.GetLeftPart(UriPartial.Path)
                : referer;
    }
}
