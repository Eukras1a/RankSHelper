using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace RankSHelper;

internal sealed class PullTimer(Configuration config)
{
    private const int StableFrames = 3;
    private const int ArrivalMs = 200;
    private const int SameZoneMs = 600;
    private long? previousSeconds;
    private PullReminder? lastReminder;
    private Zone currentZone;
    private bool settling;
    private Zone candidate;
    private long candidateSince;
    private int samples;
    private (PullTime Target, long ReceivedAt)? pendingTarget;
    internal PullTime? Target { get; private set; }
    internal event Action? ZoneChanged;

    internal bool TryResolveZone(long? frameTime = null)
    {
        if (CounterMonitor.Loading || Services.CurrentZone is not { World: > 0, Territory: > 0 } zone)
        {
            settling = true;
            samples = 0;
            return false;
        }

        // 读图标志可能先消失，随后才更新地图、分线或世界。只有框架更新能确认落地。
        if (settling)
        {
            if (candidate != zone) samples = 0;
            if (frameTime is not { } now) return false;
            if (samples == 0)
            {
                candidate = zone;
                candidateSince = now;
            }
            // 原地点可能是尚未刷新的旧值。无分线的地图允许稳定在 0 线。
            var delay = zone == currentZone ? SameZoneMs : ArrivalMs;
            if (++samples < StableFrames || now - candidateSince < delay) return false;
            settling = false;
        }

        // 地点独立于倒计时，等待 ET 和到点后的三秒也要在换服、换图、换线时清理。
        if (currentZone != zone)
        {
            var moved = currentZone != default;
            currentZone = zone;
            if (moved)
            {
                ClearTarget();
                ZoneChanged?.Invoke();
            }
        }

        // 先清理旧地点，再按原接收时间应用读图期间设置的 ET。
        if (pendingTarget is { } pending)
        {
            pendingTarget = null;
            SetTarget(pending.Target, pending.ReceivedAt);
        }
        return true;
    }

    internal void OnChat(IHandleableChatMessage message)
    {
        if ((!config.TimerFromChat && !config.TimerChatTime) || message.IsHandled ||
            message.LogKind is not (XivChatType.Shout or XivChatType.Yell)) return;
        var text = message.OriginalMessage.ExtractText();
        // 本机提示也可以显示在喊话、呼喊频道，里面的 ET 不属于开怪指令。
        if (message.OriginalSender.IsEmpty && text.StartsWith(CounterDetail.Prefix, StringComparison.Ordinal)) return;
        if (EtParser.FromChat(text) is not { } et) return;
        var ready = TryResolveZone();
        if (message.SourceKind == XivChatRelationKind.LocalPlayer && lastReminder?.Text == text &&
            lastReminder.Channel == (message.LogKind == XivChatType.Shout ? "/sh" : "/y")) return;

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var source = message.LogKind == XivChatType.Shout ? PullSource.Shout : PullSource.Yell;
        var call = PullTime.At(et, now, source);
        if (config.TimerFromChat)
        {
            if (ready) SetTarget(call, now);
            else if (!ManualActive(pendingTarget?.Target, now)) pendingTarget = (call, now);
        }

        // Append to the existing payloads so map links, colors and other chat formatting survive.
        if (config.TimerChatTime && !message.Message.TextValue.Contains("（约北京时间", StringComparison.Ordinal))
            message.Message.Append(new TextPayload($"（约北京时间 {call.Beijing}）"));
    }

    internal bool SetManual(string text)
    {
        if (EtParser.FromInput(text) is not { } et) return false;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var target = PullTime.At(et, now, PullSource.Manual);
        if (TryResolveZone()) SetTarget(target, now);
        else pendingTarget = (target, now);
        return true;
    }

    private static bool ManualActive(PullTime? target, long now) =>
        target is { Source: PullSource.Manual } && target.DueAt > now;

    private void SetTarget(PullTime target, long now)
    {
        if (target.Source != PullSource.Manual && ManualActive(Target, now)) return;

        if (target.DueAt != Target?.DueAt)
        {
            previousSeconds = target.SecondsLeft(now) + 1;
            lastReminder = null;
        }
        Target = target;
    }

    internal void ClearExpired(long now)
    {
        if (Target != null && now >= Target.DueAt) ClearTarget();
        if (pendingTarget is { } pending && now >= pending.Target.DueAt) pendingTarget = null;
    }

    internal PullReminder? UpdateAndTakeReminder(long now)
    {
        ClearExpired(now);
        if (Target == null || previousSeconds is not { } previous) return null;
        var remaining = Target.SecondsLeft(now);
        previousSeconds = remaining;
        var lead = Math.Clamp(config.TimerReminderSeconds, 1, PullReminder.MaxSeconds);
        if (previous <= lead || remaining > lead) return null;
        // Consume even an empty or disabled reminder. Re-enabling it must not replay this pull.
        previousSeconds = null;
        lastReminder = PullReminder.Create(config, out _);
        return lastReminder;
    }

    internal void Clear()
    {
        pendingTarget = null;
        ClearTarget();
    }

    private void ClearTarget()
    {
        Target = null;
        previousSeconds = null;
        lastReminder = null;
    }
}
