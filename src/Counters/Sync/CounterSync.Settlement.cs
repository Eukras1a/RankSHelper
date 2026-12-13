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
        var required = HuntRules.KillsPerTarget(zone.Territory);
        var gathers = HuntRules.GathersRequired(zone.Territory);
        if (required == 0 && gathers == 0) return "「寄了」仅可在击杀或采集计数地图使用。";
        if (IsFinishing(zone)) return "本轮正在等待结算。";
        if (!HasRun(zone)) return "当前分线暂无进行中的计数。";
        var counts = Ready ? Active.GetValueOrDefault(zone)?.Counts : local.Sessions.GetValueOrDefault(zone)?.Counts;
        if (counts == null) return "等待计数服务确认本轮数量。";
        foreach (var target in HuntRules.KillTargets(zone.Territory))
            if (counts.GetValueOrDefault(target) < required) return $"击杀数量未达标，本图每种指定目标均需 {required} 只。";
        if (gathers > 0 && counts.Values.Sum() < gathers) return $"采集次数未达标，本轮需要成功采集指定物品 {gathers} 次。";
        var seconds = (nextFailureReport - DateTime.UtcNow).TotalSeconds;
        return seconds > 0 ? $"请在 {Math.Ceiling(seconds)} 秒后再报告触发失败。" : null;
    }

    internal void ReportFailure()
    {
        var zone = Services.CurrentZone;
        if (FailureUnavailable(zone) is { } reason) { Services.Print(reason); return; }
        nextFailureReport = DateTime.UtcNow.AddSeconds(15);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        local.Sessions.Remove(zone, out var submitted);
        queuedCounts.Remove(zone);
        if (Ready)
        {
            // Counts received while this report is in flight belong to the next attempt.
            var finish = new PendingFinish(Epoch(zone), submitted, now);
            pending[zone] = finish;
            SendFinish(zone, finish);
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
        var totals = run.CycleCounts();
        messages.Detail(new(0, zone, run.Started, run.LastUpdate, now, outcome, character, new(run.Counts),
            totals.Count == 0 ? [] : new() { [character] = run.CycleTotal }, window, window?.Probability(now),
            totals, run.CycleStarted == 0 ? run.Started : run.CycleStarted, run.Failures + (outcome == "failed" ? 1 : 0)));
    }

    private void SendFinish(Zone zone, PendingFinish finish)
    {
        var timing = query.Timing(zone);
        if (!timing.Ready || sentFinishes.Contains(zone)) return;
        if (finish.Submitted is { Counts.Count: > 0 } submitted) SendCounts(zone, submitted, finish.Epoch);
        socket!.Send(new { type = "Finish", zone, epoch = finish.Epoch, outcome = "failed", finish.At, window = timing.Window });
        sentFinishes.Add(zone);
    }

    private void CancelFinish(Zone zone)
    {
        sentFinishes.Remove(zone);
        if (!pending.Remove(zone, out var finish) || finish.Submitted is not { } submitted) return;
        if (local.Sessions.TryGetValue(zone, out var next))
        {
            foreach (var (target, count) in next.Counts) submitted.AddCount(target, count);
            submitted.LastUpdate = next.LastUpdate;
        }
        local.Sessions[zone] = submitted;
    }

    internal static string OutcomeName(string? outcome) => outcome switch
    {
        "spawned" => "触发成功", "failed" => "触发失败", _ => "进行中",
    };
}
