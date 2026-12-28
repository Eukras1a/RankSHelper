using System.Text.Json;

namespace RankSHelper;

internal readonly record struct DiscardRule(uint Item, int StackSize)
{
    internal bool MatchesItem(uint item) => item != 0 && (Item == 0 || Item == item);
    internal bool Matches(uint item, long quantity) => MatchesItem(item) && quantity >= StackSize;
}

internal static class HuntRules
{
    private sealed record CounterRule(uint[] Targets, int DiscardSize, int KillsPerTarget, int GathersRequired,
        int DiscardsRequired, int MinionsRequired, bool Craft, bool DisableFailure);
    private static readonly Dictionary<uint, CounterRule> Rules = LoadRules();

    private static Dictionary<uint, CounterRule> LoadRules()
    {
        using var stream = typeof(HuntRules).Assembly.GetManifestResourceStream("RankSHelper.Resources.counter-targets.json")!;
        return JsonSerializer.Deserialize<Dictionary<uint, CounterRule>>(stream, JsonSerializerOptions.Web)!;
    }

    internal static IEnumerable<uint> CounterTerritories => Rules.Keys;
    internal static ReadOnlySpan<uint> Targets(uint territory) => Rules.GetValueOrDefault(territory)?.Targets;
    internal static bool Tracks(uint territory) => Rules.ContainsKey(territory);
    internal static int MinionsRequired(uint territory) => Rules.GetValueOrDefault(territory)?.MinionsRequired ?? 0;

    internal const uint WeeEa = 423;

    // TerritoryType → Companion。南迪接受任意宠物，不参与自动切换。
    internal static readonly IReadOnlyDictionary<uint, uint> RequiredPets = new Dictionary<uint, uint>
    {
        [397] = 148,   // 库尔札斯西部高地 · 皇家贝希摩斯宝宝
        [614] = 215,   // 延夏 · 迷你亚历山大
        [816] = 303,   // 伊尔美格 · 朱孔雀
        [956] = 434,   // 迷津 · 小巨魔
        [960] = WeeEa, // 天外天垓 · 小异亚
        [1188] = 180,  // 克扎玛乌卡湿地 · 蓝闪蝶
    }.AsReadOnly();

    // Keep in sync with Extra's CampingRule.UsesPoints and FateRule.NeedsPatrol.
    internal static bool RequiresSpawnPoints(uint territory) => territory switch
    {
        135 or 139 or 153 or 397 or 614 or 816 or 956 or 960 or 1187 or 1188 => true, // 踩点挂机
        141 or 815 or 958 or 1192 => true, // 特殊踩点
        622 => true, // 太阳神草原：石人 FATE 成功后巡点
        _ => false,
    };

    internal static ReadOnlySpan<uint> KillTargets(uint territory) =>
        Rules.GetValueOrDefault(territory) is { KillsPerTarget: > 0 } rule ? rule.Targets : [];

    internal static int KillsPerTarget(uint territory) => Rules.GetValueOrDefault(territory)?.KillsPerTarget ?? 0;
    internal static bool IsKillTerritory(uint territory) => KillsPerTarget(territory) > 0;
    internal static int GathersRequired(uint territory) => Rules.GetValueOrDefault(territory)?.GathersRequired ?? 0;
    internal static bool IsCraftTerritory(uint territory) => Rules.GetValueOrDefault(territory)?.Craft == true;
    internal static bool UsesCountWindow(uint territory) =>
        IsKillTerritory(territory) || GathersRequired(territory) > 0 || IsCraftTerritory(territory);
    internal static int DiscardsRequired(uint territory) => Rules.GetValueOrDefault(territory)?.DiscardsRequired ?? 0;
    internal static bool CanReportFailure(uint territory) =>
        Rules.GetValueOrDefault(territory) is { DisableFailure: false } rule &&
        (rule.KillsPerTarget > 0 || rule.GathersRequired > 0 || rule.DiscardsRequired > 0 || rule.MinionsRequired > 0);

    internal static DiscardRule? DiscardFor(uint territory) =>
        Rules.GetValueOrDefault(territory) is { DiscardSize: > 0 } rule ? new(rule.Targets[0], rule.DiscardSize) : null;

    internal static bool CountsKill(uint territory, uint victim, uint player, uint killer, uint owner) =>
        player != 0 && (killer == player || owner == player) && KillTargets(territory).Contains(victim);
}
