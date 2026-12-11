using HarmonyLib;
using Verse;

using SolarWeb.Stratum.MapComponents;
using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.Patches;

[HarmonyPatch(typeof(Building))]
public static class Building_Patch
{
  [HarmonyPatch(nameof(Building.SpawnSetup))]
  [HarmonyPostfix]
  public static void SpawnSetup_Postfix(Building __instance, Map map, bool respawningAfterLoad)
  {
    if (__instance == null || map == null || !RoofBuildings.BreachesAirtightness(__instance.def)) return;

    var tracker = RoofBuildingTracker.Get(map);
    if (tracker == null) return;

    tracker.RegisterAirtightnessBreacher(__instance);
    if (respawningAfterLoad)
    {
      map.GetComponent<VacuumComponent>()?.Dirty();
    }
    else
    {
      tracker.NotifyVacuumDirty(__instance.OccupiedRect());
    }
  }

  [HarmonyPatch(nameof(Building.DeSpawn))]
  [HarmonyPrefix]
  public static void DeSpawn_Prefix(Building __instance, out (Map? map, CellRect rect) __state)
  {
    __state = (null, default);
    if (__instance == null || !RoofBuildings.BreachesAirtightness(__instance.def)) return;

    var map = __instance.Map;
    if (map == null) return;

    __state = (map, __instance.OccupiedRect());
    RoofBuildingTracker.Get(map)?.DeregisterAirtightnessBreacher(__instance);
  }

  [HarmonyPatch(nameof(Building.DeSpawn))]
  [HarmonyPostfix]
  public static void DeSpawn_Postfix((Map? map, CellRect rect) __state)
  {
    if (__state.map == null) return;
    RoofBuildingTracker.Get(__state.map)?.NotifyVacuumDirty(__state.rect);
  }
}
