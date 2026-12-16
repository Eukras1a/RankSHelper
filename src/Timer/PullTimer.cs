using Dalamud.Game.Chat;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace RankSHelper;

internal sealed class PullTimer(Configuration config)
{
    private long? previousSeconds;
    private PullReminder? lastReminder;
    internal PullTime? Target { get; private set; }

    internal void OnChat(IHandleableChatMessage message)
    {
        if ((!config.TimerFromChat && !config.TimerChatTime) || message.IsHandled ||
            message.LogKind is not (XivChatType.Shout or XivChatType.Yell)) return;
        var text = message.OriginalMessage.ExtractText();
        if (message.SourceKind == XivChatRelationKind.LocalPlayer && lastReminder?.Text == text &&
            lastReminder.Channel == (message.LogKind == XivChatType.Shout ? "/sh" : "/y")) return;
        if (EtParser.FromChat(text) is not { } et) return;

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var source = message.LogKind == XivChatType.Shout ? PullSource.Shout : PullSource.Yell;
        var call = PullTime.At(et, now, source);
        if (config.TimerFromChat && !(Target is { Source: PullSource.Manual } manual && manual.DueAt > now))
            SetTarget(call, now);

        // Append to the existing payloads so map links, colors and other chat formatting survive.
        if (config.TimerChatTime && !message.Message.TextValue.Contains("（约北京时间", StringComparison.Ordinal))
            message.Message.Append(new TextPayload($"（约北京时间 {call.Beijing}）"));
    }

    internal bool SetManual(string text)
    {
        if (EtParser.FromInput(text) is not { } et) return false;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        SetTarget(PullTime.At(et, now, PullSource.Manual), now);
        return true;
    }

    private void SetTarget(PullTime target, long now)
    {
        // Repeated calls for the same pull must not re-arm a reminder that already played.
        if (target.DueAt != Target?.DueAt)
        {
            previousSeconds = target.SecondsLeft(now) + 1;
            lastReminder = null;
        }
        Target = target;
    }

    internal PullReminder? UpdateAndTakeReminder(long now)
    {
        if (Target == null) return null;
        if (now >= Target.DueAt)
        {
            Clear();
            return null;
        }

        if (previousSeconds is not { } previous) return null;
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
        Target = null;
        previousSeconds = null;
        lastReminder = null;
    }
}
