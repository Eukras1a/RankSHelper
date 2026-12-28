using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using RankSHelper.Ui;

namespace RankSHelper;

internal sealed class PetPage(Configuration config, HuntCatalog catalog)
{
    private readonly HashSet<uint> owned = [];
    private ulong character;
    private long refreshAt;

    internal void Draw()
    {
        UiWidgets.SectionHeader("宠物设置", FontAwesomeIcon.Paw);
        UiWidgets.BeginCard("pet_settings", accentLeft: UiTheme.Gold);
        var enabled = config.AutoPet;
        if (UiWidgets.ToggleSwitch("##auto_pet", "自动切换宠物", ref enabled))
        {
            config.AutoPet = enabled;
            config.Save();
        }
        UiWidgets.EndCard();
        ImGui.Spacing();

        var here = Services.CurrentZone.Territory;
        RefreshOwnership(here == 0 || PlayerActivity.Loading ? 0 : Services.Player.ContentId);
        var width = UiWidgets.BeginCard("pet_rules");
        if (ImGui.BeginTable("##pets", 3, ImGuiTableFlags.SizingStretchProp, new Vector2(width, 0)))
        {
            ImGui.TableSetupColumn("地图", ImGuiTableColumnFlags.WidthStretch, 1);
            ImGui.TableSetupColumn("宠物", ImGuiTableColumnFlags.WidthStretch, 1);
            ImGui.TableSetupColumn("拥有情况", ImGuiTableColumnFlags.WidthFixed,
                Math.Max(ImGui.CalcTextSize("拥有情况").X, ImGui.CalcTextSize("已拥有").X + UiTheme.Px(16)));
            ImGui.TableHeadersRow();
            foreach (var (territory, pet) in HuntRules.RequiredPets)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var name = catalog.ZoneName(territory);
                DrawName(uint.TryParse(name, out _) ? "未知地图" : name, territory == here ? UiTheme.Aether : UiTheme.TextPrimary);
                ImGui.TableNextColumn();
                DrawName(catalog.PetName(pet), UiTheme.TextPrimary);
                ImGui.TableNextColumn();
                if (character == 0) UiWidgets.Badge("待确认", UiTheme.TextSecondary, UiTheme.BgInput);
                else if (owned.Contains(pet)) UiWidgets.Badge("已拥有", UiTheme.Success, UiTheme.SuccessSoft);
                else UiWidgets.Badge("未拥有", UiTheme.Warning, UiTheme.WarningSoft);
            }
            ImGui.EndTable();
        }
        UiWidgets.EndCard();
    }

    private static void DrawName(string text, Vector4 color)
    {
        ImGui.SetCursorPosY(ImGui.GetCursorPosY() + UiTheme.Px(3));
        ImGui.PushTextWrapPos(0);
        ImGui.TextColored(color, text);
        ImGui.PopTextWrapPos();
    }

    private void RefreshOwnership(ulong owner)
    {
        var now = Environment.TickCount64;
        if (character == owner && now < refreshAt) return;
        character = owner;
        refreshAt = now + 1_000;
        owned.Clear();
        if (owner == 0) return;
        foreach (var id in HuntRules.RequiredPets.Values)
            if (PetCatalog.IsUnlocked(id)) owned.Add(id);
    }
}
