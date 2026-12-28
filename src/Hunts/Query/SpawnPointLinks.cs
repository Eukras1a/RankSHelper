using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace RankSHelper;

internal static class SpawnPointLinks
{
    internal static MapLinkPayload MapLink(this SpawnPoint point, uint territory, uint map) =>
        new(territory, map, point.X, point.Y, fudgeFactor: 0f);

    internal static SeString ChatLink(this SpawnPoint point, uint territory, uint map) =>
        new SeStringBuilder()
            .Add(point.MapLink(territory, map))
            .Append(SeString.TextArrowPayloads)
            .AddText(point.LinkText)
            .Add(RawPayload.LinkTerminator)
            .Build();
}
