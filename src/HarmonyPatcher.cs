namespace FlooringFloors;

public static class HarmonyPatcher
{
    public static readonly Harmony Harmony = new(BuildMetadata.PackageId);

    public static void Apply() => Harmony.PatchAll(typeof(HarmonyPatcher).Assembly);
}
