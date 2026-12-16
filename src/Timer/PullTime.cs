using System.Globalization;

namespace RankSHelper;

internal enum PullSource { Shout, Yell, Manual }

internal sealed record PullTime(TimeOnly Et, long DueAt, PullSource Source)
{
    private const long Day = 24 * HuntConditions.Hour;
    internal string Beijing { get; } = DateTimeOffset.FromUnixTimeMilliseconds(DueAt)
        .ToOffset(TimeSpan.FromHours(8)).ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    internal static TimeOnly CurrentEt(long now)
    {
        var minute = (int)(now % Day * 60 / HuntConditions.Hour);
        return new(minute / 60, minute % 60);
    }

    internal static PullTime At(TimeOnly et, long now, PullSource source)
    {
        // Round up to the first real millisecond of the ET minute. A call for this minute is due now.
        var minute = et.Hour * 60 + et.Minute;
        var due = now - now % Day + (minute * HuntConditions.Hour + 59) / 60;
        if (et < CurrentEt(now)) due += Day;
        return new(et, due, source);
    }

    internal long SecondsLeft(long now) => (Math.Max(0, DueAt - now) + 999) / 1000;
}
