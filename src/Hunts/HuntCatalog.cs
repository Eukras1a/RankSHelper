using System.Numerics;
using System.Text.Json;
using Dalamud.Game;
using Lumina.Excel.Sheets;

namespace RankSHelper;

internal sealed record Hunt(uint NpcId, string Name, string BearKey, uint Territory);
internal sealed record GameWorld(uint Id, uint DataCenter, string Name, bool Public);
internal sealed record GameMap(uint Id, string Texture, float SizeFactor)
{
    // Coordinate conversion used by the original RankSSpawnHelper map.
    internal Vector2 ToTexture(Vector2 flagPosition, Vector2 textureSize) =>
        (flagPosition - Vector2.One) * (SizeFactor * 0.01f / 40.85f) * textureSize;
}

internal sealed class HuntCatalog
{
    private readonly Dictionary<uint, Hunt> byTerritory = [];
    private readonly Dictionary<uint, GameWorld> worldsById;
    private readonly Dictionary<uint, string> zoneNames = [], npcNames = [], itemNames = [], petNames = [];
    private readonly Dictionary<uint, GameMap?> maps = [];
    private readonly Dictionary<string, string> cnCenters = [];
    internal Hunt[] Hunts { get; }
    internal IReadOnlyList<GameWorld> Worlds { get; }

    internal HuntCatalog()
    {
        var region = Services.Client.ClientLanguage switch
        {
            ClientLanguage.Japanese => "jp", ClientLanguage.English => "en",
            ClientLanguage.French => "fr", ClientLanguage.German => "de", _ => "cn",
        };
        using var stream = typeof(HuntCatalog).Assembly.GetManifestResourceStream(typeof(HuntCatalog), "Resources.hunt.json")!;
        var translations = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(stream)!;
        var bearKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, names) in translations)
            if (names.TryGetValue(region, out var localized)) bearKeys[localized] = key;

        const byte srank = 3; // NotoriousMonster.Rank, e.g. 南迪
        foreach (var zone in Services.Data.GetExcelSheet<TerritoryType>())
        {
            if (zone.Map.RowId == 0 || zone.NotoriousMonsterTerritory.RowId == 0 ||
                zone.NotoriousMonsterTerritory.ValueNullable is not { } entries) continue;
            foreach (var reference in entries.NotoriousMonsters)
            {
                if (reference.RowId == 0 || reference.ValueNullable is not { } mob || mob.Rank != srank ||
                    mob.BNpcName.ValueNullable is not { } npc) continue;
                var name = npc.Singular.ExtractText();
                if (bearKeys.TryGetValue(name, out var key))
                    byTerritory.TryAdd(zone.RowId, new(npc.RowId, name, key, zone.RowId));
            }
        }
        Hunts = byTerritory.Values.DistinctBy(x => x.NpcId).OrderBy(x => x.Territory).ToArray();
        // The CN World sheet marks playable worlds as private and can give different CN centers the same ID.
        using var groups = typeof(HuntCatalog).Assembly.GetManifestResourceStream(typeof(HuntCatalog), "Resources.worlds.json")!;
        using var json = JsonDocument.Parse(groups);
        foreach (var center in json.RootElement.EnumerateObject())
            foreach (var world in center.Value.EnumerateArray())
                cnCenters[world.GetString()!] = center.Name;
        Worlds = Services.Data.GetExcelSheet<World>().Where(w => w.DataCenter.RowId != 0)
            .Select(w => new GameWorld(w.RowId, w.DataCenter.RowId, w.Name.ExtractText(), w.IsPublic))
            .Where(w => !string.IsNullOrWhiteSpace(w.Name)).ToArray();
        worldsById = Worlds.ToDictionary(w => w.Id);
    }

    internal Hunt? ForTerritory(uint territory) => byTerritory.GetValueOrDefault(territory);
    internal string WorldName(uint id) => worldsById.GetValueOrDefault(id)?.Name ?? id.ToString();
    internal GameWorld[] RelatedWorlds(uint id)
    {
        if (!worldsById.TryGetValue(id, out var here)) return [];
        if (cnCenters.TryGetValue(here.Name, out var center))
            return Worlds.Where(w => cnCenters.GetValueOrDefault(w.Name) == center).DistinctBy(w => w.Name).ToArray();
        return here.Public ? Worlds.Where(w => w.Public && w.DataCenter == here.DataCenter).ToArray() : [here];
    }
    internal string ZoneName(uint id) => Cached(zoneNames, id, static key => Services.Data.GetExcelSheet<TerritoryType>()
        .GetRowOrDefault(key)?.PlaceName.ValueNullable?.Name.ExtractText() ?? key.ToString());
    internal string PetName(uint id) => Cached(petNames, id, static key => Services.Data.GetExcelSheet<Companion>()
        .GetRowOrDefault(key)?.Singular.ToString() ?? "未知宠物");
    internal string NpcName(uint id) => Cached(npcNames, id, static key => Services.Data.GetExcelSheet<BNpcName>()
        .GetRowOrDefault(key)?.Singular.ExtractText() ?? key.ToString());
    internal string ItemName(uint id) => Cached(itemNames, id, static key => Services.Data.GetExcelSheet<Item>()
        .GetRowOrDefault(key)?.Name.ExtractText() ?? key.ToString());

    private static T Cached<T>(Dictionary<uint, T> cache, uint id, Func<uint, T> load) =>
        cache.TryGetValue(id, out var value) ? value : cache[id] = load(id);

    internal GameMap? Map(uint territory) => Cached(maps, territory, ReadMap);

    private static GameMap? ReadMap(uint territory)
    {
        if (Services.Data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territory)?.Map.ValueNullable is not { } map)
            return null;
        var key = map.Id.ExtractText();
        return new(map.RowId, $"ui/map/{key}/{key.Replace("/", "")}_m.tex", map.SizeFactor);
    }
}
