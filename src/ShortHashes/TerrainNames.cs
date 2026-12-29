using JetBrains.Annotations;

namespace FlooringFloors.ShortHashes;

/// <summary>
/// Saves every terrain layer of a map by floor name as well as by the game's short hashes, and
/// restores it from the names when the two disagree. The game saves terrain as short hashes alone,
/// so the thousands of floors of this mod all depend on those hashes still meaning the same defs when
/// the save is read. The names do not depend on that: whatever happens to the hashes (a mod list
/// change, a hash order that is not the one the save was written in), the floors come back as saved.
/// They are plain values inside the terrain grid's node, so a save still loads once the mod is removed.
/// </summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[HarmonyPatch(typeof(TerrainGrid), nameof(TerrainGrid.ExposeData))]
public static class TerrainNamesPatch
{
    private const string KeyPrefix = "FlooringFloors_terrain_";
    private const string NamesSuffix = "_names";
    private const string GridSuffix = "_grid";

    public static void Postfix(TerrainGrid __instance)
    {
        if (Scribe.mode is not (LoadSaveMode.Saving or LoadSaveMode.LoadingVars))
            return;

        var restored = 0;
        foreach (var field in SavedShortHashes.TerrainGridFields)
        {
            if (field.GetValue(__instance) is TerrainDef[] grid)
                restored += Expose(__instance.map, grid, KeyPrefix + field.Name);
        }
        if (restored > 0)
            Log.Warning($"[{BuildMetadata.ModName}] {restored} terrain cells did not match the short hashes saved with them; restored them from the floor names the save also holds.");
    }

    /// <summary>Saves or reads one terrain layer by name. Returns how many cells were restored to another def than the hashes gave.</summary>
    private static int Expose(Map map, TerrainDef[] grid, string key)
    {
        var saving = Scribe.mode == LoadSaveMode.Saving;

        // The names of the defs the layer uses; a cell holds the number of its name, counted from 1 (0 is no terrain).
        List<string> names = null;
        var numbers = new Dictionary<TerrainDef, ushort>();
        if (saving)
        {
            names = [];
            foreach (var def in grid)
            {
                if (def is null || numbers.ContainsKey(def))
                    continue;
                names.Add(def.defName);
                numbers[def] = (ushort)names.Count;
            }
        }
        Scribe_Collections.Look(ref names, key + NamesSuffix, LookMode.Value);
        // Nothing to save for an unused layer, and nothing to read in a save without names.
        if (names.NullOrEmpty())
            return 0;

        var cells = map.cellIndices;
        var loaded = saving ? null : new ushort[grid.Length];
        MapExposeUtility.ExposeUshort(map,
            cell => grid[cells.CellToIndex(cell)] is { } def && numbers.TryGetValue(def, out var number) ? number : (ushort)0,
            (cell, number) => loaded![cells.CellToIndex(cell)] = number,
            key + GridSuffix);
        if (saving)
            return 0;

        var defs = names.Select(name => DefDatabase<TerrainDef>.GetNamedSilentFail(name)).ToArray();
        var restored = 0;
        for (var i = 0; i < loaded!.Length; i++)
        {
            var number = loaded[i];
            if (number == 0 || number > defs.Length)
                continue;
            var def = defs[number - 1];
            if (def is null || grid[i] == def)
                continue;
            grid[i] = def;
            restored++;
        }
        return restored;
    }
}
