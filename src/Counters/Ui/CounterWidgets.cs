using System.Numerics;
using Dalamud.Bindings.ImGui;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CounterWidgets(CounterSync sync, HuntCatalog catalog)
{
    private readonly Dictionary<Zone, string> locations = [];

    internal static string ReportHint(Zone zone) => HuntRules.MinionsRequired(zone.Territory) > 0
        ? "报告本线狭缝触发失败，仅发送简讯" : "报告本线本轮失败，本周期继续累计";

    internal void DrawCurrent(Zone zone, bool hud)
    {
        var field = sync.Field;
        var required = HuntRules.MinionsRequired(zone.Territory);
        if (required > 0)
        {
            var count = field.Zone == zone ? field.Nearby : 0;
            var met = count >= required;
            ImGui.TextColored(hud ? UiTheme.TextWhite : UiTheme.TextSecondary, $"小异亚 · {FieldCounters.Radius} 米内");
            ImGui.SameLine();
            ImGui.TextColored(met ? UiTheme.Success : UiTheme.TextPrimary, $"{count} / {required} 人");
            if (!hud)
            {
                UiWidgets.ProgressBar(Math.Min(1f, (float)count / required), UiWidgets.AvailWidth, UiTheme.Px(5f),
                    met ? UiTheme.Success : UiTheme.Aether, met ? UiTheme.AetherBright : UiTheme.GoldBright);
                ImGui.TextColored(UiTheme.TextMuted, "统计附近小异亚数量。");
            }
            return;
        }
        if (sync.DisplayedShared(zone) is { } shared)
        {
            if (hud) DrawHudMeta(shared.Started, shared.Failures, shared.CycleTotal, waitingSync: false);
            DrawTargetProgressList(zone, shared.Counts, shared, showBars: !hud);
        }
        else if (sync.DisplayedLocal(zone) is { } own && (own.Counts.Count > 0 || own.Failures > 0))
        {
            if (hud) DrawHudMeta(own.Started, own.Failures, own.CycleTotal, waitingSync: sync.CanSync(zone));
            DrawTargetProgressList(zone, own.Counts, showBars: !hud);
        }
        else if (!hud && HuntRules.IsCraftTerritory(zone.Territory))
            DrawTargetProgressList(zone, null);
        else if (!hud) ImGui.TextColored(UiTheme.TextMuted, "当前分线暂无进行中的触发计数。");
    }

    private static void DrawHudMeta(long started, int failures, long cycleTotal, bool waitingSync)
    {
        var meta = $"开始于 {UiWidgets.FormatTime(started)}";
        if (waitingSync) meta += " · 等待同步";
        ImGui.TextColored(UiTheme.TextSecondary, meta);
        if (failures > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(UiTheme.Danger, $"已寄 {failures} · 累计 {cycleTotal}");
        }
    }

    internal void DrawTargetProgressList(Zone zone, Dictionary<uint, long>? counts, CounterRound? shared = null, bool showBars = true)
    {
        var targets = HuntRules.Targets(zone.Territory);
        var craft = HuntRules.IsCraftTerritory(zone.Territory);
        var showOwn = shared != null || (craft && counts == null && sync.CanSync(zone));
        var killsReq = HuntRules.KillsPerTarget(zone.Territory);
        var required = killsReq > 0 ? killsReq : Math.Max(HuntRules.GathersRequired(zone.Territory), HuntRules.DiscardsRequired(zone.Territory));
        var draw = ImGui.GetWindowDrawList();
        var availWidth = showBars ? UiWidgets.AvailWidth : 0f;
        var nameColor = UiTheme.U32(showBars ? UiTheme.TextSecondary : UiTheme.TextWhite);
        foreach (var target in targets)
        {
            var name = TargetName(zone, target);
            var count = counts?.GetValueOrDefault(target) ?? 0;
            var ownCount = shared == null ? 0 : shared.PersonalCount(sync.ConnectedCharacter, target);
            var countText = required > 0 ? $"{count} / {required}" : $"{count}";
            var personal = ownCount?.ToString() ?? "—";
            var ownText = !showOwn ? "" : craft ? $"({personal})" : showBars ? $"  (本人 {personal})" : $"  ({personal})";
            var nameSize = ImGui.CalcTextSize(name);
            var countSize = ImGui.CalcTextSize(countText);
            var numbersWidth = countSize.X + ImGui.CalcTextSize(ownText).X;
            var rowWidth = Math.Max(availWidth, nameSize.X + UiTheme.Px(12f) + numbersWidth);
            var pos = ImGui.GetCursorScreenPos();
            var numbersPos = new Vector2(pos.X + rowWidth - numbersWidth, pos.Y);
            var met = required > 0 && count >= required;

            if (!showBars)
                draw.AddText(pos + new Vector2(UiTheme.Px(1f)), UiTheme.U32(UiTheme.BgWindow), name);
            draw.AddText(pos, nameColor, name);
            draw.AddText(numbersPos, UiTheme.U32(met ? UiTheme.Success : UiTheme.TextPrimary), countText);
            if (showOwn)
                draw.AddText(numbersPos + new Vector2(countSize.X, 0f), UiTheme.U32(UiTheme.Aether), ownText);
            ImGui.Dummy(new Vector2(rowWidth, Math.Max(nameSize.Y, countSize.Y)));
            if (showOwn && ImGui.IsItemHovered())
                ImGui.SetTooltip(ownCount.HasValue ? "括号内为本轮当前角色计数" : "当前计数服务尚未提供该目标的个人明细");

            if (showBars && required > 0)
                UiWidgets.ProgressBar(Math.Clamp((float)count / required, 0f, 1f), availWidth, UiTheme.Px(5f),
                    met ? UiTheme.Success : UiTheme.Aether, met ? UiTheme.AetherBright : UiTheme.GoldBright);
        }
    }

    internal string Location(Zone zone) =>
        locations.TryGetValue(zone, out var label) ? label :
            locations[zone] = Zone.WithInstance($"{catalog.WorldName(zone.World)} · {catalog.ZoneName(zone.Territory)}", zone.Instance);

    private string TargetName(Zone zone, uint id) => HuntRules.IsCraftTerritory(zone.Territory)
        ? "犎牛牛排HQ" : HuntRules.IsKillTerritory(zone.Territory)
            ? catalog.NpcName(id) : id == 0 ? "本轮舍弃次数" : catalog.ItemName(id);
}
