using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace RankSHelper.Ui;

internal static partial class UiWidgets
{
    internal static bool ToggleSwitch(string id, string label, ref bool value, string? hint = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var availW = Math.Min(AvailWidth, Math.Max(40f, ImGui.GetContentRegionAvail().X));
        var labelSize = ImGui.CalcTextSize(label);
        var hintSize = string.IsNullOrEmpty(hint) ? Vector2.Zero : ImGui.CalcTextSize(hint);

        var switchW = UiTheme.Px(36f);
        var switchH = UiTheme.Px(20f);
        var contentH = labelSize.Y + (hintSize.Y > 0 ? UiTheme.Px(2f) + hintSize.Y : 0f);
        var rowH = Math.Max(switchH, contentH);
        var hitW = Math.Max(availW, switchW + labelSize.X + UiTheme.Px(12f));

        var pressed = ImGui.InvisibleButton(id, new Vector2(hitW, rowH));
        var hovered = ImGui.IsItemHovered();
        if (pressed) value = !value;

        var swPos = new Vector2(pos.X + hitW - switchW, pos.Y + (rowH - switchH) * 0.5f);
        var textX = pos.X;
        var textY = pos.Y + (rowH - contentH) * 0.5f;
        draw.PushClipRect(pos, new Vector2(swPos.X - UiTheme.Px(8f), pos.Y + rowH), true);
        draw.AddText(new Vector2(textX, textY), UiTheme.U32(UiTheme.TextPrimary), label);
        if (!string.IsNullOrEmpty(hint))
            draw.AddText(new Vector2(textX, textY + labelSize.Y + UiTheme.Px(2f)), UiTheme.U32(UiTheme.TextMuted), hint);
        draw.PopClipRect();
        var trackColor = value
            ? (hovered ? UiTheme.GoldBright : UiTheme.Gold)
            : (hovered ? UiTheme.BgCardHover : UiTheme.BgInput);
        draw.AddRectFilled(swPos, swPos + new Vector2(switchW, switchH), UiTheme.U32(trackColor), switchH * 0.5f);
        draw.AddRect(swPos, swPos + new Vector2(switchW, switchH), UiTheme.U32(value ? UiTheme.GoldBright : UiTheme.BorderSubtle), switchH * 0.5f);

        var knobR = switchH * 0.5f - UiTheme.Px(3f);
        var knobX = value ? swPos.X + switchW - knobR - UiTheme.Px(3f) : swPos.X + knobR + UiTheme.Px(3f);
        var knobY = swPos.Y + switchH * 0.5f;
        draw.AddCircleFilled(new Vector2(knobX, knobY), knobR, UiTheme.U32(value ? UiTheme.BgHeader : UiTheme.TextSecondary));

        return pressed;
    }

    internal static bool ActionButton(
        string id,
        string label,
        FontAwesomeIcon? icon = null,
        ButtonVariant variant = ButtonVariant.Secondary,
        Vector2? size = null,
        bool disabled = false)
    {
        var draw = ImGui.GetWindowDrawList();
        var labelSize = ImGui.CalcTextSize(label);
        var iconGap = icon.HasValue ? UiTheme.Px(6f) : 0f;
        var iconW = icon.HasValue ? UiTheme.Px(14f) : 0f;
        var padX = UiTheme.Px(14f);
        var padY = UiTheme.Px(7f);
        var btnSize = size ?? new Vector2(padX * 2f + iconW + iconGap + labelSize.X, Math.Max(UiTheme.Px(30f), labelSize.Y + padY * 2f));
        if (btnSize.X <= 0f) btnSize.X = AvailWidth;
        if (btnSize.Y <= 0f) btnSize.Y = Math.Max(UiTheme.Px(30f), labelSize.Y + padY * 2f);

        var pos = ImGui.GetCursorScreenPos();
        ImGui.BeginDisabled(disabled);
        var clicked = ImGui.InvisibleButton(id, btnSize);
        ImGui.EndDisabled();
        var hovered = !disabled && ImGui.IsItemHovered();
        var active = !disabled && ImGui.IsItemActive();

        var (bg, border, fg) = variant switch
        {
            ButtonVariant.Primary => (
                active ? UiTheme.Gold : hovered ? UiTheme.GoldBright : UiTheme.Gold,
                UiTheme.GoldBright,
                UiTheme.BgHeader),
            ButtonVariant.Danger => (
                active ? UiTheme.DangerActive : hovered ? UiTheme.DangerHover : UiTheme.DangerSoft,
                UiTheme.Danger with { W = hovered ? 0.85f : 0.55f },
                active ? UiTheme.TextPrimary : UiTheme.Danger),
            ButtonVariant.DangerOutline => (
                Vector4.Zero,
                hovered || active ? UiTheme.GoldBright : UiTheme.Danger,
                active ? UiTheme.TextWhite : hovered ? UiTheme.GoldBright : UiTheme.Danger),
            ButtonVariant.Ghost => (
                active ? UiTheme.BgCardHover : hovered ? UiTheme.BgCard : Vector4.Zero,
                hovered ? UiTheme.BorderSubtle : Vector4.Zero,
                UiTheme.TextPrimary),
            _ => (
                active ? UiTheme.BgButtonActive : hovered ? UiTheme.BgCardHover : UiTheme.BgInputHover,
                hovered ? UiTheme.BorderAccent : UiTheme.BorderSubtle,
                UiTheme.TextPrimary),
        };

        if (disabled)
        {
            bg = variant == ButtonVariant.DangerOutline ? Vector4.Zero : UiTheme.BgInput;
            border = variant == ButtonVariant.DangerOutline ? UiTheme.TextMuted : UiTheme.BorderSubtle;
            fg = UiTheme.TextSecondary;
        }

        var rounding = UiTheme.Px(7f);
        if (bg.W > 0.01f) draw.AddRectFilled(pos, pos + btnSize, UiTheme.U32(bg), rounding);
        if (border.W > 0.01f)
            draw.AddRect(pos, pos + btnSize, UiTheme.U32(border), rounding, ImDrawFlags.None,
                variant == ButtonVariant.DangerOutline ? UiTheme.Px(2f) : 1f);

        var totalContentW = iconW + iconGap + labelSize.X;
        var startX = pos.X + (btnSize.X - totalContentW) * 0.5f;
        if (icon is { } ic)
        {
            DrawCenteredIcon(draw, new Vector2(startX, pos.Y), new Vector2(iconW, btnSize.Y), ic, fg);
            startX += iconW + iconGap;
        }
        draw.AddText(new Vector2(startX, pos.Y + (btnSize.Y - labelSize.Y) * 0.5f), UiTheme.U32(fg), label);

        return clicked && !disabled;
    }

    internal static bool IconButton(
        string id,
        FontAwesomeIcon icon,
        string? tooltip = null,
        bool active = false,
        Vector4? activeColor = null,
        float size = 0f)
    {
        var s = size > 0f ? size : UiTheme.Px(28f);
        var pos = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        var clicked = ImGui.InvisibleButton(id, new Vector2(s, s));
        var hovered = ImGui.IsItemHovered();

        var accent = activeColor ?? UiTheme.Gold;
        var bg = active ? accent with { W = 0.22f } : hovered ? UiTheme.BgCardHover : UiTheme.BgInput;
        var border = active ? accent with { W = 0.65f } : hovered ? UiTheme.BorderAccent : UiTheme.BorderSubtle;
        var fg = active ? accent : hovered ? UiTheme.TextPrimary : UiTheme.TextSecondary;

        draw.AddRectFilled(pos, pos + new Vector2(s, s), UiTheme.U32(bg), UiTheme.Px(7f));
        draw.AddRect(pos, pos + new Vector2(s, s), UiTheme.U32(border), UiTheme.Px(7f));
        DrawCenteredIcon(draw, pos, new Vector2(s, s), icon, fg);

        if (!string.IsNullOrEmpty(tooltip) && hovered)
            ImGui.SetTooltip(tooltip);
        return clicked;
    }

    internal static void Badge(string text, Vector4 fg, Vector4 bg, FontAwesomeIcon? icon = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var textSize = ImGui.CalcTextSize(text);
        var padX = UiTheme.Px(8f);
        var padY = UiTheme.Px(3f);
        var iconW = icon.HasValue ? UiTheme.Px(12f) : 0f;
        var gap = icon.HasValue ? UiTheme.Px(4f) : 0f;
        var size = new Vector2(padX * 2f + iconW + gap + textSize.X, textSize.Y + padY * 2f);

        draw.AddRectFilled(pos, pos + size, UiTheme.U32(bg), size.Y * 0.5f);
        var x = pos.X + padX;
        if (icon is { } ic)
        {
            DrawCenteredIcon(draw, new Vector2(x, pos.Y), new Vector2(iconW, size.Y), ic, fg);
            x += iconW + gap;
        }
        draw.AddText(new Vector2(x, pos.Y + padY), UiTheme.U32(fg), text);
        ImGui.Dummy(size);
    }

    internal static void ProgressBar(
        float fraction,
        float width,
        float height,
        Vector4 fillStart,
        Vector4 fillEnd,
        Vector4? trackBg = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var clamped = Math.Clamp(fraction, 0f, 1f);
        var rounding = height * 0.5f;
        var max = pos + new Vector2(width, height);

        draw.AddRectFilled(pos, max, UiTheme.U32(trackBg ?? UiTheme.BgInput), rounding);
        if (clamped > 0.005f)
        {
            var fillW = Math.Max(height, width * clamped);
            var fillMax = pos + new Vector2(Math.Min(width, fillW), height);
            draw.PushClipRect(pos, fillMax, true);
            draw.AddRectFilledMultiColor(
                pos,
                pos + new Vector2(width, height),
                UiTheme.U32(fillStart),
                UiTheme.U32(fillEnd),
                UiTheme.U32(fillEnd),
                UiTheme.U32(fillStart));
            draw.PopClipRect();
            draw.AddRect(pos, fillMax, UiTheme.U32(fillEnd, 0.35f), rounding);
        }
        ImGui.Dummy(new Vector2(width, height));
    }
}
