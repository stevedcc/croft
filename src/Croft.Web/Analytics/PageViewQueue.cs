using System.Threading.Channels;
using Croft.Web.Telemetry;

namespace Croft.Web.Analytics;

/// <summary>
/// Hands counted page views from the request path to <see cref="PageViewForwarder"/>. A write never
/// waits: when the queue is full the view is dropped and counted
/// (<c>croft.web.page_views.forwarded{outcome=dropped}</c>), with no log line per drop.
/// </summary>
/// <remarks>
/// The raw reader addresses sit here in memory only, for as long as a forward is pending, and are
/// never logged.
/// </remarks>
internal sealed class PageViewQueue
{
    /// <summary>A burst of 1024 views while the API is slow, at one forward at a time.</summary>
    public const int Capacity = 1024;

    private readonly Channel<PageViewHit> _channel;

    public PageViewQueue()
        : this(Capacity)
    {
    }

    internal PageViewQueue(int capacity) =>
        _channel = Channel.CreateBounded<PageViewHit>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait,
        });

    /// <summary>The forwarder's side.</summary>
    public ChannelReader<PageViewHit> Reader => _channel.Reader;

    /// <summary>Queues <paramref name="hit"/>, or drops it when the queue is full. Never waits: the
    /// response must not wait for the API.</summary>
    public bool TryEnqueue(PageViewHit hit)
    {
        if (_channel.Writer.TryWrite(hit))
        {
            return true;
        }

        WebMetrics.PageViewDropped();
        return false;
    }
}
