namespace FlooringFloors.ShortHashes;

/// <summary>How short hashes are handed out to the defs of this mod.</summary>
public enum ShortHashOrder : byte
{
    /// <summary>Not recorded in the save.</summary>
    Unknown = 0,

    /// <summary>
    /// The game's own order: every def sorted by defName, so a def of this mod can take the hash
    /// another def has without the mod. Saves that used the mod before <see cref="ModLast"/> were
    /// written with it, so they are read with it, then saved in <see cref="ModLast"/>.
    /// </summary>
    Vanilla = 1,

    /// <summary>
    /// The game's and other mods' defs first, then the defs of this mod in the hashes left. Every
    /// other def keeps the hash it has without the mod, so the mod can be added to or removed from a save.
    /// </summary>
    ModLast = 2,

    /// <summary>
    /// The hashes a save recorded for the defs its maps use (<see cref="SavedShortHashes"/>), while
    /// it loads. Never written as a save's order.
    /// </summary>
    Saved = 3,
}
