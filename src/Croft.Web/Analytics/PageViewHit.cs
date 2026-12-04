namespace Croft.Web.Analytics;

/// <summary>A counted page view, captured from the request when the post page was served.</summary>
/// <param name="PostId">The post the page showed.</param>
/// <param name="VisitorIp">The reader's address, or null when the connection had none.</param>
/// <param name="UserAgent">The <c>User-Agent</c> as sent.</param>
/// <param name="Referrer">The <c>Referer</c>, cut to scheme, host and path on the site's own origin.</param>
internal sealed record PageViewHit(Guid PostId, string? VisitorIp, string? UserAgent, string? Referrer);
