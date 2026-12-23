using HarmonyLib;
using SolarWeb.Stratum.MultiFloors.MapComponents;
using Verse.Profile;

namespace SolarWeb.Stratum.MultiFloors.Patches.Verse;

[HarmonyPatch(typeof(MemoryUtility))]
public static class MemoryUtility_Patch
{
  [HarmonyPatch(nameof(MemoryUtility.ClearAllMapsAndWorld))]
  [HarmonyPostfix]
  public static void ClearAllMapsAndWorld_Postfix() => SkyOcclusionCache.ClearLookup();
}
