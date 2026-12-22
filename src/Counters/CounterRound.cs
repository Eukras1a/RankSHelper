namespace RankSHelper;

public sealed record CounterRound(long Id, Zone Zone, long Started, long Updated, long? Ended,
    string? Outcome, string? Reporter, Dictionary<uint, long> Counts, Dictionary<string, long>? Contributors = null,
    TriggerWindow? Window = null, int? Probability = null, Dictionary<uint, long>? CycleCounts = null,
    long CycleStarted = 0, int Failures = 0)
{
    private KeyValuePair<string, long>[]? rankedContributors;
    public Dictionary<uint, long>? OwnCounts { get; init; }
    public long? KillFloor { get; init; }
    public Dictionary<string, Dictionary<uint, long>>? KillCountsByPlayer { get; init; }
    internal long AttemptTotal { get; } = Counts.Values.Sum();
    internal long CycleTotal { get; } = (CycleCounts ?? Counts).Values.Sum();
    // 击杀结算只按本轮各怪数量排名，不混入前几轮的贡献。
    private IEnumerable<KeyValuePair<string, long>> ContributorTotals => KillCountsByPlayer is { } kills
        ? kills.Select(entry => KeyValuePair.Create(entry.Key, entry.Value.Values.Sum()))
        : Contributors ?? [];
    internal KeyValuePair<string, long>[] RankedContributors => rankedContributors ??= ContributorTotals
        .OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key, StringComparer.Ordinal).ToArray();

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
