using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.ManagedFontAtlas;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CounterWidgets(CounterSync sync, HuntCatalog catalog, Configuration config, CounterFont font)
{
    private const string HudSeparator = " - ";
    internal const string TrackerNotice = "Hunt Tracker 寄录会公开你的角色名和母服。";
    private readonly Dictionary<(Zone Zone, bool Hud), string> locations = [];
    internal IFontHandle Font => font.Handle;

    internal static void Tooltip(string text)
    {
        using var font = Services.Plugin.UiBuilder.DefaultFontHandle.Push();
        ImGui.SetTooltip(text);
    }

    internal void DrawReportButton(Zone zone, float? hudHeight = null)
    {
        var required = HuntRules.MinionsRequired(zone.Territory);
        var call = required > 0 && (sync.Field.Zone != zone || sync.Field.Nearby < required);
        var reason = call ? sync.MinionUnavailable(zone, call: true) : sync.FailureUnavailable(zone);
        var seconds = call ? sync.MinionCallSeconds : 0;
        var label = !call ? "寄了点我" : seconds > 0 ? $"摇人 {seconds}s" : "摇人";
        var icon = call ? FontAwesomeIcon.Users : FontAwesomeIcon.SkullCrossbones;
        var variant = call ? ButtonVariant.Primary : ButtonVariant.Danger;
        Vector2? size = null;
        float? iconWidth = null;
        Vector4? color = null;
        if (hudHeight is { } height)
        {
            iconWidth = Math.Max(UiTheme.Px(14f), ImGui.GetFontSize());
            size = new Vector2(ImGui.CalcTextSize(call ? "摇人 30s" : label).X + UiTheme.Px(26f) + iconWidth.Value, height);
            color = call ? UiTheme.Aether : UiTheme.Danger;
            variant = call ? ButtonVariant.Secondary : ButtonVariant.DangerOutline;
        }
        else if (reason != null) variant = ButtonVariant.Secondary;

        // 两个动作使用不同的控件 ID，按下和松开之间人数变化时不执行另一个动作。
        if (UiWidgets.ActionButton(call ? "##minion_call" : "##report_failure", label, icon, variant,
                size, disabled: reason != null, labelColor: color, iconWidth: iconWidth,
                textStyle: hudHeight.HasValue ? config.CounterAppearance : null))
        {
            if (call) sync.CallMinions(zone);
            else sync.ReportFailure();
        }
        if (!ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) return;
        var hint = reason ?? (call ? $"向全服发送你的角色名@原属服务器、当前地图和分线、{FieldCounters.Radius} 米内携带小异亚的人数。\n所有人共享 30 秒冷却。"
            : required > 0 ? "报告本线狭缝触发失败，游戏内仅发送简讯" : "报告本线本轮失败，本周期继续累计");
        if (!call && sync.TrackerAttempts) hint += "\n" + TrackerNotice;
        if (hudHeight.HasValue) Tooltip(hint);
        else ImGui.SetTooltip(hint);
    }

    internal void DrawCurrent(Zone zone, bool hud)
    {
        var field = sync.Field;
        var required = HuntRules.MinionsRequired(zone.Territory);
        if (required > 0)
        {
            var count = field.Zone == zone ? field.Nearby : 0;
            var met = count >= required;
            var style = hud ? config.CounterAppearance : null;
            var name = hud ? "小异亚" + HudSeparator : $"小异亚 · {FieldCounters.Radius} 米内";
            var people = hud ? $"{count} 人" : $"{count} / {required} 人";
            UiWidgets.TextColored(style?.CounterPrimary ?? UiTheme.TextSecondary, name, style);
            if (hud && ImGui.IsItemHovered()) Tooltip($"统计 {FieldCounters.Radius} 米内携带小异亚的人数。");
            ImGui.SameLine(0f, hud ? 0f : -1f);
            UiWidgets.TextColored(met ? UiTheme.Success : style?.CounterPrimary ?? UiTheme.TextPrimary, people, style);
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
            if (hud) DrawHudStart(shared.Started);
            DrawTargetProgressList(zone, shared.Counts, shared, showBars: !hud);
        }
        else if (sync.DisplayedLocal(zone) is { } own && (own.Counts.Count > 0 || own.Failures > 0))
        {
            if (hud) DrawHudStart(own.Started);
            DrawTargetProgressList(zone, own.Counts, showBars: !hud);
        }
        else if (!hud && HuntRules.IsCraftTerritory(zone.Territory))
            DrawTargetProgressList(zone, null);
        else if (!hud) ImGui.TextColored(UiTheme.TextMuted, "当前分线暂无进行中的触发计数。");
    }

    private void DrawHudStart(long started)
    {
        var style = config.CounterAppearance;
        UiWidgets.TextColored(style.CounterSecondary, $"开始于 {UiWidgets.FormatTime(started)}", style);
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
        var gap = showBars ? UiTheme.Px(12f) : 0f;
        var style = showBars ? null : config.CounterAppearance;
        var nameColor = style?.CounterPrimary ?? UiTheme.TextSecondary;
        var countColor = style?.CounterPrimary ?? UiTheme.TextPrimary;
        var personalColor = style?.Personal ?? UiTheme.Aether;
        foreach (var target in targets)
        {
            var name = TargetName(catalog, zone.Territory, target);
            if (!showBars) name += HudSeparator;
            var count = counts?.GetValueOrDefault(target) ?? 0;
            var ownCount = shared == null ? 0 : shared.PersonalCount(sync.ConnectedCharacter, target);
            var countText = showBars && required > 0 ? $"{count} / {required}" : $"{count}";
            var personal = ownCount?.ToString() ?? "—";
            var ownText = !showOwn ? "" : !showBars ? $"  ({personal})" : craft ? $"({personal})" : $"  (本人 {personal})";
            var nameSize = ImGui.CalcTextSize(name);
            var countSize = ImGui.CalcTextSize(countText);
            var numbersWidth = countSize.X + ImGui.CalcTextSize(ownText).X;
            var rowWidth = Math.Max(availWidth, nameSize.X + gap + numbersWidth);
            var pos = ImGui.GetCursorScreenPos();
            var numbersPos = new Vector2(pos.X + rowWidth - numbersWidth, pos.Y);
            var met = required > 0 && count >= required;

            draw.AddLabel(pos, nameColor, name, style);
            draw.AddLabel(numbersPos, met ? UiTheme.Success : countColor, countText, style);
            if (showOwn)
                draw.AddLabel(numbersPos + new Vector2(countSize.X, 0f), personalColor, ownText, style);
            ImGui.Dummy(new Vector2(rowWidth, Math.Max(nameSize.Y, countSize.Y)));
            if (showOwn && ImGui.IsItemHovered())
                Tooltip(ownCount.HasValue ? "括号内为本轮当前角色计数" : "当前计数服务尚未提供该目标的个人明细");

            if (!showBars && target == 0) DrawDiscardItems(zone, shared);
            if (showBars && required > 0)
                UiWidgets.ProgressBar(Math.Clamp((float)count / required, 0f, 1f), availWidth, UiTheme.Px(5f),
                    met ? UiTheme.Success : UiTheme.Aether, met ? UiTheme.AetherBright : UiTheme.GoldBright);
        }
    }

    private void DrawDiscardItems(Zone zone, CounterRound? shared)
    {
        var style = config.CounterAppearance;
        foreach (var (item, count) in sync.LocalDiscardItems(zone, shared))
        {
            var name = catalog.ItemName(item);
            using (font.ItemNameFallback(name))
                UiWidgets.TextColored(style.CounterPrimary, name + HudSeparator, style);
            ImGui.SameLine(0f, 0f);
            UiWidgets.TextColored(style.Personal, count.ToString(), style);
        }
        font.RebuildIfNeeded();
    }

    internal string Location(Zone zone, bool hud = false)
    {
        if (locations.TryGetValue((zone, hud), out var label)) return label;
        var separator = hud ? " - " : " · ";
        return locations[(zone, hud)] = Zone.WithInstance(
            $"{catalog.WorldName(zone.World)}{separator}{catalog.ZoneName(zone.Territory)}", zone.Instance);
    }

    internal static string TargetName(HuntCatalog catalog, uint territory, uint id) => HuntRules.IsCraftTerritory(territory)
        ? "犎牛牛排HQ" : HuntRules.IsKillTerritory(territory)
            ? catalog.NpcName(id) : id == 0 ? "本轮舍弃次数" : catalog.ItemName(id);
}
