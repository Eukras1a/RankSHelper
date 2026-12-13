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
    internal CounterWidgets Widgets { get; } = new(sync, catalog);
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
            Widgets.DrawTargetProgressList(zone, shared.Counts, shared, showBars: false);
        }
        else if (own != null && (own.Counts.Count > 0 || own.Failures > 0))
        {
            DrawHudMeta(own.Started, own.Failures, own.CycleTotal, waitingSync: sync.Ready);
            Widgets.DrawTargetProgressList(zone, own.Counts, showBars: false);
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

        var location = Widgets.Location(zone);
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
}
