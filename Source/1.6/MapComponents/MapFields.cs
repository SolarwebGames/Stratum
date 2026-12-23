using System.Runtime.CompilerServices;
using SolarWeb.Stratum.Hooks;
using Verse;

namespace SolarWeb.Stratum.MapComponents;

internal static class MapFields
{
  private sealed class Fields(Map map)
  {
    public readonly Map map = map;
    public MapHookRegistry? hookRegistry;
    public RoofBuildingTracker? buildingTracker;
    public SkylightCoating? coating;
    public RoofIntegrityGrid? integrityGrid;
    public GrowthBoosterTracker? growthBoosters;
  }

  private static ConditionalWeakTable<Map, Fields> fieldsByMap = new();
  private static Fields? lastUsed;

  internal static ref MapHookRegistry? HookRegistry(this Map map) => ref FieldsOf(map).hookRegistry;

  internal static ref RoofBuildingTracker? BuildingTracker(this Map map) => ref FieldsOf(map).buildingTracker;

  internal static ref SkylightCoating? CachedCoating(this Map map) => ref FieldsOf(map).coating;

  internal static ref RoofIntegrityGrid? CachedIntegrityGrid(this Map map) => ref FieldsOf(map).integrityGrid;

  internal static ref GrowthBoosterTracker? CachedGrowthBoosters(this Map map) => ref FieldsOf(map).growthBoosters;

  // The game can keep an emptied map after a save is loaded, and its entry with it.
  internal static void Clear()
  {
    fieldsByMap = new ConditionalWeakTable<Map, Fields>();
    lastUsed = null;
  }

  private static Fields FieldsOf(Map map)
  {
    var fields = lastUsed;
    if (fields != null && fields.map == map) return fields;

    fields = fieldsByMap.GetValue(map, static key => new Fields(key));
    lastUsed = fields;
    return fields;
  }
}
