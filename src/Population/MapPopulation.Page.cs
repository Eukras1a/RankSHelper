using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed partial class MapPopulation
{
    internal void Draw()
    {
        UiWidgets.SectionHeader("地图人数探测", "查看各分线实时人数或通过玩家搜索统计全图角色数", FontAwesomeIcon.Users);

        var zone = Services.CurrentZone;
        if (zone.World == 0)
        {
            UiWidgets.BeginCard("pop_offline", accentLeft: UiTheme.TextMuted);
            ImGui.TextColored(UiTheme.TextSecondary, "登录后可查询当前所在地图的人数分布。");
            UiWidgets.EndCard();
            return;
        }

        var location = Zone.WithInstance($"{catalog.WorldName(zone.World)} · {catalog.ZoneName(zone.Territory)}", zone.Instance);
        UiWidgets.BeginCard("pop_location", accentLeft: UiTheme.Gold);
        ImGui.TextColored(UiTheme.TextMuted, "当前所在区域");
        ImGui.TextColored(UiTheme.TextPrimary, location);
        UiWidgets.EndCard();
        ImGui.Spacing();

        if (zone.Instance != 0)
        {
            UiWidgets.BeginCard("pop_instances", accentLeft: UiTheme.Aether);
            if (samples.TryGetValue((zone.World, zone.Territory), out var sample))
            {
                ImGui.TextColored(UiTheme.TextPrimary, "大水晶分线人数采样");
                ImGui.SameLine();
                UiWidgets.Badge($"采样于 {sample.CapturedAt:HH:mm:ss}", UiTheme.Aether, UiTheme.AetherSoft, FontAwesomeIcon.Clock);
                ImGui.Spacing();

                uint maxCount = 1;
                foreach (var c in sample.Counts)
                    if (c <= 10000 && c > maxCount) maxCount = c;

                var availW = UiWidgets.AvailWidth;
                for (var i = 0; i < sample.Counts.Length; i++)
                {
                    var lineNum = (uint)(i + 1);
                    var isHere = lineNum == zone.Instance;
                    var val = sample.Counts[i];
                    var known = val <= 10000;

                    var rowPos = ImGui.GetCursorScreenPos();
                    var draw = ImGui.GetWindowDrawList();
                    var lineLabel = isHere ? $"{lineNum} 线（当前）" : $"{lineNum} 线";
                    var valLabel = known ? $"{val} 人" : "未知";
                    var valSize = ImGui.CalcTextSize(valLabel);

                    draw.AddText(rowPos, UiTheme.U32(isHere ? UiTheme.GoldBright : UiTheme.TextSecondary), lineLabel);
                    draw.AddText(new Vector2(rowPos.X + availW - valSize.X, rowPos.Y), UiTheme.U32(known ? UiTheme.TextPrimary : UiTheme.TextMuted), valLabel);
                    ImGui.SetCursorScreenPos(new Vector2(rowPos.X, rowPos.Y + ImGui.GetFontSize() + UiTheme.Px(4f)));
                    ImGui.Dummy(Vector2.Zero);

                    var frac = known ? Math.Clamp((float)val / maxCount, 0.02f, 1f) : 0f;
                    var startCol = isHere ? UiTheme.Gold : UiTheme.Aether;
                    var endCol = isHere ? UiTheme.GoldBright : UiTheme.AetherBright;
                    UiWidgets.ProgressBar(frac, availW, UiTheme.Px(6f), startCol, endCol);

                    if (i < sample.Counts.Length - 1) ImGui.Dummy(new Vector2(0f, UiTheme.Px(4f)));
                }
            }
            else
            {
                ImGui.TextColored(UiTheme.TextPrimary, "分线人数尚未采样");
                ImGui.TextColored(UiTheme.TextMuted, "在以太之光打开「移动至其他副本」菜单即可自动记录各分线人数。");
            }
            UiWidgets.EndCard();
            ImGui.Spacing();
        }

        UiWidgets.BeginCard("pop_scanner", accentLeft: Running ? UiTheme.Aether : UiTheme.BorderSubtle);
        ImGui.TextColored(UiTheme.TextPrimary, "全图玩家搜索统计");
        ImGui.TextColored(UiTheme.TextMuted, "自动按等级、职业与大国防联军分批检索并去重统计当前地图人数");
        ImGui.Spacing();

        var (fg, bg) = state switch
        {
            SearchState.Running => (UiTheme.Aether, UiTheme.AetherSoft),
            SearchState.Complete => (UiTheme.Success, UiTheme.SuccessSoft),
            SearchState.Partial => (UiTheme.Warning, UiTheme.WarningSoft),
            SearchState.Failed => (UiTheme.Danger, UiTheme.DangerSoft),
            _ => (UiTheme.TextSecondary, UiTheme.BgInput),
        };
        if (state != SearchState.Idle && searchZone == zone && players.Count > 0)
        {
            var lowerBound = incomplete || state is SearchState.Partial or SearchState.Failed;
            var foundLabel = lowerBound ? $"至少 {players.Count} 人" : $"{players.Count} 人";
            UiWidgets.Badge($"已检索：{foundLabel}", fg, bg, FontAwesomeIcon.UserCheck);
            if (Running)
            {
                ImGui.SameLine();
                UiWidgets.Badge($"剩余队列 {remaining.Count} 组", UiTheme.GoldBright, UiTheme.GoldSoft, FontAwesomeIcon.Sync);
            }
            ImGui.Spacing();
        }

        if (status.Length > 0)
        {
            ImGui.TextColored(fg, status);
            ImGui.Spacing();
        }

        if (UiWidgets.ActionButton(
                "##pop_start",
                Running ? "查询进行中…" : "查询地图人数",
                FontAwesomeIcon.Search,
                ButtonVariant.Primary,
                disabled: Running))
        {
            Start();
        }
        if (Running)
        {
            ImGui.SameLine();
            if (UiWidgets.ActionButton("##pop_stop", "停止查询", FontAwesomeIcon.Stop, ButtonVariant.Danger))
                Stop("查询已停止。");
        }
        UiWidgets.EndCard();
    }
}
