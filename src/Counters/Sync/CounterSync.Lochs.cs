namespace RankSHelper;

// 与待发送的 DiscardObservation 分开保存。服务器确认后，本机仍需按结算时间划分本轮明细。
public sealed record LochsDiscard(string Player, Zone Zone, long At, uint Item);

internal sealed partial class CounterSync
{
    private (Zone Zone, string Player, long From, long Through, long Limit)? discardItemsKey;
    private KeyValuePair<uint, long>[] discardItems = [];

    private void QueueDiscard(DiscardObservation ev, uint item)
    {
        config.PendingDiscards.Add(ev);
        // 只在收到游戏的成功日志时记录一次。整组舍弃、断线重发和回执均不额外增加次数。
        if (HuntRules.DiscardFor(ev.Zone.Territory) is { Item: 0 } && item != 0)
        {
            config.LochsDiscards.Add(new(ev.Player, ev.Zone, ev.At, item));
            InvalidateDiscardItems();
        }
        OutboxChanged();
    }

    private void InvalidateDiscardItems()
    {
        discardItemsKey = null;
        config.MarkDirty();
    }

    internal KeyValuePair<uint, long>[] LocalDiscardItems(Zone zone, CounterRound? shared)
    {
        if (character.Length == 0 || config.LochsDiscards.Count == 0 ||
            HuntRules.DiscardFor(zone.Territory) is not { Item: 0 }) return [];

        long from, through, limit;
        if (shared != null)
        {
            if (shared.Zone != zone) return [];
            from = Math.Max(shared.Started, shared.Window?.Open ?? 0);
            through = shared.Ended ?? shared.Updated;
            var total = shared.Counts.GetValueOrDefault(0u);
            limit = Math.Min(total, shared.PersonalCount(character, 0) ?? total);
        }
        else
        {
            if (DisplayedLocal(zone) is not { Window: { } window } own) return [];
            from = window.Open;
            through = own.LastUpdate;
            limit = own.Counts.GetValueOrDefault(0u);
        }
        if (limit <= 0 || from <= 0 || through < from) return [];

        // 同一份明细同时用于逐帧悬浮窗和结算。按首次出现顺序分组，不把其他人的次数分摊到物品上。
        var key = (zone, character, from, through, limit);
        if (discardItemsKey == key) return discardItems;
        var items = new Dictionary<uint, long>();
        long matched = 0;
        foreach (var e in config.LochsDiscards)
        {
            if (e.Zone != zone || e.Player != character || e.At < from || e.At > through || e.Item == 0) continue;
            items[e.Item] = items.GetValueOrDefault(e.Item) + 1;
            matched++;
        }
        discardItemsKey = key;
        // 时钟偏差或补报可能使归属暂时不确定，此时只展示已知合计。
        return discardItems = matched > limit ? [] : items.ToArray();
    }
}
