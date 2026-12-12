using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CounterWindow(Configuration config, CounterSync sync, HuntCatalog catalog)
    : Window("计数窗口###RankSHelperCounter")
{
    private readonly Dictionary<Zone, string> locations = [];
    private IDisposable? themeScope;
    private Zone timingZone;
    private HuntTiming timing;
    private bool wasInWindow;

    public override bool DrawConditions() => InWindow(Services.CurrentZone, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) &&
        !Services.Condition[ConditionFlag.BetweenAreas] && !Services.Condition[ConditionFlag.BetweenAreas51];

    private bool InWindow(Zone zone, long now) => zone.World != 0 && zone == timingZone && timing.Ready &&
        sync.KnownWindow(zone, timing.Window) is { } window && now >= window.Open;

    internal void UpdateAvailability(Zone zone, HuntTiming latest, bool needsCounter)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var moved = zone != timingZone;
        // A fresh visit waits for its own timing. A failed refresh cannot shorten a known cooldown.
        if (moved || (latest.Ready && (latest.Window != null || timing.Window == null || now >= timing.Window.Open)))
            timing = latest;
        timingZone = zone;
        var inWindow = InWindow(zone, now);
        if (!inWindow || moved || !wasInWindow) IsOpen = inWindow && needsCounter;
        wasInWindow = inWindow;
    }

    public override void PreDraw()
    {
        Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoResize |
            ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;
        if (config.CounterLocked) Flags |= ImGuiWindowFlags.NoMove;
        themeScope = UiTheme.PushTheme(windowPadding: UiTheme.Px(config.CounterCompact ? 4f : 8f), windowBgAlpha: 0f);
    }

    public override void PostDraw()
    {
        themeScope?.Dispose();
        themeScope = null;
    }

    public override void Draw()
    {
        var zone = Services.CurrentZone;
        DrawHudHeader(zone);
        if (HuntRules.DiscardFor(zone.Territory) is { } rule)
        {
            var ruleText = rule.Item == 0
                ? "手动舍弃任意物品 · 每次记 1 次"
                : $"手动舍弃 {catalog.ItemName(rule.Item)} · ≥{rule.StackSize} 个/组";
            ImGui.TextColored(UiTheme.GoldBright, ruleText);
        }

        var own = sync.DisplayedLocal(zone);
        if (sync.Ready && sync.Active.TryGetValue(zone, out var shared))
        {
            DrawHudMeta(shared.Started, shared.Failures, shared.CycleTotal, waitingSync: false);
            DrawTargetProgressList(zone, shared.Counts, shared, showBars: false);
        }
        else if (own != null && (own.Counts.Count > 0 || own.Failures > 0))
        {
            DrawHudMeta(own.Started, own.Failures, own.CycleTotal, waitingSync: sync.Ready);
            DrawTargetProgressList(zone, own.Counts, showBars: false);
        }
        else
        {
            ImGui.TextColored(UiTheme.TextSecondary, "当前地图暂无计数");
        }

        if (sync.IsFinishing(zone))
            ImGui.TextColored(UiTheme.Warning, "等待服务确认结算…");
    }

    private void DrawHudHeader(Zone zone)
    {
        DrawHudActions(zone);

        var location = Location(zone);
        var pos = ImGui.GetCursorScreenPos();
        var size = ImGui.CalcTextSize(location);
        var dotWidth = config.CounterCompact ? 0f : UiTheme.Px(14f);
        var draw = ImGui.GetWindowDrawList();
        ImGui.InvisibleButton("##hud_header_drag", new Vector2(size.X + dotWidth, size.Y));
        var (dotColor, _, connection) = UiWidgets.ConnectionStyle(sync.ConnectionState);
        if (!config.CounterCompact)
            draw.AddCircleFilled(pos + new Vector2(dotWidth * 0.4f, size.Y * 0.5f), UiTheme.Px(3f), UiTheme.U32(dotColor));
        var textPos = pos + new Vector2(dotWidth, 0f);
        draw.AddText(textPos + new Vector2(UiTheme.Px(1f)), UiTheme.U32(UiTheme.BgWindow), location);
        draw.AddText(textPos, UiTheme.U32(UiTheme.TextWhite), location);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip($"{connection}\n{(config.CounterLocked ? "悬浮窗已锁定" : "拖动服务器或地图名称可移动悬浮窗")}");
        if (!config.CounterLocked && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
    }

    private void DrawHudActions(Zone zone)
    {
        var height = Math.Max(UiTheme.Px(28f), ImGui.GetTextLineHeight() + UiTheme.Px(8f));
        if (HuntRules.CanReportFailure(zone.Territory))
        {
            var reason = sync.FailureUnavailable(zone);
            const string label = "寄了点我";
            var buttonSize = new Vector2(ImGui.CalcTextSize(label).X + UiTheme.Px(40f), height);
            if (UiWidgets.ActionButton("##hud_report_failure", label, FontAwesomeIcon.SkullCrossbones,
                    ButtonVariant.DangerOutline, buttonSize, disabled: reason != null))
                sync.ReportFailure();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(reason ?? "报告本线本轮失败，本周期继续累计");
            ImGui.SameLine();
        }

        var lockLabel = config.CounterLocked ? "[解锁]" : "[锁定]";
        var size = ImGui.CalcTextSize(lockLabel);
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##hud_lock_toggle", new Vector2(size.X, height));
        var textY = MathF.Floor((height - size.Y) * 0.5f);
        ImGui.GetWindowDrawList().AddText(pos + new Vector2(0f, textY), UiTheme.U32(UiTheme.GoldBright), lockLabel);
        if (clicked)
        {
            config.CounterLocked = !config.CounterLocked;
            config.Save();
        }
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

    internal void DrawTargetProgressList(Zone zone, Dictionary<uint, long> counts, CounterRound? shared = null, bool showBars = true)
    {
        var targets = HuntRules.Targets(zone.Territory);
        var killsReq = HuntRules.KillsPerTarget(zone.Territory);
        var required = killsReq > 0 ? killsReq : HuntRules.GathersRequired(zone.Territory);
        var draw = ImGui.GetWindowDrawList();
        var availWidth = showBars ? UiWidgets.AvailWidth : 0f;
        var hudMonster = !showBars && HuntRules.IsKillTerritory(zone.Territory);
        var nameColor = UiTheme.U32(hudMonster ? UiTheme.TextWhite : UiTheme.TextSecondary);
        foreach (var target in targets)
        {
            var name = TargetName(zone, target);
            var count = counts.GetValueOrDefault(target);
            var ownCount = shared?.PersonalCount(sync.ConnectedCharacter, target);
            var countText = required > 0 ? $"{count} / {required}" : $"{count}";
            var personal = ownCount?.ToString() ?? "—";
            var ownText = shared == null ? "" : showBars ? $"  (本人 {personal})" : $"  ({personal})";
            var nameSize = ImGui.CalcTextSize(name);
            var countSize = ImGui.CalcTextSize(countText);
            var numbersWidth = countSize.X + ImGui.CalcTextSize(ownText).X;
            var rowWidth = Math.Max(availWidth, nameSize.X + UiTheme.Px(12f) + numbersWidth);
            var pos = ImGui.GetCursorScreenPos();
            var numbersPos = new Vector2(pos.X + rowWidth - numbersWidth, pos.Y);
            var met = required > 0 && count >= required;

            if (hudMonster)
                draw.AddText(pos + new Vector2(UiTheme.Px(1f)), UiTheme.U32(UiTheme.BgWindow), name);
            draw.AddText(pos, nameColor, name);
            draw.AddText(numbersPos, UiTheme.U32(met ? UiTheme.Success : UiTheme.TextPrimary), countText);
            if (shared != null)
                draw.AddText(numbersPos + new Vector2(countSize.X, 0f), UiTheme.U32(UiTheme.Aether), ownText);
            ImGui.Dummy(new Vector2(rowWidth, Math.Max(nameSize.Y, countSize.Y)));
            if (shared != null && ImGui.IsItemHovered())
                ImGui.SetTooltip(ownCount.HasValue ? "括号内为本轮当前角色对该目标的贡献" : "当前计数服务尚未提供该目标的个人明细");

            if (showBars && required > 0)
                UiWidgets.ProgressBar(Math.Clamp((float)count / required, 0f, 1f), availWidth, UiTheme.Px(5f),
                    met ? UiTheme.Success : UiTheme.Aether, met ? UiTheme.AetherBright : UiTheme.GoldBright);
        }
    }

    internal void DrawOverlaySettings()
    {
        var locked = config.CounterLocked;
        if (UiWidgets.ToggleSwitch("##cfg_locked", "锁定悬浮窗位置", ref locked, "开启后不可拖动计数悬浮窗"))
        {
            config.CounterLocked = locked;
            config.Save();
        }
        ImGui.Spacing();

        var compact = config.CounterCompact;
        if (UiWidgets.ToggleSwitch("##cfg_compact", "精简模式", ref compact, "缩小悬浮窗内边距并隐藏连接状态点"))
        {
            config.CounterCompact = compact;
            config.Save();
        }
    }

    internal void DrawCycleCard(CounterRound row, bool expanded, Action onToggle)
    {
        var counts = row.CycleCounts ?? row.Counts;
        var started = row.CycleStarted == 0 ? row.Started : row.CycleStarted;
        var accent = row.Failures > 0 ? UiTheme.Danger : row.Window != null ? UiTheme.Aether : UiTheme.Gold;

        UiWidgets.BeginCard($"cycle_{row.Id}", accentLeft: accent);
        var availW = UiWidgets.AvailWidth;
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();

        var loc = Location(row.Zone);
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
            DrawTargetProgressList(row.Zone, counts);

            if (row.Contributors is { Count: > 0 })
            {
                ImGui.Spacing();
                ImGui.TextColored(UiTheme.TextSecondary, $"参与角色 ({row.Contributors.Count})");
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

    internal string Location(Zone zone) =>
        locations.TryGetValue(zone, out var label) ? label :
            locations[zone] = Zone.WithInstance($"{catalog.WorldName(zone.World)} · {catalog.ZoneName(zone.Territory)}", zone.Instance);

    internal string TargetName(Zone zone, uint id) => HuntRules.IsKillTerritory(zone.Territory)
        ? catalog.NpcName(id) : id == 0 ? "舍弃次数" : catalog.ItemName(id);
}
