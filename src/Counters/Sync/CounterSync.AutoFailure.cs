namespace RankSHelper;

internal sealed partial class CounterSync
{
    internal const int AutoFailureDelaySeconds = 5;
    private (Zone Zone, long Attempt, long Open, long Due)? autoFailure;
    private readonly Dictionary<Zone, long> reportedAttempts = [];

    // 只有已发出、还在等回执的请求需要 Extra 等待。观察期间 Extra 可以随时接管。
    internal bool AutoFailurePending => Ready && pending.TryGetValue(Field.Zone, out var finish) &&
        finish.Automatic && sentFinishes.Contains(Field.Zone);

    internal void CancelAutoFailure() => autoFailure = null;

    // 每次现场扫描后重新核对，期间不预占计数，也不把自动报告放进离线队列。
    internal void UpdateAutoFailure(Zone zone, HuntTiming timing, long now, long signal, Func<bool> extraBusy)
    {
        var minions = HuntRules.MinionsRequired(zone.Territory);
        if (minions > 0 && Field.Nearby < minions) reportedAttempts.Remove(zone);
        if (!config.AutoReportFailure || !CanSync(zone) || !HuntRules.CanReportFailure(zone.Territory) ||
            Field.Zone != zone || sentLocation != zone || CounterMonitor.Location(Services.CurrentZone) != zone ||
            contentId == 0 || contentId != Services.Player.ContentId || offlineFailures.ContainsKey(zone) ||
            !timing.Ready || timing.SeenAt > 0 || KnownWindow(zone, timing.Window) is not { } window ||
            now < window.Open || signal >= window.Open || Field.LastSeenAt >= window.Open || SeenSince(zone, window.Open))
        {
            CancelAutoFailure();
            return;
        }

        long attempt;
        if (minions > 0)
        {
            // 狭缝没有个人计数。同一批人持续在场时，其他人先报也不能在冷却后补报。
            attempt = window.Open;
            if (Field.Nearby >= minions && RecentMinionFailure(zone, now)) reportedAttempts[zone] = attempt;
            if (Services.Objects.LocalPlayer?.CurrentMinion?.RowId != HuntRules.WeeEa)
            {
                CancelAutoFailure();
                return;
            }
        }
        else
        {
            // Contributors 可能包含前几轮。只认服务端确认的本轮本人贡献。
            if (Active.GetValueOrDefault(zone) is not { Ended: null, OwnCounts: { } own } row ||
                !own.Values.Any(n => n > 0) || row.Window != null && row.Window.Open != window.Open)
            {
                CancelAutoFailure();
                return;
            }
            attempt = row.Id;
        }

        if (reportedAttempts.GetValueOrDefault(zone) == attempt || FailureUnavailable(zone) != null || extraBusy())
        {
            CancelAutoFailure();
            return;
        }
        if (autoFailure is not { } wait || wait.Zone != zone || wait.Attempt != attempt || wait.Open != window.Open)
        {
            autoFailure = (zone, attempt, window.Open, now + AutoFailureDelaySeconds * 1000);
            return;
        }
        if (now < wait.Due) return;
        CancelAutoFailure();
        // 计数查询可能为补齐死亡时间而使用单独查询，仍需尊重列表中只有目击的记录。
        if (minions == 0 && query.Timing(zone, forCounter: false).SeenAt > 0) return;
        SubmitFailure(zone, timing);
    }
}
