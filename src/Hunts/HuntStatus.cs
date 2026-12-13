namespace RankSHelper;

public sealed record TriggerWindow(long Open, long Force)
{
    internal int Probability(long at) => Force == Open ? (at >= Open ? 100 : 0)
        : (int)Math.Round(Math.Clamp((double)(at - Open) / (Force - Open), 0, 1) * 100, MidpointRounding.AwayFromZero);
}

internal sealed record HuntStatus(double ExpectMinTime, double ExpectMaxTime, int Missing)
{
    internal TriggerWindow? Window { get; } = Missing == 0 ? new((long)Math.Round(ExpectMinTime), (long)Math.Round(ExpectMaxTime)) : null;
    internal bool CanTrigger(long now) => Missing == 0 && now >= ExpectMinTime;

    internal string Phase(long now)
    {
        if (Missing != 0) return "熊站标记为丢失，触发状态待确认";
        if (!CanTrigger(now)) return "不可触发（未进入窗口期）";
        if (now >= ExpectMaxTime) return "当前可触发（已进入强制期）";
        return $"当前可触发（刷新窗口进度 {(now - ExpectMinTime) / (ExpectMaxTime - ExpectMinTime):P0}）";
    }
}

internal sealed record SpawnPoint(string Key, float X, float Y, bool? State = null);
internal sealed record HuntMap(SpawnPoint?[]? SpawnPoints);
