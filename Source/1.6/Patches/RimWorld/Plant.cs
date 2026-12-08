using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using SolarWeb.Stratum.ThingComps;
using SolarWeb.Stratum.MapComponents;

namespace SolarWeb.Stratum.Patches;

[HarmonyPatch(typeof(Plant))]
public static class Plant_Patch
{
  private static readonly ConditionalWeakTable<Map, GrowthBoosterTracker> trackerCache = new();

  private static GrowthBoosterTracker? TrackerFor(Map map)
  {
    if (trackerCache.TryGetValue(map, out var tracker)) return tracker;

    var resolved = map.GetComponent<GrowthBoosterTracker>();
    if (resolved != null) trackerCache.Add(map, resolved);
    return resolved;
  }

  private static GrowthBooster? FindBestBooster(Plant plant, out float bestFactor)
  {
    bestFactor = 1f;
    var map = plant.Map;
    if (map == null || !plant.Spawned) return null;

    var tracker = TrackerFor(map);
    if (tracker == null) return null;

    var list = tracker.boostersList;
    int count = list.Count;
    if (count == 0) return null;

    IntVec3 plantPos = plant.Position;
    Room? plantRoom = null;
    bool resolvedPlantRoom = false;
    GrowthBooster? bestBooster = null;

    for (int i = 0; i < count; i++)
    {
      var booster = list[i];
      if (!booster.IsActive) continue;

      var props = booster.Props;
      if (props == null || props.growthRateFactor <= bestFactor) continue;

      IntVec3 boosterPos = booster.parent.Position;
      int dx = plantPos.x - boosterPos.x;
      int dz = plantPos.z - boosterPos.z;
      float radius = props.radius;
      if (dx * dx + dz * dz > radius * radius) continue;

      if (props.roomRestricted)
      {
        if (!resolvedPlantRoom)
        {
          plantRoom = plant.GetRoom();
          resolvedPlantRoom = true;
        }
        if (plantRoom == null || booster.parent.GetRoom() != plantRoom) continue;
      }

      bestFactor = props.growthRateFactor;
      bestBooster = booster;
    }

    return bestBooster;
  }

  [HarmonyPatch(nameof(Plant.GrowthRate), MethodType.Getter)]
  [HarmonyPostfix]
  public static void GrowthRate_Postfix(Plant __instance, ref float __result)
  {
    if (__result <= 0f) return;

    if (FindBestBooster(__instance, out float bestFactor) != null)
    {
      __result *= bestFactor;
    }
  }

  [HarmonyPatch(nameof(Plant.GrowthRateCalcDesc), MethodType.Getter)]
  [HarmonyPostfix]
  public static void GrowthRateCalcDesc_Postfix(Plant __instance, ref string __result)
  {
    var bestBooster = FindBestBooster(__instance, out float bestFactor);
    if (bestBooster != null)
    {
      string label = bestBooster.parent.LabelCap;
      float percentage = (bestFactor - 1f) * 100f;
      string entry = $"{label}: +{percentage:F0}%";

      if (string.IsNullOrEmpty(__result))
      {
        __result = entry;
      }
      else
      {
        __result += $"\n{entry}";
      }
    }
  }
}
