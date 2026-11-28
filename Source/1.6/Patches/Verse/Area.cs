using HarmonyLib;
using RimWorld;
using Verse;

using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.Patches;

[HarmonyPatch]
public static class Area_Patch
{
  private static bool IsNoRoof(Area area)
  {
    return area != null && area.Map != null && area.Map.areaManager != null && area == area.Map.areaManager.NoRoof;
  }

  /// <summary>
  /// Refuses to mark a cell for roof removal while a roof building sits on it.
  /// </summary>
  /// <remarks>
  /// Removal of such a roof is blocked further down the line, in
  /// <see cref="WorkGiver_RemoveRoof_Patch"/> and <see cref="JobDriver_RemoveRoof_Patch"/>. Without
  /// this the designation is accepted anyway and then sits in the area forever with nothing to
  /// explain why no pawn will touch it.
  /// </remarks>
  [HarmonyPatch(typeof(Area), "Set")]
  [HarmonyPrefix]
  public static bool Set_Prefix(Area __instance, IntVec3 c, bool val)
  {
    if (!val || !IsNoRoof(__instance)) return true;

    var blocker = RoofBuildings.GetRoofRemovalBlocker(__instance.Map, c);
    if (blocker == null) return true;

    // Messages dedupes identical text, so a drag across a row of panels reads as one rejection.
    Messages.Message("Stratum_RoofBlockedByRoofBuilding".Translate(blocker.Label),
      new TargetInfo(c, __instance.Map), MessageTypeDefOf.RejectInput, historical: false);
    return false;
  }

  [HarmonyPatch(typeof(Area), "Set")]
  [HarmonyPostfix]
  public static void Set_Postfix(Area __instance, IntVec3 c, ref bool val)
  {
    if (IsNoRoof(__instance))
    {
      __instance.Map.mapDrawer?.MapMeshDirty(c, MapMeshFlagDefOf.Roofs);
    }
  }
}
