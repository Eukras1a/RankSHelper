namespace RankSHelper;

public sealed record DiscardObservation(string Id, string Player, Zone Zone, long At, TriggerWindow? Window = null);
public sealed record DiscardSighting(string Id, string Player, Zone Zone, long At, uint SpawnId, TriggerWindow? Window = null)
{
    public long? PresenceAt { get; init; }
}
[Flags]
public enum BriefKind
{
    None = 0, Spawned = 1, Failed = 2, Early = 4, MinionCall = 8,
    All = Spawned | Failed | Early | MinionCall,
}

internal sealed record CounterNotice(long Id, Zone Zone, string Outcome, int? Probability)
{
    internal BriefKind Kind => Outcome switch
    {
        "spawned" => BriefKind.Spawned,
        "failed" => BriefKind.Failed,
        "early" => BriefKind.Early,
        _ => BriefKind.None,
    };

    internal static CounterNotice? Early(Zone zone) =>
        zone.World != 0 && (HuntRules.DiscardFor(zone.Territory) != null || HuntRules.IsCraftTerritory(zone.Territory))
            ? new(0, zone with { Instance = 0 }, "early", null) : null;
}

// 只发送现场成功操作，不进入计数、离线补报或结算队列。
internal sealed record EarlyAction(string EventId, Zone Zone, long At, string Kind, uint Target, int Quantity,
    long DeathAt, TriggerWindow Window, long Grant)
{
    public string Type => "EarlyAction";

    internal static EarlyAction? Create(Zone zone, long at, string kind, uint target, int quantity,
        long deathAt, TriggerWindow? window, long seenAt, long grant = 0)
    {
        if (zone.World == 0 || zone.Instance > 9 || deathAt <= 0 || deathAt > at || seenAt > 0 ||
            window == null || at >= window.Open || window.Force < window.Open) return null;
        var matches = kind switch
        {
            "discard" => HuntRules.DiscardFor(zone.Territory) is { } rule &&
                target == rule.Item && quantity >= rule.StackSize,
            "craft" => HuntRules.IsCraftTerritory(zone.Territory) &&
                HuntRules.Targets(zone.Territory).Contains(target) && quantity == 3,
            _ => false
        };
        return matches ? new(Guid.NewGuid().ToString("N"), zone, at, kind, target, quantity, deathAt, window, grant) : null;
    }
}

internal sealed record MinionCallNotice(Zone Zone, int Nearby, string? Reporter)
{
    internal const int CooldownMs = 30_000;

    internal static MinionCallNotice? Read(CounterReply reply) =>
        reply.Zone is { World: > 0 and <= 65535, Instance: <= 9 } zone &&
        reply.Nearby is >= 0 and var nearby && nearby < HuntRules.MinionsRequired(zone.Territory)
            ? new(zone, nearby, reply.Reporter) : null;

    internal string Format(string world, string map)
    {
        var place = Zone.WithInstance($"{world}-{map}", Zone.Instance);
        var text = $"狭缝摇人 · {place} - {Nearby}/{HuntRules.MinionsRequired(Zone.Territory)} 人";
        if (Reporter is null or { Length: > 128 } || Reporter.Any(char.IsControl)) return text;
        var parts = Reporter.Split('@');
        return parts.Length == 2 && !parts.Any(string.IsNullOrWhiteSpace) ? $"{text} · 发起者 {Reporter}" : text;
    }
}

// 仅供当前周期列表与进图提示使用，不作为本机计数的结算边界。
internal sealed record CycleFailure(Zone Zone, long At, string Source, string? Reporter = null, bool? Auto = null)
{
    internal static string FormatLast(Zone zone, long at, string world, string map)
    {
        var place = Zone.WithInstance($"{world}-{map}", zone.Instance);
        var time = DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime();
        return $"{place} · 上次寄了 {time:MM-dd HH:mm:ss}";
    }
}

internal sealed record RoundBoundary(Zone Zone, long Id, long Ended, string? Outcome = null, uint? SpawnId = null, long Spawned = 0)
{
    public TriggerWindow? DeathWindow { get; init; }

    internal string LastFailureText(string world, string map) => CycleFailure.FormatLast(Zone, Ended, world, map);
}
internal sealed class CounterReply
{
    public required string Type { get; init; }
    public bool? Allowed { get; init; }
    public long Grant { get; init; }
    public bool SupportsActReplay { get; init; }
    public string? Reason { get; init; }
    public Zone? Zone { get; init; }
    public CounterRound? Round { get; init; }
    public CounterRound[] Active { get; init; } = [];
    public uint World { get; init; }
    public bool SupportsCycleFailures { get; init; }
    public bool TrackerAttempts { get; init; }
    public bool SilverFailuresReady { get; init; }
    public CycleFailure[] CycleFailures { get; init; } = [];
    public RoundBoundary[] Boundaries { get; init; } = [];
    public RoundBoundary? Boundary { get; init; }
    public CounterRound? Next { get; init; }
    public string? Message { get; init; }
    public string? EventId { get; init; }
    public CounterNotice? Notice { get; init; }
    public bool SupportsPendingWindow { get; init; }
    public bool SupportsDiscardFailure { get; init; }
    public bool SupportsMinionFailure { get; init; }
    public bool SupportsMinionCall { get; init; }
    public int? Nearby { get; init; }
    public string? Reporter { get; init; }
    public int? MinionCallCooldownMs { get; init; }
    public bool SupportsCraftCounts { get; init; }
    public bool SupportsEarlyActions { get; init; }
    public bool SupportsUntimedDiscards { get; init; }
    public bool SupportsKillWindows { get; init; }
    public bool SupportsGatherWindows { get; init; }
    public bool SupportsSilentSightings { get; init; }
    public bool SupportsScopedDetails { get; init; }
    public bool PendingWindow { get; init; }
    public TriggerWindow? Window { get; init; }
    public int Protocol { get; init; }
}
