using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace RankSHelper.Ui;

internal enum ButtonVariant { Primary, Secondary, Danger, Ghost, DangerOutline }

internal static class UiWidgets
{
    private readonly record struct CardState(Vector2 Start, float Width, float InnerWidth, float Padding, Vector4? AccentLeft, Vector4? BgOverride);
    private static readonly Stack<CardState> CardStack = new();

    internal static float AvailWidth => CardStack.TryPeek(out var s) ? s.InnerWidth : Math.Max(40f, ImGui.GetContentRegionAvail().X);

    internal static float DrawWindowHeader(
        string id,
        string title,
        string? subtitle,
        Action onClose,
        CounterConnectionState? connectionState = null,
        Action? rightActions = null,
        bool draggable = true,
        bool showPluginIcon = true,
        Action? onToggleMinimized = null,
        bool minimized = false)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetWindowPos();
        var width = ImGui.GetWindowWidth();
        var height = UiTheme.Px(50f);
        var padX = UiTheme.Px(16f);

        // Header surface + subtle bottom divider + top gold accent hairline
        draw.AddRectFilled(pos, pos + new Vector2(width, height), UiTheme.U32(UiTheme.BgHeader), UiTheme.Px(10f), ImDrawFlags.RoundCornersTop);
        draw.AddRectFilledMultiColor(
            pos + new Vector2(UiTheme.Px(14f), 0f),
            pos + new Vector2(width - UiTheme.Px(14f), UiTheme.Px(2f)),
            UiTheme.U32(UiTheme.Gold, 0.05f),
            UiTheme.U32(UiTheme.Gold, 0.65f),
            UiTheme.U32(UiTheme.Gold, 0.65f),
            UiTheme.U32(UiTheme.Gold, 0.05f));
        draw.AddLine(pos + new Vector2(0f, height), pos + new Vector2(width, height), UiTheme.U32(UiTheme.BorderSubtle), 1f);

        // Left: emblem + title + subtitle
        var cursorX = pos.X + padX;
        if (showPluginIcon)
        {
            var iconSize = UiTheme.Px(26f);
            var iconPos = new Vector2(cursorX, pos.Y + (height - iconSize) * 0.5f);
            if (UiTheme.GetPluginIcon()?.GetWrapOrDefault() is { } wrap)
            {
                draw.AddImageRounded(wrap.Handle, iconPos, iconPos + new Vector2(iconSize), Vector2.Zero, Vector2.One, 0xFFFFFFFF, UiTheme.Px(6f));
                draw.AddRect(iconPos, iconPos + new Vector2(iconSize), UiTheme.U32(UiTheme.Gold, 0.45f), UiTheme.Px(6f));
            }
            else
            {
                draw.AddRectFilled(iconPos, iconPos + new Vector2(iconSize), UiTheme.U32(UiTheme.GoldSoft), UiTheme.Px(6f));
                draw.AddRect(iconPos, iconPos + new Vector2(iconSize), UiTheme.U32(UiTheme.Gold, 0.5f), UiTheme.Px(6f));
                DrawCenteredIcon(draw, iconPos, new Vector2(iconSize), FontAwesomeIcon.Crosshairs, UiTheme.Gold);
            }
            cursorX += iconSize + UiTheme.Px(10f);
        }

        var titleSize = ImGui.CalcTextSize(title);
        var titleY = pos.Y + (height - titleSize.Y) * 0.5f;
        draw.AddText(new Vector2(cursorX, titleY), UiTheme.U32(UiTheme.TextPrimary), title);
        cursorX += titleSize.X + UiTheme.Px(10f);

        if (!string.IsNullOrEmpty(subtitle))
        {
            var subSize = ImGui.CalcTextSize(subtitle);
            var pillH = subSize.Y + UiTheme.Px(6f);
            var pillW = subSize.X + UiTheme.Px(14f);
            var pillPos = new Vector2(cursorX, pos.Y + (height - pillH) * 0.5f);
            draw.AddRectFilled(pillPos, pillPos + new Vector2(pillW, pillH), UiTheme.U32(UiTheme.GoldSoft), pillH * 0.5f);
            draw.AddText(pillPos + new Vector2(UiTheme.Px(7f), UiTheme.Px(3f)), UiTheme.U32(UiTheme.GoldBright), subtitle);
            cursorX += pillW + UiTheme.Px(8f);
        }

        // Right controls: close button, optional extra actions, connection badge
        var btnSize = UiTheme.Px(28f);
        var closePos = new Vector2(pos.X + width - padX - btnSize, pos.Y + (height - btnSize) * 0.5f);
        var rightEdge = closePos.X - UiTheme.Px(8f);

        ImGui.SetCursorScreenPos(closePos);
        if (IconButton($"##{id}_close", FontAwesomeIcon.Times, "关闭窗口", size: btnSize))
            onClose();

        if (onToggleMinimized != null)
        {
            var togglePos = new Vector2(rightEdge - btnSize, closePos.Y);
            ImGui.SetCursorScreenPos(togglePos);
            if (IconButton($"##{id}_minimize", minimized ? FontAwesomeIcon.WindowRestore : FontAwesomeIcon.Minus,
                    minimized ? "还原窗口" : "最小化", size: btnSize))
                onToggleMinimized();
            rightEdge = togglePos.X - UiTheme.Px(8f);
        }

        if (rightActions != null)
        {
            ImGui.SetCursorScreenPos(new Vector2(rightEdge - UiTheme.Px(28f), pos.Y + (height - btnSize) * 0.5f));
            rightActions();
            rightEdge = ImGui.GetItemRectMin().X - UiTheme.Px(8f);
        }

        if (connectionState is { } state)
        {
            var (dotCol, bgCol, text) = ConnectionStyle(state);
            var pillSize = MeasureConnectionBadge(text);
            var badgePos = new Vector2(rightEdge - pillSize.X, pos.Y + (height - pillSize.Y) * 0.5f);
            DrawConnectionBadgeAt(draw, badgePos, pillSize, dotCol, bgCol, text);
            rightEdge = badgePos.X - UiTheme.Px(8f);
        }

        // Drag area spans only unused header space so right buttons remain 100% clickable
        if (draggable)
        {
            var dragWidth = Math.Max(20f, rightEdge - pos.X);
            ImGui.SetCursorScreenPos(pos);
            ImGui.InvisibleButton($"##{id}_drag", new Vector2(dragWidth, height));
            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
                ImGui.SetWindowPos(pos + ImGui.GetIO().MouseDelta);
        }

        ImGui.SetCursorScreenPos(pos + new Vector2(0f, height));
        ImGui.Dummy(Vector2.Zero);
        return height;
    }

    internal static bool SidebarNavItem(
        string id,
        FontAwesomeIcon icon,
        string label,
        bool selected,
        string? badge = null,
        Vector4? badgeColor = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var availW = Math.Min(AvailWidth, Math.Max(40f, ImGui.GetContentRegionAvail().X));
        var height = UiTheme.Px(38f);
        var pos = ImGui.GetCursorScreenPos();
        var size = new Vector2(availW, height);

        var clicked = ImGui.InvisibleButton(id, size);
        var hovered = ImGui.IsItemHovered();

        var bg = selected ? UiTheme.GoldSoft : hovered ? UiTheme.BgCardHover : Vector4.Zero;
        if (bg.W > 0.01f)
            draw.AddRectFilled(pos, pos + size, UiTheme.U32(bg), UiTheme.Px(8f));
        if (selected)
        {
            draw.AddRect(pos, pos + size, UiTheme.U32(UiTheme.BorderAccent), UiTheme.Px(8f));
            var barW = UiTheme.Px(3f);
            var barPad = UiTheme.Px(8f);
            draw.AddRectFilled(
                pos + new Vector2(0f, barPad),
                pos + new Vector2(barW, height - barPad),
                UiTheme.U32(UiTheme.GoldBright),
                barW * 0.5f);
        }

        var iconColor = selected ? UiTheme.GoldBright : hovered ? UiTheme.TextPrimary : UiTheme.TextSecondary;
        var textColor = selected ? UiTheme.TextPrimary : hovered ? UiTheme.TextPrimary : UiTheme.TextSecondary;
        var iconArea = new Vector2(UiTheme.Px(34f), height);
        DrawCenteredIcon(draw, pos + new Vector2(UiTheme.Px(4f), 0f), iconArea, icon, iconColor);

        var labelSize = ImGui.CalcTextSize(label);
        draw.AddText(
            pos + new Vector2(UiTheme.Px(38f), (height - labelSize.Y) * 0.5f),
            UiTheme.U32(textColor),
            label);

        if (!string.IsNullOrEmpty(badge))
        {
            var bColor = badgeColor ?? UiTheme.Aether;
            var bText = ImGui.CalcTextSize(badge);
            var bPadX = UiTheme.Px(7f);
            var bH = bText.Y + UiTheme.Px(4f);
            var bW = Math.Max(bH, bText.X + bPadX * 2f);
            var bPos = pos + new Vector2(availW - bW - UiTheme.Px(8f), (height - bH) * 0.5f);
            draw.AddRectFilled(bPos, bPos + new Vector2(bW, bH), UiTheme.U32(bColor, 0.20f), bH * 0.5f);
            draw.AddText(
                bPos + new Vector2((bW - bText.X) * 0.5f, (bH - bText.Y) * 0.5f),
                UiTheme.U32(bColor),
                badge);
        }

        return clicked;
    }

    internal static void SectionHeader(string title, string? subtitle = null, FontAwesomeIcon? icon = null)
    {
        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var x = pos.X;
        var titleSize = ImGui.CalcTextSize(title);

        if (icon is { } ic)
        {
            var boxSize = titleSize.Y + UiTheme.Px(6f);
            DrawCenteredIcon(draw, new Vector2(x, pos.Y - UiTheme.Px(2f)), new Vector2(boxSize), ic, UiTheme.Gold);
            x += boxSize + UiTheme.Px(6f);
        }

        draw.AddText(new Vector2(x, pos.Y), UiTheme.U32(UiTheme.TextPrimary), title);
        var nextY = pos.Y + titleSize.Y;

        if (!string.IsNullOrEmpty(subtitle))
        {
            nextY += UiTheme.Px(3f);
            var subSize = ImGui.CalcTextSize(subtitle);
            draw.AddText(new Vector2(pos.X, nextY), UiTheme.U32(UiTheme.TextMuted), subtitle);
            nextY += subSize.Y;
        }

        ImGui.SetCursorScreenPos(new Vector2(pos.X, nextY + UiTheme.Px(6f)));
        ImGui.Dummy(Vector2.Zero);
    }

    internal static float BeginCard(string id, Vector4? accentLeft = null, float padding = 14f, Vector4? bgOverride = null)
    {
        var pad = UiTheme.Px(padding);
        var start = ImGui.GetCursorScreenPos();
        var width = Math.Max(60f, ImGui.GetContentRegionAvail().X);
        var draw = ImGui.GetWindowDrawList();
        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);

        ImGui.PushID(id);
        ImGui.BeginGroup();
        ImGui.SetCursorScreenPos(start + new Vector2(pad, pad));
        ImGui.BeginGroup();
        var innerWidth = Math.Max(20f, width - pad * 2f);
        ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + innerWidth);
        ImGui.PushItemWidth(innerWidth);

        CardStack.Push(new(start, width, innerWidth, pad, accentLeft, bgOverride));
        return innerWidth;
    }

    internal static void EndCard()
    {
        var state = CardStack.Pop();
        ImGui.PopItemWidth();
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var itemMaxY = ImGui.GetItemRectMax().Y;
        ImGui.EndGroup();
        ImGui.PopID();

        var endY = Math.Max(state.Start.Y + state.Padding * 2f, itemMaxY + state.Padding);
        var min = state.Start;
        var max = new Vector2(state.Start.X + state.Width, endY);

        var draw = ImGui.GetWindowDrawList();
        draw.ChannelsSetCurrent(0);
        var rounding = UiTheme.Px(10f);
        draw.AddRectFilled(min, max, UiTheme.U32(state.BgOverride ?? UiTheme.BgCard), rounding);
        draw.AddRect(min, max, UiTheme.U32(UiTheme.BorderSubtle), rounding);

        if (state.AccentLeft is { } accent)
        {
            var barW = UiTheme.Px(3f);
            var insetY = UiTheme.Px(8f);
            if (max.Y - min.Y > insetY * 2f + 2f)
            {
                draw.AddRectFilled(
                    new Vector2(min.X, min.Y + insetY),
                    new Vector2(min.X + barW, max.Y - insetY),
                    UiTheme.U32(accent),
                    barW * 0.5f);
            }
        }

        draw.ChannelsMerge();
        ImGui.SetCursorScreenPos(new Vector2(min.X, endY));
        ImGui.Dummy(Vector2.Zero);
    }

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

    internal static void WindowTimeline(long nowMs, HuntStatus? status)
    {
        if (status == null) return;
        if (status.Missing != 0)
        {
            Badge("熊站标记丢失，状态待确认", UiTheme.Warning, UiTheme.WarningSoft, FontAwesomeIcon.ExclamationTriangle);
            return;
        }
        WindowTimeline(nowMs, status.Window);
    }

    internal static void WindowTimeline(long nowMs, TriggerWindow? window)
    {
        if (window == null) return;
        var availW = Math.Max(80f, AvailWidth);
        var isForced = nowMs >= window.Force;
        var isOpen = nowMs >= window.Open;
        var prob = window.Probability(nowMs);

        Vector4 color;
        string phaseText;
        float progress;
        if (!isOpen)
        {
            color = UiTheme.TextSecondary;
            var rem = TimeSpan.FromMilliseconds(Math.Max(0, window.Open - nowMs));
            phaseText = $"不可触发 · 距进入窗口期约 {FormatDuration(rem)}";
            progress = 0f;
        }
        else if (isForced)
        {
            color = UiTheme.Danger;
            phaseText = "可触发 · 强制期 · 100%";
            progress = 1f;
        }
        else
        {
            color = UiTheme.Aether;
            phaseText = $"可触发 · 窗口期内 · {prob}%";
            progress = window.Force > window.Open
                ? Math.Clamp((float)(nowMs - window.Open) / (window.Force - window.Open), 0f, 1f)
                : 1f;
        }

        var draw = ImGui.GetWindowDrawList();
        var pos = ImGui.GetCursorScreenPos();
        var phaseSize = ImGui.CalcTextSize(phaseText);
        var openStr = FormatTime(window.Open);
        var forceStr = FormatTime(window.Force);
        var rangeStr = $"{openStr} → {forceStr}";
        var rangeSize = ImGui.CalcTextSize(rangeStr);

        draw.AddText(pos, UiTheme.U32(color), phaseText);
        if (availW > phaseSize.X + rangeSize.X + UiTheme.Px(16f))
            draw.AddText(new Vector2(pos.X + availW - rangeSize.X, pos.Y), UiTheme.U32(UiTheme.TextMuted), rangeStr);

        ImGui.SetCursorScreenPos(new Vector2(pos.X, pos.Y + phaseSize.Y + UiTheme.Px(5f)));
        var endColor = isForced ? UiTheme.Danger : isOpen ? UiTheme.GoldBright : UiTheme.TextMuted;
        var startColor = isForced ? UiTheme.Warning : isOpen ? UiTheme.Aether : UiTheme.TextMuted;
        ProgressBar(progress, availW, UiTheme.Px(6f), startColor, endColor);
    }

    internal static void DrawConnectionBadgeInline(CounterConnectionState state)
    {
        var (dotCol, bgCol, text) = ConnectionStyle(state);
        var size = MeasureConnectionBadge(text);
        var pos = ImGui.GetCursorScreenPos();
        DrawConnectionBadgeAt(ImGui.GetWindowDrawList(), pos, size, dotCol, bgCol, text);
        ImGui.Dummy(size);
    }

    internal static (Vector4 Dot, Vector4 Bg, string Label) ConnectionStyle(CounterConnectionState state) => state switch
    {
        CounterConnectionState.Connected => (UiTheme.Success, UiTheme.SuccessSoft, "计数服务已连接"),
        CounterConnectionState.Connecting => (UiTheme.Warning, UiTheme.WarningSoft, "服务连接中…"),
        CounterConnectionState.Disconnected => (UiTheme.Danger, UiTheme.DangerSoft, "连接断开 · 重试中"),
        CounterConnectionState.Outdated => (UiTheme.Warning, UiTheme.WarningSoft, "协议版本过低"),
        _ => (UiTheme.TextMuted, UiTheme.BgCardHover, "等待登录"),
    };

    private static Vector2 MeasureConnectionBadge(string text)
    {
        var t = ImGui.CalcTextSize(text);
        return new Vector2(UiTheme.Px(22f) + t.X + UiTheme.Px(10f), t.Y + UiTheme.Px(6f));
    }

    private static void DrawConnectionBadgeAt(ImDrawListPtr draw, Vector2 pos, Vector2 size, Vector4 dotCol, Vector4 bgCol, string text)
    {
        draw.AddRectFilled(pos, pos + size, UiTheme.U32(bgCol), size.Y * 0.5f);
        draw.AddRect(pos, pos + size, UiTheme.U32(dotCol, 0.35f), size.Y * 0.5f);
        var dotCenter = new Vector2(pos.X + UiTheme.Px(11f), pos.Y + size.Y * 0.5f);
        draw.AddCircleFilled(dotCenter, UiTheme.Px(5f), UiTheme.U32(dotCol, 0.28f));
        draw.AddCircleFilled(dotCenter, UiTheme.Px(3.2f), UiTheme.U32(dotCol));
        var tSize = ImGui.CalcTextSize(text);
        draw.AddText(new Vector2(pos.X + UiTheme.Px(19f), pos.Y + (size.Y - tSize.Y) * 0.5f), UiTheme.U32(dotCol), text);
    }

    internal static void DrawCenteredIcon(ImDrawListPtr draw, Vector2 boxPos, Vector2 boxSize, FontAwesomeIcon icon, Vector4 color)
    {
        var str = icon.ToIconString();
        using var _ = Services.Plugin.UiBuilder.IconFontFixedWidthHandle.Push();
        var textSize = ImGui.CalcTextSize(str);
        var textPos = boxPos + (boxSize - textSize) * 0.5f;
        draw.AddText(textPos, UiTheme.U32(color), str);
    }

    internal static string FormatTime(long milliseconds) =>
        DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToLocalTime().ToString("MM-dd HH:mm");

    internal static string FormatDuration(TimeSpan span)
    {
        if (span.TotalHours >= 1) return $"{(int)span.TotalHours}小时{span.Minutes}分";
        if (span.TotalMinutes >= 1) return $"{(int)span.TotalMinutes}分";
        return $"{Math.Max(1, (int)span.TotalSeconds)}秒";
    }
}
