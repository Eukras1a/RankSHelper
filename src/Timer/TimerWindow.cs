using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class TimerWindow : Window
{
    private const string InputHint = "输入时间，无需冒号";
    private readonly Configuration config;
    private readonly PullTimer timer;
    private IDisposable? themeScope;
    private string? draft;
    private bool invalid;

    internal TimerWindow(Configuration config, PullTimer timer) : base("开怪计时###RankSHelperTimer")
    {
        this.config = config;
        this.timer = timer;
        IsOpen = config.ShowTimerWindow;
        RespectCloseHotkey = false;
        Flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.AlwaysAutoResize |
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoFocusOnAppearing;
    }

    public override bool DrawConditions() => Services.Client.IsLoggedIn &&
        !Services.Condition[ConditionFlag.BetweenAreas] && !Services.Condition[ConditionFlag.BetweenAreas51];

    public override void PreDraw() => themeScope = UiTheme.PushTheme();

    public override void PostDraw()
    {
        themeScope?.Dispose();
        themeScope = null;
    }

    internal void ToggleVisibility() => SetVisible(!IsOpen);

    internal void ShowOnPresence()
    {
        if (config.ShowTimerOnPresence) IsOpen = true;
    }

    private void SetVisible(bool visible)
    {
        IsOpen = visible;
        if (config.ShowTimerWindow == visible) return;
        config.ShowTimerWindow = visible;
        config.Save();
    }

    internal void Logout()
    {
        Clear();
        IsOpen = config.ShowTimerWindow;
    }

    private void Clear()
    {
        timer.Clear();
        draft = null;
        invalid = false;
    }

    private static string EtLabel(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    public override void Draw()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        UiWidgets.DrawWindowHeader("timer", "开怪计时", $"当前 ET {EtLabel(PullTime.CurrentEt(now))}",
            () => SetVisible(false), showPluginIcon: false);
        var pad = UiTheme.Px(14f);
        var width = Math.Max(UiTheme.Px(270f), EditorControlsWidth() + ImGui.CalcTextSize(InputHint).X +
            2 * ImGui.GetStyle().FramePadding.X + UiTheme.Px(4f));
        ImGui.Indent(pad);
        DrawTimer(now, width);
        ImGui.Unindent(pad);
        ImGui.Dummy(new Vector2(width + pad * 2f, UiTheme.Px(5f)));
    }

    internal void DrawPage()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        UiWidgets.SectionHeader($"开怪计时  ·  当前 ET {EtLabel(PullTime.CurrentEt(now))}", icon: FontAwesomeIcon.Clock);
        var width = UiWidgets.BeginCard("timer_status", UiTheme.Gold, padding: 12f);
        DrawTimer(now, width);
        ImGui.TextColored(UiTheme.TextSecondary, "手动设置优先，到点后自动清除计时。");
        UiWidgets.EndCard();

        UiWidgets.BeginCard("timer_settings", UiTheme.Aether, padding: 12f);
        var visible = IsOpen;
        if (UiWidgets.ToggleSwitch("##timer_window", "显示计时悬浮窗（/s et）", ref visible))
            SetVisible(visible);
        var presence = config.ShowTimerOnPresence;
        if (UiWidgets.ToggleSwitch("##timer_presence", "感知到 S 怪气息时自动显示计时悬浮窗", ref presence))
        {
            config.ShowTimerOnPresence = presence;
            config.Save();
        }
        var auto = config.TimerFromChat;
        if (UiWidgets.ToggleSwitch("##timer_auto", "自动采用喊话和呼喊中的 ET", ref auto))
        {
            config.TimerFromChat = auto;
            config.Save();
        }
        var annotate = config.TimerChatTime;
        if (UiWidgets.ToggleSwitch("##timer_chat", "在原消息末尾显示北京时间（仅自己可见）", ref annotate))
        {
            config.TimerChatTime = annotate;
            config.Save();
        }
        UiWidgets.EndCard();
        DrawReminderSettings();
    }

    private void DrawReminderSettings()
    {
        var width = UiWidgets.BeginCard("timer_reminder", UiTheme.Aether, padding: 12f);
        var enabled = config.TimerReminderEnabled;
        if (UiWidgets.ToggleSwitch("##timer_reminder_enabled", "开怪前提醒", ref enabled))
        {
            config.TimerReminderEnabled = enabled;
            config.Save();
        }
        if (enabled)
        {
            var x = ImGui.GetCursorPosX();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.TextSecondary, "提前");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(UiTheme.Px(68f));
            var seconds = config.TimerReminderSeconds;
            if (ImGui.InputInt("##timer_seconds", ref seconds, 0, 0))
            {
                config.TimerReminderSeconds = Math.Clamp(seconds, 1, PullReminder.MaxSeconds);
                config.MarkDirty();
            }
            ImGui.SameLine();
            ImGui.TextColored(UiTheme.TextSecondary, "秒");
            ImGui.SameLine();
            ImGui.TextColored(UiTheme.TextSecondary, "频道");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(x + width - ImGui.GetCursorPosX());
            var channel = config.TimerReminderChannel ?? "";
            var label = PullReminder.Channels.TryGetValue(channel, out var name) ? $"{name} {channel}" : "请选择频道";
            if (ImGui.BeginCombo("##timer_channel", label))
            {
                foreach (var (command, title) in PullReminder.Channels)
                {
                    if (!ImGui.Selectable($"{title} {command}", command == channel)) continue;
                    config.TimerReminderChannel = command;
                    config.Save();
                }
                ImGui.EndCombo();
            }
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(UiTheme.TextSecondary, "内容");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(x + width - ImGui.GetCursorPosX());
            var text = config.TimerReminderText ?? "";
            if (ImGui.InputTextWithHint("##timer_message", "留空不提醒", ref text, 512))
            {
                config.TimerReminderText = text;
                config.MarkDirty();
            }
            var reminder = PullReminder.Create(config, out var error);
            if (error != null) ImGui.TextColored(UiTheme.Warning, error);
            else if (reminder == null) ImGui.TextColored(UiTheme.TextSecondary, "没有可发送的内容，本次不提醒。");
            else if (reminder.Channel != "/e") ImGui.TextColored(UiTheme.Warning, "此频道的其他玩家也会收到提醒。");
            else ImGui.TextColored(UiTheme.TextSecondary, "仅自己可见，清空内容即可取消提醒。");
        }
        UiWidgets.EndCard();
    }

    private void DrawTimer(long now, float width)
    {
        var target = timer.Target is { } current && now < current.DueAt ? current : null;
        var seconds = target?.SecondsLeft(now);
        var countdown = seconds is { } s ? $"{s / 3600:00}:{s / 60 % 60:00}:{s % 60:00}" : "--:--:--";
        var color = target == null ? UiTheme.TextMuted : UiTheme.GoldBright;
        var status = target?.Source switch
        {
            null => "等待 ET",
            PullSource.Manual => "手动",
            PullSource.Shout => "喊话",
            _ => "呼喊"
        };
        if (target != null) status += $" · ET {EtLabel(target.Et)}";

        var x = ImGui.GetCursorPosX();
        var size = ImGui.GetFontSize() * 1.45f;
        ImGui.GetWindowDrawList().AddText(ImGui.GetFont(), size, ImGui.GetCursorScreenPos(),
            UiTheme.U32(color), countdown, 0f);
        ImGui.Dummy(new Vector2(0f, size));
        ImGui.SameLine();
        ImGui.SetCursorPosX(x + width - ImGui.CalcTextSize(status).X - UiTheme.Px(16f));
        UiWidgets.Badge(status, UiTheme.Aether, UiTheme.AetherSoft);

        var beijing = $"北京时间 {target?.Beijing ?? "--:--:--"}";
        ImGui.TextColored(UiTheme.TextSecondary, "预计开怪");
        ImGui.SameLine();
        ImGui.SetCursorPosX(x + width - ImGui.CalcTextSize(beijing).X);
        ImGui.PushTextWrapPos(-1f);
        ImGui.TextColored(UiTheme.TextPrimary, beijing);
        ImGui.PopTextWrapPos();
        ImGui.Spacing();
        DrawEditor(width, target);
    }

    private static float EditorButtonWidth() => ImGui.CalcTextSize("设置").X + UiTheme.Px(24f);

    private static float EditorControlsWidth() =>
        ImGui.CalcTextSize("ET").X + 2f * EditorButtonWidth() + 3f * ImGui.GetStyle().ItemSpacing.X;

    private void DrawEditor(float width, PullTime? target)
    {
        var button = new Vector2(EditorButtonWidth(), ImGui.GetFrameHeight());
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(UiTheme.TextSecondary, "ET");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(width - EditorControlsWidth());
        var text = draft ?? (target == null ? "" : EtLabel(target.Et));
        var before = text;
        var submit = ImGui.InputTextWithHint("##target_et", InputHint, ref text, 64,
            ImGuiInputTextFlags.AutoSelectAll | ImGuiInputTextFlags.EnterReturnsTrue);
        if (text != before)
        {
            draft = text;
            invalid = false;
        }
        ImGui.SameLine();
        if (UiWidgets.ActionButton("##timer_set", "设置", variant: ButtonVariant.Primary, size: button) || submit)
        {
            invalid = !timer.SetManual(text);
            if (!invalid) draft = null;
        }
        ImGui.SameLine();
        if (UiWidgets.ActionButton("##timer_clear", "清除", size: button))
            Clear();
        if (invalid) ImGui.TextColored(UiTheme.Warning, "时间无效，格式为 12:30 或 1230");
    }
}
