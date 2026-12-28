using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;

namespace RankSHelper;

internal sealed class TriggerLog : IDisposable
{
    private readonly KillCounter counter;
    private readonly CounterSync sync;
    private readonly DiscardMenu discardMenu;
    private readonly Action onPresence;
    private (Zone Zone, uint Item, uint Message, long Tick) lastGather;

    internal TriggerLog(KillCounter counter, CounterSync sync, DiscardMenu discardMenu, Action onPresence)
    {
        this.counter = counter;
        this.sync = sync;
        this.discardMenu = discardMenu;
        this.onPresence = onPresence;
        Services.Chat.LogMessage += OnLog;
    }

    private void OnLog(ILogMessage message)
    {
        var id = message.LogMessageId;
        // 进图和图内触发都会收到这条气息提示，读图时角色和分线信息可能尚未就绪。
        if (id == 9331)
        {
            onPresence();
            return;
        }
        if (id is not (720 or 1049 or 1050 or 1053 or 1054 or 3512 or 3559 or >= 1156 and <= 1159) ||
            !message.TryGetIntParameter(0, out var raw) || raw <= 0) return;
        var zone = Services.CurrentZone;
        if (zone.World == 0) return;
        if (id is >= 1156 and <= 1159)
        {
            if (!HuntRules.IsCraftTerritory(zone.Territory) || CounterMonitor.Loading || Services.Player.ClassJob.RowId != 15) return;
            if (sync.Field.AcceptCraft(zone, id, (uint)raw, message.TryGetIntParameter(1, out var count) ? count : 0,
                IsSelf(message), Services.Condition[ConditionFlag.Crafting] ||
                Services.Condition[ConditionFlag.ExecutingCraftingAction], Environment.TickCount64))
                sync.RecordCraft(zone, (uint)raw);
            return;
        }
        var item = (uint)(raw >= 1_000_000 && raw < 2_000_000 ? raw - 1_000_000 : raw);
        if (id == 720)
        {
            if (HuntRules.DiscardFor(zone.Territory) is { } rule &&
                message.TryGetIntParameter(1, out var quantity) && rule.Matches(item, quantity) && IsSelf(message) != false)
                sync.RecordDiscard(zone, item, quantity, discardMenu.TakeReceipt(zone, item, quantity));
            return;
        }
        if (HuntRules.GathersRequired(zone.Territory) == 0 || !HuntRules.Targets(zone.Territory).Contains(item)) return;
        var fishing = id is 3512 or 3559;
        if (fishing != (zone.Territory is 140 or 154)) return;
        if (!(IsSelf(message) ?? (Services.Condition[ConditionFlag.Gathering] || Services.Condition[ConditionFlag.Fishing]))) return;

        // Some acquisition messages have both a full and an abbreviated display form.
        var tick = Environment.TickCount64;
        if (!fishing && lastGather.Zone == zone && lastGather.Item == item && tick - lastGather.Tick < 250 &&
            (lastGather.Message is 1049 or 1050) != (id is 1049 or 1050))
        { lastGather = default; return; }
        lastGather = (zone, item, id, tick);
        counter.Record(zone, item);
    }

    private static bool? IsSelf(ILogMessage message)
    {
        var actor = message.SourceEntity;
        if (actor is not { IsPlayer: true } || actor.Name.IsEmpty) return null;
        return actor.Name.ToString() == Services.Player.CharacterName &&
            (actor.HomeWorldId == 0 || actor.HomeWorldId == Services.Player.HomeWorld.RowId);
    }

    public void Dispose() => Services.Chat.LogMessage -= OnLog;
}
