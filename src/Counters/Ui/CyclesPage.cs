using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CyclesPage(HuntCatalog catalog, KillCounter counter, CounterSync sync, CounterWidgets widgets)
{
    private readonly HashSet<long> expandedCycles = [];
    private readonly HashSet<long> seenCycles = [];
    private CycleFailure[]? failureSnapshot;
    private CycleFailure[][] failureGroups = [];
    private uint failureWorld;
    private int failureCount, failurePage;
    private Zone? expandedFailures;
    private bool? showFailures;

    internal void Draw()
    {
        UiWidgets.SectionHeader("当前触发周期", FontAwesomeIcon.Bolt);

        var world = Services.CurrentZone.World;
        if (world == 0)
        {
            UiWidgets.BeginCard("cyc_offline", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextSecondary, "登录后可查看当前所在服务器的触发周期。");
            UiWidgets.EndCard();
            return;
        }

        UiWidgets.Badge(catalog.WorldName(world), UiTheme.GoldBright, UiTheme.GoldSoft, FontAwesomeIcon.Globe);
        ImGui.SameLine();
        UiWidgets.Badge(sync.Ready ? "本服实时同步" : "离线 · 仅显示本机", sync.Ready ? UiTheme.Success : UiTheme.Warning, sync.Ready ? UiTheme.SuccessSoft : UiTheme.WarningSoft);
        ImGui.Spacing();

        if (sync.Ready)
        {
            var rows = sync.SortedActive;
            if (sync.SupportsCycleFailures && DrawFailureTab(world, rows.Length)) return;
            if (rows.Length == 0)
            {
                UiWidgets.BeginCard("cyc_empty", accentLeft: UiTheme.TextMuted);
                ImGui.TextColored(UiTheme.TextMuted, "当前服务器暂无进行中的计数。");
                UiWidgets.EndCard();
                return;
            }

            foreach (var row in rows)
            {
                if (seenCycles.Add(row.Id) && (row.Zone == Services.CurrentZone || rows.Length <= 2))
                    expandedCycles.Add(row.Id);

                var expanded = expandedCycles.Contains(row.Id);
                DrawCycleCard(row, expanded, () =>
                {
                    if (!expandedCycles.Remove(row.Id)) expandedCycles.Add(row.Id);
                });
                ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
            }
            return;
        }

        var any = false;
        foreach (var (zone, run) in counter.Sessions)
        {
            if (zone.World != world || (run.Counts.Count == 0 && run.Failures == 0)) continue;
            any = true;
            UiWidgets.BeginCard($"cyc_local_{zone}", accentLeft: UiTheme.Aether);
            ImGui.TextColored(UiTheme.TextPrimary, widgets.Location(zone));
            ImGui.TextColored(UiTheme.TextMuted, $"本轮开始于 {UiWidgets.FormatTime(run.Started)}");
            ImGui.Spacing();
            widgets.DrawTargetProgressList(zone, run.Counts);
            UiWidgets.EndCard();
            ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
        }
        if (!any)
        {
            UiWidgets.BeginCard("cyc_local_empty", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextMuted, "暂无进行中的触发周期。");
            UiWidgets.EndCard();
        }
    }

    internal int ActiveCount(uint world)
    {
        if (!sync.Ready || world == 0) return 0;
        var count = sync.Active.Count;
        if (!sync.SupportsCycleFailures) return count;
        RefreshFailures(world);
        foreach (var group in failureGroups)
            if (!sync.Active.ContainsKey(group[0].Zone)) count++;
        return count;
    }

    private void RefreshFailures(uint world)
    {
        // 服务端每次整批替换。按最新一次失败的时间排列分线，同一分线内也保持倒序。
        if (failureWorld != world || failureSnapshot != sync.CycleFailures)
        {
            failureWorld = world;
            failureSnapshot = sync.CycleFailures;
            failureGroups = failureSnapshot.Where(r => r.Zone.World == world)
                .GroupBy(r => r.Zone).Select(g => g.ToArray()).ToArray();
            failureCount = failureGroups.Sum(group => group.Length);
            if (!failureGroups.Any(group => group[0].Zone == expandedFailures)) expandedFailures = null;
        }
    }

    private bool DrawFailureTab(uint world, int active)
    {
        RefreshFailures(world);
        var failures = showFailures ?? (active == 0 && failureCount > 0);
        var size = new Vector2(MathF.Floor((UiWidgets.AvailWidth - ImGui.GetStyle().ItemSpacing.X) / 2), 0);
        if (UiWidgets.ActionButton("##cyc_counts", $"触发计数（{active}）",
                variant: failures ? ButtonVariant.Secondary : ButtonVariant.Primary, size: size))
            showFailures = failures = false;
        ImGui.SameLine();
        if (UiWidgets.ActionButton("##cyc_failures", $"失败记录（{failureCount}）",
                variant: failures ? ButtonVariant.Primary : ButtonVariant.Secondary, size: size))
            showFailures = failures = true;
        ImGui.Spacing();
        if (!failures) return false;

        if (!sync.SilverFailuresReady)
            ImGui.TextColored(UiTheme.Warning, "银山雀儿暂未同步，记录可能不完整。");
        if (failureCount == 0)
            ImGui.TextColored(UiTheme.TextSecondary, "本服当前触发周期内暂无失败记录。");
        foreach (var group in failureGroups) DrawFailureGroup(group);
        return true;
    }

    private void DrawFailureGroup(CycleFailure[] rows)
    {
        var zone = rows[0].Zone;
        var width = UiWidgets.BeginCard($"cyc_fail_{zone}", zone == Services.CurrentZone ? UiTheme.Gold : UiTheme.Aether);
        var map = catalog.ZoneName(zone.Territory);
        var hunt = catalog.ForTerritory(zone.Territory)?.Name;
        var title = $"{Zone.WithInstance(hunt ?? map, zone.Instance)} · 共 {rows.Length} 次";
        var fullTitle = $"{title} · {map}";
        var separateMap = hunt != null && ImGui.CalcTextSize(fullTitle).X + UiTheme.Px(22f) > width;
        if (hunt != null && !separateMap) title = fullTitle;
        var expanded = rows.Length > 1 && expandedFailures == zone;
        if (rows.Length == 1) ImGui.TextColored(UiTheme.TextPrimary, title);
        else if (UiWidgets.Foldout("##expand", title, ref expanded))
        {
            expandedFailures = expanded ? zone : null;
            failurePage = 0;
        }
        if (separateMap) ImGui.TextColored(UiTheme.TextSecondary, map);

        const int pageSize = 6;
        var last = (rows.Length - 1) / pageSize;
        if (expanded) failurePage = Math.Min(failurePage, last);
        var start = expanded ? failurePage * pageSize : 0;
        var end = expanded ? Math.Min(rows.Length, start + pageSize) : 1;
        for (var i = start; i < end; i++)
        {
            var row = rows[i];
            var time = DateTimeOffset.FromUnixTimeMilliseconds(row.At).ToLocalTime();
            var silver = row.Source == "silver";
            var mode = row.Auto switch { true => " · 自动", false => " · 手动", null => "" };
            var source = (silver ? "银山雀儿" : "小助手") + mode;
            var reporter = string.IsNullOrWhiteSpace(row.Reporter) ? "匿名" : row.Reporter;
            var right = ImGui.GetCursorScreenPos().X + width;
            ImGui.TextColored(UiTheme.TextSecondary, $"{time:MM-dd HH:mm:ss}");
            ImGui.SameLine();
            ImGui.TextColored(silver ? UiTheme.Aether : UiTheme.GoldBright, source);
            if (ImGui.GetItemRectMax().X + ImGui.GetStyle().ItemSpacing.X + ImGui.CalcTextSize(reporter).X <= right)
                ImGui.SameLine();
            ImGui.TextColored(UiTheme.TextPrimary, reporter);
        }
        if (expanded && last > 0)
        {
            if (UiWidgets.ActionButton("##newer", "上一页", disabled: failurePage == 0)) failurePage--;
            ImGui.SameLine();
            ImGui.TextUnformatted($"{failurePage + 1} / {last + 1}");
            ImGui.SameLine();
            if (UiWidgets.ActionButton("##older", "下一页", disabled: failurePage == last)) failurePage++;
        }
        UiWidgets.EndCard();
    }

    private void DrawCycleCard(CounterRound row, bool expanded, Action onToggle)
    {
        // 只合并展示次数。结算、贡献和本轮进度仍使用原生计数。
        var failures = row.Failures;
        if (sync.SupportsCycleFailures)
        {
            failures = 0;
            foreach (var group in failureGroups)
                if (group[0].Zone == row.Zone) { failures = group.Length; break; }
        }
        var accent = failures > 0 ? UiTheme.Danger : row.Window != null ? UiTheme.Aether : UiTheme.Gold;

        UiWidgets.BeginCard($"cycle_{row.Id}", accentLeft: accent);
        var availW = UiWidgets.AvailWidth;
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();

        var loc = widgets.Location(row.Zone);
        var huntName = catalog.ForTerritory(row.Zone.Territory)?.Name;
        var title = string.IsNullOrEmpty(huntName) ? loc : $"{loc} · {huntName}";
        if (UiWidgets.Foldout($"##cycle_hdr_{row.Id}", title, ref expanded)) onToggle();
        var headerH = ImGui.GetItemRectSize().Y;

        var totalStr = $"本轮 {row.AttemptTotal} 次";
        var totalSize = ImGui.CalcTextSize(totalStr);
        var badgeH = totalSize.Y + UiTheme.Px(6f);
        var badgeW = totalSize.X + UiTheme.Px(16f);
        var badgePos = new Vector2(pos.X + availW - badgeW, pos.Y + (headerH - badgeH) * 0.5f);
        draw.AddRectFilled(badgePos, badgePos + new Vector2(badgeW, badgeH), UiTheme.U32(UiTheme.GoldSoft), badgeH * 0.5f);
        draw.AddText(badgePos + new Vector2(UiTheme.Px(8f), UiTheme.Px(3f)), UiTheme.U32(UiTheme.GoldBright), totalStr);

        if (failures > 0)
        {
            var failStr = $"已寄 {failures}";
            var failSize = ImGui.CalcTextSize(failStr);
            var fW = failSize.X + UiTheme.Px(14f);
            var fPos = new Vector2(badgePos.X - fW - UiTheme.Px(6f), badgePos.Y);
            draw.AddRectFilled(fPos, fPos + new Vector2(fW, badgeH), UiTheme.U32(UiTheme.DangerSoft), badgeH * 0.5f);
            draw.AddText(fPos + new Vector2(UiTheme.Px(7f), UiTheme.Px(3f)), UiTheme.U32(UiTheme.Danger), failStr);
        }

        if (expanded)
        {
            ImGui.Spacing();
            ImGui.TextColored(UiTheme.TextMuted, $"本轮开始于 {UiWidgets.FormatTime(row.Started)}");

            if (row.Window != null)
            {
                ImGui.Spacing();
                UiWidgets.WindowTimeline(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), row.Window);
            }

            ImGui.Spacing();
            widgets.DrawTargetProgressList(row.Zone, row.Counts, HuntRules.IsCraftTerritory(row.Zone.Territory) ? row : null);

            if (row.RankedContributors is { Length: > 0 } players)
            {
                ImGui.Spacing();
                ImGui.TextColored(UiTheme.TextSecondary, $"参与玩家 ({players.Length}) · 本周期累计贡献");
                ImGui.Spacing();
                DrawContributorChips(players, availW);
            }
        }

        UiWidgets.EndCard();
    }

    private static void DrawContributorChips(KeyValuePair<string, long>[] contributors, float maxWidth)
    {
        var draw = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var x = start.X;
        var y = start.Y;
        var gapX = UiTheme.Px(6f);
        var gapY = UiTheme.Px(6f);
        var lineH = ImGui.GetFontSize() + UiTheme.Px(8f);

        for (var i = 0; i < contributors.Length; i++)
        {
            var (player, count) = contributors[i];
            var label = i == 0 ? $"#1 {player} · {count}" : $"{player} · {count}";
            var size = ImGui.CalcTextSize(label);
            var chipW = size.X + UiTheme.Px(14f);
            if (x > start.X && x + chipW > start.X + maxWidth)
            {
                x = start.X;
                y += lineH + gapY;
            }
            var isTop = i == 0;
            var bg = isTop ? UiTheme.GoldSoft : UiTheme.BgInput;
            var border = isTop ? UiTheme.BorderAccent : UiTheme.BorderSubtle;
            var fg = isTop ? UiTheme.GoldBright : UiTheme.TextSecondary;
            var chipPos = new Vector2(x, y);
            draw.AddRectFilled(chipPos, chipPos + new Vector2(chipW, lineH), UiTheme.U32(bg), lineH * 0.5f);
            draw.AddRect(chipPos, chipPos + new Vector2(chipW, lineH), UiTheme.U32(border), lineH * 0.5f);
            draw.AddText(chipPos + new Vector2(UiTheme.Px(7f), UiTheme.Px(4f)), UiTheme.U32(fg), label);
            x += chipW + gapX;
        }

        ImGui.SetCursorScreenPos(new Vector2(start.X, y + lineH));
        ImGui.Dummy(Vector2.Zero);
    }
}
