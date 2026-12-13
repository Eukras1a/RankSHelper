using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Snapshot = (string Json, long ReceivedAt);

namespace RankSHelper;

// Kept self-contained in both plugin repositories. When both are loaded, Extra
// requests the base plugin's tasks via IPC instead of running a second poller.
internal sealed partial class BearData(HttpClient http, Func<long>? clock = null, int spacingMs = 1000, int batchMs = 60) : IDisposable
{
    internal const int TimerIntervalMs = 60_000;
    internal const int MapIntervalMs = 30_000;
    private const int FailureIntervalMs = 30_000;
    private const string TimersUrl = "https://tracker.beartoolkit.com/api/lastDeathTimers";
    private const string MapUrl = "https://tracker-api.beartoolkit.com/public/huntmap";
    private long Now => clock?.Invoke() ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private readonly record struct Key(string Url, string World, string Hunt = "", uint Instance = 0, long Cycle = 0);
    private sealed class Entry
    {
        internal Task<Snapshot> Task = null!;
        internal long Expires;
    }

    private readonly object gate = new();
    private readonly Dictionary<Key, Entry> cache = [];
    private readonly SemaphoreSlim serial = new(1, 1);
    private CancellationTokenSource lifetime = new();
    private readonly HashSet<string> worlds = new(StringComparer.Ordinal);
    private Task<Snapshot>? batch;
    private long blockedUntil, nextSend, nextPrune;
    private int rateLimits;
    private bool disposed;

    internal Func<string, bool, Task<Snapshot>?>? SharedTimers { get; init; }
    internal Func<string, string, uint, long, Task<Snapshot>?>? SharedMap { get; init; }

    internal Task<Snapshot> Timers(string world, bool verify = false) =>
        Read(new(TimersUrl, world), TimerIntervalMs, verify, static (data, key, fresh, token) =>
            data.SharedTimers?.Invoke(key.World, fresh) ?? data.QueueWorld(key.World, token));

    internal Task<Snapshot> Map(string world, string name, uint instance, long opens) =>
        Read(new(MapUrl, world, name, instance, opens), MapIntervalMs, false, static (data, key, _, token) =>
            data.SharedMap?.Invoke(key.World, key.Hunt, key.Instance, key.Cycle) ??
            data.Send(MapUrl, HuntBody(key), token));

    private static JsonContent HuntBody(Key key) => JsonContent.Create(
        new { WorldName = key.World, HuntName = HuntName(key.Hunt, key.Instance) }, options: JsonSerializerOptions.Default);

    private static string HuntName(string name, uint instance) => instance == 0 ? name : $"{name} {instance}";

    private delegate Task<Snapshot> Request(BearData data, Key key, bool verify, CancellationToken token);

    private Task<Snapshot> Read(Key key, int interval, bool verify, Request start)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var now = Now;
            if (now >= nextPrune)
            {
                foreach (var old in cache.Where(p => p.Value.Task.IsCompleted && now >= p.Value.Expires).Select(p => p.Key).ToArray())
                    cache.Remove(old);
                nextPrune = now + TimerIntervalMs;
            }
            // A post-action verification must be sent after the action. Only an
            // unsent batch can satisfy it, never a previous or in-flight poll.
            if (!verify && cache.TryGetValue(key, out var hit) && (!hit.Task.IsCompleted || now < hit.Expires))
                return hit.Task;
            var entry = cache[key] = new();
            return entry.Task = Fetch(key, entry, interval, verify, start, lifetime.Token);
        }
    }

    private async Task<Snapshot> Fetch(Key key, Entry entry, int interval, bool verify, Request start, CancellationToken token)
    {
        try
        {
            CheckLimit();
            var result = await start(this, key, verify, token).WaitAsync(token).ConfigureAwait(false);
            entry.Expires = result.ReceivedAt + interval;
            return result;
        }
        catch (Exception error)
        {
            // IPC passes the original task. Retain its throttle even if the
            // provider is unloaded and this plugin resumes direct requests.
            if (error is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } &&
                error.Data["BearRetryAt"] is long retryAt)
                LimitUntil(retryAt);
            var until = Volatile.Read(ref blockedUntil);
            var now = Now;
            entry.Expires = until > now ? until : now + FailureIntervalMs;
            if (error is OperationCanceledException or HttpRequestException or IOException or InvalidDataException or JsonException)
                throw;
            throw new HttpRequestException("熊站数据服务不可用", error);
        }
    }

    // Called under gate. Multiple worlds requested on the same frame join one
    // POST. The individual cache keys still expire and refresh independently.
    private Task<Snapshot> QueueWorld(string world, CancellationToken token)
    {
        worlds.Add(world);
        if (batchMs == 0) return SendBatch(token);
        return batch ??= SendBatch(token);
    }

    private async Task<Snapshot> SendBatch(CancellationToken token)
    {
        await Task.Delay(batchMs, token).ConfigureAwait(false);
        string[] requested;
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            if (disposed || token != lifetime.Token) throw new OperationCanceledException(token);
            requested = [.. worlds];
            worlds.Clear();
            batch = null;
        }
        return await Send(TimersUrl, JsonContent.Create(new { QueryDeathTimers = requested, RankType = "sRank" },
            options: JsonSerializerOptions.Default), token).ConfigureAwait(false);
    }

    private async Task<Snapshot> Send(string url, HttpContent content, CancellationToken token)
    {
        using var body = content;
        await serial.WaitAsync(token).ConfigureAwait(false);
        try
        {
            CheckLimit();
            var delay = nextSend - Environment.TickCount64;
            if (delay > 0)
            {
                await Task.Delay((int)delay, token).ConfigureAwait(false);
                CheckLimit();
            }
            token.ThrowIfCancellationRequested();
            nextSend = Environment.TickCount64 + spacingMs;
            using var response = await http.PostAsync(url, body, token).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var now = Now;
                var header = response.Headers.RetryAfter;
                var retry = header?.Delta ?? (header?.Date - DateTimeOffset.FromUnixTimeMilliseconds(now));
                var fallback = Math.Min(900_000, 60_000L << Math.Min(rateLimits++, 4));
                var wait = retry > TimeSpan.Zero ? (long)Math.Ceiling(retry.Value.TotalMilliseconds) : fallback;
                LimitUntil(now + Math.Max(wait, spacingMs));
                CheckLimit();
            }
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                url == TimersUrl && (!root.TryGetProperty("timers", out var timers) || timers.ValueKind != JsonValueKind.Array) ||
                url == MapUrl && (!(root.TryGetProperty("spawnPoints", out var points) || root.TryGetProperty("SpawnPoints", out points)) ||
                    points.ValueKind != JsonValueKind.Array))
                throw new InvalidDataException("熊站响应缺少有效数据");
            rateLimits = 0;
            return (json, Now);
        }
        finally { serial.Release(); }
    }

    private void LimitUntil(long until)
    {
        lock (gate)
            if (until > blockedUntil) Volatile.Write(ref blockedUntil, until);
    }

    private void CheckLimit()
    {
        var until = Volatile.Read(ref blockedUntil);
        if (Now < until)
            throw new HttpRequestException($"熊站请求受限（429），请于 {DateTimeOffset.FromUnixTimeMilliseconds(until).ToLocalTime():HH:mm:ss} 后重试",
                null, HttpStatusCode.TooManyRequests) { Data = { ["BearRetryAt"] = until } };
    }

    internal void Clear()
    {
        CancellationTokenSource previous;
        lock (gate)
        {
            previous = lifetime;
            if (!disposed) lifetime = new();
            cache.Clear();
            worlds.Clear();
            batch = null;
        }
        previous.Cancel();
        previous.Dispose();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Clear();
    }
}
