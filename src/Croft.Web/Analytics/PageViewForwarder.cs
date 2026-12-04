using Croft.Shared.Contracts;
using Croft.Web.Services;
using Croft.Web.Telemetry;

namespace Croft.Web.Analytics;

/// <summary>
/// Sends the queued page views to the API (<c>POST /api/analytics/pageview</c>), one at a time,
/// through the "BlogApi" client, with the reader's address and the ingest key
/// (<see cref="ApiImageProxy.ForwardVisitor(HttpRequestMessage, string?, IConfiguration)"/>) and the
/// reader's user agent. The API stamps the view with its own clock, so this needs none.
/// </summary>
/// <remarks>
/// <para>For each view the outcome is recorded first (<c>croft.web.page_views.forwarded</c>, sent or
/// failed), then logged if at all, then the next view is read. A failure (a non-2xx answer, or any
/// exception but the shutdown's cancellation; a client timeout counts) never stops the loop.</para>
/// <para>An outage is two log lines, not one per view: the first failure after a success (or after
/// startup) logs a Warning, later failures log nothing, and the next success logs one Information
/// line with the number of failures in between. No line carries the reader's address, user agent or
/// referrer.</para>
/// <para>On shutdown the views still queued are lost: at most <see cref="PageViewQueue.Capacity"/>,
/// plus the one in flight, per pod stop (deploys, node moves). No metric shows that loss
/// (<c>dropped</c> counts only a full queue); there is no drain.</para>
/// </remarks>
internal sealed partial class PageViewForwarder(
    PageViewQueue queue,
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<PageViewForwarder> logger) : BackgroundService
{
    /// <summary>The API's page-view endpoint.</summary>
    public const string ApiPath = "/api/analytics/pageview";

    private int _failuresSinceSuccess;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var hit in queue.Reader.ReadAllAsync(stoppingToken))
        {
            await ForwardAsync(hit, stoppingToken);
        }
    }

    private async Task ForwardAsync(PageViewHit hit, CancellationToken stoppingToken)
    {
        string failure;
        try
        {
            var client = httpClientFactory.CreateClient(BlogApiHttpClient.Name);
            using var request = new HttpRequestMessage(HttpMethod.Post, ApiPath)
            {
                Content = JsonContent.Create(new PageViewRequest(hit.PostId, hit.Referrer)),
            };
            ApiImageProxy.ForwardVisitor(request, hit.VisitorIp, configuration);
            if (!string.IsNullOrEmpty(hit.UserAgent))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", hit.UserAgent);
            }

            using var response = await client.SendAsync(request, stoppingToken);
            if (response.IsSuccessStatusCode)
            {
                Succeeded();
                return;
            }

            failure = ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        // A forward that fails for any reason must not end the loop: every later view would be lost
        // until the pod restarts. Only the shutdown's own cancellation ends it.
        catch (Exception ex) when (!(ex is OperationCanceledException && stoppingToken.IsCancellationRequested))
        {
            failure = ex.GetType().Name;
        }

        Failed(hit.PostId, failure);
    }

    private void Succeeded()
    {
        WebMetrics.PageViewSent();
        if (_failuresSinceSuccess > 0)
        {
            PageViewForwardRecovered(logger, _failuresSinceSuccess);
            _failuresSinceSuccess = 0;
        }
    }

    private void Failed(Guid postId, string failure)
    {
        WebMetrics.PageViewForwardFailed();
        if (_failuresSinceSuccess++ == 0)
        {
            PageViewForwardFailed(logger, postId, failure);
        }
    }

    [LoggerMessage(EventName = nameof(PageViewForwardFailed), Level = LogLevel.Warning,
        Message = "Forwarding the page view of post {PostId} to the API failed ({Failure}); later failures are not logged until a forward succeeds.")]
    private static partial void PageViewForwardFailed(ILogger logger, Guid postId, string failure);

    [LoggerMessage(EventName = nameof(PageViewForwardRecovered), Level = LogLevel.Information,
        Message = "Forwarding page views to the API works again after {FailureCount} failed forwards.")]
    private static partial void PageViewForwardRecovered(ILogger logger, int failureCount);
}
