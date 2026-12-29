namespace RankSHelper;

internal sealed partial class CounterSync
{
    private void Receive(CounterReply reply)
    {
        if (ConnectionState == CounterConnectionState.Outdated && reply.Type != "Snapshot") return;
        switch (reply.Type)
        {
            case "Snapshot":
                ApplySnapshot(reply);
                break;
            case "CycleFailures" when Ready && SupportsCycleFailures && reply.World == world:
                ApplyCycleFailures(reply);
                break;
            case "Counter" when reply.Round is { } row && row.Zone.World == world:
                if (reply.Boundary != null) ApplyBoundary(reply.Boundary);
                SetActive(row);
                if (row.Window != null && HuntRules.DiscardFor(row.Zone.Territory) is { } discard && local.Sessions.TryGetValue(row.Zone, out var own) && own.Window != row.Window)
                    own.Classify(discard.Item, row.Window);
                if (!HuntRules.UsesCountWindow(row.Zone.Territory)) CounterUpdated?.Invoke(row.Zone);
                break;
            case "Reset" when reply.Boundary is { } boundary:
                ApplyBoundary(boundary);
                if (reply.Next is { } next && next.Zone.World == world) SetActive(next);
                if (local.Sessions.TryGetValue(boundary.Zone, out var ongoing)) Publish(boundary.Zone, ongoing);
                RoundFinished?.Invoke(boundary.Zone);
                break;
            case "EarlyNotice" when supportsEarlyActions && reply.Zone is { } place && CounterNotice.Early(place) is { } early:
                messages.Brief(early);
                break;
            case "MinionCallNotice" when supportsMinionCall && MinionCallNotice.Read(reply) is { } call:
                SetMinionCallCooldown(reply.MinionCallCooldownMs ?? MinionCallNotice.CooldownMs);
                messages.MinionCall(call);
                break;
            case "Notice" when reply.Notice is { Outcome: "failed" or "spawned" } notice && !HuntRules.IsCraftTerritory(notice.Zone.Territory):
                messages.Brief(notice);
                break;
            case "Detail" when reply.Round is { } detail && !HuntRules.IsCraftTerritory(detail.Zone.Territory):
                ShowSettlement(detail, supportsScopedDetails);
                break;
            case "DiscardAck" when reply.EventId is { } id:
                if (!sentDiscards.Remove(id)) break;
                var confirmed = config.PendingDiscards.Find(ev => ev.Id == id && ev.Player == character);
                if (confirmed == null) break;
                if (reply.PendingWindow || (!supportsPendingWindow && confirmed.Window == null))
                {
                    stagedDiscards.Add(id);
                    break;
                }
                if (reply.Window != null) CountDiscard(confirmed, reply.Window);
                stagedDiscards.Remove(id);
                locallyCounted.Remove(id);
                config.PendingDiscards.Remove(confirmed);
                OutboxChanged();
                break;
            case "SightingAck" when reply.EventId is { } sighting:
                sentSightings.Remove(sighting);
                if (config.PendingSightings.Find(e => e.Id == sighting && e.Player == character) is { } seen)
                {
                    RememberSpawn(seen.Zone, seen.SpawnId, seen.At);
                    config.PendingSightings.Remove(seen);
                    OutboxChanged();
                }
                break;
            case "Error" when supportsMinionCall && reply.MinionCallCooldownMs is { } remaining:
                SetMinionCallCooldown(remaining);
                Services.PrintNotice(config, reply.Message ?? "摇人请求未成功。");
                break;
            case "Error":
                if (reply.Zone is { } rejected)
                {
                    if (rejected.World == world && pending.ContainsKey(rejected))
                    {
                        CancelFinish(rejected);
                        if (local.Sessions.TryGetValue(rejected, out var resumed)) Publish(rejected, resumed);
                    }
                }
                else
                {
                    foreach (var zone in pending.Keys.Where(zone => zone.World == world).ToArray()) CancelFinish(zone);
                }
                Services.Print(reply.Message == "本次目击不属于当前触发周期。"
                    ? "本次不属于当前触发周期。"
                    : reply.Message ?? "计数服务拒绝了请求。");
                break;
        }
    }

    private void ApplyBoundary(RoundBoundary boundary)
    {
        var zone = boundary.Zone;
        if (boundaries.TryGetValue(zone, out var seen) && seen.Id >= boundary.Id) return;
        boundaries[zone] = boundary;
        if (HuntRules.DiscardFor(zone.Territory) is { Item: 0 } &&
            config.LochsDiscards.RemoveAll(e => e.Zone == zone && e.At <= boundary.Ended) > 0)
            InvalidateDiscardItems();
        checkingCounts.Remove(zone);
        if (boundary.Outcome != "failed" && countWindows.TryGetValue(zone, out var priorWindow) &&
            (priorWindow.Open <= boundary.Ended || PreferTimer(boundary, null, priorWindow) == null))
            countWindows.Remove(zone);
        if (boundary.Outcome == "window_changed" && HuntRules.UsesCountWindow(zone.Territory))
            TrimCounts(zone, boundary.Ended + 1);
        var spawned = LastSpawned(zone);
        if (boundary.SpawnId is > 0 && boundary.Spawned > 0) RememberSpawn(zone, boundary.SpawnId.Value, boundary.Spawned);
        queuedCounts.Remove(zone);
        Active.Remove(zone);
        sortedActive = null;
        if (offlineFailures.TryGetValue(zone, out var queue))
        {
            while (queue.TryPeek(out var prior) && (prior.At <= boundary.Ended ||
                ClosedCycle(spawned, prior.At, prior.Submitted?.Window))) queue.Dequeue();
            if (queue.Count == 0) offlineFailures.Remove(zone);
        }
        if (pending.TryGetValue(zone, out var finish) && finish.Epoch != boundary.Id)
        {
            sentFinishes.Remove(zone);
            pending.Remove(zone);
        }
        if (local.Sessions.TryGetValue(zone, out var run))
        {
            if (ClosedCycle(spawned, run.Started, run.Window))
                local.Sessions.Remove(zone);
            else if (boundary.Outcome == "failed" && HuntRules.DiscardFor(zone.Territory) is { } discard)
            {
                run.StartDiscardAttempt(discard.Item, boundary.Ended);
                if (run.Discards.Count == 0) local.Sessions.Remove(zone);
            }
            else if (run.Started < boundary.Ended || (run.Started == boundary.Ended && run.Epoch != null) ||
                (run.Window != null && run.Window.Open <= boundary.Ended && HuntRules.DiscardFor(zone.Territory) != null))
                local.Sessions.Remove(zone);
            else run.Epoch = boundary.Id;
        }
        if (boundary.Outcome == "failed") return;
        var removed = config.PendingDiscards.RemoveAll(ev =>
        {
            if (ev.Zone != zone || (ev.At > boundary.Ended && (ev.Window == null || ev.Window.Open > boundary.Ended)
                && !ClosedCycle(spawned, ev.At, ev.Window))) return false;
            locallyCounted.Remove(ev.Id);
            sentDiscards.Remove(ev.Id);
            stagedDiscards.Remove(ev.Id);
            return true;
        });
        removed += config.PendingSightings.RemoveAll(ev =>
        {
            if (ev.Zone != zone || (ev.At > boundary.Ended && !ClosedCycle(spawned, ev.At, SightingWindow(ev.Window, ev.At)))) return false;
            if (boundary.SpawnId == null && boundary.Outcome == "spawned" && ev.At == boundary.Ended)
                RememberSpawn(zone, ev.SpawnId, ev.At);
            sentSightings.Remove(ev.Id);
            return true;
        });
        if (removed > 0) OutboxChanged();
    }

    private void ApplyCycleFailures(CounterReply reply)
    {
        SilverFailuresReady = SupportsCycleFailures && reply.SilverFailuresReady;
        CycleFailures = !SupportsCycleFailures ? [] : reply.CycleFailures
            .Where(row => row.Zone.World == world && HuntRules.CanReportFailure(row.Zone.Territory) && row.Zone.Instance <= 9 &&
                row.At is > 0 and <= 253402300799999 && row.Source is "helper" or "silver")
            .OrderByDescending(row => row.At).ToArray();
    }

    private void ApplySnapshot(CounterReply reply)
    {
        TrackerAttempts = reply.Protocol >= 2 && reply.TrackerAttempts;
        if (reply.Protocol < 2)
        {
            ConnectionState = CounterConnectionState.Outdated;
            return;
        }
        // Drain obsolete local observations before sending any queued counts on a new socket.
        foreach (var boundary in reply.Boundaries)
            if (boundary.Zone.World == world) ApplyBoundary(boundary);
        Active.Clear();
        checkingCounts.Clear();
        sortedActive = null;
        queuedCounts.Clear();
        ConnectionState = CounterConnectionState.Connected;
        SupportsCycleFailures = reply.SupportsCycleFailures;
        ApplyCycleFailures(reply);
        supportsKillWindows = reply.SupportsKillWindows;
        supportsGatherWindows = reply.SupportsGatherWindows;
        supportsPendingWindow = reply.SupportsPendingWindow;
        supportsDiscardFailure = reply.SupportsDiscardFailure;
        supportsMinionFailure = reply.SupportsMinionFailure;
        supportsMinionCall = reply.SupportsMinionCall;
        SetMinionCallCooldown(reply.MinionCallCooldownMs ?? 0);
        SupportsCraftCounts = reply.SupportsCraftCounts;
        supportsSilentSightings = reply.SupportsSilentSightings;
        supportsScopedDetails = reply.SupportsScopedDetails;
        supportsEarlyActions = reply.SupportsEarlyActions;
        supportsUntimedDiscards = supportsEarlyActions && reply.SupportsUntimedDiscards;
        retrySeconds = 5;
        nextOutbox = DateTime.MinValue;
        foreach (var row in reply.Active)
            if (row.Zone.World == world) SetActive(row);
        foreach (var (zone, finish) in pending.Where(entry => entry.Key.World == world).ToArray())
        {
            sentFinishes.Remove(zone);
            if (finish.Epoch != Epoch(zone) || (finish.Submitted == null && !Active.ContainsKey(zone)) ||
                (!supportsDiscardFailure && HuntRules.DiscardsRequired(zone.Territory) > 0)) pending.Remove(zone);
            // 自动报告断线后不补发。快照仍在同一轮时把在途计数归还本机。
            else if (finish.Automatic) CancelFinish(zone);
        }
        foreach (var (zone, run) in local.Sessions.Where(entry => entry.Key.World == world).ToArray())
        {
            if (pending.ContainsKey(zone)) continue;
            if (BelongsToRound(zone, run)) Publish(zone, run);
            else local.Sessions.Remove(zone);
        }
        var current = Services.CurrentZone;
        if (Active.ContainsKey(current) && !HuntRules.UsesCountWindow(current.Territory)) CounterUpdated?.Invoke(current);
    }
}
