using System.Runtime.CompilerServices;
using System.Text.Json;

namespace RankSHelper;

internal sealed class BearTracker(BearData data)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record TimerRow(string? WorldName, string? HuntKey, string? HuntName, uint Instance,
        double? LastDeathTime, bool IsMaint, double? MissingCounter, double? Missing, JsonElement LastSeen);
    private sealed record TimerBatch(TimerRow?[]? Timers);
    private sealed class TimerIndex : Dictionary<(string World, string Hunt, uint Line), HuntStatus> { }

    // A batch body may be shared by several worlds and by many counter reads. Index it once.
    // The indexes have no separate TTL and disappear with BearData's response strings.
    private readonly ConditionalWeakTable<string, Lazy<TimerIndex>> batches = new(), singles = new();

    internal async Task<HuntStatus> Status(string world, string name, uint instance, bool allowSingle, CancellationToken token,
        bool forCounter = false)
    {
        var key = (world, name, instance);
        if (BearIntervals.For(name) == null)
        {
            if (!allowSingle) throw new InvalidDataException("缺少该目标的计时规则，请选择单个服务器查询");
            var reply = await data.Status(world, name, instance).WaitAsync(token).ConfigureAwait(false);
            var raw = JsonSerializer.Deserialize<HuntStatus>(reply.Json, Json);
            if (raw is { ExpectMinTime: > 0 } && raw.ExpectMaxTime >= raw.ExpectMinTime &&
                raw.ExpectMaxTime <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()) return raw;
            throw new InvalidDataException("熊站暂无有效的刷新时间");
        }

        var batch = await data.Timers(world).WaitAsync(token).ConfigureAwait(false);
        var index = batches.GetValue(batch.Json, static body => new(() => Parse(body, false))).Value;
        // A sighting alone answers a display query. Counters still need the original
        // single-world lookup when the batch has no last death and no missing marker.
        if (index.TryGetValue(key, out var status) && (!forCounter || status.Window != null || status.Missing != 0))
            return status;

        // Never turn a data-center query with absent lines into one request per world.
        if (!allowSingle) throw new InvalidDataException("计时列表缺少该分线记录，可选择单个服务器查询");
        token.ThrowIfCancellationRequested();
        var single = await data.QueryStatus(world, name, instance).WaitAsync(token).ConfigureAwait(false);
        var result = singles.GetValue(single.Json, static body => new(() => Parse(body, true))).Value;
        return result.GetValueOrDefault(key) ?? throw new InvalidDataException("熊站未返回该服务器、目标和分线的有效记录");
    }

    private static TimerIndex Parse(string body, bool single)
    {
        TimerRow?[] rows = single ? [JsonSerializer.Deserialize<TimerRow>(body, Json)]
            : JsonSerializer.Deserialize<TimerBatch>(body, Json)?.Timers ?? throw new InvalidDataException("熊站响应缺少计时列表");
        TimerIndex index = new();
        foreach (var row in rows)
        {
            if (row?.WorldName is not { Length: > 0 } world || row.Instance > 99) continue;
            var key = single ? row.HuntName : row.HuntKey;
            if (string.IsNullOrEmpty(key)) continue;
            var line = row.Instance;
            var name = row.HuntName ?? key;
            var space = name.LastIndexOf(' ');
            if (space > 0 && uint.TryParse(name.AsSpan(space + 1), out var suffix) && suffix is > 0 and <= 99)
            {
                if (line != 0 && line != suffix) continue;
                line = suffix;
                if (key == name) key = name[..space];
            }
            if (BearIntervals.For(key) is not { } hours) continue;
            // Compare the rounded millisecond timestamps just as Extra does. Older
            // sightings belong to the previous cycle and must not suppress a new window.
            var seen = row.LastSeen.ValueKind == JsonValueKind.Number && row.LastSeen.TryGetDouble(out var stamp) &&
                stamp is > 0 and < 253402300000d && Math.Round(stamp * 1000) > Math.Round((row.LastDeathTime ?? 0) * 1000)
                ? (long)Math.Round(stamp * 1000) : 0;
            var missing = (single ? row.Missing : row.MissingCounter) > 0;
            if (missing || row.LastDeathTime is not (> 0 and < 253402300000d and var death))
            {
                if (missing || seen > 0) index[(world, key, line)] = new(0, 0, missing ? 1 : 0) { Seen = seen };
                continue;
            }
            // The web API carries Unix seconds including fractions, public/huntStatus uses milliseconds.
            var open = death * 1000 + (row.IsMaint ? hours.MaintDelay : hours.Delay) * 3_600_000;
            var force = open + (row.IsMaint ? hours.MaintWindow : hours.Window) * 3_600_000;
            if (force <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
                index[(world, key, line)] = new(open, force, 0) { Seen = seen, DeathAt = (long)Math.Round(death * 1000) };
        }
        return index;
    }

    internal async Task<SpawnPoint[]> Points(string world, string name, uint instance, long opens, CancellationToken token)
    {
        var reply = await data.Map(world, name, instance, opens).WaitAsync(token).ConfigureAwait(false);
        var map = JsonSerializer.Deserialize<HuntMap>(reply.Json, Json);
        var rows = map?.SpawnPoints ?? throw new InvalidDataException("熊站未返回点位列表");
        var excluded = rows.OfType<SpawnPoint>().Where(p => p.State == true).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        return rows.OfType<SpawnPoint>().Where(p => p.State == false && !string.IsNullOrWhiteSpace(p.Key) &&
            !excluded.Contains(p.Key) && p.X is >= 1 and <= 45 && p.Y is >= 1 and <= 45)
            .DistinctBy(p => p.Key).ToArray();
    }
}
