using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace RankSHelper;

internal sealed class CounterSocket : IDisposable
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };
    private readonly CancellationTokenSource stop = new();
    private readonly Channel<byte[]> outgoing = Channel.CreateUnbounded<byte[]>(new() { SingleReader = true, SingleWriter = true });
    internal readonly ConcurrentQueue<CounterReply> Incoming = new();
    internal Task<string> Completion { get; }

    internal CounterSocket(Uri endpoint, string token, uint world, string player, Zone? location)
        : this(endpoint, token, world, player, location, act: false) { }

    internal CounterSocket(Uri endpoint, string token, uint world, string player, Zone? location, bool act,
        string? device = null, bool observer = false)
    {
        object watch = act
            ? new { type = "Watch", world, player, protocol = 2, zone = location, client = "act", device, observer }
            : new { type = "Watch", world, player, protocol = 2, zone = location, cycleFailures = true };
        Completion = Task.Run(() => Run(endpoint, token, watch));
    }

    internal void Send<T>(T message) => outgoing.Writer.TryWrite(JsonSerializer.SerializeToUtf8Bytes(message, WireJson));

    private async Task<string> Run(Uri endpoint, string token, object watch)
    {
        using var socket = new ClientWebSocket();
        using var session = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        try
        {
            var first = JsonSerializer.SerializeToUtf8Bytes(watch, WireJson);
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(15);
            if (token.Length > 0) socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
            session.CancelAfter(TimeSpan.FromSeconds(10));
            await socket.ConnectAsync(endpoint, session.Token).ConfigureAwait(false);
            // A server must also answer Watch before the connection is ready to share counts.
            var sending = SendLoop(socket, first, session.Token);
            var receiving = ReceiveLoop(socket, session);
            try { await (await Task.WhenAny(sending, receiving).ConfigureAwait(false)).ConfigureAwait(false); }
            finally
            {
                session.Cancel();
                socket.Abort();
                try { await Task.WhenAll(sending, receiving).ConfigureAwait(false); }
                catch (Exception) when (session.IsCancellationRequested) { }
            }
            return "连接已关闭";
        }
        catch (OperationCanceledException) { return "连接超时或已断开"; }
        catch (Exception ex) { return ex.Message; }
    }

    private async Task SendLoop(ClientWebSocket socket, byte[] first, CancellationToken token)
    {
        await socket.SendAsync(first.AsMemory(), WebSocketMessageType.Text, true, token).ConfigureAwait(false);
        await foreach (var data in outgoing.Reader.ReadAllAsync(token).ConfigureAwait(false))
            await socket.SendAsync(data.AsMemory(), WebSocketMessageType.Text, true, token).ConfigureAwait(false);
        await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, token).ConfigureAwait(false);
    }

    private async Task ReceiveLoop(ClientWebSocket socket, CancellationTokenSource session)
    {
        var buffer = new byte[8192];
        using var message = new MemoryStream();
        while (true)
        {
            var frame = await socket.ReceiveAsync(buffer.AsMemory(), session.Token).ConfigureAwait(false);
            if (frame.MessageType == WebSocketMessageType.Close) return;
            if (message.Length + frame.Count > 2 * 1024 * 1024) throw new InvalidDataException("计数消息过大");
            message.Write(buffer, 0, frame.Count);
            if (!frame.EndOfMessage) continue;
            var reply = JsonSerializer.Deserialize<CounterReply>(
                message.GetBuffer().AsSpan(0, (int)message.Length), WireJson);
            if (reply == null) throw new InvalidDataException("计数消息为空");
            if (reply.Type == "Snapshot") session.CancelAfter(Timeout.Infinite);
            Incoming.Enqueue(reply);
            message.SetLength(0);
            if (message.Capacity > 64 * 1024) message.Capacity = buffer.Length;
        }
    }

    internal void CloseAfterSending()
    {
        stop.CancelAfter(TimeSpan.FromSeconds(2));
        outgoing.Writer.TryComplete();
        _ = Completion.ContinueWith(_ => stop.Dispose(), TaskScheduler.Default);
    }

    public void Dispose()
    {
        stop.Cancel();
        outgoing.Writer.TryComplete();
        _ = Completion.ContinueWith(_ => stop.Dispose(), TaskScheduler.Default);
    }
}
