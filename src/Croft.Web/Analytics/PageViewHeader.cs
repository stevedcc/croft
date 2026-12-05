namespace Croft.Web.Analytics;

/// <summary>
/// The response header a post page carries its post id in. The output cache stores and replays
/// response headers, so the header reaches <see cref="PageViewCountingMiddleware"/> on a cache hit
/// too, where the page itself does not run. The id is public (the API returns it with the post), so
/// the header stays on the response.
/// </summary>
internal static class PageViewHeader
{
    public const string Name = "Croft-Post-Id";
}
