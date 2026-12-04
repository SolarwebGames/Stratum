using System.Collections.Generic;
using Verse;
using SolarWeb.Stratum.Hooks;
using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.MapComponents;

public class RoofBuildingTracker : MapComponent
{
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

  public RoofBuildingTracker(Map map) : base(map)
  {
  }

  public override void FinalizeInit()
  {
    base.FinalizeInit();
    var registry = MapHookRegistry.Get(map);
    if (registry != null)
    {
      registry.Register<MapHookRegistry.RoofChangedHandler>(MapHookRegistry.HookId.RoofChanged, OnRoofChanged);
    }
  }

  public override void MapRemoved()
  {
    base.MapRemoved();
    pendingRoofLoss.Clear();
    ThingComps.PowerPlantSolarRooftop.ClearCacheForMap(map);
    var registry = MapHookRegistry.Get(map);
    if (registry != null)
    {
      registry.Unregister<MapHookRegistry.RoofChangedHandler>(MapHookRegistry.HookId.RoofChanged, OnRoofChanged);
    }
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
