using System.Net.Http.Json;
using System.Text.Json;

namespace RankSHelper;

public sealed record TriggerWindow(long Open, long Force)
{
    internal int Probability(long at) => Force == Open ? (at >= Open ? 100 : 0)
        : (int)Math.Round(Math.Clamp((double)(at - Open) / (Force - Open), 0, 1) * 100, MidpointRounding.AwayFromZero);
}

internal sealed record HuntStatus(double ExpectMinTime, double ExpectMaxTime, int Missing)
{
    internal TriggerWindow? Window { get; } = Missing == 0 ? new((long)ExpectMinTime, (long)ExpectMaxTime) : null;
    internal bool CanTrigger(long now) => Missing == 0 && now >= ExpectMinTime;

    internal string Phase(long now)
    {
        if (Missing != 0) return "熊站标记为丢失，触发状态待确认";
        if (!CanTrigger(now)) return "不可触发（未进入窗口期）";
        if (now >= ExpectMaxTime) return "当前可触发（已进入强制期）";
        return $"当前可触发（刷新窗口进度 {(now - ExpectMinTime) / (ExpectMaxTime - ExpectMinTime):P0}）";
    }
}
internal sealed record SpawnPoint(string Key, float X, float Y);
internal sealed record HuntMap(SpawnPoint[]? SpawnPoints);

internal sealed class BearTracker(HttpClient http)
{
    internal static readonly Uri BaseAddress = new("https://tracker-api.beartoolkit.com/");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim slots = new(4);

    private static Dictionary<string, string> Parameters(string world, string name, uint instance) => new()
    {
        ["WorldName"] = world,
        ["HuntName"] = instance == 0 ? name : $"{name} {instance}",
    };

    internal async Task<HuntStatus> Status(string world, string name, uint instance, CancellationToken token)
    {
        using var body = new FormUrlEncodedContent(Parameters(world, name, instance));
        var status = await Post<HuntStatus>("public/huntStatus", body, token).ConfigureAwait(false);
        if (status is { ExpectMinTime: > 0 } && status.ExpectMaxTime >= status.ExpectMinTime &&
            status.ExpectMaxTime <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()) return status;
        throw new InvalidDataException("熊站暂无有效的刷新时间");
    }

    internal async Task<SpawnPoint[]> Points(string world, string name, uint instance, CancellationToken token)
    {
        using var body = JsonContent.Create(Parameters(world, name, instance), options: Json);
        var map = await Post<HuntMap>("public/huntmap", body, token).ConfigureAwait(false);
        return map?.SpawnPoints ?? throw new InvalidDataException("熊站未返回点位列表");
    }

    private async Task<T?> Post<T>(string path, HttpContent body, CancellationToken token)
    {
        await slots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var reply = await http.PostAsync(path, body, token).ConfigureAwait(false);
            reply.EnsureSuccessStatusCode();
            return await reply.Content.ReadFromJsonAsync<T>(Json, token).ConfigureAwait(false);
        }
        finally { slots.Release(); }
    }
}
