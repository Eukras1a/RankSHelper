namespace RankSHelper;

internal sealed partial class CounterSync
{
    private bool supportsKillWindows, supportsGatherWindows;
    private DateTime nextCountCheck;
    private readonly Dictionary<Zone, TriggerWindow> countWindows = [], sentCountWindows = [];
    private readonly Dictionary<Zone, CounterRound> checkingCounts = [];

    // 其他地图只读本服共用的计时列表，缺线不逐个补查。当前地图仍由 CounterMonitor 补查。
    private void RefreshCountWindows(DateTime now)
    {
        if (now < nextCountCheck) return;
        nextCountCheck = now.AddSeconds(1);
        if (Active.Count == 0 && checkingCounts.Count == 0 && local.Sessions.Count == 0 &&
            pending.Count == 0 && offlineFailures.Count == 0) return;
        foreach (var zone in Active.Keys.Concat(checkingCounts.Keys).Concat(local.Sessions.Keys)
            .Concat(pending.Keys).Concat(offlineFailures.Keys)
            .Where(z => z.World == world && HuntRules.UsesCountWindow(z.Territory)).Distinct().ToArray())
            CheckCountTiming(zone, query.Timing(zone, allowSingle: false));
    }

    private void SetActive(CounterRound row)
    {
        var zone = row.Zone;
        if (!HuntRules.UsesCountWindow(zone.Territory))
        {
            Active[zone] = row;
            sortedActive = null;
            return;
        }
        // 首份快照在熊站计时返回前不进入界面和 IPC。回包期间只保留最新一份。
        checkingCounts[zone] = row;
        CheckCountTiming(zone, query.Timing(zone, allowSingle: false));
    }

    private long CountStart(Zone zone)
    {
        var boundary = boundaries.GetValueOrDefault(zone);
        var open = countWindows.GetValueOrDefault(zone)?.Open ?? boundary?.DeathWindow?.Open ?? 0;
        return boundary?.Outcome == "window_changed" ? Math.Max(open, boundary.Ended + 1) : open;
    }

    private void CheckCountTiming(Zone zone, HuntTiming timing)
    {
        var supported = HuntRules.IsCraftTerritory(zone.Territory) ? SupportsCraftCounts :
            HuntRules.IsKillTerritory(zone.Territory) ? supportsKillWindows : supportsGatherWindows;
        var row = checkingCounts.GetValueOrDefault(zone) ?? Active.GetValueOrDefault(zone);
        var previous = countWindows.GetValueOrDefault(zone);
        var window = KnownWindow(zone, timing.Window);
        // 播报台只提供死亡观测。普通周期预测不能挡住随后确认的维护计时。
        if (window != null && window != boundaries.GetValueOrDefault(zone)?.DeathWindow) countWindows[zone] = window;
        var open = CountStart(zone);
        var retainedFrom = supported && row?.Window?.Open == open ? row.KillFloor ?? 0 : 0;
        if (retainedFrom == 0 && previous != null && previous.Open < open &&
            (timing.DeathAt > 0 ? timing.DeathAt < previous.Open : open < previous.Force))
            retainedFrom = previous.Open;
        if (open > 0) TrimCounts(zone, open, retainedFrom);

        if (Ready && supported && zone.World == world && window?.Open == open && timing.Window == window &&
            timing.DeathAt > 0 && timing.DeathAt < open && timing.DeathAt <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 1000 &&
            sentCountWindows.GetValueOrDefault(zone) != window)
        {
            socket!.Send(new { type = "Window", zone, window, deathAt = timing.DeathAt });
            sentCountWindows[zone] = window;
        }

        if (row == null || !timing.Ready) return;
        // 新服务会校正同周期的计时偏差并按来源过滤。未校正的旧轮次不能覆盖本机新进度。
        var corrected = supported && row.Window?.Open == open && row.KillFloor is > 0 and var floor &&
            floor <= row.Started && floor > timing.DeathAt;
        if (!corrected && (row.Started < open || row.Window?.Open < open || row.CycleStarted > 0 && row.CycleStarted < open))
        {
            checkingCounts.Remove(zone);
            if (Active.Remove(zone)) sortedActive = null;
            return;
        }
        if (!checkingCounts.Remove(zone)) return;
        Active[zone] = row;
        sortedActive = null;
        CounterUpdated?.Invoke(zone);
    }

    private void TrimCounts(Zone zone, long open, long retainedFrom = 0)
    {
        if (offlineFailures.TryGetValue(zone, out var failures))
        {
            while (failures.TryPeek(out var item) && (item.Submitted?.Started ?? item.At) < open) failures.Dequeue();
            if (failures.Count == 0) offlineFailures.Remove(zone);
        }
        if (pending.TryGetValue(zone, out var finish) && (finish.Submitted?.Started ?? finish.At) < open)
        {
            pending.Remove(zone);
            sentFinishes.Remove(zone);
        }
        if (!local.Sessions.TryGetValue(zone, out var run)) return;
        var current = run.CountsSince(open, retainedFrom);
        if (current == run) return;
        queuedCounts.Remove(zone);
        if (current == null) local.Sessions.Remove(zone);
        else
        {
            local.Sessions[zone] = current;
            QueueCount(zone, current);
        }
    }
}
