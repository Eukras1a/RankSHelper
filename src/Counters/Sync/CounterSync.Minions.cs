namespace RankSHelper;

internal sealed partial class CounterSync
{
    private bool supportsMinionCall;
    private long nextMinionCall;
    internal int MinionCallSeconds => (int)((Math.Max(0, nextMinionCall - Environment.TickCount64) + 999) / 1000);

    private void SetMinionCallCooldown(int remainingMs) =>
        nextMinionCall = Environment.TickCount64 + Math.Clamp(remainingMs, 0, MinionCallNotice.CooldownMs);

    internal string? MinionUnavailable(Zone zone, bool call)
    {
        var required = HuntRules.MinionsRequired(zone.Territory);
        if (required == 0 || zone != Field.Zone || CounterMonitor.Location(Services.CurrentZone) != zone)
            return "请等待当前分线的现场计数。";
        if (call && Field.Nearby >= required) return "附近人数已达标，无需摇人。";
        if (!call && Field.Nearby < required) return $"周围 {FieldCounters.Radius} 米内需至少 {required} 人携带小异亚。";
        if (!CanSync(zone)) return "请等待计数服务连接后再报告。";
        if (call && !supportsMinionCall) return "当前计数服务尚不支持狭缝摇人。";
        if (!call && !supportsMinionFailure) return "当前计数服务尚不支持狭缝报告「寄了」。";
        if (sentLocation != zone || contentId != Services.Player.ContentId) return "正在同步当前分线。";
        if (Field.Spawn != 0 || Field.Timing.SeenAt > 0) return "本线已目击狭缝。";
        if (!Field.Timing.Ready || KnownWindow(zone, Field.Timing.Window) is not { } window)
            return "正在确认当前分线的触发状态。";
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (now < window.Open) return "当前分线不可触发。";
        if (SeenSince(zone, window.Open) || Field.LastSeenAt >= window.Open) return "本线已触发狭缝。";
        if (call)
            return MinionCallSeconds > 0 ? "全服共享 30 秒摇人冷却，请稍后再试。" : null;
        return RecentMinionFailure(zone, now) ? "本线已报告过触发失败，请稍后再试。" : null;
    }

    // 只响应摇人按钮。点击时人数已够也不改为报寄，自动点寄和命令同样不会转为摇人。
    internal void CallMinions(Zone zone)
    {
        if (zone != Field.Zone || CounterMonitor.Location(Services.CurrentZone) != zone ||
            HuntRules.MinionsRequired(zone.Territory) == 0 || Services.Objects.LocalPlayer == null) return;
        Field.ScanMinions(RefreshTiming(zone));
        if (MinionUnavailable(zone, call: true) is { } reason) { Services.PrintNotice(config, reason); return; }
        SendMinionReport(zone, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), call: true);
    }

    private void SendMinionReport(Zone zone, long at, bool call)
    {
        var window = KnownWindow(zone, Field.Timing.Window)!;
        // 先挡住重复点击，再按服务端回执校准所有人的倒计时。摇人不占用点寄次数。
        if (call) SetMinionCallCooldown(MinionCallNotice.CooldownMs);
        else reportedAttempts[zone] = window.Open;
        socket!.Send(new { type = call ? "MinionCall" : "MinionFailure",
            zone, epoch = Epoch(zone), at, nearby = Field.Nearby, window });
    }
}
