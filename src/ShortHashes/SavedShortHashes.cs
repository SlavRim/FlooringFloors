using System.Reflection;

namespace FlooringFloors.ShortHashes;

/// <summary>
/// The short hashes a save's maps were written with, by defName, for the terrain and thing defs
/// they use. Read back before the maps load, they make every hash in the save resolve to the def it
/// meant, whatever changed since: an update of this mod adding floors, or mods added or removed.
/// </summary>
public static class SavedShortHashes
{
    /// <summary>The terrain grids of every version (top, under, foundation and temporary terrain).</summary>
    internal static readonly FieldInfo[] TerrainGridFields = typeof(TerrainGrid)
        .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
        .Where(field => field.FieldType == typeof(TerrainDef[]))
        .ToArray();

    /// <summary>The terrain defs the maps use, with their current hashes.</summary>
    public static Dictionary<string, ushort> UsedTerrainDefs()
    {
        var used = new Dictionary<string, ushort>();
        foreach (var map in Find.Maps ?? [])
        {
            if (map.terrainGrid is null)
                continue;
            foreach (var field in TerrainGridFields)
            {
                if (field.GetValue(map.terrainGrid) is not TerrainDef[] grid)
                    continue;
                foreach (var def in grid)
                {
                    if (def is not null)
                        used[def.defName] = def.shortHash;
                }
            }
        }
        return used;
    }

    /// <summary>The thing defs saved by hash (deep resources and compressed things such as rock), with their current hashes.</summary>
    public static Dictionary<string, ushort> UsedThingDefs()
    {
        var used = new Dictionary<string, ushort>();
        foreach (var map in Find.Maps ?? [])
        {
            foreach (var hash in map.deepResourceGrid?.defGrid ?? [])
            {
                if (hash != 0 && DefDatabase<ThingDef>.GetByShortHash(hash) is { } def)
                    used[def.defName] = hash;
            }
            foreach (var thing in map.listerThings?.AllThings ?? [])
            {
                if (thing.def.saveCompressible)
                    used[thing.def.defName] = thing.def.shortHash;
            }
        }
        return used;
    }
}
