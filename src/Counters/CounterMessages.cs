namespace RankSHelper;

internal sealed class CounterMessages(HuntCatalog catalog)
{
    private string Place(Zone zone) => Zone.WithInstance($"{catalog.WorldName(zone.World)}-{catalog.ZoneName(zone.Territory)}", zone.Instance);
    private static string Chance(int? probability) => probability is { } n ? $"{n}%" : "未知";
    private static string Time(long at) => DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime().ToString("MM-dd HH:mm:ss");

    internal void Brief(CounterNotice notice) => Services.PrintOutcome(
        $"{Place(notice.Zone)}  {(notice.Outcome == "spawned" ? "触发成功" : "寄了")}，触发概率{Chance(notice.Probability)}。", notice.Outcome == "spawned");

    internal void Detail(CounterRound row)
    {
        if (row.Ended is not { } ended) return;
        var success = row.Outcome == "spawned";
        void Print(string line) => Services.PrintOutcome(line, success);
        var totals = row.CycleCounts ?? row.Counts;
        var total = totals.Values.Sum();
        var participants = row.Contributors ?? [];
        var own = participants.GetValueOrDefault(Services.Character);
        var kind = HuntRules.IsKillTerritory(row.Zone.Territory) ? "击杀" : HuntRules.GathersRequired(row.Zone.Territory) > 0 ? "采集" : "舍弃";
        var hunt = catalog.ForTerritory(row.Zone.Territory)?.Name;
        var start = row.Window is { } window && window.Open <= ended ? window.Open : row.CycleStarted != 0 && row.CycleStarted <= ended ? row.CycleStarted : row.Started;
        Print($"{Place(row.Zone)} {hunt} · {CounterSync.OutcomeName(row.Outcome)}，触发概率{Chance(row.Probability)}，本周期{kind} {total} 次，你参与 {own} 次。");
        if (row.Failures > 0) Print(success ? $"本周期已寄 {row.Failures} 次。" : $"本轮{kind} {row.Counts.Values.Sum()} 次，本周期已寄 {row.Failures} 次。");
        if (row.Window == null && kind == "舍弃") Print($"结算时间 {Time(ended)}，最早可触发时间未知。");
        else Print($"{(row.Window == null ? "首次记录" : "开始")} {Time(start)}，结算 {Time(ended)}，历时 {TimeSpan.FromMilliseconds(Math.Max(0, ended - start)).TotalMinutes:0.#} 分钟。");
        foreach (var (id, n) in totals.OrderBy(p => p.Key))
        {
            var name = HuntRules.IsKillTerritory(row.Zone.Territory) ? catalog.NpcName(id) : id == 0 ? "任意物品" : catalog.ItemName(id);
            Print($"{name} × {n}");
        }
        foreach (var group in row.RankedContributors.Chunk(5))
            Print(string.Join("，", group.Select(x => $"{x.Key}-{x.Value}")));
    }
}
