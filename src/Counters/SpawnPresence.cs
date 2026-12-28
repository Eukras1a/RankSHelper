namespace RankSHelper;

// 进图和图内触发共用 9331。只有在同一服、图、线稳定停留后收到的提示才可用于播报。
internal sealed class SpawnPresence
{
    private const long EntryDelay = 5_000;
    internal const long MaxAge = 60_000;
    private Zone current;
    private long entered, signal;

    // 进图气息也要阻止自动报寄，播报资格仍由 Recent 单独判断。
    internal long LastSignal => signal;

    internal bool Visit(Zone zone, long now)
    {
        if (current == zone) return false;
        current = zone;
        entered = now;
        signal = 0;
        return true;
    }

    internal void Record(Zone zone, long now)
    {
        // 进图提示也记下原始时间，不能让它的重复日志在读图结束后变成现场触发。
        if (zone.World != 0 && zone == current && (signal == 0 || now - signal > MaxAge)) signal = now;
    }

    internal long? Recent(long now) => signal - entered >= EntryDelay && now - signal is >= 0 and <= MaxAge ? signal : null;
    internal void Clear() => signal = 0;
}
