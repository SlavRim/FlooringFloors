using JetBrains.Annotations;

namespace FlooringFloors.ShortHashes;

/// <summary>Hands the short hashes out again, with this mod's defs last, after the game gave them out.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[HarmonyPatch(typeof(ShortHashGiver), nameof(ShortHashGiver.GiveAllShortHashes))]
public static class GiveAllShortHashesPatch
{
    public static void Postfix() => ShortHashAssigner.AfterGiveAllShortHashes();
}

/// <summary>
/// Records in every save the short hashes its maps use (<see cref="SavedShortHashes"/>) and its
/// <see cref="ShortHashOrder"/>, and reads a save with them. They are plain values in the game's node
/// rather than a game component, so a save still loads without errors once the mod is removed. The
/// small components load before the world and the maps, so the hashes are in place before any map
/// reads them.
/// </summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[HarmonyPatch(typeof(Game), nameof(Game.ExposeSmallComponents))]
public static class ExposeSmallComponentsPatch
{
    private const string OrderKey = "FlooringFloors_shortHashOrder";
    private const string TerrainHashesKey = "FlooringFloors_terrainShortHashes";
    private const string ThingHashesKey = "FlooringFloors_thingShortHashes";

    public static void Postfix()
    {
        // Saves are written in ModLast: a save read otherwise is switched once loaded.
        var order = ShortHashAssigner.Current == ShortHashOrder.ModLast ? 
            ShortHashOrder.ModLast : ShortHashOrder.Unknown;
        // Stored as int: 1.5 cannot read ushort values from a save.
        Dictionary<string, int> terrainHashes = null, thingHashes = null;
        if (Scribe.mode == LoadSaveMode.Saving)
        {
            terrainHashes = SavedShortHashes.UsedTerrainDefs().ToDictionary(entry => entry.Key, entry => (int)entry.Value);
            thingHashes = SavedShortHashes.UsedThingDefs().ToDictionary(entry => entry.Key, entry => (int)entry.Value);
        }
        Scribe_Values.Look(ref order, OrderKey);
        Scribe_Collections.Look(ref terrainHashes, TerrainHashesKey, LookMode.Value, LookMode.Value);
        Scribe_Collections.Look(ref thingHashes, ThingHashesKey, LookMode.Value, LookMode.Value);
        if (Scribe.mode != LoadSaveMode.LoadingVars)
            return;

        if (!terrainHashes.NullOrEmpty() || !thingHashes.NullOrEmpty())
        {
            try
            {
                var changed = ShortHashAssigner.ApplySaved(new Dictionary<Type, Dictionary<string, ushort>>
                {
                    [typeof(TerrainDef)] = ToHashes(terrainHashes),
                    [typeof(ThingDef)] = ToHashes(thingHashes),
                });
                if (changed > 0)
                    Log.Message($"[{BuildMetadata.ModName}] {changed} defs had other short hashes when this save was written; reading it with those.");
            }
            catch (Exception ex)
            {
                // Floors are saved by name as well (TerrainNamesPatch), so they are still restored.
                Log.Error($"[{BuildMetadata.ModName}] Could not read the short hashes saved with this save: {ex}");
                ShortHashAssigner.Apply(ShortHashOrder.ModLast);
            }
            return;
        }

        if (order == ShortHashOrder.Unknown)
            order = ShortHashAssigner.OrderOfUnmarkedSave();
        if (order == ShortHashOrder.Vanilla)
            Log.Message($"[{BuildMetadata.ModName}] This save used the mod before its defs were given short hashes last: reading it in the game's own order, it is saved in the new one.");
        ShortHashAssigner.Apply(order);
    }

    private static Dictionary<string, ushort> ToHashes(Dictionary<string, int> saved) =>
        saved?.Where(entry => entry.Value is > 0 and <= ushort.MaxValue)
            .ToDictionary(entry => entry.Key, entry => (ushort)entry.Value);
}

/// <summary>Once a save is loaded (or failed to), the game goes back to <see cref="ShortHashOrder.ModLast"/>, in which saves are written.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
[HarmonyPatch(typeof(Game), nameof(Game.LoadGame))]
public static class LoadGamePatch
{
    public static void Finalizer() => ShortHashAssigner.AfterLoadGame();
}
