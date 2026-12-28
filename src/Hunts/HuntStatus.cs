namespace RankSHelper;

public sealed record TriggerWindow(long Open, long Force)
{
    internal double ProgressPercent(long at) => Force == Open ? (at >= Open ? 100 : 0)
        : Math.Clamp((double)(at - Open) / (Force - Open), 0, 1) * 100;

    internal int Probability(long at) => (int)Math.Round(ProgressPercent(at), MidpointRounding.AwayFromZero);
}

internal sealed record HuntStatus(double ExpectMinTime, double ExpectMaxTime, int Missing)
{
    // The counter uses the underlying cooldown even if a sighting or a time restriction
    // currently rules out another attempt. Only the query UI evaluates those conditions.
    internal TriggerWindow? Window { get; } = Missing == 0 && ExpectMinTime > 0
        ? new((long)Math.Round(ExpectMinTime), (long)Math.Round(ExpectMaxTime)) : null;
    internal long Seen { get; init; }
    internal long DeathAt { get; init; }

    internal HuntOutlook Outlook(uint huntId, long now, HuntConditions conditions)
    {
        if (Seen > 0) return new(null, $"熊站已目击 · {LocalTime(Seen)}");
        if (Window == null) return new(null, Missing != 0 ? "熊站标记丢失，状态待确认" : "刷新时间未知");
        var forecast = conditions.Forecast(huntId, Window.Open, now);
        if (now < Window.Open)
        {
            var summary = forecast is { Unknown: false } ? "不可触发" : $"不可触发 · 预计 {LocalTime(Window.Open)}";
            return new(false, summary, forecast);
        }

        var phase = now >= Window.Force ? "强制期" : $"刷新进度 {Window.Probability(now)}%";
        if (forecast == null) return new(true, $"可触发 · {phase}");
        if (forecast.Unknown) return new(null, $"待确认 · {phase}", forecast);
        if (forecast.Active) return new(true, $"{phase} · {forecast.Detail}", forecast);
        var detail = conditions.For(huntId, now)?.Detail ?? "时段未满足";
        return new(false, $"不可触发 · {phase} · {detail}", forecast);
    }

    private static string LocalTime(long at) =>
        DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime().ToString("MM/dd HH:mm");
}

internal readonly record struct HuntOutlook(bool? Triggerable, string Phase, AttemptWindow? Forecast = null)
{
    internal bool CanAttempt => Triggerable == true;

    internal string Message => Forecast switch
    {
        { Active: true } current => $"{current.Label} · {Phase}",
        { } next => $"{Phase} · {next.Label}",
        _ => Phase,
    };
}

internal sealed record SpawnPoint(string Key, float X, float Y, bool? State = null)
{
    private const string Prefix = "SpawnPoint";
    internal int? Number => Key.StartsWith(Prefix, StringComparison.Ordinal) &&
        int.TryParse(Key.Substring(Prefix.Length), System.Globalization.NumberStyles.None, null, out var n) && n > 0 ? n : null;

    internal string LinkText => Number is { } number
        ? FormattableString.Invariant($"{number:D2} ({X:F2}, {Y:F2})")
        : FormattableString.Invariant($"({X:F2}, {Y:F2})");
}

internal sealed record HuntMap(SpawnPoint?[]? SpawnPoints);
