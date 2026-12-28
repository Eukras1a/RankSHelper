using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class FloatingIconWindow : Window
{
    private readonly Action restore;
    private IDisposable? themeScope;
    private Vector2 grabOffset;

    internal FloatingIconWindow(Action restore) : base("悬浮图标###RankSHelperIcon")
    {
        this.restore = restore;
        Size = new Vector2(40f);
        SizeCondition = ImGuiCond.Always;
        PositionCondition = ImGuiCond.FirstUseEver;
        ForceMainWindow = true;
        RespectCloseHotkey = false;
        DisableWindowSounds = DisableFadeInFadeOut = true;
        AllowPinning = AllowClickthrough = AllowBackgroundBlur = false;
        Flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoBackground |
            ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoFocusOnAppearing;
    }

    public override void PreDraw() => themeScope = UiTheme.PushTheme(windowBgAlpha: 0f);

    public override void PostDraw()
    {
        themeScope?.Dispose();
        themeScope = null;
    }

    public override void Draw()
    {
        var pos = ImGui.GetWindowPos();
        var size = ImGui.GetWindowSize();
        ImGui.SetCursorScreenPos(pos);
        var clicked = ImGui.InvisibleButton("##main_floating_icon", size,
            ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        var hovered = ImGui.IsItemHovered();
        UiWidgets.DrawPluginIcon(pos, size.X, hovered);

        if (clicked && ImGui.IsMouseReleased(ImGuiMouseButton.Left))
        {
            restore();
            return;
        }

        if (ImGui.IsItemClicked(ImGuiMouseButton.Right)) grabOffset = ImGui.GetMousePos() - pos;
        var dragging = ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Right);
        if (hovered && !ImGui.IsItemActive()) ImGui.SetTooltip("左键打开，按住右键拖动");

        // 以游戏视口为界，缩小窗口或调整界面缩放后仍能点到整个图标。
        var viewport = ImGui.GetMainViewport();
        var target = dragging ? ImGui.GetMousePos() - grabOffset : pos;
        var limit = Vector2.Max(viewport.WorkSize - size, Vector2.Zero);
        var next = Vector2.Clamp(target, viewport.WorkPos, viewport.WorkPos + limit);
        if (next == pos) return;
        ImGui.SetWindowPos(next);
        ImGuiP.MarkIniSettingsDirty(ImGuiP.GetCurrentWindow());
    }
}
