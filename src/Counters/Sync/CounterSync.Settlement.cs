namespace RankSHelper;

internal sealed partial class CounterSync
{
    private void ResumeOfflineFailures(Zone zone)
    {
        if (pending.ContainsKey(zone)) return;
        var queue = offlineFailures[zone];
        var finish = queue.Dequeue();
        pending[zone] = finish with { Epoch = Epoch(zone) };
        if (queue.Count == 0) offlineFailures.Remove(zone);
    }

    internal string? FailureUnavailable(Zone zone)
    {
        if (zone.World == 0) return "请先登录角色。";
        if (!HuntRules.CanReportFailure(zone.Territory)) return "当前地图不支持报告「寄了」。";
        if (IsFinishing(zone)) return "本轮正在等待结算。";
        var discards = HuntRules.DiscardsRequired(zone.Territory);
        var minions = HuntRules.MinionsRequired(zone.Territory);
        if (minions > 0)
        {
            if (zone != Field.Zone || CounterMonitor.Location(Services.CurrentZone) != zone)
                return "请等待当前分线的现场计数。";
            if (Field.Nearby < minions) return $"周围 {FieldCounters.Radius} 米内需至少 {minions} 人携带小异亚。";
            if (!Ready || zone.World != world) return "请等待计数服务连接后再报告。";
            if (!supportsMinionFailure) return "当前计数服务尚不支持狭缝报告「寄了」。";
            if (sentLocation != zone) return "正在同步当前分线。";
            if (Field.Spawn != 0 || Field.Timing.SeenAt > 0) return "本线已目击狭缝。";
            if (!Field.Timing.Ready || KnownWindow(zone, Field.Timing.Window) is not { } window)
                return "正在确认当前分线的触发状态。";
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (now < window.Open) return "当前分线不可触发。";
            if (SeenSince(zone, window.Open)) return "本线已触发狭缝。";
            if (RecentMinionFailure(zone, now))
                return "本线已报告过触发失败，请稍后再试。";
        }
        else if (discards > 0)
        {
            if (!Ready || zone.World != world) return "请等待计数服务连接后确认本线舍弃次数。";
            if (!supportsDiscardFailure) return "当前计数服务尚不支持湖区报告「寄了」。";
            var shared = Active.GetValueOrDefault(zone);
            if (shared?.Window is not { } window || shared.Counts.GetValueOrDefault(0u) < discards)
                return $"本线本轮需累计 {discards} 次有效舍弃。";
            if (SeenSince(zone, window.Open))
                return "本轮已触发 S 怪，不能报告「寄了」。";
            if (config.PendingDiscards.Exists(d => d.Zone == zone && d.Player == character && d.At >= window.Open))
                return "正在等待计数服务确认舍弃记录。";
        }
        else
        {
            if (CountStart(zone) > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) return "当前分线不可触发。";
            if (!HasRun(zone)) return "当前分线暂无进行中的计数。";
            var counts = Ready ? Active.GetValueOrDefault(zone)?.Counts : local.Sessions.GetValueOrDefault(zone)?.Counts;
            if (counts == null) return "等待计数服务确认本轮数量。";
            var required = HuntRules.KillsPerTarget(zone.Territory);
            foreach (var target in HuntRules.KillTargets(zone.Territory))
                if (counts.GetValueOrDefault(target) < required) return $"击杀数量未达标，本图每种指定目标均需 {required} 只。";
            var gathers = HuntRules.GathersRequired(zone.Territory);
            if (gathers > 0 && counts.Values.Sum() < gathers) return $"采集次数未达标，本轮需要成功采集指定物品 {gathers} 次。";
        }
        var seconds = (nextFailureReport - DateTime.UtcNow).TotalSeconds;
        return seconds > 0 ? $"请在 {Math.Ceiling(seconds)} 秒后再报告触发失败。" : null;
    }

    private bool SeenSince(Zone zone, long open) => recentSpawns.GetValueOrDefault(zone).At >= open ||
        config.PendingSightings.Exists(s => s.Zone == zone && s.Player == character && s.At >= open);

    private bool RecentMinionFailure(Zone zone, long now) =>
        boundaries.GetValueOrDefault(zone) is { Outcome: "failed" } last && now - last.Ended < 15_000;

    internal void ReportFailure()
    {
        var zone = Services.CurrentZone;
        var minions = HuntRules.MinionsRequired(zone.Territory) > 0;
        if (minions && zone == Field.Zone && !CounterMonitor.Loading) Field.ScanMinions(RefreshTiming(zone));
        if (FailureUnavailable(zone) is { } reason) { Services.Print(reason); return; }
        SubmitFailure(zone);
    }

    private void SubmitFailure(Zone zone, HuntTiming? automaticTiming = null)
    {
        CancelAutoFailure();
        nextFailureReport = DateTime.UtcNow.AddSeconds(15);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (HuntRules.MinionsRequired(zone.Territory) > 0)
        {
            // 人数只在现场扫描当下有效，断线不补发，也不创建个人计数。
            var window = KnownWindow(zone, Field.Timing.Window)!;
            reportedAttempts[zone] = window.Open;
            socket!.Send(new { type = "MinionFailure", zone, epoch = Epoch(zone), at = now,
                nearby = Field.Nearby, window });
            return;
        }
        // 舍弃事件已逐笔上报，收到分轮回执后再按事件时间划分本机记录。
        KillCounter.Session? submitted = null;
        if (HuntRules.DiscardFor(zone.Territory) == null) local.Sessions.Remove(zone, out submitted);
        queuedCounts.Remove(zone);
        if (Ready)
        {
            // Counts received while this report is in flight belong to the next attempt.
            if (Active.TryGetValue(zone, out var row)) reportedAttempts[zone] = row.Id;
            var finish = new PendingFinish(Epoch(zone), submitted, now, Automatic: automaticTiming.HasValue);
            pending[zone] = finish;
            SendFinish(zone, finish, automaticTiming);
        }
        else if (submitted != null)
        {
            localAttemptEnds[zone] = now;
            PrintLocal(zone, "failed", submitted, now);
            if (!offlineFailures.TryGetValue(zone, out var queue)) offlineFailures[zone] = queue = new();
            queue.Enqueue(new(Epoch(zone), submitted, now));
            local.Sessions[zone] = submitted.NextAttempt();
            RoundFinished?.Invoke(zone);
        }
    }

    private void PrintLocal(Zone zone, string outcome, KillCounter.Session run, long now)
    {
        var window = query.Timing(zone).Window;
        ShowSettlement(new(0, zone, run.Started, run.LastUpdate, now, outcome, character, new(run.Counts),
            new() { [character] = run.Counts.Values.Sum() }, window, window?.Probability(now),
            CycleStarted: run.CycleStarted == 0 ? run.Started : run.CycleStarted, Failures: run.Failures + (outcome == "failed" ? 1 : 0))
            { OwnCounts = run.Counts }, scoped: true);
    }

    private void ShowSettlement(CounterRound row, bool scoped)
    {
        if (row.Ended == null || row.Outcome is not { } outcome) return;
        var attempt = CounterDetail.ForAttempt(row, character, scoped,
            checkingCounts.GetValueOrDefault(row.Zone) ?? Active.GetValueOrDefault(row.Zone));
        // 消息在途时角色可能已经切图或换线，展示前再检查一次。
        if (attempt == null || !CounterDetail.Participated(attempt, character) || CounterMonitor.Location(Services.CurrentZone) != row.Zone)
        {
            messages.Brief(new(row.Id, row.Zone, outcome, row.Probability));
            return;
        }
        messages.Detail(attempt, character, LocalDiscardItems(attempt.Zone, attempt));
    }

    private void SendFinish(Zone zone, PendingFinish finish, HuntTiming? observed = null)
    {
        var discard = HuntRules.DiscardsRequired(zone.Territory) > 0;
        var timing = discard ? new HuntTiming(true, Active[zone].Window) : observed ?? query.Timing(zone);
        if (!timing.Ready || sentFinishes.Contains(zone)) return;
        if (!discard)
        {
            CheckCountTiming(zone, timing);
            if (!pending.ContainsKey(zone)) return;
        }
        if (!discard && finish.Submitted is { Counts.Count: > 0 } submitted) SendCounts(zone, submitted, finish.Epoch);
        socket!.Send(new { type = "Finish", zone, epoch = finish.Epoch, outcome = "failed", finish.At, window = timing.Window });
        sentFinishes.Add(zone);
    }

    private void CancelFinish(Zone zone)
    {
        sentFinishes.Remove(zone);
        if (!pending.Remove(zone, out var finish) || finish.Submitted is not { } submitted) return;
        if (local.Sessions.TryGetValue(zone, out var next)) submitted.Merge(next);
        local.Sessions[zone] = submitted;
    }
}
