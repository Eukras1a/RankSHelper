namespace RankSSpawnHelperLocal;

internal readonly record struct Zone(uint World, uint Territory, uint Instance);
internal readonly record struct DiscardRule(uint Item, int StackSize);
internal enum DiscardMode { Split, Discard, SplitAndDiscard }
internal enum StackAction { Skip, Split, Discard }

internal static class HuntRules
{
    // Nuko's RankSSpawnHelper kill conditions, keyed by TerritoryType and BNpcName.
    internal static ReadOnlySpan<uint> KillTargets(uint territory) => territory switch
    {
        959 => [10461, 10462, 10463],
        957 => [10697, 10698, 10701],
        817 => [8789, 8598, 8599],
        613 => [5750, 5751],
        612 => [5685, 5671],
        402 => [3556, 3580, 3540],
        147 => [113],
        _ => [],
    };

    internal static DiscardRule? DiscardFor(uint territory) => territory switch
    {
        621 => new(0, 1),       // 基拉巴尼亚湖区使用玩家选定的物品
        813 => new(27850, 1),   // 雷克兰德
        961 => new(36256, 5),   // 厄尔庇斯
        1189 => new(7767, 50),  // 亚克特尔树海
        _ => null,
    };

    internal static bool CountsKill(uint territory, uint victim, uint player, uint killer, uint owner) =>
        player != 0 && (killer == player || owner == player) && KillTargets(territory).Contains(victim);

    internal static StackAction ForStack(DiscardMode mode, int quantity, int required)
    {
        if (quantity == required && mode != DiscardMode.Split) return StackAction.Discard;
        if (quantity > required && mode != DiscardMode.Discard) return StackAction.Split;
        return StackAction.Skip;
    }
}
