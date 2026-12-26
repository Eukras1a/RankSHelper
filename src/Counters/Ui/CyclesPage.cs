using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CyclesPage(HuntCatalog catalog, KillCounter counter, CounterSync sync, CounterWidgets widgets)
{
    private readonly HashSet<long> expandedCycles = [];
    private readonly HashSet<long> seenCycles = [];

    internal void Draw()
    {
        UiWidgets.SectionHeader("当前触发周期", "查看本服所有正在进行的 S 怪触发周期与参与者统计", FontAwesomeIcon.Bolt);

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
        UiWidgets.Badge(sync.Ready ? "全服实时同步" : "离线 · 仅显示本机", sync.Ready ? UiTheme.Success : UiTheme.Warning, sync.Ready ? UiTheme.SuccessSoft : UiTheme.WarningSoft);
        ImGui.Spacing();

        if (sync.Ready)
        {
            var rows = sync.SortedActive;
            if (rows.Length == 0)
            {
                UiWidgets.BeginCard("cyc_empty", accentLeft: UiTheme.TextMuted);
                ImGui.TextColored(UiTheme.TextMuted, "当前服务器暂无进行中的触发周期。");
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
            ImGui.TextColored(UiTheme.TextMuted, $"开始于 {UiWidgets.FormatTime(run.CycleStarted == 0 ? run.Started : run.CycleStarted)}");
            ImGui.Spacing();
            widgets.DrawTargetProgressList(zone, run.CycleCounts());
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

    private void DrawCycleCard(CounterRound row, bool expanded, Action onToggle)
    {
        // 湖区按本轮进度判断能否报告失败，周期累计单独保留在标题栏。
        var counts = HuntRules.DiscardsRequired(row.Zone.Territory) > 0 ? row.Counts : row.CycleCounts ?? row.Counts;
        var started = row.CycleStarted == 0 ? row.Started : row.CycleStarted;
        var accent = row.Failures > 0 ? UiTheme.Danger : row.Window != null ? UiTheme.Aether : UiTheme.Gold;

        UiWidgets.BeginCard($"cycle_{row.Id}", accentLeft: accent);
        var availW = UiWidgets.AvailWidth;
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();

        var loc = widgets.Location(row.Zone);
        var huntName = catalog.ForTerritory(row.Zone.Territory)?.Name;
        var title = string.IsNullOrEmpty(huntName) ? loc : $"{loc} · {huntName}";
        var titleSize = ImGui.CalcTextSize(title);

        var headerH = Math.Max(UiTheme.Px(26f), titleSize.Y + UiTheme.Px(4f));
        if (ImGui.InvisibleButton($"##cycle_hdr_{row.Id}", new Vector2(availW, headerH)))
            onToggle();
        var hovered = ImGui.IsItemHovered();

        var chevron = expanded ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight;
        UiWidgets.DrawCenteredIcon(draw, pos, new Vector2(UiTheme.Px(16f), headerH), chevron, hovered ? UiTheme.GoldBright : UiTheme.TextSecondary);
        draw.AddText(new Vector2(pos.X + UiTheme.Px(22f), pos.Y + (headerH - titleSize.Y) * 0.5f), UiTheme.U32(hovered ? UiTheme.GoldBright : UiTheme.TextPrimary), title);

        // Right-aligned badges: total count + optional failures
        var totalStr = $"累计 {row.CycleTotal} 次";
        var totalSize = ImGui.CalcTextSize(totalStr);
        var badgeH = totalSize.Y + UiTheme.Px(6f);
        var badgeW = totalSize.X + UiTheme.Px(16f);
        var badgePos = new Vector2(pos.X + availW - badgeW, pos.Y + (headerH - badgeH) * 0.5f);
        draw.AddRectFilled(badgePos, badgePos + new Vector2(badgeW, badgeH), UiTheme.U32(UiTheme.GoldSoft), badgeH * 0.5f);
        draw.AddText(badgePos + new Vector2(UiTheme.Px(8f), UiTheme.Px(3f)), UiTheme.U32(UiTheme.GoldBright), totalStr);

        if (row.Failures > 0)
        {
            var failStr = $"已寄 {row.Failures}";
            var failSize = ImGui.CalcTextSize(failStr);
            var fW = failSize.X + UiTheme.Px(14f);
            var fPos = new Vector2(badgePos.X - fW - UiTheme.Px(6f), badgePos.Y);
            draw.AddRectFilled(fPos, fPos + new Vector2(fW, badgeH), UiTheme.U32(UiTheme.DangerSoft), badgeH * 0.5f);
            draw.AddText(fPos + new Vector2(UiTheme.Px(7f), UiTheme.Px(3f)), UiTheme.U32(UiTheme.Danger), failStr);
        }

        if (expanded)
        {
            ImGui.Spacing();
            var meta = row.Failures > 0
                ? $"开始于 {UiWidgets.FormatTime(started)}  ·  本轮已完成 {row.AttemptTotal} 次"
                : $"开始于 {UiWidgets.FormatTime(started)}";
            ImGui.TextColored(UiTheme.TextMuted, meta);

            if (row.Window != null)
            {
                ImGui.Spacing();
                UiWidgets.WindowTimeline(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), row.Window);
            }

            ImGui.Spacing();
            widgets.DrawTargetProgressList(row.Zone, counts, HuntRules.IsCraftTerritory(row.Zone.Territory) ? row : null);

            if (row.Contributors is { Count: > 0 })
            {
                ImGui.Spacing();
                ImGui.TextColored(UiTheme.TextSecondary, $"参与玩家 ({row.Contributors.Count})");
                ImGui.Spacing();
                DrawContributorChips(row.RankedContributors, availW);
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
