using HarmonyLib;
using Verse;
using Verse.AI;
using RimWorld;

using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.Patches;

[HarmonyPatch]
public static class WorkGiver_RemoveRoof_Patch
{
  [HarmonyPatch(typeof(WorkGiver_Scanner), nameof(WorkGiver_Scanner.AllowUnreachable), MethodType.Getter)]
  [HarmonyPostfix]
  public static void AllowUnreachable_Postfix(WorkGiver_Scanner __instance, ref bool __result)
  {
    if (__instance is WorkGiver_RemoveRoof)
    {
      __result = true;
    }
  }

  [HarmonyPatch(typeof(WorkGiver_RemoveRoof), nameof(WorkGiver_RemoveRoof.HasJobOnCell))]
  [HarmonyPrefix]
  public static bool HasJobOnCell_Prefix(Pawn pawn, IntVec3 c, ref bool __result)
  {
    if (pawn == null || pawn.Map == null) return true;

    if (RoofBuildings.HasNonMinifiableRoofBuildingAt(pawn.Map, c))
    {
      __result = false;
      return false;
    }
    return true;
  }

  [HarmonyPatch(typeof(WorkGiver_RemoveRoof), nameof(WorkGiver_RemoveRoof.HasJobOnCell))]
  [HarmonyPostfix]
  public static void HasJobOnCell_Postfix(WorkGiver_RemoveRoof __instance, Pawn pawn, IntVec3 c, bool forced, ref bool __result)
  {
    if (!__result || pawn == null || pawn.Map == null) return;

    Danger maxDanger = __instance.MaxPathDanger(pawn);
    if (pawn.CanReach(c, __instance.PathEndMode, maxDanger)) return;

    if (!RoofReachUtility.CanReachRoofCell(pawn, c, maxDanger, forced))
    {
      JobFailReason.Is("NoPath".Translate());
      __result = false;
    }
  }

  [HarmonyPatch(typeof(WorkGiver_RemoveRoof), nameof(WorkGiver_RemoveRoof.JobOnCell))]
  [HarmonyPostfix]
  public static void JobOnCell_Postfix(WorkGiver_RemoveRoof __instance, Pawn pawn, IntVec3 c, bool forced, ref Job? __result)
  {
    if (__result == null || pawn == null || pawn.Map == null) return;

    Danger maxDanger = __instance.MaxPathDanger(pawn);
    if (pawn.CanReach(c, __instance.PathEndMode, maxDanger)) return;

    if (RoofReachUtility.TryFindStandCell(pawn, c, maxDanger, forced, out IntVec3 standCell))
    {
      __result.targetB = standCell;
    }
    else
    {
      __result = null;
    }
  }
}
