using System;
using System.Collections.Generic;
using System.Linq;

namespace RankSHelper;

internal sealed record ConditionWindow(bool? Matches, string Requirement, string Detail, long ChangeAt);

// Local display only. The force time is not a closing time, and never cuts a condition short.
internal sealed record AttemptWindow(long Start, long End, string Requirement, string Detail, bool Active)
{
    internal bool Unknown => Start <= 0;
    internal string Label
    {
        get
        {
            if (Unknown) return $"时段待确认 · {Detail}";
            var start = DateTimeOffset.FromUnixTimeMilliseconds(Start).ToLocalTime();
            var text = Active ? "当前可触发" : $"预计可触发 {start:MM-dd HH:mm:ss}";
            if (End > 0)
            {
                var end = DateTimeOffset.FromUnixTimeMilliseconds(End).ToLocalTime();
                text += Active ? " · 至 " : "–";
                text += start.Date == end.Date ? $"{end:HH:mm:ss}" : $"{end:MM-dd HH:mm:ss}";
            }
            return text;
        }
    }
}

// The two plugins are distributed separately. Keep the CN schedule and evaluator identical.
internal sealed record GatheringSlot(uint Hunt, uint Item, string Name, int Start, int Duration, int Period = 24)
{
    private static readonly GatheringSlot[] Slots =
    [
        new(2962, 7760, "3级拉诺西亚土壤", 19, 3),
        new(2965, 7593, "拉诺西亚韭葱", 8, 3),
        new(4377, 12536, "皇金矿", 2, 2, 12),
        new(4377, 12634, "星极花", 4, 2, 12),
    ];
    private static readonly Dictionary<uint, GatheringSlot[]> ByHunt =
        Slots.GroupBy(s => s.Hunt).ToDictionary(g => g.Key, g => g.ToArray());
    internal static GatheringSlot? ForItem(uint item) => Array.Find(Slots, s => s.Item == item);
    internal bool Available(int hour) => hour % Period >= Start && hour % Period < Start + Duration;
    internal string Hours => $"ET {Start:00}:00–{Start + Duration:00}:00" +
        (Period == 12 ? $" / {Start + 12:00}:00–{Start + Duration + 12:00}:00" : "");

    internal static ConditionWindow? Window(uint hunt, long at)
    {
        if (!ByHunt.TryGetValue(hunt, out var slots)) return null;
        var hour = at / HuntConditions.Hour;
        GatheringSlot? Node(long h) => Array.Find(slots, slot => slot.Available((int)(h % 24)));
        var active = Node(hour);
        // Adjacent windows may require a different item, job and folklore book.
        do { hour++; } while (Node(hour) == active);
        var requirement = string.Join("，", slots.Select(s => $"{s.Name} {s.Hours}"));
        return new(active != null, requirement, active == null ? "采集时段未满足" : $"可采集{active.Name}",
            hour * HuntConditions.Hour);
    }
}

internal sealed class HuntConditions
{
    internal const long Hour = 175_000; // One Eorzean hour in real milliseconds.
    private const long Period = 8 * Hour;
    private const long Day = 24 * Hour;
    private const uint Clear = 1, Fair = 2, Fog = 4, Rain = 7, Showers = 8;

    private sealed record Rule(string Requirement, uint Territory = 0, Func<uint, bool>? Weather = null,
        int ContinuousMinutes = 0, Func<int, int, bool>? Time = null, string TimeReason = "时段未满足");

    // TerritoryType IDs identify the hunt's map, including when viewing a remote world.
    // CN trigger conditions: https://ff14.huijiwiki.com/wiki/怪物狩猎
    private static readonly Dictionary<uint, Rule> Rules = new()
    {
        [2953] = new("中央林区连续降雨 30 分钟", 148, w => w == Rain, 30),
        [2955] = new("新月首日 ET 00:00–03:00，以及第 1–4 日 ET 17:00 至次日 03:00", Time: (day, hour) =>
            (day <= 5 && hour < 3) || (day <= 4 && hour >= 17), TimeReason: "月相或时段未满足"),
        [2956] = new("审判鳐 ET 17:00–21:00", Time: (_, hour) => hour is >= 17 and < 21),
        [2957] = new("西萨纳兰为碧空或晴朗", 140, w => w is Clear or Fair),
        [2963] = new("满月第 16–19 日 ET 17:00 至次日 03:00", Time: (day, hour) =>
            (day is >= 16 and <= 19 && hour >= 17) || (day is >= 17 and <= 20 && hour < 3),
            TimeReason: "月相或时段未满足"),
        [2964] = new("东拉诺西亚连续无雨 200 分钟", 137, w => w is not (Rain or Showers), 200),
        [5985] = new("延夏 ET 17:00 至次日 08:00", Time: (_, hour) => hour >= 17 || hour < 8),
        // https://eorzea-weather.com/en/hunt/the-ruby-sea
        [5984] = new("满月 ET 第 16 日 12:00 至第 20 日 12:00", Time: (day, hour) =>
            (day == 16 && hour >= 12) || day is >= 17 and <= 19 || (day == 20 && hour < 12), TimeReason: "月相未满足"),
        [10617] = new("迷津为碧空或晴朗，ET 09:00–17:00", 956, w => w is Clear or Fair,
            Time: (_, hour) => hour is >= 9 and < 17),
        [13360] = new("奥阔帕恰山为薄雾，新月第 1–4 日 ET 00:00–08:00", 1187, w => w == Fog,
            Time: (day, hour) => day <= 4 && hour < 8, TimeReason: "月相或时段未满足"),
    };

    private readonly Dictionary<uint, uint[]?> weatherByTerritory;
    private readonly Dictionary<uint, (long From, long Until, ConditionWindow Result)> cached = [];

    private readonly Func<bool>? allowFishEyes;
    private readonly Func<uint, uint?>? currentWeather;
    private readonly Dictionary<(uint Hunt, long Start), ConditionWindow> predictions = [];

    internal HuntConditions(Func<uint, uint[]?> readRates, Func<bool>? allowFishEyes = null)
        : this(readRates, allowFishEyes, null) { }

    internal HuntConditions(Func<uint, uint[]?> readRates, Func<bool>? allowFishEyes, Func<uint, uint?>? currentWeather)
    {
        this.allowFishEyes = allowFishEyes;
        this.currentWeather = currentWeather;
        weatherByTerritory = Rules.Values.Where(rule => rule.Weather != null).Select(rule => rule.Territory)
            .Distinct().ToDictionary(id => id, readRates);
    }

    internal ConditionWindow? For(uint huntId, long now)
    {
        // A future prediction must never consume the weather at the player's current location.
        // Recheck even on a cached ET slot so arriving on the map or a weather change takes effect now.
        if (Rules.TryGetValue(huntId, out var rule) && rule.Weather is { } accepts &&
            weatherByTerritory[rule.Territory] is { Length: 100 } rates &&
            currentWeather?.Invoke(rule.Territory) is > 0 and var actual &&
            accepts(actual) != accepts(rates[ForecastRoll(now - now % Period)]))
            return new(null, rule.Requirement, "现场天气与预报不符", 0);
        if (huntId == 2956 && !InJudgerayWindow(now) && allowFishEyes?.Invoke() == true)
            return new(true, "审判鳐 ET 17:00–21:00，其他时段需鱼眼", "需使用鱼眼", 0);
        if (cached.TryGetValue(huntId, out var hit) && now >= hit.From && now < hit.Until) return hit.Result;
        var result = Evaluate(huntId, now);
        if (result != null)
        {
            // The reason may change before the next match, e.g. rain duration versus time of day.
            var next = now - now % Hour + Hour;
            cached[huntId] = (now, result.ChangeAt > 0 ? Math.Min(next, result.ChangeAt) : next, result);
        }
        return result;
    }

    internal AttemptWindow? Forecast(uint huntId, long opens, long now, ConditionWindow? current = null)
    {
        var start = Math.Max(now, opens);
        if (start <= 0 || start > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds()) return null;
        var window = start == now ? current ?? For(huntId, now) : Predict(huntId, start);
        if (window == null) return null;
        if (window.Matches == false && window.ChangeAt > start)
        {
            start = window.ChangeAt;
            window = Predict(huntId, start)!;
        }
        if (window.Matches != true || start > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
            return new(0, 0, window.Requirement, window.Matches == null ? window.Detail : "尚未找到可用时段", false);
        var end = window.ChangeAt <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() ? window.ChangeAt : 0;
        return new(start, end, window.Requirement, window.Detail, start == now);
    }

    private ConditionWindow? Predict(uint huntId, long start)
    {
        if (huntId == 2956 && !InJudgerayWindow(start) && allowFishEyes?.Invoke() == true)
            return new(true, "审判鳐 ET 17:00–21:00，其他时段需鱼眼", "需使用鱼眼", 0);
        if (predictions.TryGetValue((huntId, start), out var hit)) return hit;
        var result = Evaluate(huntId, start);
        if (result == null) return null;
        if (predictions.Count >= 512) predictions.Clear();
        predictions[(huntId, start)] = result;
        return result;
    }

    private ConditionWindow? Evaluate(uint huntId, long now)
    {
        if (!Rules.TryGetValue(huntId, out var rule))
            return GatheringSlot.Window(huntId, now);
        var rates = weatherByTerritory.GetValueOrDefault(rule.Territory);
        if (rule.Weather != null && rates is not { Length: 100 })
            return new(null, rule.Requirement, "天气数据未知", 0);

        var (reason, next) = Check(rule, rates, now);
        var matches = reason == null;
        long changeAt = 0;
        // Check weather changes, ET hours and the exact end of a continuous rain/dry requirement.
        // A bounded search also handles a game data change that makes a condition impossible.
        for (var at = next; at <= now + 32 * 24 * Day;)
        {
            var future = Check(rule, rates, at);
            if ((future.Reason == null) != matches)
            {
                changeAt = at;
                break;
            }
            at = future.Next;
        }
        var detail = reason ?? (rule.Weather == null ? "时段已满足" : rule.Time == null ? "天气已满足" : "天气及时段已满足");
        return new(matches, rule.Requirement, detail, changeAt);
    }

    internal static bool InJudgerayWindow(long at) => at / Hour % 24 is >= 17 and < 21;

    private static (string? Reason, long Next) Check(Rule rule, uint[]? rates, long at)
    {
        var block = at - at % Period;
        var next = rule.Time == null ? block + Period : at - at % Hour + Hour;
        if (rule.Weather is { } accepts && rates != null)
        {
            if (!accepts(rates[ForecastRoll(block)])) return ("天气未满足", next);
            var duration = rule.ContinuousMinutes * 60_000L;
            var start = block;
            while (at - start < duration && start >= Period && accepts(rates[ForecastRoll(start - Period)]))
                start -= Period;
            if (at < start + duration) return ("天气持续时间不足", Math.Min(next, start + duration));
        }

        var day = (int)(at / Day % 32) + 1;
        var hour = (int)(at / Hour % 24);
        return rule.Time != null && !rule.Time(day, hour) ? (rule.TimeReason, next) : (null, next);
    }

    // The game's normal weather forecast is shared across worlds. Apply this roll to each map's WeatherRate sheet.
    // https://ffxiv.pf-n.co/skywatcher
    internal static uint ForecastRoll(long block)
    {
        var bell = (uint)(block / Hour % 24);
        var seed = unchecked((uint)(block / Day) * 100 + (bell - bell % 8 + 8) % 24);
        var mixed = seed ^ (seed << 11);
        return (mixed ^ (mixed >> 8)) % 100;
    }
}
