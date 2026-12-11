using System.Collections.Generic;
using Verse;
using SolarWeb.Stratum.Hooks;
using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.MapComponents;

public class RoofBuildingTracker : MapComponent
{
  private static readonly Dictionary<Map, RoofBuildingTracker> cache = [];

  private bool lastShowRoofBuildings;
  private bool lastIsPlacingOrDesignating;
  private bool lastShowRoofOverlay;

  /// <summary>
  /// Roof buildings whose roof is gone, waiting to be uninstalled or destroyed.
  /// </summary>
  /// <remarks>
  /// Filled from the <c>RoofGrid.SetRoof</c> hook and drained a step later. Acting inline would
  /// destroy buildings while roof collapse is still iterating its own cell buffer, which can feed
  /// new cells back into the collapse it is in the middle of resolving.
  /// </remarks>
  private readonly List<RoofBuildings.PendingRoofLoss> pendingRoofLoss = [];

  private readonly List<Thing> airtightnessBreachers = [];
  private readonly HashSet<Thing> airtightnessBreacherSet = [];

  public bool HasAirtightnessBreachers => airtightnessBreachers.Count > 0;

  public static RoofBuildingTracker? Get(Map? map)
  {
    if (map == null) return null;
    if (cache.TryGetValue(map, out var tracker))
    {
      return tracker;
    }
    tracker = map.GetComponent<RoofBuildingTracker>();
    if (tracker != null)
    {
      cache[map] = tracker;
    }
    return tracker;
  }

  public RoofBuildingTracker(Map map) : base(map)
  {
    cache[map] = this;
  }

  public override void FinalizeInit()
  {
    base.FinalizeInit();
    cache[map] = this;
    var registry = MapHookRegistry.Get(map);
    if (registry != null)
    {
      registry.Register<MapHookRegistry.RoofChangedHandler>(MapHookRegistry.HookId.RoofChanged, OnRoofChanged);
    }

    var buildings = map.listerThings?.ThingsInGroup(ThingRequestGroup.BuildingArtificial);
    if (buildings != null)
    {
      bool addedAny = false;
      for (int i = 0; i < buildings.Count; i++)
      {
        var b = buildings[i];
        if (b != null && b.Spawned && RoofBuildings.BreachesAirtightness(b.def))
        {
          if (airtightnessBreacherSet.Add(b))
          {
            airtightnessBreachers.Add(b);
            addedAny = true;
          }
        }
      }

      if (addedAny)
      {
        map.GetComponent<VacuumComponent>()?.Dirty();
      }
    }
  }

  public override void MapRemoved()
  {
    base.MapRemoved();
    cache.Remove(map);
    pendingRoofLoss.Clear();
    airtightnessBreachers.Clear();
    airtightnessBreacherSet.Clear();
    ThingComps.PowerPlantSolarRooftop.ClearCacheForMap(map);
    var registry = MapHookRegistry.Get(map);
    if (registry != null)
    {
      registry.Unregister<MapHookRegistry.RoofChangedHandler>(MapHookRegistry.HookId.RoofChanged, OnRoofChanged);
    }
  }

  public void RegisterAirtightnessBreacher(Thing thing)
  {
    if (thing == null) return;
    if (airtightnessBreacherSet.Add(thing))
    {
      airtightnessBreachers.Add(thing);
    }
  }

  public void DeregisterAirtightnessBreacher(Thing thing)
  {
    if (thing == null) return;
    if (airtightnessBreacherSet.Remove(thing))
    {
      airtightnessBreachers.Remove(thing);
    }
  }

  public void NotifyVacuumDirty(CellRect rect)
  {
    map.GetComponent<VacuumComponent>()?.Dirty();

    if (map.regionAndRoomUpdater == null || !map.regionAndRoomUpdater.Enabled) return;

    Room? lastRoom = null;
    foreach (var cell in rect)
    {
      if (!cell.InBounds(map)) continue;
      var room = cell.GetRoom(map);
      if (room != null && room != lastRoom)
      {
        room.Notify_RoofChanged();
        lastRoom = room;
      }
    }
  }

  public bool RoomHasAirtightnessBreacher(Room? room)
  {
    if (room == null || airtightnessBreachers.Count == 0) return false;

    for (int i = 0; i < airtightnessBreachers.Count; i++)
    {
      var thing = airtightnessBreachers[i];
      if (thing == null || !thing.Spawned || thing.Map != map) continue;

      if (thing.def.size == IntVec2.One)
      {
        if (thing.Position.GetRoom(map) == room) return true;
      }
      else
      {
        foreach (var cell in thing.OccupiedRect())
        {
          if (cell.InBounds(map) && cell.GetRoom(map) == room) return true;
        }
      }
    }

    return false;
  }

  public int CountDistrictAirtightnessBreachers(District? district)
  {
    if (district == null || airtightnessBreachers.Count == 0) return 0;

    int count = 0;
    for (int i = 0; i < airtightnessBreachers.Count; i++)
    {
      var thing = airtightnessBreachers[i];
      if (thing == null || !thing.Spawned || thing.Map != map) continue;

      if (thing.def.size == IntVec2.One)
      {
        if (thing.Position.GetDistrict(map) == district) count++;
      }
      else
      {
        foreach (var cell in thing.OccupiedRect())
        {
          if (cell.InBounds(map) && cell.GetDistrict(map) == district) count++;
        }
      }
    }

    return count;
  }

  public bool CellHasAirtightnessBreacher(IntVec3 cell)
  {
    if (airtightnessBreachers.Count == 0) return false;

    for (int i = 0; i < airtightnessBreachers.Count; i++)
    {
      var thing = airtightnessBreachers[i];
      if (thing == null || !thing.Spawned || thing.Map != map) continue;

      if (thing.def.size == IntVec2.One)
      {
        if (thing.Position == cell) return true;
      }
      else if (thing.OccupiedRect().Contains(cell))
      {
        return true;
      }
    }

    return false;
  }

  public static bool RoomHasAirtightnessBreacher(Map? map, Room? room)
  {
    return Get(map)?.RoomHasAirtightnessBreacher(room) == true;
  }

  public static int CountDistrictAirtightnessBreachers(Map? map, District? district)
  {
    return Get(map)?.CountDistrictAirtightnessBreachers(district) ?? 0;
  }

  public static bool CellHasAirtightnessBreacher(Map? map, IntVec3 cell)
  {
    return Get(map)?.CellHasAirtightnessBreacher(cell) == true;
  }

  private void OnRoofChanged(Map m, IntVec3 cell, RoofDef? oldRoof, RoofDef? newRoof)
  {
    if (m != map) return;
    if (newRoof == null)
    {
      // Decided now, while isDeconstructingRoof still describes the cause; applied later.
      RoofBuildings.CollectRoofLoss(map, cell, pendingRoofLoss);
    }
  }

  private void DrainPendingRoofLoss()
  {
    if (pendingRoofLoss.Count == 0) return;

    // Applying an entry can queue more (a collapse cascading outward), so drain from the front
    // until the list settles rather than snapshotting the count.
    for (int i = 0; i < pendingRoofLoss.Count; i++)
    {
      RoofBuildings.ApplyRoofLoss(pendingRoofLoss[i]);
    }
    pendingRoofLoss.Clear();
  }

  public override void MapComponentTick()
  {
    base.MapComponentTick();
    DrainPendingRoofLoss();
  }

  public override void MapComponentUpdate()
  {
    // Roof changes can happen while the game is paused, where no tick will come to drain them.
    DrainPendingRoofLoss();

    bool showOverlay = Find.PlaySettings != null && Find.PlaySettings.showRoofOverlay;
    bool showBuildings = RoofBuildings.showRoofBuildings;
    bool isPlacing = RoofBuildings.IsPlacingOrDesignatingRoofs(map);

    if (showOverlay != lastShowRoofOverlay || showBuildings != lastShowRoofBuildings || isPlacing != lastIsPlacingOrDesignating)
    {
      lastShowRoofOverlay = showOverlay;
      lastShowRoofBuildings = showBuildings;
      lastIsPlacingOrDesignating = isPlacing;

      RoofBuildings.DirtyAllRoofBuildingCells(map);
    }
  }
}
