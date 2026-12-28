using Dalamud.Game.Gui.ContextMenu;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace RankSHelper;

internal sealed class DiscardMenu : IDisposable
{
    private const int TimeoutMs = 5_000;
    private static readonly InventoryType[] Bags =
        [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];
    private static readonly Dictionary<uint, int> FixedStackSizes = HuntRules.CounterTerritories
        .Select(HuntRules.DiscardFor).OfType<DiscardRule>().Where(rule => rule.Item != 0)
        .ToDictionary(rule => rule.Item, rule => rule.StackSize);
    private readonly record struct Slot(InventoryType Bag, ushort Index);
    private readonly record struct Stack(uint Item, int Quantity, InventoryItem.ItemFlags Flags);
    // 合并指定目标格，拆分由游戏分配空格。
    private readonly record struct Transfer(Slot From, Slot? To, int Quantity);
    private sealed record Request(Zone Zone, ulong Character, Slot Source, Stack Original, int Amount)
    {
        internal Stack Group => Original with { Quantity = Amount };
        internal int StackLimit;
        internal long Deadline = Environment.TickCount64 + TimeoutMs;
        internal uint MenuOwner;
        internal bool ClosingMenu;
        internal bool ConfirmOnly;
        internal Dictionary<Slot, Stack>? Before;
        internal Transfer? InFlight;
        internal Slot? DiscardSent;
    }

    private readonly CounterMonitor monitor;
    private readonly Configuration config;
    private Dictionary<uint, string>? eligibleItems;
    private readonly Dictionary<Slot, Stack> current = [];
    private readonly Dictionary<Slot, Stack> preview = [];
    private readonly Dictionary<(uint Item, InventoryItem.ItemFlags Flags), int> byQuality = [];
    private readonly Dictionary<uint, (int Quantity, int Groups)> stock = [];
    private ulong stockCharacter;
    private Zone stockZone;
    private long nextStockRead;
    private readonly List<Request> awaitingLog = [];
    private Request? pending;
    private int menuVersion;
    private bool menuOffered;
    internal Func<bool> ExtraBusy { private get; init; } = static () => false;
    private bool ChangingInventory => pending is { InFlight: not null } or { DiscardSent: not null };
    internal bool HasSubmitted => ChangingInventory || awaitingLog.Count != 0;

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

    // 仅供舍弃页显示。操作始终重新读取格位，合并或拆分两端分帧到账时沿用上一次完整数量。
    internal unsafe IReadOnlyDictionary<uint, (int Quantity, int Groups)>? PreviewStock()
    {
        var zone = Services.CurrentZone;
        var character = Services.Player.IsLoaded ? Services.Player.ContentId : 0;
        if (character == 0 || zone.World == 0 || zone.Territory == 0 || PlayerActivity.Loading)
        {
            stockCharacter = 0;
            return null;
        }

        var now = Environment.TickCount64;
        var changing = ChangingInventory;
        if (character == stockCharacter && zone == stockZone && (changing || now < nextStockRead)) return stock;
        stockCharacter = 0;
        if (changing) return null;

        var inventory = InventoryManager.Instance();
        if (inventory == null || !ReadBags(inventory, preview)) return null;
        byQuality.Clear();
        foreach (var stack in preview.Values)
        {
            if (stack.Item == 0 || stack.Quantity <= 0 || (stack.Flags & InventoryItem.ItemFlags.Collectable) != 0) continue;
            var key = (stack.Item, stack.Flags);
            byQuality[key] = byQuality.GetValueOrDefault(key) + stack.Quantity;
        }
        stock.Clear();
        foreach (var (key, quantity) in byQuality)
        {
            var previous = stock.GetValueOrDefault(key.Item);
            var groups = quantity / FixedStackSizes.GetValueOrDefault(key.Item, 1);
            stock[key.Item] = (previous.Quantity + quantity, previous.Groups + groups);
        }
        stockCharacter = character;
        stockZone = zone;
        nextStockRead = now + 500;
        return stock;
    }

    internal void SetAutoDiscard(bool enabled)
    {
        if (config.AutoDiscard == enabled) return;
        config.AutoDiscard = enabled;
        EndRequest();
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
        // 新菜单已取代尚未关闭的物品菜单，不再处理上一次右击。
        if (pending is { MenuOwner: > 0 }) { EndRequest(); return; }
        if (menuOffered) EndRequest();
        if (pending != null || args.MenuType != ContextMenuType.Inventory ||
            args.Target is not MenuTargetInventory { TargetItem: { } item }) return;
        var zone = Services.CurrentZone;
        var bag = (InventoryType)item.ContainerType;
        if (zone.World == 0 || HuntRules.DiscardFor(zone.Territory) is not { } rule ||
            !Bags.Contains(bag) || item.InventorySlot > ushort.MaxValue || item.IsCollectable ||
            item.Quantity <= 0 || !rule.MatchesItem(item.BaseItemId)) return;
        if (rule.Item == 0 && !config.DiscardItems.Contains(item.BaseItemId)) return;
        if (ExtraBusy()) return;
        if (Services.Data.GetExcelSheet<Item>().GetRowOrDefault(item.BaseItemId) is not { } row || !Eligible(row) ||
            row.StackSize < rule.StackSize || row.StackSize > int.MaxValue || item.Quantity > row.StackSize) return;

        var source = new Slot(bag, (ushort)item.InventorySlot);
        var stack = new Stack(item.BaseItemId, item.Quantity,
            item.IsHq ? InventoryItem.ItemFlags.HighQuality : InventoryItem.ItemFlags.None);
        var request = new Request(zone, Services.Player.ContentId, source, stack, rule.StackSize)
            { StackLimit = (int)row.StackSize };
        if (stack.Quantity < rule.StackSize && !PrepareMerge(request)) return;

        var version = ++menuVersion;
        var owner = config.AutoDiscard ? RightClickOwner() : 0;
        if (owner != 0)
        {
            request.MenuOwner = owner;
            pending = request;
            return;
        }

        menuOffered = true;
        args.AddMenuItem(new()
        {
            PrefixChar = 'S',
            PrefixColor = 70, // UIColor 浅蓝色 #79C7EC，各主题一致。
            Name = $"拆分并舍弃 ×{rule.StackSize}",
            OnClicked = _ =>
            {
                if (pending != null || version != menuVersion || (rule.Item == 0 && !config.DiscardItems.Contains(stack.Item))) return;
                if (ExtraBusy()) { EndRequest(); return; }
                menuOffered = false;
                request.Deadline = Environment.TickCount64 + TimeoutMs;
                pending = request;
            },
        });
    }

    // 不足一组时先查实时背包。无法补齐则保留原生右键菜单，不移动任何物品。
    private unsafe bool PrepareMerge(Request request)
    {
        var inventory = InventoryManager.Instance();
        if (inventory == null || !ReadBags(inventory, current) ||
            current.GetValueOrDefault(request.Source) != request.Original || FindDonor(request) == null) return false;
        request.Before = new(current);
        return true;
    }

    private Slot? FindDonor(Request request)
    {
        var clicked = current[request.Source];
        var needed = request.Amount - clicked.Quantity;
        var room = request.StackLimit - clicked.Quantity;
        Slot? enough = null, partial = null, oversized = null;
        var total = 0;
        foreach (var (slot, stack) in current)
        {
            if (slot == request.Source || stack.Item != clicked.Item || stack.Flags != clicked.Flags ||
                stack.Quantity <= 0 || stack.Quantity > request.StackLimit) continue;
            var count = stack.Quantity;
            if (count == needed) return slot;
            total += count;
            if (count > room) oversized ??= slot;
            else if (count > needed)
            {
                if (enough == null || count < current[enough.Value].Quantity) enough = slot;
            }
            else if (partial == null || count > current[partial.Value].Quantity) partial = slot;
        }
        if (total < needed) return null;
        // 整叠合入会腾出空格。只有超出堆叠上限时才需要先占用空格拆出差额。
        return enough ?? partial ?? (current.ContainsValue(default) ? oversized : null);
    }

    // 手柄和其他插件也能调出物品菜单，只有背包内的鼠标右击才自动舍弃。
    private static unsafe uint RightClickOwner()
    {
        var input = UIInputData.Instance();
        if (input == null) return 0;
        ref readonly var mouse = ref input->CursorInputs;
        if (!mouse.IsGameWindowFocused ||
            ((mouse.MouseButtonPressedFlags | mouse.MouseButtonReleasedFlags) & MouseButtonFlags.RBUTTON) == 0) return 0;
        var inventory = AgentInventory.Instance();
        var context = AgentInventoryContext.Instance();
        return inventory != null && context != null && inventory->GetAddonId() == context->OwnerAddonId
            ? context->OwnerAddonId : 0;
    }

    // OnMenuOpened 早于实际显示，下一帧核对归属后按卫月自定义菜单项的方式关闭。
    private unsafe bool FinishMenu(Request request)
    {
        var inventory = AgentInventory.Instance();
        if (inventory == null || inventory->GetAddonId() != request.MenuOwner)
        {
            Stop("背包窗口已变化，已取消自动舍弃。");
            return false;
        }
        var menu = Services.GameGui.GetAddonByName<AddonContextMenu>("ContextMenu");
        if (request.ClosingMenu)
        {
            if (menu != null && menu->IsVisible) return false;
            request.MenuOwner = 0;
            return true;
        }

        var context = AgentInventoryContext.Instance();
        if (menu == null || !menu->IsVisible || menu->BlockedParentId != request.MenuOwner ||
            context == null || context->OwnerAddonId != request.MenuOwner ||
            context->TargetInventoryId != request.Source.Bag || context->TargetInventorySlotId != request.Source.Index)
        {
            Stop("物品菜单已变化，已取消自动舍弃。");
            return false;
        }
        if (!menu->IsReady) return false;
        request.ClosingMenu = true;
        menu->FireCallbackInt(-2);
        return false;
    }

    internal unsafe void Update(Zone zone)
    {
        var now = Environment.TickCount64;
        for (var i = awaitingLog.Count - 1; i >= 0; i--)
        {
            var submitted = awaitingLog[i];
            if (now >= submitted.Deadline || zone != submitted.Zone || Services.Player.ContentId != submitted.Character)
                awaitingLog.RemoveAt(i);
        }
        if (menuOffered)
        {
            var menu = Services.GameGui.GetAddonByName<AddonContextMenu>("ContextMenu");
            if (menu == null || !menu->IsVisible || ExtraBusy()) EndRequest();
        }
        if (pending is not { } request) return;
        // Extra 接管后只确认已发出的操作。即使它在回执前结束，也不再合并、拆分或舍弃。
        if (!request.ConfirmOnly && ExtraBusy())
        {
            if (!ChangingInventory) { EndRequest(); return; }
            request.ConfirmOnly = true;
        }
        if (now >= request.Deadline)
        {
            Stop(request.MenuOwner != 0 ? "等待物品菜单关闭超时，已取消自动舍弃。" : "等待背包更新超时，请检查背包，未重试。");
            return;
        }
        if (zone != request.Zone || request.Character == 0 || Services.Player.ContentId != request.Character || !PlayerActivity.CanAct)
        { Stop("角色、地图、分线或操作状态已变化，已停止，请检查背包。"); return; }

        var inventory = InventoryManager.Instance();
        if (inventory == null) { Stop("背包不可用，已停止操作。"); return; }
        foreach (ref readonly var op in inventory->PendingOperations)
        {
            if (op.IsEmpty || (op.SourceItemId == 0 && op.DestinationItemId == 0)) continue;
            if (request.InFlight == null && request.DiscardSent == null) Stop("背包操作尚未完成，请稍后再试。");
            return;
        }
        if (!ReadBags(inventory, current)) { Stop("无法确认背包内容，已停止操作。"); return; }
        if (request.DiscardSent is { } sent)
        {
            // 只等待游戏回执，计数统一由 TriggerLog 处理。
            if (!current.TryGetValue(sent, out var after) || (after != default && after != request.Group))
                Stop("舍弃后物品格发生其他变化，请检查背包。");
            else if (after == default) EndRequest();
            return;
        }

        var target = request.Source;
        Slot? topUp = null;
        if (request.InFlight is { } transfer)
        {
            if (!TryConfirmTransfer(transfer, request.Before!, out var received)) return;
            if (request.ConfirmOnly) { EndRequest(); return; }
            if (transfer.To == null)
            {
                // 从点击格拆出的是待舍弃的一组，从其他格拆出的是待合并的差额。
                if (transfer.From == request.Source) target = received;
                else topUp = received;
            }
        }
        else if (current.GetValueOrDefault(target) != request.Original)
        { Stop("选中的物品、品质或数量已变化，已取消舍弃。"); return; }
        else if (request.Before is { } initial && !current.SequenceEqual(initial))
        { Stop("合并前背包已变化，已取消舍弃。"); return; }

        if (monitor.DiscardUnavailable(zone) is { } reason) { Stop(reason); return; }
        if (request.MenuOwner != 0 && !FinishMenu(request)) return;
        request.Deadline = now + TimeoutMs;
        var quantity = current[target].Quantity;
        if (quantity < request.Amount)
        {
            if ((topUp ?? FindDonor(request)) is not { } donor)
            { Stop("无法合并出一组同品质物品，已取消舍弃。"); return; }
            var count = current[donor].Quantity;
            SendTransfer(inventory, request, count > request.StackLimit - quantity
                ? new(donor, null, request.Amount - quantity)
                : new(donor, target, count));
            return;
        }
        if (quantity > request.Amount)
        {
            SendTransfer(inventory, request, new(target, null, request.Amount));
            return;
        }
        if (current[target] != request.Group) { Stop("物品或品质已变化，已取消舍弃。"); return; }
        request.DiscardSent = target;
        request.Before = null;
        request.InFlight = null;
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

    private static unsafe bool ReadBags(InventoryManager* inventory, Dictionary<Slot, Stack> slots)
    {
        slots.Clear();
        foreach (var type in Bags)
        {
            var bag = inventory->GetInventoryContainer(type);
            if (bag == null || bag->Type != type || !bag->IsLoaded || bag->Items == null ||
                bag->Size is <= 0 or > ushort.MaxValue) return false;
            for (ushort i = 0; i < bag->Size; i++)
            {
                ref var item = ref bag->Items[i];
                if (item.IsSymbolic || (item.ItemId != 0 && (item.Container != type || item.Slot != i))) return false;
                slots[new(type, i)] = item.ItemId == 0 && item.Quantity == 0
                    ? default : new(item.ItemId, item.Quantity, item.Flags);
            }
        }
        return true;
    }

    private unsafe void SendTransfer(InventoryManager* inventory, Request request, Transfer transfer)
    {
        request.InFlight = transfer;
        request.Before = new(current);
        var from = transfer.From;
        if (transfer.To is { } to)
        {
            if (inventory->MoveItemSlot(from.Bag, from.Index, to.Bag, to.Index) != 0)
                Stop("游戏未接受合并操作，已取消舍弃。");
            return;
        }
        if (!current.ContainsValue(default)) { Stop("背包没有空位，无法拆分。"); return; }
        if (inventory->SplitItem(from.Bag, from.Index, transfer.Quantity) != 0)
            Stop("游戏未接受拆分操作，已取消舍弃。");
    }

    // 两端可能分帧到账。合并只认指定格，拆分只认原先为空的新格。
    private bool TryConfirmTransfer(Transfer transfer, Dictionary<Slot, Stack> before, out Slot target)
    {
        target = default;
        if (current.Count != before.Count) { Stop("背包格数已变化，已取消舍弃。"); return false; }
        var source = before[transfer.From];
        var remainder = transfer.To != null ? default : source with { Quantity = source.Quantity - transfer.Quantity };
        var found = false;
        foreach (var (slot, stack) in current)
        {
            if (before.TryGetValue(slot, out var old))
            {
                if (old == stack) continue;
                if (slot == transfer.From && stack == remainder) continue;
                if (!found && (transfer.To is { } to ? slot == to : old == default) &&
                    stack == (source with { Quantity = old.Quantity + transfer.Quantity }))
                {
                    found = true;
                    target = slot;
                    continue;
                }
            }
            Stop("合并或拆分时背包发生其他变化，已取消舍弃，请检查背包。");
            return false;
        }
        return found && current[transfer.From] == remainder;
    }

    private void Stop(string message)
    {
        EndRequest();
        Services.Print(message);
    }

    private void EndRequest()
    {
        stockCharacter = 0;
        menuVersion++;
        menuOffered = false;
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
