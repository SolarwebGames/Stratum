using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

using SolarWeb.Stratum.MapComponents;
using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.Patches;

[HarmonyPatch]
public static class Vacuum_Patch
{
  [HarmonyPatch(typeof(Room), nameof(Room.ExposedToSpace), MethodType.Getter)]
  [HarmonyPostfix]
  public static void ExposedToSpace_Postfix(Room __instance, ref bool __result)
  {
    if (__result || __instance == null) return;

    var map = __instance.Map;
    if (map == null || AtmosphereUtility.GetExteriorVacuum(map) <= 0f) return;

    if (RoofBuildingTracker.RoomHasAirtightnessBreacher(map, __instance))
    {
      __result = true;
    }
  }

  [HarmonyPatch(typeof(District), nameof(District.ExposedVacuumCount))]
  [HarmonyPostfix]
  public static void ExposedVacuumCount_Postfix(District __instance, int threshold, ref int __result)
  {
    if (__result >= threshold || __instance == null) return;

    var map = __instance.Map;
    if (map == null || AtmosphereUtility.GetExteriorVacuum(map) <= 0f) return;

    int breachers = RoofBuildingTracker.CountDistrictAirtightnessBreachers(map, __instance);
    if (breachers > 0)
    {
      __result = Mathf.Min(threshold, __result + breachers);
    }
  }

  [HarmonyPatch(typeof(VacuumComponent), "HasDirectPathToVacuum")]
  [HarmonyPostfix]
  // `warning` must match vanilla's `out HashSet<IntVec3> warning`: Harmony binds by name and refuses
  // (aborting the whole PatchAll) a by-ref parameter of a different type.
  public static void HasDirectPathToVacuum_Postfix(Room room, ref HashSet<IntVec3> warning, ref bool __result)
  {
    if (__result || room == null || room.TouchesMapEdge) return;

    var map = room.Map;
    if (map == null || AtmosphereUtility.GetExteriorVacuum(map) <= 0f) return;

    if (RoofBuildingTracker.RoomHasAirtightnessBreacher(map, room))
    {
      __result = true;
      // The cells vanilla flags in its vacuum-leak overlay: here, the breaching roof buildings.
      warning = [];
      foreach (var cell in room.Cells)
      {
        if (RoofBuildingTracker.CellHasAirtightnessBreacher(map, cell)) warning.Add(cell);
      }
    }
  }

  [HarmonyPatch(typeof(VacuumUtility), nameof(VacuumUtility.IsRoomAirtight))]
  [HarmonyPostfix]
  public static void IsRoomAirtight_Postfix(Room room, ref bool __result)
  {
    if (!__result || room == null) return;

    var map = room.Map;
    if (map == null) return;

    if (RoofBuildingTracker.RoomHasAirtightnessBreacher(map, room))
    {
      __result = false;
    }
  }
}
