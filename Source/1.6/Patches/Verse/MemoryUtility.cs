using HarmonyLib;
using SolarWeb.Stratum.MapComponents;
using Verse.Profile;

namespace SolarWeb.Stratum.Patches;

[HarmonyPatch(typeof(MemoryUtility))]
public static class MemoryUtility_Patch
{
  [HarmonyPatch(nameof(MemoryUtility.ClearAllMapsAndWorld))]
  [HarmonyPostfix]
  public static void ClearAllMapsAndWorld_Postfix() => MapFields.Clear();
}
