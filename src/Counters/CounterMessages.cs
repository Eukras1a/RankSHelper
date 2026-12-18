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

    internal void Detail(CounterRound row, string character)
    {
        if (row.Ended is not { } ended || row.Outcome == null) return;
        var success = row.Outcome == "spawned";
        void Print(string line) => Services.PrintOutcome(line, success);
        var own = row.Contributors?.GetValueOrDefault(character) ?? 0;
        var totals = row.CycleCounts ?? row.Counts;
        var kind = HuntRules.IsKillTerritory(row.Zone.Territory) ? "击杀" : HuntRules.GathersRequired(row.Zone.Territory) > 0 ? "采集" : "舍弃";
        Print($"{Place(row.Zone)} · {CounterSync.OutcomeName(row.Outcome)}，{Progress(row.Probability)}，本周期{kind} {row.CycleTotal} 次，你参与 {own} 次。");
        if (row.Failures > 0) Print(success ? $"本周期已寄 {row.Failures} 次。" : $"本轮{kind} {row.AttemptTotal} 次，本周期已寄 {row.Failures} 次。");
        long? earliest = row.Window is { } window && window.Open <= ended ? window.Open : null;
        if (earliest == null && kind == "舍弃") Print($"结算时间 {Time(ended)}，最早可触发时间未知。");
        else
        {
            var start = earliest ?? (row.CycleStarted > 0 && row.CycleStarted <= ended ? row.CycleStarted : row.Started);
            var duration = ended > start ? UiWidgets.FormatDuration(TimeSpan.FromMilliseconds(ended - start)) : "0秒";
            Print($"{(earliest.HasValue ? "最早可触发" : "首次记录")} {Time(start)}，结算 {Time(ended)}，历时 {duration}。");
        }
        foreach (var (id, n) in totals.OrderBy(p => p.Key))
        {
            var name = HuntRules.IsKillTerritory(row.Zone.Territory) ? catalog.NpcName(id) : id == 0 ? "任意物品" : catalog.ItemName(id);
            Print($"{name} × {n}");
        }
        foreach (var group in row.RankedContributors.Chunk(5))
            Print(string.Join("，", group.Select(x => $"{x.Key}-{x.Value}")));
    }
}
