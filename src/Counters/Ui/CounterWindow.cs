using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CounterWindow(Configuration config, CounterSync sync, HuntCatalog catalog, CounterFont font)
    : Window("计数窗口###RankSHelperCounter")
{
    internal CounterWidgets Widgets { get; } = new(sync, catalog, config, font);
    private IDisposable? themeScope;
    private Zone timingZone;
    private HuntTiming timing;
    private bool wasAvailable;

    public override bool DrawConditions()
    {
        var zone = Services.CurrentZone;
        if (zone.World == 0 || zone != timingZone || CounterMonitor.Loading) return false;
        if (HuntRules.MinionsRequired(zone.Territory) > 0) return true;
        return timing.Ready && sync.HasProgress(zone) && sync.KnownWindow(zone, timing.Window) is { } window &&
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= window.Open;
    }

    internal void UpdateAvailability(Zone zone, HuntTiming latest)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var moved = zone != timingZone;
        // A fresh visit waits for its own timing. A failed refresh cannot shorten a known cooldown.
        if (moved || (latest.Ready && (latest.Window != null || timing.Window == null || now >= timing.Window.Open)))
            timing = latest;
        timingZone = zone;
        if (moved) wasAvailable = false;
        RefreshVisibility();
    }

    internal void RefreshVisibility()
    {
        var available = DrawConditions();
        // 手动隐藏后，后续计数更新不反复弹出。换线或下一轮有进度时再显示。
        if (!available || !wasAvailable) IsOpen = available;
        wasAvailable = available;
    }

    public override void PreDraw()
    {
        var style = config.CounterAppearance;
        themeScope = OverlayStyle.Prepare(this, style, new Vector2(80 + 150 * style.FontScale, 100),
            UiTheme.Px(4f), config.CounterLocked);
    }

    public override void PostDraw()
    {
        themeScope?.Dispose();
        themeScope = null;
    }

    public override void Draw()
    {
        OverlayStyle.Apply(config, config.CounterAppearance);
        using var fontScope = Widgets.Font.Push();
        var zone = Services.CurrentZone;
        DrawHudHeader(zone);
        Widgets.DrawCurrent(zone, hud: true);
    }

    private void DrawHudHeader(Zone zone)
    {
        DrawHudActions(zone);

        var location = Widgets.Location(zone, hud: true);
        var pos = ImGui.GetCursorScreenPos();
        var size = ImGui.CalcTextSize(location);
        var dotWidth = UiTheme.Px(14f);
        var draw = ImGui.GetWindowDrawList();
        var style = config.CounterAppearance;
        var (dotColor, _, connection) = UiWidgets.ConnectionStyle(sync.ConnectionState);
        ImGui.InvisibleButton("##hud_header_drag", new Vector2(size.X + dotWidth, size.Y));
        draw.AddCircleFilled(pos + new Vector2(dotWidth * 0.4f, size.Y * 0.5f), UiTheme.Px(3f), UiTheme.U32(dotColor));
        draw.AddLabel(pos + new Vector2(dotWidth, 0f), style.CounterPrimary, location, style);
        if (ImGui.IsItemHovered())
        {
            if (sync.CanSync(zone) && sync.DisplayedShared(zone) == null && sync.DisplayedLocal(zone) != null)
                connection += " · 等待同步";
            CounterWidgets.Tooltip($"{connection}\n{(config.CounterLocked ? "悬浮窗已锁定" : "拖动服务器或地图名称可移动悬浮窗")}");
        }
        if (!config.CounterLocked && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            ImGui.SetWindowPos(ImGui.GetWindowPos() + ImGui.GetIO().MouseDelta);
    }

    private void DrawHudActions(Zone zone)
    {
        var style = config.CounterAppearance;
        var height = Math.Max(UiTheme.Px(28f), ImGui.GetTextLineHeight() + UiTheme.Px(8f));
        if (HuntRules.CanReportFailure(zone.Territory))
        {
            var reason = sync.FailureUnavailable(zone);
            const string label = "寄了点我";
            var iconWidth = Math.Max(UiTheme.Px(14f), ImGui.GetFontSize());
            var buttonSize = new Vector2(ImGui.CalcTextSize(label).X + UiTheme.Px(26f) + iconWidth, height);
            if (UiWidgets.ActionButton("##hud_report_failure", label, FontAwesomeIcon.SkullCrossbones,
                    ButtonVariant.DangerOutline, buttonSize, disabled: reason != null, labelColor: UiTheme.Danger,
                    iconWidth: iconWidth, textStyle: style))
                sync.ReportFailure();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                CounterWidgets.Tooltip(reason ?? CounterWidgets.ReportHint(zone));
            ImGui.SameLine();
        }

        var lockLabel = config.CounterLocked ? "[解锁]" : "[锁定]";
        var size = ImGui.CalcTextSize(lockLabel);
        var pos = ImGui.GetCursorScreenPos();
        var clicked = ImGui.InvisibleButton("##hud_lock_toggle", new Vector2(size.X, height));
        var textY = MathF.Floor((height - size.Y) * 0.5f);
        ImGui.GetWindowDrawList().AddLabel(pos + new Vector2(0f, textY), style.CounterSecondary, lockLabel, style);
        if (clicked)
        {
            config.CounterLocked = !config.CounterLocked;
            config.Save();
        }
    }
}
