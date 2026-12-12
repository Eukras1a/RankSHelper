using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;

namespace RankSHelper;

public sealed record CounterRound(long Id, Zone Zone, long Started, long Updated, long? Ended,
    string? Outcome, string? Reporter, Dictionary<uint, long> Counts, Dictionary<string, long>? Contributors = null,
    TriggerWindow? Window = null, int? Probability = null, Dictionary<uint, long>? CycleCounts = null,
    long CycleStarted = 0, int Failures = 0)
{
    private KeyValuePair<string, long>[]? rankedContributors;
    public Dictionary<uint, long>? OwnCounts { get; init; }
    internal long AttemptTotal { get; } = Counts.Values.Sum();
    internal long CycleTotal { get; } = (CycleCounts ?? Counts).Values.Sum();
    internal KeyValuePair<string, long>[] RankedContributors => rankedContributors ??=
        Contributors?.OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key, StringComparer.Ordinal).ToArray() ?? [];

    internal long? PersonalCount(string player, uint target)
    {
        if (OwnCounts != null) return OwnCounts.GetValueOrDefault(target);
        // Older services return target totals for the attempt and character totals for the cycle.
        var targetCount = Counts.GetValueOrDefault(target);
        if (targetCount == 0) return 0;
        if (Contributors == null || player.Length == 0) return null;
        var playerTotal = Contributors.GetValueOrDefault(player);
        if (playerTotal == 0) return 0;
        if (Contributors.Count == 1) return targetCount;
        if (targetCount == CycleTotal && (CycleCounts != null || Failures == 0) && playerTotal <= targetCount)
            return playerTotal;
        return null;
    }
}

public sealed record DiscardObservation(string Id, string Player, Zone Zone, long At, TriggerWindow? Window = null);
public sealed record DiscardSighting(string Id, string Player, Zone Zone, long At, uint SpawnId, TriggerWindow? Window = null);
internal sealed record CounterNotice(long Id, Zone Zone, string Outcome, int? Probability);

internal sealed record RoundBoundary(Zone Zone, long Id, long Ended, string? Outcome = null, uint? SpawnId = null, long Spawned = 0);
internal sealed class CounterReply
{
    public required string Type { get; init; }
    public Zone? Zone { get; init; }
    public CounterRound? Round { get; init; }
    public CounterRound[] Active { get; init; } = [];
    public RoundBoundary[] Boundaries { get; init; } = [];
    public RoundBoundary? Boundary { get; init; }
    public CounterRound? Next { get; init; }
    public string? Message { get; init; }
    public string? EventId { get; init; }
    public CounterNotice? Notice { get; init; }
    public bool SupportsPendingWindow { get; init; }
    public bool PendingWindow { get; init; }
    public TriggerWindow? Window { get; init; }
    public int Protocol { get; init; }
}

// The socket worker only exchanges immutable JSON with the framework thread.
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

    internal CounterSocket(Uri endpoint, string token, uint world, string player)
    {
        Send(new { type = "Watch", world, player, protocol = 2 });
        Completion = Task.Run(() => Run(endpoint, token));
    }

    internal void Send<T>(T message) => outgoing.Writer.TryWrite(JsonSerializer.SerializeToUtf8Bytes(message, WireJson));

    private async Task<string> Run(Uri endpoint, string token)
    {
        using var socket = new ClientWebSocket();
        using var session = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        try
        {
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(15);
            if (token.Length > 0) socket.Options.SetRequestHeader("Authorization", "Bearer " + token);
            session.CancelAfter(TimeSpan.FromSeconds(10));
            await socket.ConnectAsync(endpoint, session.Token).ConfigureAwait(false);
            // A server must also answer Watch before the connection is ready to share counts.
            var sending = SendLoop(socket, session.Token);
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

    private async Task SendLoop(ClientWebSocket socket, CancellationToken token)
    {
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
