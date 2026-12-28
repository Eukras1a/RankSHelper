using System.Text;

namespace RankSHelper;

internal sealed class CounterDetail
{
    internal const string Prefix = "[S怪小助手] ";
    internal const string Copied = "详情已复制到剪贴板。";
    internal const string CopyFailed = "未能复制到剪贴板。";
    internal enum Tone { Normal, Body, Highlight }
    internal readonly List<(Tone Tone, string Text)> Parts = [];
    internal string Text => string.Concat(Parts.Select(part => part.Text));

    internal static string Brief(CounterNotice notice, string world, string map, string? hunt)
    {
        if (notice.Outcome == "early") return $"有猪猪连CD都没进就想触发了！ --> {map}--{world}";
        var place = Zone.WithInstance($"{world}-{map}", notice.Zone.Instance);
        if (!string.IsNullOrEmpty(hunt)) place += $" {hunt}";
        var progress = notice.Probability is { } n ? $"刷新进度 {n}%" : "刷新进度未知";
        return $"{place} · {(notice.Outcome == "spawned" ? "触发成功" : "寄了")}，{progress}。";
    }

    // 独立结算
    internal static CounterRound? ForAttempt(CounterRound row, string player, bool scoped, CounterRound? live)
    {
        if (HuntRules.IsKillTerritory(row.Zone.Territory))
            return row.KillCountsByPlayer == null && row.OwnCounts is { } kills &&
                (scoped || row.Outcome == "failed" || row.Failures == 0)
                    ? row with { KillCountsByPlayer = new() { [player] = kills } } : row;

        if (row.CycleCounts == null) return row;

        var attempt = row;
        if (row.Outcome == "spawned" && row.Failures > 0 && row.AttemptTotal == row.CycleTotal)
        {
            if (live == null || row.Id <= 0 || live.Id != row.Id || live.Zone != row.Zone ||
                live.CycleCounts == null || live.CycleTotal != row.CycleTotal ||
                row.CycleCounts.Any(p => live.CycleCounts.GetValueOrDefault(p.Key) != p.Value)) return null;
            attempt = live;
        }

        var total = attempt.AttemptTotal;
        var players = row.Contributors;
        if (total <= 0 || players == null || players.GetValueOrDefault(player) <= 0) return null;
        if (players.Values.Sum() != total)
        {
            // 旧数据处理
            var own = attempt.OwnCounts?.Values.Sum() ?? (players.Count == 1 ? total : 0);
            if (own <= 0 || own > total) return null;
            var current = new Dictionary<string, long> { [player] = own };
            if (players.Count == 2 && own < total) current[players.Keys.Single(name => name != player)] = total - own;
            players = current;
        }
        return new CounterRound(row.Id, row.Zone, row.Started, row.Updated, row.Ended, row.Outcome,
            row.Reporter, attempt.Counts, players, row.Window, row.Probability, CycleStarted: row.CycleStarted,
            Failures: row.Failures) { OwnCounts = attempt.OwnCounts };
    }

    internal static bool Participated(CounterRound row, string player) =>
        HuntRules.IsKillTerritory(row.Zone.Territory)
            ? row.KillCountsByPlayer?.GetValueOrDefault(player)?.Values.Any(n => n > 0) == true
            : row.Contributors?.GetValueOrDefault(player) > 0 && (row.OwnCounts == null || row.OwnCounts.Values.Any(n => n > 0));

    internal static CounterDetail Format(CounterRound row, string world, string map, string? hunt, Func<uint, string> targetName,
        string? character = null, KeyValuePair<uint, long>[]? localDiscards = null)
    {
        var ended = row.Ended ?? throw new ArgumentException("缺少结算时间", nameof(row));
        var failed = row.Outcome == "failed";
        var place = Zone.WithInstance($"{world} · {map}", row.Zone.Instance, compact: true);
        hunt ??= "S 怪";
        var title = failed ? $"不好啦！{hunt}寄啦！\n报告时间" : $"太好啦！{hunt}触发成功！\n触发时间";
        var time = DateTimeOffset.FromUnixTimeMilliseconds(ended).ToLocalTime().ToString("MM-dd HH:mm:ss");
        // 简讯
        double? percent = row.Window is { } window && window.Open <= ended && window.Force >= window.Open
            ? window.ProgressPercent(ended) : row.Probability;
        var progress = percent is { } n ? FormattableString.Invariant($"{n:F2}%") : "未知";
        var detail = new CounterDetail();
        var parts = detail.Parts;
        parts.Add((Tone.Body, $"{place}\n{title}  {time}"));
        parts.Add((Tone.Normal, "\n刷新进度  "));
        parts.Add((Tone.Highlight, progress));
        if (failed)
        {
            var reporter = row.Reporter?.Trim();
            if (reporter is null or "" or "null" || reporter.Any(char.IsControl)) reporter = "未知";
            parts.Add((Tone.Normal, "\n喊寄的人  "));
            parts.Add((Tone.Highlight, reporter));
        }

        parts.Add((Tone.Body, $"\n\n计数详情（合计 {row.AttemptTotal}）"));
        var lines = new StringBuilder();
        void AddCounts(Dictionary<uint, long> values, string indent)
        {
            foreach (var entry in values.OrderBy(p => p.Key))
            {
                if (entry.Value <= 0) continue;
                var name = entry.Key == 0 ? "任意物品" : targetName(entry.Key);
                lines.Append($"\n{indent}{name} × {entry.Value}");
            }
        }
        AddCounts(row.Counts, "    ");
        parts.Add((Tone.Highlight, lines.ToString()));
        lines.Clear();
        var players = row.RankedContributors.Where(p => p.Value > 0).ToArray();
        var partial = row.KillCountsByPlayer == null && players.Sum(p => p.Value) < row.AttemptTotal;
        parts.Add((Tone.Normal, partial ? "\n\n本人贡献" : $"\n\n参与详情（共 {players.Length} 人）"));
        foreach (var player in players)
        {
            var name = player.Key.Any(char.IsControl) ? "未知" : player.Key;
            lines.Append($"\n    {name} × {player.Value}");
            if (row.KillCountsByPlayer?.GetValueOrDefault(player.Key) is { } personal)
                AddCounts(personal, "        ");
            if (player.Key == character && localDiscards != null)
                foreach (var item in localDiscards)
                    lines.Append($"\n        {targetName(item.Key)} - {item.Value}");
        }
        parts.Add((Tone.Highlight, lines.ToString()));
        return detail;
    }
}

internal sealed class CounterClipboard
{
    // 离线结算
    private readonly Dictionary<Zone, (string Player, long Ended, string Outcome)> last = [];

    internal bool TryCopy(CounterRound row, string player, Func<string> getText, Action<string> write)
    {
        if (row.Ended is not { } ended || row.Outcome is not ("failed" or "spawned")) return false;
        var territory = row.Zone.Territory;
        if (!HuntRules.IsKillTerritory(territory) &&
            (row.Outcome != "spawned" || HuntRules.DiscardFor(territory) == null)) return false;
        var key = (player, ended, row.Outcome);
        if (last.GetValueOrDefault(row.Zone) == key || !CounterDetail.Participated(row, player)) return false;
        write(getText());
        last[row.Zone] = key;
        return true;
    }
}
