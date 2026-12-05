using System.Net;
using System.Text.Json;
using System.Threading.Channels;

namespace Croft.Web.Tests.Analytics;

/// <summary>
/// Sits on the "BlogApi" client in front of the stub API. It answers the page-view POST itself (204 by
/// default, or what <see cref="Respond"/> scripts: a status, an exception, a hold) and writes each one
/// to <see cref="Forwards"/>, so a test waits on the channel and the stub's unlocked request list is
/// touched only by the request path. Every other call goes on to the stub; the post reads
/// (<c>GET /api/posts/{slug}</c>) are counted on the way.
/// </summary>
internal sealed class PageViewCapture : DelegatingHandler
{
    /// <summary>The API's page-view endpoint, the path the Web forwards views to.</summary>
    public const string ApiPath = "/api/analytics/pageview";

    private readonly Channel<ForwardedView> _forwards = Channel.CreateUnbounded<ForwardedView>();
    private readonly Lock _gate = new();
    private readonly Dictionary<string, int> _postReads = [];
    private int _views;

    /// <summary>Answers the n-th page-view POST (1-based). Null: 204.</summary>
    public Func<int, CancellationToken, Task<HttpResponseMessage>>? Respond { get; init; }

    /// <summary>The page-view POSTs, in the order they arrived (written before they are answered).</summary>
    public ChannelReader<ForwardedView> Forwards => _forwards.Reader;

    /// <summary>How many times the API was asked for the post <paramref name="slug"/>.</summary>
    public int PostReads(string slug)
    {
        lock (_gate)
        {
            return _postReads.GetValueOrDefault(slug);
        }
    }

    /// <summary>The next forward, or a timeout after 10 s.</summary>
    public async Task<ForwardedView> NextAsync() =>
        await _forwards.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Post && path == ApiPath)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var json = JsonDocument.Parse(body);
            var view = new ForwardedView(
                path,
                json.RootElement.GetProperty("postId").GetGuid(),
                json.RootElement.TryGetProperty("referrer", out var referrer) ? referrer.GetString() : null,
                Header(request, "X-Visitor-IP"),
                Header(request, "X-Analytics-Key"),
                Header(request, "User-Agent"));
            var number = Interlocked.Increment(ref _views);
            _forwards.Writer.TryWrite(view);
            return Respond is null
                ? new HttpResponseMessage(HttpStatusCode.NoContent)
                : await Respond(number, cancellationToken);
        }

        if (request.Method == HttpMethod.Get && path.StartsWith("/api/posts/", StringComparison.Ordinal)
            && path.Count(c => c == '/') == 3)
        {
            lock (_gate)
            {
                var slug = path["/api/posts/".Length..];
                _postReads[slug] = _postReads.GetValueOrDefault(slug) + 1;
            }
        }

        return await base.SendAsync(request, cancellationToken);
    }

    // As sent: the validated view would split a User-Agent into its product tokens.
    private static string? Header(HttpRequestMessage request, string name) =>
        request.Headers.NonValidated.TryGetValues(name, out var values) ? values.ToString() : null;
}

/// <summary>A page view as the Web forwarded it to the API.</summary>
internal sealed record ForwardedView(
    string Path, Guid PostId, string? Referrer, string? VisitorIp, string? IngestKey, string? UserAgent);
