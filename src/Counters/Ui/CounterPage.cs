using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class CounterPage(Configuration config, HuntCatalog catalog, KillCounter counter, CounterSync sync, CounterWidgets widgets)
{
    internal void Draw()
    {
        UiWidgets.SectionHeader("实时触发计数", "自动追踪击杀、采集与舍弃进度，支持跨线实时同步", FontAwesomeIcon.Bullseye);

        var zone = Services.CurrentZone;
        if (!HuntRules.Targets(zone.Territory).IsEmpty)
        {
            var huntName = catalog.ForTerritory(zone.Territory)?.Name;
            var header = string.IsNullOrEmpty(huntName) ? widgets.Location(zone) : $"{widgets.Location(zone)} · {huntName}";
            UiWidgets.BeginCard("cnt_current_zone", accentLeft: UiTheme.Gold);
            ImGui.TextColored(UiTheme.GoldBright, $"当前地图：{header}");
            ImGui.Spacing();

            var own = sync.DisplayedLocal(zone);
            if (sync.Ready && sync.Active.TryGetValue(zone, out var shared))
                widgets.DrawTargetProgressList(zone, shared.Counts, shared);
            else if (own != null && (own.Counts.Count > 0 || own.Failures > 0))
                widgets.DrawTargetProgressList(zone, own.Counts);
            else
                ImGui.TextColored(UiTheme.TextMuted, "当前分线暂无进行中的触发计数。");

            if (HuntRules.CanReportFailure(zone.Territory))
            {
                ImGui.Spacing();
                var reason = sync.FailureUnavailable(zone);
                if (UiWidgets.ActionButton("##tab_fail", "寄了点我", FontAwesomeIcon.SkullCrossbones, reason == null ? ButtonVariant.Danger : ButtonVariant.Secondary, disabled: reason != null))
                    sync.ReportFailure();
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(reason ?? "报告本线本轮失败，本周期继续累计");
            }
            UiWidgets.EndCard();
            ImGui.Spacing();
        }

        UiWidgets.BeginCard("cnt_settings", accentLeft: UiTheme.Aether);
        var enabled = config.CountKills;
        if (UiWidgets.ToggleSwitch("##cfg_count_kills", "记录触发计数", ref enabled, "自动统计本人及召唤物击杀、本人采集与物品舍弃"))
        {
            config.CountKills = enabled;
            config.Save();
        }
        if (!counter.Available)
        {
            ImGui.Spacing();
            UiWidgets.Badge("当前游戏版本的击杀事件不可用", UiTheme.Warning, UiTheme.WarningSoft, FontAwesomeIcon.ExclamationTriangle);
        }
        ImGui.Spacing();
        DrawOverlaySettings();
        ImGui.Spacing();
        DrawDetailColors();
        UiWidgets.EndCard();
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
        var locked = config.CounterLocked;
        if (UiWidgets.ToggleSwitch("##cfg_locked", "锁定悬浮窗位置", ref locked, "开启后不可拖动计数悬浮窗"))
        {
            config.CounterLocked = locked;
            config.Save();
        }
        ImGui.Spacing();

        var compact = config.CounterCompact;
        if (UiWidgets.ToggleSwitch("##cfg_compact", "精简模式", ref compact, "缩小悬浮窗内边距并隐藏连接状态点"))
        {
            config.CounterCompact = compact;
            config.Save();
        }
    }

    private void DrawDetailColors()
    {
        var colors = new ChatColorRow("详情配色");
        var success = colors.Pick("成功正文", config.SpawnedMessageColor, Configuration.DefaultSpawnedMessageColor);
        var failure = colors.Pick("失败正文", config.FailedMessageColor, Configuration.DefaultFailedMessageColor);
        var highlight = colors.Pick("高亮", config.HighlightColor, Configuration.DefaultHighlightColor);
        if (success == config.SpawnedMessageColor && failure == config.FailedMessageColor && highlight == config.HighlightColor) return;
        config.SpawnedMessageColor = success;
        config.FailedMessageColor = failure;
        config.HighlightColor = highlight;
        config.Save();
    }
}
