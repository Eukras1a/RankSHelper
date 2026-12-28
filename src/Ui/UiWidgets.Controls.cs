using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace RankSHelper.Ui;

internal static partial class UiWidgets
{
    internal static void AddLabel(this ImDrawListPtr draw, Vector2 position, Vector4 color, string text, OverlayAppearance? style)
    {
        if (style is { ShadowEnabled: true, ShadowOpacity: > 0 })
            DrawTextShadow(draw, position, text, style);
        draw.AddText(position, UiTheme.U32(color), text);
    }

    private static void DrawTextShadow(ImDrawListPtr draw, Vector2 position, string text, OverlayAppearance style)
    {
        const int limit = OverlayAppearance.MaxShadowOffset;
        var origin = position + new Vector2(Math.Clamp(style.ShadowOffsetX, -limit, limit),
            Math.Clamp(style.ShadowOffsetY, -limit, limit));
        var color = style.ShadowRgb is { } rgb ? UiTheme.Hex(rgb) : UiTheme.CounterShadow;
        var alpha = Math.Clamp(style.ShadowOpacity, 0, 100) / 100f;
        var radius = Math.Clamp(style.ShadowBlur, 0, OverlayAppearance.MaxShadowBlur);
        if (radius == 0)
        {
            draw.AddText(origin, UiTheme.U32(color, alpha), text);
            return;
        }

        ReadOnlySpan<float> weights = radius == 1 ? [0.25f, 0.5f, 0.25f] : [0.0625f, 0.25f, 0.375f, 0.25f, 0.0625f];
        for (var y = -radius; y <= radius; y++)
        for (var x = -radius; x <= radius; x++)
        {
            var opacity = alpha * weights[x + radius] * weights[y + radius];
            draw.AddText(origin + new Vector2(x, y), UiTheme.U32(color, opacity), text);
        }
    }

    internal static void TextColored(Vector4 color, string text, OverlayAppearance? style)
    {
        if (style == null)
        {
            ImGui.TextColored(color, text);
            return;
        }
        ImGui.GetWindowDrawList().AddLabel(ImGui.GetCursorScreenPos(), color, text, style);
        ImGui.Dummy(ImGui.CalcTextSize(text));
    }

    internal static bool Foldout(string id, string title, ref bool expanded, Vector4? titleColor = null)
    {
        var pos = ImGui.GetCursorScreenPos();
        var height = Math.Max(UiTheme.Px(26f), ImGui.GetTextLineHeight() + UiTheme.Px(4f));
        var pressed = ImGui.InvisibleButton(id, new Vector2(AvailWidth, height));
        if (pressed) expanded = !expanded;

        var hovered = ImGui.IsItemHovered();
        var draw = ImGui.GetWindowDrawList();
        var chevron = expanded ? FontAwesomeIcon.ChevronDown : FontAwesomeIcon.ChevronRight;
        DrawCenteredIcon(draw, pos, new Vector2(UiTheme.Px(16f), height), chevron, hovered ? UiTheme.GoldBright : UiTheme.TextSecondary);
        var textPos = pos + new Vector2(UiTheme.Px(22f), (height - ImGui.GetTextLineHeight()) * 0.5f);
        draw.AddText(textPos, UiTheme.U32(hovered ? UiTheme.GoldBright : titleColor ?? UiTheme.TextPrimary), title);
        return pressed;
    }

    internal static bool ToggleSwitch(string id, string label, ref bool value, string? hint = null, string? trailingText = null)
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
        var hitW = trailingText == null ? Math.Max(availW, switchW + labelSize.X + UiTheme.Px(12f)) : availW;

        var pressed = ImGui.InvisibleButton(id, new Vector2(hitW, rowH));
        var hovered = ImGui.IsItemHovered();
        if (pressed) value = !value;

        var swPos = new Vector2(pos.X + hitW - switchW, pos.Y + (rowH - switchH) * 0.5f);
        var textX = pos.X;
        var textY = pos.Y + (rowH - contentH) * 0.5f;
        var textRight = swPos.X - UiTheme.Px(8f);
        if (trailingText != null)
        {
            var size = ImGui.CalcTextSize(trailingText);
            var x = textRight - size.X;
            draw.AddText(new Vector2(x, pos.Y + (rowH - size.Y) * 0.5f), UiTheme.U32(UiTheme.TextSecondary), trailingText);
            textRight = x - UiTheme.Px(8f);
            if (hovered && labelSize.X > textRight - textX) ImGui.SetTooltip(label);
        }
        draw.PushClipRect(pos, new Vector2(textRight, pos.Y + rowH), true);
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
        bool disabled = false,
        Vector4? labelColor = null,
        float? iconWidth = null,
        OverlayAppearance? textStyle = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var labelSize = ImGui.CalcTextSize(label);
        var iconGap = icon.HasValue ? UiTheme.Px(6f) : 0f;
        var iconW = icon.HasValue ? iconWidth ?? UiTheme.Px(14f) : 0f;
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
                UiTheme.Danger,
                hovered || active ? UiTheme.TextWhite : UiTheme.Danger),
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
        draw.AddLabel(new Vector2(startX, pos.Y + (btnSize.Y - labelSize.Y) * 0.5f), labelColor ?? fg, label, textStyle);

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
