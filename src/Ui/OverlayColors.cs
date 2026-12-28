using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Utility.Raii;

namespace RankSHelper.Ui;

internal static class OverlayColors
{
    private const ImGuiColorEditFlags Swatch = ImGuiColorEditFlags.NoAlpha |
        ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop;
    private static readonly Vector4[] Palette =
    [
        UiTheme.TextWhite, UiTheme.TextSecondary, UiTheme.Gold, UiTheme.Aether, UiTheme.Success, UiTheme.Danger,
        UiTheme.TextPrimary, UiTheme.TextMuted, UiTheme.GoldBright, UiTheme.AetherBright, UiTheme.Warning, UiTheme.BgWindow
    ];

    internal static void Pick(string label, float width, ref uint? rgb, Vector4 fallback)
    {
        var selected = rgb is { } value ? UiTheme.Hex(value) : fallback with { W = 1 };
        var button = new Vector2(UiTheme.Px(52f), ImGui.GetFrameHeight());
        var right = ImGui.GetCursorPosX() + width;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.TextSecondary, label);
        ImGui.SameLine();
        ImGui.SetCursorPosX(right - button.X);
        ImGui.PushID(label);
        if (ImGui.ColorButton("##swatch", selected, Swatch, button)) ImGui.OpenPopup("##colors");
        if (ImGui.IsItemHovered()) ImGui.SetTooltip($"选择{label} · #{Rgb(selected):X6}");
        if (ImGui.IsPopupOpen("##colors"))
        {
            using var pad = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, new Vector2(UiTheme.Px(12f)));
            if (ImGui.BeginPopup("##colors"))
            {
                ImGui.TextColored(UiTheme.TextPrimary, label);
                var size = new Vector2(UiTheme.Px(30f));
                for (var i = 0; i < Palette.Length; i++)
                {
                    if (i % 6 != 0) ImGui.SameLine();
                    var color = Palette[i] with { W = 1 };
                    if (ImGui.ColorButton($"##preset{i}", color, Swatch, size))
                    {
                        rgb = Rgb(color);
                        ImGui.CloseCurrentPopup();
                    }
                    if (color == selected)
                        ImGui.GetWindowDrawList().AddRect(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(),
                            UiTheme.U32(UiTheme.GoldBright), UiTheme.Px(4f));
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip($"#{Rgb(color):X6}");
                }

                var custom = new Vector3(selected.X, selected.Y, selected.Z);
                ImGui.SetNextItemWidth(size.X * 6 + ImGui.GetStyle().ItemSpacing.X * 5);
                if (ImGui.ColorPicker3("##custom", ref custom, ImGuiColorEditFlags.NoSidePreview |
                        ImGuiColorEditFlags.NoOptions | ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.PickerHueBar))
                    rgb = Rgb(new Vector4(custom, 1));
                if (UiWidgets.ActionButton("##reset", "恢复默认颜色", variant: ButtonVariant.Ghost))
                {
                    rgb = null;
                    ImGui.CloseCurrentPopup();
                }
                ImGui.EndPopup();
            }
        }
        ImGui.PopID();
    }

    private static uint Rgb(Vector4 color) => (uint)MathF.Round(color.X * 255) << 16 |
        (uint)MathF.Round(color.Y * 255) << 8 | (uint)MathF.Round(color.Z * 255);

    internal static void Preview(float width, OverlayAppearance style, bool showPersonal, IFontHandle? previewFont)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var height = ImGui.GetFrameHeight();
        var rowStep = height + ImGui.GetStyle().ItemSpacing.Y;
        var size = new Vector2(width, showPersonal ? height + rowStep : height);
        var radius = UiTheme.Px(5f);
        draw.AddRectFilled(pos, pos + size, UiTheme.U32(UiTheme.Hex(style.BackgroundRgb, style.Alpha)), radius);
        draw.AddRect(pos, pos + size, UiTheme.U32(UiTheme.BorderSubtle), radius);
        var primary = showPersonal ? style.CounterPrimary : style.Primary ?? UiTheme.TextWhite;
        var secondary = style.Secondary ?? UiTheme.TextSecondary;
        var textStyle = showPersonal ? style : null;
        using (previewFont?.Push())
        {
            Row(0, "预览", secondary, "12:30", showPersonal ? secondary : primary);
            if (showPersonal) Row(rowStep, "鱼粉 - 14", primary, "(0)", style.Personal);
        }
        ImGui.Dummy(size);
        if (style.Opacity == 0 && ImGui.IsItemHovered()) ImGui.SetTooltip("调高背景不透明度即可看到所选颜色。");

        void Row(float offset, string label, Vector4 labelColor, string value, Vector4 valueColor)
        {
            var a = ImGui.CalcTextSize(label);
            var b = ImGui.CalcTextSize(value);
            var gap = UiTheme.Px(10f);
            var origin = pos + new Vector2((width - a.X - gap - b.X) / 2, offset + (height - a.Y) / 2);
            draw.AddLabel(origin, labelColor, label, textStyle);
            draw.AddLabel(origin + new Vector2(a.X + gap, 0), valueColor, value, textStyle);
        }
    }
}
