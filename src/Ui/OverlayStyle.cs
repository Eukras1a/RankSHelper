using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace RankSHelper.Ui;

internal static class OverlayStyle
{
    internal const ImGuiWindowFlags AutoSize = ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize |
        ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

    internal static IDisposable Prepare(Window window, OverlayAppearance style, Vector2 minimum,
        float padding = 0, bool locked = false)
    {
        var wasAutomatic = (window.Flags & ImGuiWindowFlags.AlwaysAutoResize) != 0;
        window.Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoFocusOnAppearing |
            (style.ManualSize ? ImGuiWindowFlags.HorizontalScrollbar : AutoSize);
        if (locked) window.Flags |= ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize;
        window.SizeConstraints = style.ManualSize ? new WindowSizeConstraints
        {
            MinimumSize = minimum,
            MaximumSize = Vector2.Max(minimum, ImGui.GetIO().DisplaySize / UiTheme.Scale)
        } : null;
        // 卫月会按全局缩放还原逻辑尺寸。
        window.SizeCondition = wasAutomatic ? ImGuiCond.Always : ImGuiCond.Appearing;
        window.Size = style.ManualSize && style.Width > 0 && style.Height > 0
            ? new Vector2(style.Width, style.Height) : null;

        var theme = UiTheme.PushTheme(windowPadding: padding);
        theme.Add(ImRaii.PushColor(ImGuiCol.WindowBg, UiTheme.Hex(style.BackgroundRgb, style.Alpha)));
        theme.Add(ImRaii.PushColor(ImGuiCol.Border, UiTheme.BorderSubtle with { W = style.Alpha }));
        if (style.Primary is { } primary) theme.Add(ImRaii.PushColor(ImGuiCol.Text, primary));
        if (style.Secondary is { } secondary) theme.Add(ImRaii.PushColor(ImGuiCol.TextDisabled, secondary));
        return theme;
    }

    internal static void Apply(Configuration config, OverlayAppearance style)
    {
        ImGui.SetWindowFontScale(style.FontScale);
        if (!style.ManualSize) return;
        var size = ImGui.GetWindowSize() / UiTheme.Scale;
        var width = (int)MathF.Round(size.X);
        var height = (int)MathF.Round(size.Y);
        if (style.Width == width && style.Height == height) return;
        style.Width = width;
        style.Height = height;
        config.MarkDirty();
    }

    internal static void DrawSettings(Configuration config, OverlayAppearance style, int defaultOpacity,
        bool locked = false, IFontHandle? previewFont = null)
    {
        var start = ImGui.GetCursorScreenPos();
        var gap = UiTheme.Px(24f);
        var width = (UiWidgets.AvailWidth - gap) / 2;
        var showPersonal = style == config.CounterAppearance;
        var primary = style.PrimaryRgb;
        var secondary = style.SecondaryRgb;
        var personal = style.PersonalRgb;
        var background = (uint?)style.BackgroundRgb;
        var font = style.FontPercent;
        var opacity = style.Opacity;

        ImGui.BeginGroup();
        ImGui.TextColored(UiTheme.Aether, "文字");
        Slider("字号", width, ref font, 75, 200, "%d%%");
        OverlayColors.Pick("主要文字", width, ref primary, showPersonal ? UiTheme.CounterText : UiTheme.TextWhite);
        OverlayColors.Pick("次要文字", width, ref secondary, UiTheme.TextSecondary);
        if (showPersonal) OverlayColors.Pick("本人计数", width, ref personal, UiTheme.Aether);
        ImGui.EndGroup();
        ImGui.SetCursorScreenPos(start + new Vector2(width + gap, 0));
        ImGui.BeginGroup();
        ImGui.TextColored(UiTheme.Aether, "背景");
        Slider("不透明度", width, ref opacity, 0, 100, "%d%%");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("0% 为全透明，文字和按钮保持可见。");
        OverlayColors.Pick("背景颜色", width, ref background, UiTheme.BgWindow);
        var rgb = background ?? UiTheme.WindowRgb;
        if (font != style.FontPercent || primary != style.PrimaryRgb || secondary != style.SecondaryRgb ||
            personal != style.PersonalRgb || opacity != style.Opacity || rgb != style.BackgroundRgb)
        {
            style.FontPercent = font;
            style.PrimaryRgb = primary;
            style.SecondaryRgb = secondary;
            style.PersonalRgb = personal;
            style.Opacity = opacity;
            style.BackgroundRgb = rgb;
            config.MarkDirty();
        }
        OverlayColors.Preview(width, style, showPersonal, previewFont);
        ImGui.EndGroup();
        var divider = start.X + width + gap / 2;
        ImGui.GetWindowDrawList().AddLine(new Vector2(divider, start.Y),
            new Vector2(divider, ImGui.GetItemRectMax().Y), UiTheme.U32(UiTheme.BorderSubtle));
        ImGui.Spacing();

        var manual = style.ManualSize;
        if (UiWidgets.ToggleSwitch("##manual_size", "手动调整大小", ref manual,
                locked ? "先解锁悬浮窗，再拖动右下角" : "开启后拖动右下角，关闭后自动适应内容"))
        {
            style.ManualSize = manual;
            config.Save();
        }
        if (UiWidgets.ActionButton("##restore_appearance", "恢复默认外观", variant: ButtonVariant.Secondary))
        {
            style.FontPercent = 100;
            if (showPersonal) style.ResetShadow();
            style.PrimaryRgb = style.SecondaryRgb = style.PersonalRgb = null;
            style.BackgroundRgb = UiTheme.WindowRgb;
            style.Opacity = defaultOpacity;
            style.ManualSize = false;
            style.Width = style.Height = 0;
            config.Save();
        }
    }

    internal static void DrawShadowSettings(Configuration config, OverlayAppearance style)
    {
        using var id = ImRaii.PushId("counter_shadow");
        var enabled = style.ShadowEnabled;
        if (UiWidgets.ToggleSwitch("##enabled", "启用阴影", ref enabled))
        {
            style.ShadowEnabled = enabled;
            config.Save();
        }

        var start = ImGui.GetCursorScreenPos();
        var gap = UiTheme.Px(24f);
        var width = (UiWidgets.AvailWidth - gap) / 2;
        var color = style.ShadowRgb;
        var opacity = style.ShadowOpacity;
        var x = style.ShadowOffsetX;
        var y = style.ShadowOffsetY;
        var blur = style.ShadowBlur;
        const int limit = OverlayAppearance.MaxShadowOffset;
        ImGui.BeginGroup();
        OverlayColors.Pick("阴影颜色", width, ref color, UiTheme.CounterShadow);
        Slider("水平偏移", width, ref x, -limit, limit, "%d px");
        Slider("垂直偏移", width, ref y, -limit, limit, "%d px");
        ImGui.EndGroup();
        ImGui.SetCursorScreenPos(start + new Vector2(width + gap, 0));
        ImGui.BeginGroup();
        Slider("不透明度", width, ref opacity, 0, 100, "%d%%");
        Slider("模糊半径", width, ref blur, 0, OverlayAppearance.MaxShadowBlur, "%d px");
        var reset = UiWidgets.ActionButton("##reset", "重置阴影", size: new Vector2(width, ImGui.GetFrameHeight()));
        ImGui.EndGroup();
        if (reset)
        {
            style.ResetShadow();
            config.Save();
        }
        else if (color != style.ShadowRgb || opacity != style.ShadowOpacity || x != style.ShadowOffsetX ||
                 y != style.ShadowOffsetY || blur != style.ShadowBlur)
        {
            style.ShadowRgb = color;
            style.ShadowOpacity = opacity;
            style.ShadowOffsetX = x;
            style.ShadowOffsetY = y;
            style.ShadowBlur = blur;
            config.MarkDirty();
        }
    }

    private static void Slider(string label, float width, ref int value, int min, int max, string format)
    {
        var right = ImGui.GetCursorPosX() + width;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.TextSecondary, label);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(right - ImGui.GetCursorPosX());
        ImGui.SliderInt($"##{label}", ref value, min, max, format, ImGuiSliderFlags.AlwaysClamp);
    }
}
