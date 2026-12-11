using System.Text.Json;

namespace RankSHelper;

public readonly record struct Zone(uint World, uint Territory, uint Instance)
{
    internal static string WithInstance(string label, uint instance) => instance == 0 ? label : $"{label} · {instance} 线";
}
internal readonly record struct DiscardRule(uint Item, int StackSize);

internal static class HuntRules
{
    private sealed record CounterRule(uint[] Targets, int DiscardSize, int KillsPerTarget, int GathersRequired);
    private static readonly Dictionary<uint, CounterRule> Rules = LoadRules();

    private static Dictionary<uint, CounterRule> LoadRules()
    {
        using var stream = typeof(HuntRules).Assembly.GetManifestResourceStream("RankSHelper.Resources.counter-targets.json")!;
        return JsonSerializer.Deserialize<Dictionary<uint, CounterRule>>(stream, JsonSerializerOptions.Web)!;
    }

    internal static ReadOnlySpan<uint> Targets(uint territory) => Rules.GetValueOrDefault(territory)?.Targets;

    internal static ReadOnlySpan<uint> KillTargets(uint territory) =>
        Rules.GetValueOrDefault(territory) is { KillsPerTarget: > 0 } rule ? rule.Targets : [];

    internal static int KillsPerTarget(uint territory) => Rules.GetValueOrDefault(territory)?.KillsPerTarget ?? 0;
    internal static bool IsKillTerritory(uint territory) => KillsPerTarget(territory) > 0;
    internal static int GathersRequired(uint territory) => Rules.GetValueOrDefault(territory)?.GathersRequired ?? 0;
    internal static bool CanReportFailure(uint territory) => IsKillTerritory(territory) || GathersRequired(territory) > 0;

    internal static DiscardRule? DiscardFor(uint territory) =>
        Rules.GetValueOrDefault(territory) is { DiscardSize: > 0 } rule ? new(rule.Targets[0], rule.DiscardSize) : null;

    internal static bool CountsKill(uint territory, uint victim, uint player, uint killer, uint owner) =>
        player != 0 && (killer == player || owner == player) && KillTargets(territory).Contains(victim);

}
