namespace FlooringFloors.ShortHashes;

/// <summary>
/// Maps save their terrain, deep resources and compressed things (rock, ore) as the defs' short
/// hashes. The game hands those out in defName order and moves a def to the next free hash on a
/// collision, so the thousands of floors this mod adds (with their blueprints and frames) would
/// take hashes that other defs have without it: a save from before the mod would load rock as
/// carpet and deep ore as floor blueprints, and one saved with it would break once it is removed.
/// This hands the hashes of this mod's defs out last (<see cref="ShortHashOrder.ModLast"/>), so
/// every other def keeps the hash it has without the mod.
/// </summary>
public static class ShortHashAssigner
{
    private const string BlueprintPrefix = "Blueprint_";
    private const string InstallPrefix = "Install_";
    private const string FramePrefix = "Frame_";

    /// <summary>The hashes in <see cref="ShortHashOrder.ModLast"/> order, of the def types this mod has defs of.</summary>
    private static readonly Dictionary<Type, List<(Def Def, ushort Hash)>> ModLastHashes = new();

    /// <summary>The order the current short hashes were given out in.</summary>
    public static ShortHashOrder Current { get; private set; } = ShortHashOrder.Vanilla;

    /// <summary>
    /// The game handed out every hash in its own order (on startup, or a hot reload): hand them out
    /// again with this mod's defs last. This is done here, after the game's pass, rather than by
    /// skipping this mod's defs inside it: a JIT may inline the method handing out one hash into
    /// that pass, and a patch on it would then miss some defs.
    /// </summary>
    public static void AfterGiveAllShortHashes()
    {
        ModLastHashes.Clear();
        foreach (var defType in GenDefDatabase.AllDefTypesWithDatabases())
        {
            var defs = AllDefs(defType);
            if (!defs.Any(IsOwnDef))
                continue;
            SortLikeGame(defs);
            var own = defs.Where(IsOwnDef).ToList();
            defs.RemoveAll(IsOwnDef);
            defs.AddRange(own);
            Reassign(defType, defs);
            ModLastHashes[defType] = defs.Select(def => (def, def.shortHash)).ToList();
        }
        Current = ShortHashOrder.ModLast;
    }

    /// <summary>
    /// Gives the defs named in <paramref name="saved"/> the hashes the save recorded for them, per def
    /// type, and every other def of those types a hash the save does not use (in
    /// <see cref="ShortHashOrder.ModLast"/> order). Hashes of defs that are gone stay unused, so the
    /// game handles them as missing defs. Returns how many defs had another hash than now.
    /// </summary>
    public static int ApplySaved(Dictionary<Type, Dictionary<string, ushort>> saved)
    {
        Apply(ShortHashOrder.ModLast);
        var changed = 0;
        foreach (var (defType, hashes) in saved)
        {
            // Only types handed out again here, which ModLast puts back once the save is loaded.
            if (hashes.NullOrEmpty() || !ModLastHashes.TryGetValue(defType, out var modLast))
                continue;
            var defs = modLast.Select(entry => entry.Def).ToList();
            var takenHashes = new HashSet<ushort>(hashes.Values);
            var rest = new List<Def>();
            foreach (var def in defs)
            {
                if (hashes.TryGetValue(def.defName, out var hash))
                {
                    if (def.shortHash != hash)
                        changed++;
                    def.shortHash = hash;
                }
                else
                {
                    def.shortHash = 0;
                    rest.Add(def);
                }
            }
            foreach (var def in rest)
                ShortHashGiver.GiveShortHash(def, defType, takenHashes);
            ShortHashGiver.takenHashesPerDeftype[defType] = takenHashes;
            RebuildShortHashDictionary(defType);
        }
        Current = ShortHashOrder.Saved;
        return changed;
    }

    /// <summary>Hands the hashes out again in <paramref name="order"/>, if they are not already.</summary>
    public static void Apply(ShortHashOrder order)
    {
        if (order is ShortHashOrder.Unknown or ShortHashOrder.Saved)
            return;
        if (order == Current)
        {
            // Trust the order only while every def still has the hash it was given, so hashes changed
            // behind our back (by an error halfway through a switch, or by another mod) are put back.
            if (order != ShortHashOrder.ModLast || IsModLastIntact())
                return;
            Log.Warning($"[{BuildMetadata.ModName}] Some short hashes were changed while the mod's order was active; restoring them.");
        }
        foreach (var (defType, hashes) in ModLastHashes)
        {
            if (order == ShortHashOrder.ModLast)
            {
                // Every def gets its hash back before any is taken, as the current ones may be in any order.
                var takenHashes = new HashSet<ushort>();
                foreach (var (def, hash) in hashes)
                {
                    def.shortHash = hash;
                    takenHashes.Add(hash);
                }
                ShortHashGiver.takenHashesPerDeftype[defType] = takenHashes;
                RebuildShortHashDictionary(defType);
            }
            else
            {
                var defs = hashes.Select(entry => entry.Def).ToList();
                SortLikeGame(defs);
                Reassign(defType, defs);
            }
        }
        Current = order;
    }

    /// <summary>Whether every def still has the hash <see cref="ShortHashOrder.ModLast"/> gave it.</summary>
    private static bool IsModLastIntact()
    {
        foreach (var hashes in ModLastHashes.Values)
        {
            foreach (var (def, hash) in hashes)
            {
                if (def.shortHash != hash)
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// A save finished loading (or failed to): go back to <see cref="ShortHashOrder.ModLast"/>, in which
    /// saves are written. Most map data holds defs once loaded, but the deep resource grid keeps the
    /// hashes it was saved with and looks them up as it goes, so its cells are moved to the new hashes.
    /// </summary>
    public static void AfterLoadGame()
    {
        try
        {
            MoveToModLast();
        }
        catch (Exception ex)
        {
            Log.Error($"[{BuildMetadata.ModName}] Could not move the loaded save to the mod's short hashes: {ex}");
            Apply(ShortHashOrder.ModLast);
        }
    }

    private static void MoveToModLast()
    {
        var loadedOrder = Current;
        var loadedByHash = CurrentThingHashes();

        // A cell holding something other than a resource was saved in another order, by a version of
        // the mod that mixed the orders up (added to a running save before ModLast, or one that switched
        // orders without moving these cells). Read such cells in the game's order, or in ModLast if
        // the save was read in the game's order.
        Dictionary<ushort, ThingDef> otherByHash = null;
        var repaired = 0;
        var cells = new List<(ushort[] Grid, int Index, ThingDef Def)>();
        foreach (var map in Find.Maps ?? [])
        {
            var grid = map.deepResourceGrid?.defGrid;
            if (grid is null)
                continue;
            for (var i = 0; i < grid.Length; i++)
            {
                var hash = grid[i];
                if (hash is 0)
                    continue;
                var def = loadedByHash.TryGetValue(hash);
                if (!IsDeepResource(def))
                {
                    otherByHash ??= HashesOf(loadedOrder == ShortHashOrder.Vanilla ? 
                        ShortHashOrder.ModLast : ShortHashOrder.Vanilla);
                    var other = otherByHash.TryGetValue(hash);
                    if (IsDeepResource(other))
                    {
                        def = other;
                        repaired++;
                    }
                }
                // ReSharper disable once ConditionIsAlwaysTrueOrFalse
                if (def is not null)
                    cells.Add((grid, i, def));
            }
        }

        Apply(ShortHashOrder.ModLast);
        foreach (var (grid, index, def) in cells)
            grid[index] = def.shortHash;
        if (repaired > 0)
            Log.Message($"[{BuildMetadata.ModName}] Restored {repaired} deep resource cells that an earlier version of the mod had mixed up with its own defs.");
    }

    /// <summary>The thing defs by their hash in <paramref name="order"/>; leaves the hashes in that order.</summary>
    private static Dictionary<ushort, ThingDef> HashesOf(ShortHashOrder order)
    {
        Apply(order);
        return CurrentThingHashes();
    }

    private static Dictionary<ushort, ThingDef> CurrentThingHashes() =>
        DefDatabase<ThingDef>.AllDefs.ToDictionary(def => def.shortHash);

    private static bool IsDeepResource(ThingDef def) => def is { category: ThingCategory.Item };

    /// <summary>The order the save being loaded was written in, when it did not record one.</summary>
    public static ShortHashOrder OrderOfUnmarkedSave()
    {
        // A save that already had the mod was written in the game's own order; any other save
        // is getting the mod added now.
        var modIds = ScribeMetaHeaderUtility.loadedModIdsList;
        return modIds is not null && modIds.Any(IsThisMod) ? ShortHashOrder.Vanilla : ShortHashOrder.ModLast;
    }

    private static bool IsThisMod(string packageId)
    {
        var id = StripPostfix(packageId);
        return id.Equals(StripPostfix(Mod.Instance.Content.PackageIdPlayerFacing), StringComparison.OrdinalIgnoreCase)
               || Mod.LegacyPackageIds.Any(legacy => id.Equals(legacy, StringComparison.OrdinalIgnoreCase));
    }

    private static string StripPostfix(string? packageId)
    {
        packageId ??= string.Empty;
        foreach (var postfix in new[] { "_steam", "_copy" })
        {
            if (packageId.EndsWith(postfix, StringComparison.OrdinalIgnoreCase))
                return packageId.Substring(0, packageId.Length - postfix.Length);
        }
        return packageId;
    }

    /// <summary>
    /// The order of ShortHashGiver.GiveAllShortHashes: defName, compared as on the game's main thread
    /// (invariant culture in 1.7, en-US before: the same for these names).
    /// </summary>
    private static void SortLikeGame(List<Def> defs) =>
        defs.Sort((a, b) => string.Compare(a.defName, b.defName, StringComparison.InvariantCulture));

    /// <summary>Hands out every hash of <paramref name="defType"/> again, in the order of <paramref name="defs"/>.</summary>
    private static void Reassign(Type defType, List<Def> defs)
    {
        foreach (var def in defs)
            def.shortHash = 0;
        var takenHashes = new HashSet<ushort>();
        foreach (var def in defs)
            ShortHashGiver.GiveShortHash(def, defType, takenHashes);
        ShortHashGiver.takenHashesPerDeftype[defType] = takenHashes;
        RebuildShortHashDictionary(defType);
    }

    private static List<Def> AllDefs(Type defType)
    {
        var database = typeof(DefDatabase<>).MakeGenericType(defType);
        return ((IEnumerable)database.GetProperty(nameof(DefDatabase<Def>.AllDefs))!.GetValue(null)).Cast<Def>().ToList();
    }

    private static void RebuildShortHashDictionary(Type defType)
    {
        var database = typeof(DefDatabase<>).MakeGenericType(defType);
        ((IDictionary)database.GetField(nameof(DefDatabase<Def>.defsByShortHash), AccessTools.all)!.GetValue(null)).Clear();
        database.GetMethod(nameof(DefDatabase<Def>.InitializeShortHashDictionary))!.Invoke(null, null);
    }

    /// <summary>
    /// Defs from this mod's files, and those its compatibility patches add (which have no mod) together
    /// with the defs the game generates from them: carpet colors, blueprints and frames.
    /// </summary>
    private static bool IsOwnDef(Def def)
    {
        if (def.modContentPack is not null)
            return def.modContentPack == Mod.Instance.Content;

        var name = def.defName ?? "";
        if (name.StartsWith(BlueprintPrefix, StringComparison.Ordinal))
            name = name.Substring(BlueprintPrefix.Length);
        else if (name.StartsWith(FramePrefix, StringComparison.Ordinal))
            name = name.Substring(FramePrefix.Length);
        if (name.StartsWith(InstallPrefix, StringComparison.Ordinal))
            name = name.Substring(InstallPrefix.Length);
        return name.StartsWith("KS_", StringComparison.Ordinal)
               || name.StartsWith("ksFloor_", StringComparison.Ordinal)
               || name == "KSFlooringFloors";
    }
}
