namespace RankSHelper;

public sealed record DiscardObservation(string Id, string Player, Zone Zone, long At, TriggerWindow? Window = null);
public sealed record DiscardSighting(string Id, string Player, Zone Zone, long At, uint SpawnId, TriggerWindow? Window = null)
{
    public long? PresenceAt { get; init; }
}
internal sealed record CounterNotice(long Id, Zone Zone, string Outcome, int? Probability);

internal sealed record RoundBoundary(Zone Zone, long Id, long Ended, string? Outcome = null, uint? SpawnId = null, long Spawned = 0)
{
    public TriggerWindow? DeathWindow { get; init; }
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
    public RoundBoundary[] Boundaries { get; init; } = [];
    public RoundBoundary? Boundary { get; init; }
    public CounterRound? Next { get; init; }
    public string? Message { get; init; }
    public string? EventId { get; init; }
    public CounterNotice? Notice { get; init; }
    public bool SupportsPendingWindow { get; init; }
    public bool SupportsDiscardFailure { get; init; }
    public bool SupportsKillWindows { get; init; }
    public bool SupportsGatherWindows { get; init; }
    public bool SupportsSilentSightings { get; init; }
    public bool SupportsScopedDetails { get; init; }
    public bool PendingWindow { get; init; }
    public TriggerWindow? Window { get; init; }
    public int Protocol { get; init; }
}
