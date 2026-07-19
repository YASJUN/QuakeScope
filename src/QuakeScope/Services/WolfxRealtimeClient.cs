using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using QuakeScope.Models;

namespace QuakeScope.Services;

public sealed class WolfxRealtimeClient : IAsyncDisposable
{
    private static readonly (string Source, string Endpoint)[] Feeds =
    [
        ("JMA EEW", "wss://ws-api.wolfx.jp/jma_eew"),
        ("CENC EEW", "wss://ws-api.wolfx.jp/cenc_eew"),
        ("四川 EEW", "wss://ws-api.wolfx.jp/sc_eew")
    ];

    private readonly CancellationTokenSource _shutdown = new();
    private readonly List<Task> _feedTasks = [];
    private int _connectedFeeds;

    public event EventHandler<Earthquake>? WarningReceived;
    public event EventHandler<int>? ConnectionCountChanged;

    public void Start()
    {
        if (_feedTasks.Count > 0) return;
        foreach (var feed in Feeds)
            _feedTasks.Add(RunFeedAsync(feed.Source, feed.Endpoint, _shutdown.Token));
    }

    private async Task RunFeedAsync(string source, string endpoint, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            using var socket = new ClientWebSocket();
            var connected = false;
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            try
            {
                await socket.ConnectAsync(new Uri(endpoint), cancellationToken);
                connected = true;
                UpdateConnectionCount(1);
                await ReceiveLoopAsync(source, socket, cancellationToken);
            }
            catch (Exception exception) when (exception is WebSocketException or HttpRequestException or OperationCanceledException)
            {
                // The feed loop reconnects after transient network or server failures.
            }
            finally
            {
                if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None); }
                    catch (WebSocketException) { }
                }
                if (connected) UpdateConnectionCount(-1);
            }

            try { await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken); }
            catch (TaskCanceledException) { break; }
        }
    }

    private async Task ReceiveLoopAsync(string source, ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close) return;
                message.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text) continue;
            var json = Encoding.UTF8.GetString(message.ToArray());
            try
            {
                var warning = WolfxJsonParser.ParseEarlyWarning(source, json);
                WarningReceived?.Invoke(this, warning);
            }
            catch (System.Text.Json.JsonException)
            {
                // Ignore non-data keepalive messages.
            }
        }
    }

    private void UpdateConnectionCount(int delta)
    {
        var count = Interlocked.Add(ref _connectedFeeds, delta);
        if (count < 0)
        {
            Interlocked.Exchange(ref _connectedFeeds, 0);
            count = 0;
        }
        ConnectionCountChanged?.Invoke(this, count);
    }

    public async ValueTask DisposeAsync()
    {
        _shutdown.Cancel();
        try { await Task.WhenAll(_feedTasks); }
        catch (TaskCanceledException) { }
        _shutdown.Dispose();
    }
}
