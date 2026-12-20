using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CounterMessages(HuntCatalog catalog)
{
    private string Place(Zone zone)
    {
        var place = Zone.WithInstance($"{catalog.WorldName(zone.World)}-{catalog.ZoneName(zone.Territory)}", zone.Instance);
        return catalog.ForTerritory(zone.Territory) is { } hunt ? $"{place} {hunt.Name}" : place;
    }

    private static string Progress(int? value) => value is { } n ? $"刷新进度 {n}%" : "刷新进度未知";
    private static string Time(long at) => DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime().ToString("MM-dd HH:mm:ss");

    internal void Brief(CounterNotice notice) => Services.PrintOutcome(
        $"{Place(notice.Zone)} · {(notice.Outcome == "spawned" ? "触发成功" : "寄了")}，{Progress(notice.Probability)}。", notice.Outcome == "spawned");

    internal void Detail(CounterRound row)
    {
        if (row.Ended is not { } ended || row.Outcome == null) return;
        Brief(new(row.Id, row.Zone, row.Outcome, row.Probability));
        void Print(string line) => Services.PrintOutcome(line, row.Outcome == "spawned", prefix: false);
        long? earliest = row.Window is { } window && window.Open <= ended ? window.Open : null;
        if (earliest == null && HuntRules.DiscardFor(row.Zone.Territory) != null)
            Print($"结算时间 {Time(ended)}，最早可触发时间未知。");
        else
        {
            var start = earliest ?? (row.CycleStarted > 0 && row.CycleStarted <= ended ? row.CycleStarted : row.Started);
            var duration = ended > start ? UiWidgets.FormatDuration(TimeSpan.FromMilliseconds(ended - start)) : "0秒";
            Print($"{(earliest.HasValue ? "最早可触发" : "首次记录")} {Time(start)}，结算 {Time(ended)}，历时 {duration}。");
        }
        if (!HuntRules.IsKillTerritory(row.Zone.Territory))
        {
            foreach (var (id, n) in (row.CycleCounts ?? row.Counts).OrderBy(p => p.Key))
                Print($"{(id == 0 ? "任意物品" : catalog.ItemName(id))} × {n}");
        }
        foreach (var (player, total) in row.RankedContributors)
        {
            if (total <= 0) continue;
            Print($"{player}-{total}");
            if (row.KillCountsByPlayer?.GetValueOrDefault(player) is not { } counts) continue;
            foreach (var (id, n) in counts.OrderBy(p => p.Key))
                if (n > 0) Print($"{catalog.NpcName(id)} x {n}");
        }
    }
}
