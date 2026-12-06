using System.Net.Http.Json;
using System.Text.Json;

namespace RankSSpawnHelperLocal;

internal sealed record HuntStatus(double ExpectMinTime, double ExpectMaxTime, int Missing);
internal sealed record SpawnPoint(string Key, float X, float Y);
internal sealed record HuntMap(SpawnPoint[]? SpawnPoints);

internal sealed class BearTracker(HttpClient http)
{
    internal static readonly Uri BaseAddress = new("https://tracker-api.beartoolkit.com/");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static Dictionary<string, string> Parameters(string world, string name, uint instance) => new()
    {
        ["WorldName"] = world,
        ["HuntName"] = instance == 0 ? name : $"{name} {instance}",
    };

    internal async Task<HuntStatus> Status(string world, string name, uint instance, CancellationToken token)
    {
        using var body = new FormUrlEncodedContent(Parameters(world, name, instance));
        using var reply = await http.PostAsync("public/huntStatus", body, token).ConfigureAwait(false);
        reply.EnsureSuccessStatusCode();
        var status = await reply.Content.ReadFromJsonAsync<HuntStatus>(Json, token).ConfigureAwait(false);
        if (status == null || status.ExpectMinTime <= 0 || status.ExpectMaxTime < status.ExpectMinTime ||
            status.ExpectMaxTime > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds())
            throw new InvalidDataException("熊站暂无有效的刷新时间");
        return status;
    }

    internal async Task<SpawnPoint[]> Points(string world, string name, uint instance, CancellationToken token)
    {
        using var reply = await http.PostAsJsonAsync("public/huntmap", Parameters(world, name, instance), Json, token)
            .ConfigureAwait(false);
        reply.EnsureSuccessStatusCode();
        var map = await reply.Content.ReadFromJsonAsync<HuntMap>(Json, token).ConfigureAwait(false);
        return map?.SpawnPoints ?? throw new InvalidDataException("熊站未返回点位列表");
    }
}
