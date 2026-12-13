using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;

namespace RankSHelper.Ui;

internal static partial class UiWidgets
{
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
}
