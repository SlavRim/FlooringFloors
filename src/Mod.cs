global using HarmonyLib;
global using Mod = FlooringFloors.Mod;

namespace FlooringFloors;

public sealed class Mod : Verse.Mod
{
    public static Mod Instance { get; private set; }
    
    /// <summary>Package ids this mod was published under before, which saves list it by.</summary>
    public static readonly string[] LegacyPackageIds = ["ks.flooringfloors"];

    public Mod(ModContentPack content) : base(content)
    {
        Instance = this;
        HarmonyPatcher.Apply();
    }
}
