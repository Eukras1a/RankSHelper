using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CounterPage(Configuration config, HuntCatalog catalog, KillCounter counter, CounterSync sync, CounterWidgets widgets)
{
    private bool overlayExpanded;
    private bool shadowExpanded;
    private bool messageColorsExpanded;

    internal void CollapseSettings() => overlayExpanded = shadowExpanded = messageColorsExpanded = false;

    internal void Draw()
    {
        UiWidgets.SectionHeader("实时触发计数", FontAwesomeIcon.Bullseye);

        var zone = Services.CurrentZone;
        if (HuntRules.Tracks(zone.Territory))
        {
            var huntName = catalog.ForTerritory(zone.Territory)?.Name;
            var header = string.IsNullOrEmpty(huntName) ? widgets.Location(zone) : $"{widgets.Location(zone)} · {huntName}";
            UiWidgets.BeginCard("cnt_current_zone", accentLeft: UiTheme.Gold);
            ImGui.TextColored(UiTheme.GoldBright, $"当前地图：{header}");
            ImGui.Spacing();

            widgets.DrawCurrent(zone, hud: false);

            if (HuntRules.CanReportFailure(zone.Territory))
            {
                ImGui.Spacing();
                var reason = sync.FailureUnavailable(zone);
                if (UiWidgets.ActionButton("##tab_fail", "寄了点我", FontAwesomeIcon.SkullCrossbones, reason == null ? ButtonVariant.Danger : ButtonVariant.Secondary, disabled: reason != null))
                    sync.ReportFailure();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(reason ?? CounterWidgets.ReportHint(zone));
            }
            UiWidgets.EndCard();
            ImGui.Spacing();
        }

        UiWidgets.BeginCard("cnt_settings", accentLeft: UiTheme.Aether);
        if (!counter.Available)
        {
            UiWidgets.Badge("当前游戏版本的击杀事件不可用", UiTheme.Warning, UiTheme.WarningSoft, FontAwesomeIcon.ExclamationTriangle);
            ImGui.Spacing();
        }
        DrawAutoCopy();
        ImGui.Spacing();
        DrawAutoFailure();
        UiWidgets.EndCard();
        ImGui.Spacing();

        DrawOverlaySettings();
        ImGui.Spacing();

        DrawMessageSettings();
        ImGui.Spacing();

        ImGui.TextColored(UiTheme.TextSecondary, "本机计数记录");
        ImGui.Spacing();

        var any = false;
        foreach (var (sZone, session) in counter.Sessions)
        {
            if (session.Counts.Count == 0 && session.Failures == 0) continue;
            any = true;
            UiWidgets.BeginCard($"cnt_local_{sZone}", accentLeft: UiTheme.BorderAccent);
            var rowPos = ImGui.GetCursorScreenPos();
            var availW = UiWidgets.AvailWidth;
            ImGui.TextColored(UiTheme.TextPrimary, $"{widgets.Location(sZone)}");
            ImGui.TextColored(UiTheme.TextMuted, $"开始于 {UiWidgets.FormatTime(session.Started)}");
            var nextY = ImGui.GetCursorScreenPos().Y;

            if (HuntRules.DiscardFor(sZone.Territory) == null)
            {
                var btnW = UiTheme.Px(76f);
                var btnH = UiTheme.Px(24f);
                ImGui.SetCursorScreenPos(new Vector2(rowPos.X + availW - btnW, rowPos.Y));
                if (UiWidgets.ActionButton($"##clr_{sZone}", "清除", FontAwesomeIcon.TrashAlt, ButtonVariant.Ghost, new Vector2(btnW, btnH)))
                    sync.ClearLocal(sZone);
                ImGui.SetCursorScreenPos(new Vector2(rowPos.X, Math.Max(nextY, rowPos.Y + btnH + UiTheme.Px(6f))));
            }
            ImGui.Spacing();

            widgets.DrawTargetProgressList(sZone, session.Counts);
            UiWidgets.EndCard();
            ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
        }

        if (!any)
        {
            UiWidgets.BeginCard("cnt_local_empty", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextMuted, "暂无本机计数记录。");
            UiWidgets.EndCard();
        }
    }

    private void DrawOverlaySettings()
    {
        UiWidgets.BeginCard("cnt_appearance", accentLeft: UiTheme.Gold);
        if (UiWidgets.Foldout("##counter_settings", "计数悬浮窗设置", ref overlayExpanded, UiTheme.Gold))
            shadowExpanded = false;
        if (overlayExpanded)
        {
            ImGui.Spacing();
            var locked = config.CounterLocked;
            if (UiWidgets.ToggleSwitch("##cfg_locked", "锁定悬浮窗位置和大小", ref locked, "开启后不可拖动计数悬浮窗"))
            {
                config.CounterLocked = locked;
                config.Save();
            }
            ImGui.Spacing();
            var style = config.CounterAppearance;
            OverlayStyle.DrawSettings(config, style, 0, locked, widgets.Font);
            ImGui.Spacing();
            UiWidgets.Foldout("##shadow_settings", "阴影设置", ref shadowExpanded, UiTheme.Aether);
            if (shadowExpanded) OverlayStyle.DrawShadowSettings(config, style);
        }
        UiWidgets.EndCard();
    }

    private void DrawAutoCopy()
    {
        var copy = config.AutoCopyDetails;
        if (UiWidgets.ToggleSwitch("##cfg_copy_details", "自动复制结算详情", ref copy, "成功/寄了时复制"))
        {
            config.AutoCopyDetails = copy;
            config.Save();
        }
    }

    private void DrawAutoFailure()
    {
        var enabled = config.AutoReportFailure;
        if (UiWidgets.ToggleSwitch("##cfg_auto_failure", "自动点寄", ref enabled))
        {
            config.AutoReportFailure = enabled;
            config.Save();
        }
    }

    private void DrawMessageSettings()
    {
        UiWidgets.BeginCard("cnt_message_colors", accentLeft: UiTheme.Gold);
        UiWidgets.Foldout("##message_colors", "成功/寄了 · 文本配色", ref messageColorsExpanded, UiTheme.Gold);
        if (messageColorsExpanded)
        {
            ImGui.Spacing();
            DrawDetailColors();
            ImGui.Spacing();
            DrawBriefColors();
        }
        UiWidgets.EndCard();
    }

    private void DrawDetailColors()
    {
        var colors = new ChatColorRow("结算详情");
        var success = colors.Pick("成功", config.SpawnedMessageColor, Configuration.DefaultSpawnedMessageColor,
            "触发成功时的地点、结果、时间和计数详情标题");
        var failure = colors.Pick("寄了", config.FailedMessageColor, Configuration.DefaultFailedMessageColor,
            "寄了时的地点、结果、时间和计数详情标题");
        var detail = colors.Pick("标签", config.DetailTextColor, Configuration.DefaultDetailTextColor,
            "「刷新进度」「喊寄的人」「参与详情」和「本人贡献」");
        var highlight = colors.Pick("高亮", config.HighlightColor, Configuration.DefaultHighlightColor,
            "刷新进度值、报告人、计数明细和玩家贡献");
        if (success == config.SpawnedMessageColor && failure == config.FailedMessageColor &&
            detail == config.DetailTextColor && highlight == config.HighlightColor) return;
        config.SpawnedMessageColor = success;
        config.FailedMessageColor = failure;
        config.DetailTextColor = detail;
        config.HighlightColor = highlight;
        config.Save();
    }

    private void DrawBriefColors()
    {
        var colors = new ChatColorRow("单行简讯");
        var success = colors.Pick("成功", config.SpawnedBriefColor, Configuration.DefaultSpawnedBriefColor, "触发成功时的整条简讯");
        var failure = colors.Pick("寄了", config.FailedBriefColor, Configuration.DefaultFailedBriefColor, "寄了时的整条简讯");
        if (success == config.SpawnedBriefColor && failure == config.FailedBriefColor) return;
        config.SpawnedBriefColor = success;
        config.FailedBriefColor = failure;
        config.Save();
    }
}
