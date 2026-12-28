using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace RankSHelper;

internal sealed class PetSwitcher(Configuration config, Func<bool> extraBusy)
{
    private const int EntryDelayMs = 750;
    private const int CheckIntervalMs = 500;
    private const int MaxChecks = 20;
    private const int MaxAttempts = 3;
    private (ulong Character, uint Territory, uint Pet) visit;
    private long nextCheck, summonUntil;
    private uint? initialPet;
    private int checks, attempts;
    private bool finished;

    internal bool Busy => Environment.TickCount64 < summonUntil;

    internal void Reset()
    {
        visit = default;
        summonUntil = 0;
    }

    internal unsafe void Update(Zone zone)
    {
        if (!config.AutoPet) { visit = default; return; }
        var now = Environment.TickCount64;
        if (zone.World == 0 || zone.Territory == 0 || PlayerActivity.Loading || Services.Player.ContentId == 0)
        {
            nextCheck = now + EntryDelayMs;
            return;
        }

        if (!HuntRules.RequiredPets.TryGetValue(zone.Territory, out var pet)) { visit = default; return; }
        var key = (Services.Player.ContentId, zone.Territory, pet);
        if (visit != key)
        {
            visit = key;
            finished = false;
            initialPet = null;
            checks = attempts = 0;
            nextCheck = now + EntryDelayMs;
        }
        if (finished)
        {
            if (now < summonUntil && Services.Objects.LocalPlayer?.CurrentMinion?.RowId == pet) summonUntil = 0;
            return;
        }
        // 进图等待和重试期间也让出本次换宠，避免任务结束后覆盖 Extra 恢复的宠物。
        if (extraBusy()) { finished = true; return; }
        if (now < nextCheck) return;
        nextCheck = now + CheckIntervalMs;
        if (Services.Objects.LocalPlayer is not { IsTargetable: true, IsDead: false } player) return;

        var current = player.CurrentMinion?.RowId ?? 0;
        var mounted = Mounted();
        if (mounted && current == 0) return;
        initialPet ??= current;
        if (current == pet || current != initialPet)
        {
            finished = true;
            return;
        }

        if (mounted || player.IsCasting || !PlayerActivity.CanAct || Occupied()) return;
        if (++checks > MaxChecks) { finished = true; return; }
        if (!PetCatalog.IsUnlocked(pet)) return;
        var actions = ActionManager.Instance();
        if (actions == null || actions->AnimationLock > 0 || actions->ActionQueued ||
            actions->GetActionStatus(ActionType.Companion, pet) != 0) return;
        attempts++;
        // 同一宠物的再次召唤会将其收回。与 Extra 的换宠间隔一致，给游戏留出回读时间。
        if (actions->UseAction(ActionType.Companion, pet))
        {
            summonUntil = now + 2_000;
            finished = true;
        }
        else finished = attempts >= MaxAttempts;
    }

    private static bool Mounted()
    {
        var flags = Services.Condition;
        return flags[ConditionFlag.Mounted] || flags[ConditionFlag.InFlight] || flags[ConditionFlag.RidingPillion] ||
            flags[ConditionFlag.Mounting] || flags[ConditionFlag.Mounting71] || flags[ConditionFlag.MountOrOrnamentTransition];
    }

    private static bool Occupied()
    {
        var flags = Services.Condition;
        return flags[ConditionFlag.Occupied] || flags[ConditionFlag.OccupiedInEvent] || flags[ConditionFlag.WatchingCutscene] ||
            flags[ConditionFlag.Crafting] || flags[ConditionFlag.Gathering] || flags[ConditionFlag.Fishing];
    }
}
