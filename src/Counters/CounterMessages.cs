namespace RankSHelper;

internal sealed class CounterMessages(HuntCatalog catalog, Configuration config)
{
    private string Place(Zone zone)
    {
        var place = Zone.WithInstance($"{catalog.WorldName(zone.World)}-{catalog.ZoneName(zone.Territory)}", zone.Instance);
        return catalog.ForTerritory(zone.Territory) is { } hunt ? $"{place} {hunt.Name}" : place;
    }

    private static string Progress(int? value) => value is { } n ? $"刷新进度 {n}%" : "刷新进度未知";
    private static string Time(long at) => DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime().ToString("MM-dd HH:mm:ss");
    private string ItemName(uint id) => id == 0 ? "任意物品" : catalog.ItemName(id);

    internal void Brief(CounterNotice notice) => Services.PrintOutcome(
        $"{Place(notice.Zone)} · {(notice.Outcome == "spawned" ? "触发成功" : "寄了")}，{Progress(notice.Probability)}。", notice.Outcome == "spawned");

    internal void Detail(CounterRound row)
    {
        if (row.Ended is not { } ended || row.Outcome is not ("spawned" or "failed")) return;
        var failed = row.Outcome == "failed";
        var bodyColor = failed ? config.FailedMessageColor : config.SpawnedMessageColor;
        var zone = row.Zone;
        var place = Zone.WithInstance($"{catalog.WorldName(zone.World)} · {catalog.ZoneName(zone.Territory)}",
            zone.Instance, compact: true);
        var hunt = catalog.ForTerritory(zone.Territory)?.Name ?? "S 怪";
        var title = failed ? $"不好啦！{hunt}寄啦！\n报告时间" : $"太好啦！{hunt}触发成功！\n触发时间";
        // 简讯只传整数，详情优先用本周期时间计算两位小数。
        double? percent = row.Window is { } window && window.Open <= ended && window.Force >= window.Open
            ? window.ProgressPercent(ended) : row.Probability;
        var progress = percent is { } n ? FormattableString.Invariant($"{n:F2}%") : "未知";
        var kills = HuntRules.IsKillTerritory(zone.Territory);
        var counts = kills ? row.Counts : row.CycleCounts ?? row.Counts;
        var total = kills ? row.AttemptTotal : row.CycleTotal;
        var players = row.RankedContributors.Where(p => p.Value > 0).ToArray();

        // 沿用原版前缀与分段配色，整条详情只写入一次聊天栏。
        var message = Services.ChatPrefix()
            .AddUiForeground($"{place}\n{title}  {Time(ended)}", bodyColor)
            .AddText("\n刷新进度  ").AddUiForeground(progress, config.HighlightColor);
        if (failed)
        {
            // 代报人可能没有贡献，旧服务缺少报告人时也不能用排名推断。
            var reporter = row.Reporter?.Trim();
            if (string.IsNullOrEmpty(reporter) || reporter == "null" || reporter.Any(char.IsControl)) reporter = "未知";
            message.AddText("\n喊寄的人  ").AddUiForeground(reporter, config.HighlightColor);
        }
        message.AddUiForeground($"\n\n计数详情（合计 {total}）", bodyColor).AddUiForeground(config.HighlightColor);
        foreach (var (id, count) in counts.OrderBy(p => p.Key))
            if (count > 0) message.AddText($"\n    {(kills ? catalog.NpcName(id) : ItemName(id))} × {count}");

        message.AddUiForegroundOff().AddText($"\n\n参与详情（共 {players.Length} 人）").AddUiForeground(config.HighlightColor);
        foreach (var (player, contribution) in players)
        {
            message.AddText($"\n    {player} × {contribution}");
            if (row.KillCountsByPlayer?.GetValueOrDefault(player) is not { } personal) continue;
            foreach (var (id, count) in personal.OrderBy(p => p.Key))
                if (count > 0) message.AddText($"\n        {catalog.NpcName(id)} × {count}");
        }
        Services.Chat.Print(message.AddUiForegroundOff().Build());
    }
}
