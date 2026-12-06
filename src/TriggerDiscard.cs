using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Inventory;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace RankSSpawnHelperLocal;

internal sealed class TriggerDiscard : IDisposable
{
    private static readonly InventoryType[] Bags =
        [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];
    private sealed record Slot(InventoryType Bag, ushort Index, uint ItemId, int Quantity);
    private sealed record Pending(Slot Slot, bool WasDiscard, DateTime Sent);

    private readonly Configuration config;
    private readonly Dictionary<uint, string> eligible;
    private string search = "";
    private string status = "";
    private Zone zone;
    private DiscardMode mode;
    private DiscardRule rule;
    private uint clickedItem;
    private bool? clickedHq;
    private InventoryType[] bags = Bags;
    private int requested;
    private int completed;
    private bool running;
    private Pending? pending;

    internal TriggerDiscard(Configuration config)
    {
        this.config = config;
        eligible = Services.Data.GetExcelSheet<Item>().Where(i =>
                (i.FilterGroup == 4 && i.LevelItem.RowId == 1 && !i.IsUnique) ||
                (i.FilterGroup == 12 && i.RowId is not (36256 or 27850 or 7767)) || i.FilterGroup == 17)
            .Where(i => !string.IsNullOrWhiteSpace(i.Name.ExtractText()))
            .ToDictionary(i => i.RowId, i => i.Name.ExtractText());
        Services.ContextMenu.OnMenuOpened += OnMenuOpened;
    }

    internal void Draw()
    {
        var enabled = config.EnableDiscard;
        if (ImGui.Checkbox("启用触发物品舍弃", ref enabled))
        {
            config.EnableDiscard = enabled;
            if (!enabled && running) Stop("已停止");
            config.Save();
        }
        var current = HuntRules.DiscardFor(Services.Client.TerritoryType);
        if (current is { Item: > 0 } fixedRule)
            ImGui.TextUnformatted($"本图每次舍弃 {HuntCatalog.ItemName(fixedRule.Item)} × {fixedRule.StackSize}");
        else if (current is { Item: 0 })
            ImGui.TextUnformatted("本图从下方选定物品中逐个舍弃。");
        else
            ImGui.TextWrapped("支持基拉巴尼亚湖区、雷克兰德、厄尔庇斯和亚克特尔树海。");

        var repeats = config.Repeats;
        if (ImGui.InputInt("重复次数", ref repeats)) { config.Repeats = Math.Clamp(repeats, 1, 50); config.Save(); }
        if (current is { Item: 0 })
        {
            var amount = config.LochsItemsPerRound;
            if (ImGui.InputInt("湖区每轮件数", ref amount)) { config.LochsItemsPerRound = Math.Clamp(amount, 1, 50); config.Save(); }
        }
        ImGui.BeginDisabled(!enabled || current == null || running);
        if (ImGui.Button("拆分并舍弃")) Start(DiscardMode.SplitAndDiscard, config.Repeats);
        ImGui.EndDisabled();
        if (running)
        {
            ImGui.SameLine();
            if (ImGui.Button("停止")) Stop("已停止");
        }
        if (status.Length != 0) ImGui.TextWrapped(status);

        ImGui.Separator();
        ImGui.TextUnformatted("基拉巴尼亚湖区的舍弃列表");
        ImGui.InputTextWithHint("##itemSearch", "搜索可添加的物品", ref search, 100);
        var list = search.Length == 0
            ? config.DiscardItems.Where(eligible.ContainsKey).Select(id => KeyValuePair.Create(id, eligible[id])).ToArray()
            : eligible.Where(i => i.Value.Contains(search, StringComparison.OrdinalIgnoreCase)).Take(100).ToArray();
        foreach (var (id, name) in list)
        {
            var selected = config.DiscardItems.Contains(id);
            if (ImGui.Checkbox($"{name}##item{id}", ref selected)) SelectItem(id, selected);
        }
        if (list.Length == 0) ImGui.TextUnformatted(search.Length == 0 ? "尚未选择物品" : "没有匹配的物品");
    }

    private void SelectItem(uint id, bool add)
    {
        if (add) config.DiscardItems.Add(id);
        else config.DiscardItems.Remove(id);
        config.Save();
    }

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (args.MenuType != ContextMenuType.Inventory || args.Target is not MenuTargetInventory { TargetItem: { } item }) return;
        var bag = (InventoryType)item.ContainerType;
        if (!Bags.Contains(bag) && item.ContainerType is not (GameInventoryType.SaddleBag1 or GameInventoryType.SaddleBag2)) return;
        var id = item.BaseItemId;
        if (eligible.ContainsKey(id))
        {
            var selected = config.DiscardItems.Contains(id);
            args.AddMenuItem(new() { Name = selected ? "从湖区舍弃列表移除" : "加入湖区舍弃列表", OnClicked = _ => SelectItem(id, !selected) });
        }
        if (!config.EnableDiscard || HuntRules.DiscardFor(Services.Client.TerritoryType) is not { } current ||
            !Allowed(current, id)) return;
        var hq = item.IsHq;
        args.AddMenuItem(new()
        {
            Name = "拆分并舍弃触发物品",
            OnClicked = _ => Start(DiscardMode.SplitAndDiscard, current.Item == 0 ? config.Repeats : 1, id, bag, hq),
        });
    }

    private bool Allowed(DiscardRule current, uint item) => current.Item == 0
        ? config.DiscardItems.Contains(item) && eligible.ContainsKey(item) : current.Item == item;

    internal void Command(DiscardMode action, string args)
    {
        var count = config.Repeats;
        if (args.Length > 0 && (!int.TryParse(args.Trim(), out count) || count is < 1 or > 50))
        {
            Services.Print("次数须为 1 到 50 的整数。");
            return;
        }
        Start(action, count);
    }

    private void Start(DiscardMode action, int count, uint item = 0, InventoryType? bag = null, bool? hq = null)
    {
        if (running) { Services.Print("物品操作正在进行中。"); return; }
        if (!config.EnableDiscard) { Services.Print("请先启用触发物品舍弃。"); return; }
        var currentZone = Services.CurrentZone;
        if (currentZone.World == 0 || HuntRules.DiscardFor(currentZone.Territory) is not { } current)
        { Services.Print("当前地图不支持舍弃触发物品。"); return; }
        if (item != 0 && !Allowed(current, item)) return;
        zone = currentZone;
        mode = action;
        rule = current;
        clickedItem = item;
        clickedHq = hq;
        bags = bag.HasValue ? [bag.Value] : Bags;
        requested = Math.Clamp(count, 1, 50);
        if (rule.Item == 0 && action == DiscardMode.SplitAndDiscard)
            requested *= Math.Clamp(config.LochsItemsPerRound, 1, 50);
        completed = 0;
        pending = null;
        running = true;
        status = $"已处理 0 / {requested}";
    }

    internal unsafe void Update()
    {
        if (!running) return;
        if (!config.EnableDiscard || !Services.Client.IsLoggedIn || zone != Services.CurrentZone ||
            Services.Condition[ConditionFlag.BetweenAreas] || Services.Condition[ConditionFlag.BetweenAreas51])
        { Stop("角色或地图已切换"); return; }
        var inventory = InventoryManager.Instance();
        if (inventory == null) { Stop("背包不可用"); return; }
        if (pending is { } previous)
        {
            var bag = inventory->GetInventoryContainer(previous.Slot.Bag);
            if (bag == null || !bag->IsLoaded || bag->Items == null || previous.Slot.Index >= bag->Size) { Stop("背包已关闭"); return; }
            var slot = bag->Items[previous.Slot.Index];
            if (slot.ItemId == previous.Slot.ItemId && slot.Quantity == previous.Slot.Quantity)
            {
                if (DateTime.UtcNow - previous.Sent > TimeSpan.FromSeconds(5)) Stop("等待背包更新超时");
                return;
            }
            pending = null;
            if (previous.WasDiscard || mode == DiscardMode.Split) completed++;
            status = $"已处理 {completed} / {requested}";
            if (completed == requested) { Stop("操作完成"); return; }
        }

        Slot? whole = null, split = null;
        foreach (var type in bags)
        {
            var bag = inventory->GetInventoryContainer(type);
            if (bag == null || !bag->IsLoaded || bag->Items == null) continue;
            for (ushort i = 0; i < bag->Size; i++)
            {
                ref var slot = ref bag->Items[i];
                if (slot.ItemId == 0 || !Allowed(rule, slot.ItemId) || (clickedItem != 0 && clickedItem != slot.ItemId)) continue;
                var hq = (slot.Flags & InventoryItem.ItemFlags.HighQuality) != 0;
                if (clickedHq.HasValue && clickedHq.Value != hq) continue;
                var action = HuntRules.ForStack(mode, slot.Quantity, rule.StackSize);
                if (action == StackAction.Discard) whole ??= new(type, i, slot.ItemId, slot.Quantity);
                if (action == StackAction.Split) split ??= new(type, i, slot.ItemId, slot.Quantity);
            }
        }
        bool discard = whole != null;
        var target = whole ?? split;
        if (target == null) { Stop("没有符合物品和堆叠数量的库存"); return; }
        var error = discard ? inventory->DiscardItem(target.Bag, target.Index)
                            : inventory->SplitItem(target.Bag, target.Index, rule.StackSize);
        if (error != 0) { Stop(discard ? "游戏未接受舍弃操作" : "拆分失败，请检查背包空位"); return; }
        pending = new(target, discard, DateTime.UtcNow);
    }

    private void Stop(string reason)
    {
        running = false;
        pending = null;
        status = $"{reason}，已处理 {completed} / {requested}。";
        Services.Print(status);
    }

    internal void Cancel()
    {
        if (running) Stop("已停止");
    }

    public void Dispose()
    {
        running = false;
        Services.ContextMenu.OnMenuOpened -= OnMenuOpened;
    }
}
