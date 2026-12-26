using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.Gui.ContextMenu;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace RankSHelper;

internal sealed class DiscardMenu : IDisposable
{
    private const int TimeoutMs = 5_000;
    private static readonly InventoryType[] Bags =
        [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];
    private readonly record struct Slot(InventoryType Bag, ushort Index);
    private readonly record struct Stack(uint Item, int Quantity, InventoryItem.ItemFlags Flags);
    private sealed record Request(Zone Zone, ulong Character, Slot Source, Stack Original, int Amount)
    {
        internal Stack Group => Original with { Quantity = Amount };
        internal long Deadline = Environment.TickCount64 + TimeoutMs;
        internal Dictionary<Slot, Stack>? BeforeSplit;
        internal Slot? DiscardSent;
    }

    private readonly CounterMonitor monitor;
    private readonly Configuration config;
    private Dictionary<uint, string>? eligibleItems;
    private readonly Dictionary<Slot, Stack> current = [];
    private readonly List<Request> awaitingLog = [];
    private Request? pending;
    private int menuVersion;

    internal DiscardMenu(CounterMonitor monitor, Configuration config)
    {
        this.monitor = monitor;
        this.config = config;
        config.DiscardItems ??= [];
        Services.ContextMenu.OnMenuOpened += OnMenuOpened;
    }

    private static bool Eligible(Item item) => item is
        { RowId: > 0, StackSize: > 1, IsIndisposable: false, IsUnique: false, AlwaysCollectable: false };

    internal IReadOnlyDictionary<uint, string> EligibleItems => eligibleItems ??= Services.Data.GetExcelSheet<Item>()
        .Where(Eligible).Select(item => (item.RowId, Name: item.Name.ExtractText()))
        .Where(item => !string.IsNullOrWhiteSpace(item.Name))
        .ToDictionary(item => item.RowId, item => item.Name);

    internal void SetEnabled(bool enabled)
    {
        if (config.EnableDiscard == enabled) return;
        config.EnableDiscard = enabled;
        if (!enabled) Cancel();
        config.Save();
    }

    internal void SelectItem(uint id, bool selected)
    {
        if (selected)
        {
            if (!EligibleItems.ContainsKey(id) || !config.DiscardItems.Add(id)) return;
        }
        else
        {
            if (!config.DiscardItems.Remove(id)) return;
            menuVersion++;
            if (pending is { } request && request.Original.Item == id &&
                HuntRules.DiscardFor(request.Zone.Territory) is { Item: 0 }) Cancel();
        }
        config.Save();
    }

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (!config.EnableDiscard || pending != null || args.MenuType != ContextMenuType.Inventory ||
            args.Target is not MenuTargetInventory { TargetItem: { } item }) return;
        var zone = Services.CurrentZone;
        var bag = (InventoryType)item.ContainerType;
        if (zone.World == 0 || HuntRules.DiscardFor(zone.Territory) is not { } rule ||
            !Bags.Contains(bag) || item.InventorySlot > ushort.MaxValue || item.IsCollectable ||
            !rule.Matches(item.BaseItemId, item.Quantity)) return;
        if (rule.Item == 0 && !config.DiscardItems.Contains(item.BaseItemId)) return;
        if (Services.Data.GetExcelSheet<Item>().GetRowOrDefault(item.BaseItemId) is not { } row || !Eligible(row)) return;

        var version = ++menuVersion;
        var character = Services.Player.ContentId;
        var source = new Slot(bag, (ushort)item.InventorySlot);
        var stack = new Stack(item.BaseItemId, item.Quantity,
            item.IsHq ? InventoryItem.ItemFlags.HighQuality : InventoryItem.ItemFlags.None);
        args.AddMenuItem(new()
        {
            PrefixChar = 'S',
            PrefixColor = 70, // UIColor 浅蓝色 #79C7EC，各主题一致。
            Name = $"拆分并舍弃 ×{rule.StackSize}",
            OnClicked = _ =>
            {
                if (version != menuVersion || !config.EnableDiscard ||
                    (rule.Item == 0 && !config.DiscardItems.Contains(stack.Item))) return;
                pending ??= new(zone, character, source, stack, rule.StackSize);
            },
        });
    }

    private static bool CanAct => Services.Objects.LocalPlayer is { IsTargetable: true } &&
        !Services.Condition[ConditionFlag.BetweenAreas] && !Services.Condition[ConditionFlag.BetweenAreas51] &&
        !Services.Condition[ConditionFlag.TradeOpen] && !Services.Condition[ConditionFlag.LoggingOut] &&
        !Services.Condition[ConditionFlag.Casting] && !Services.Condition[ConditionFlag.InCombat] &&
        !Services.Condition[ConditionFlag.Unconscious] && !Services.Condition[ConditionFlag.OccupiedInQuestEvent] &&
        !Services.Condition[ConditionFlag.OccupiedInCutSceneEvent];

    internal unsafe void Update(Zone zone)
    {
        var now = Environment.TickCount64;
        for (var i = awaitingLog.Count - 1; i >= 0; i--)
        {
            var submitted = awaitingLog[i];
            if (now >= submitted.Deadline || zone != submitted.Zone || Services.Player.ContentId != submitted.Character)
                awaitingLog.RemoveAt(i);
        }
        if (pending is not { } request) return;
        if (now >= request.Deadline) { Stop("等待背包更新超时，请检查背包，未重试。"); return; }
        if (zone != request.Zone || request.Character == 0 || Services.Player.ContentId != request.Character || !CanAct)
        { Stop("角色、地图、分线或操作状态已变化，已停止，请检查背包。"); return; }

        var inventory = InventoryManager.Instance();
        if (inventory == null) { Stop("背包不可用，已停止操作。"); return; }
        foreach (ref readonly var op in inventory->PendingOperations)
        {
            if (op.IsEmpty || (op.SourceItemId == 0 && op.DestinationItemId == 0)) continue;
            if (request.BeforeSplit == null && request.DiscardSent == null) Stop("背包操作尚未完成，请稍后再试。");
            return;
        }
        if (!ReadBags(inventory)) { Stop("无法确认背包内容，已停止操作。"); return; }
        if (request.DiscardSent is { } sent)
        {
            // 只等待游戏回执，计数统一由 TriggerLog 处理。
            if (!current.TryGetValue(sent, out var after) || (after != default && after != request.Group))
                Stop("舍弃后物品格发生其他变化，请检查背包。");
            else if (after == default) EndRequest();
            return;
        }

        var target = request.Source;
        if (request.BeforeSplit is { } before)
        {
            if (!TryFindSplit(request, before, out target)) return;
        }
        else if (current.GetValueOrDefault(target) != request.Original)
        { Stop("选中的物品、品质或数量已变化，已取消舍弃。"); return; }

        if (monitor.DiscardUnavailable(zone) is { } reason) { Stop(reason); return; }
        request.Deadline = now + TimeoutMs;
        if (request.BeforeSplit == null && request.Original.Quantity > request.Amount)
        {
            if (!current.ContainsValue(default)) { Stop("背包没有空位，无法拆分。"); return; }
            request.BeforeSplit = new(current);
            if (inventory->SplitItem(target.Bag, target.Index, request.Amount) != 0)
                Stop("游戏未接受拆分操作，已取消舍弃。");
            return;
        }
        request.DiscardSent = target;
        request.BeforeSplit = null;
        if (inventory->DiscardItem(target.Bag, target.Index) != 0)
            Stop("游戏未接受舍弃操作，请检查背包。");
        else awaitingLog.Add(request);
    }

    // 格位清空和 720 日志可能跨帧到达。只有本体提交的一组可使用计时未知时的简讯。
    internal bool TakeReceipt(Zone zone, uint item, int quantity)
    {
        for (var i = 0; i < awaitingLog.Count; i++)
        {
            var request = awaitingLog[i];
            if (request.Zone != zone || request.Character != Services.Player.ContentId ||
                request.Original.Item != item || request.Amount != quantity ||
                Environment.TickCount64 >= request.Deadline) continue;
            awaitingLog.RemoveAt(i);
            return true;
        }
        return false;
    }

    private unsafe bool ReadBags(InventoryManager* inventory)
    {
        current.Clear();
        foreach (var type in Bags)
        {
            var bag = inventory->GetInventoryContainer(type);
            if (bag == null || bag->Type != type || !bag->IsLoaded || bag->Items == null ||
                bag->Size is <= 0 or > ushort.MaxValue) return false;
            for (ushort i = 0; i < bag->Size; i++)
            {
                ref var item = ref bag->Items[i];
                if (item.IsSymbolic || (item.ItemId != 0 && (item.Container != type || item.Slot != i))) return false;
                current[new(type, i)] = item.ItemId == 0 && item.Quantity == 0
                    ? default : new(item.ItemId, item.Quantity, item.Flags);
            }
        }
        return true;
    }

    // 原格扣减和新格到账可能分帧到达。绝不能改用背包里已有的同名整组。
    private bool TryFindSplit(Request request, Dictionary<Slot, Stack> before, out Slot target)
    {
        target = default;
        var remainder = request.Original with { Quantity = request.Original.Quantity - request.Amount };
        var found = false;
        foreach (var (slot, stack) in current)
        {
            if (before.TryGetValue(slot, out var old))
            {
                if (old == stack) continue;
                if (slot == request.Source && stack == remainder) continue;
                if (!found && old == default && stack == request.Group)
                {
                    found = true;
                    target = slot;
                    continue;
                }
            }
            Stop("拆分时背包发生其他变化，已取消舍弃，请检查背包。");
            return false;
        }
        return found && current.Count == before.Count && current.GetValueOrDefault(request.Source) == remainder;
    }

    private void Stop(string message)
    {
        EndRequest();
        Services.Print(message);
    }

    private void EndRequest()
    {
        menuVersion++;
        pending = null;
    }

    internal void Cancel()
    {
        EndRequest();
        awaitingLog.Clear();
    }

    public void Dispose()
    {
        Services.ContextMenu.OnMenuOpened -= OnMenuOpened;
        Cancel();
    }
}
