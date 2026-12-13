namespace RankSHelper;

internal sealed partial class BearData
{
    // Single-world fallbacks only. Do not turn an incomplete DC snapshot into
    // a separate request per world.
    internal Task<(string Json, long ReceivedAt)> QueryStatus(string world, string name, uint instance)
    {
        const string url = "https://tracker.beartoolkit.com/api/queryHuntStatus";
        return Read(new(url, world, name, instance), TimerIntervalMs, false, static (data, key, _, token) =>
            data.Send(key.Url, HuntBody(key), token));
    }

    internal Task<(string Json, long ReceivedAt)> Status(string world, string name, uint instance)
    {
        const string url = "https://tracker-api.beartoolkit.com/public/huntStatus";
        return Read(new(url, world, name, instance), TimerIntervalMs, false, static (data, key, _, token) =>
            data.Send(key.Url, new FormUrlEncodedContent(new Dictionary<string, string>
                { ["WorldName"] = key.World, ["HuntName"] = HuntName(key.Hunt, key.Instance) }), token));
    }
}
