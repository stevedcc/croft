using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace Croft.Web.E2E;

/// <summary>
/// A forwarding proxy with a fixed delay each way, for <see cref="NavigationTimingTests"/>: the
/// browser is given it as its HTTP proxy, and it passes the bytes on to the one site under test
/// (Kestrel accepts the absolute-form request line a proxy is sent). The bytes of a connection are
/// held for the delay and keep their order; chunks are delayed side by side, not one after another,
/// so the delay is a latency and not a bandwidth limit. It also counts requests and response bytes.
/// Not <c>page.route</c>: routing turns the browser's HTTP cache off.
/// </summary>
public sealed partial class LatencyProxy : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly TimeSpan _delay;
    private readonly int _targetPort;
    private readonly Task _accepting;
    private long _requests;
    private long _responseBytes;

    public LatencyProxy(int targetPort, TimeSpan delay)
    {
        _targetPort = targetPort;
        _delay = delay;
        _listener.Start();
        _accepting = AcceptAsync();
    }

    public string Url => $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    /// <summary>Requests sent through the proxy since it started.</summary>
    public long Requests => Interlocked.Read(ref _requests);

    /// <summary>Bytes sent back to the browser (headers and encoded bodies) since it started.</summary>
    public long ResponseBytes => Interlocked.Read(ref _responseBytes);

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var browser = await _listener.AcceptTcpClientAsync(_stop.Token);
                _ = ServeAsync(browser);
            }
        }
        catch (OperationCanceledException)
        {
            // Disposed.
        }
    }

    private async Task ServeAsync(TcpClient browser)
    {
        using (browser)
        using (var server = new TcpClient())
        {
            try
            {
                await server.ConnectAsync(IPAddress.Loopback, _targetPort, _stop.Token);
                browser.NoDelay = server.NoDelay = true;
                await Task.WhenAny(
                    PumpAsync(browser.GetStream(), server.GetStream(), CountRequests),
                    PumpAsync(server.GetStream(), browser.GetStream(), chunk => Interlocked.Add(ref _responseBytes, chunk.Length)));
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // The browser or the site closed the connection, or the proxy is being disposed.
            }
        }
    }

    private void CountRequests(byte[] chunk) =>
        Interlocked.Add(ref _requests, RequestLine().Count(Encoding.ASCII.GetString(chunk)));

    private async Task PumpAsync(NetworkStream from, NetworkStream to, Action<byte[]> count)
    {
        var held = Channel.CreateUnbounded<(long Arrived, byte[] Bytes)>();
        var writing = Task.Run(async () =>
        {
            await foreach (var (arrived, bytes) in held.Reader.ReadAllAsync(_stop.Token))
            {
                var wait = _delay - TimeProvider.System.GetElapsedTime(arrived);
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, _stop.Token);
                }

                count(bytes);
                await to.WriteAsync(bytes, _stop.Token);
            }
        });
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await from.ReadAsync(buffer, _stop.Token)) > 0)
        {
            held.Writer.TryWrite((TimeProvider.System.GetTimestamp(), buffer[..read]));
        }

        held.Writer.Complete();
        await writing;
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _accepting;
        _stop.Dispose();
    }

    [GeneratedRegex("(?:GET|HEAD|POST) http://")]
    private static partial Regex RequestLine();
}
