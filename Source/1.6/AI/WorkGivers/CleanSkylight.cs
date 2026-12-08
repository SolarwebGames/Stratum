using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

using SolarWeb.Stratum.MapComponents;
using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.AI.WorkGivers;

public class CleanSkylight : WorkGiver_Scanner
{
  public override PathEndMode PathEndMode => PathEndMode.Touch;

  public override bool AllowUnreachable => true;

  public override Danger MaxPathDanger(Pawn pawn)
  {
    return Danger.Deadly;
  }

  public override bool ShouldSkip(Pawn pawn, bool forced = false)
  {
    if (!Stratum.Settings.enableSkylightCoating) return true;
    var map = pawn.Map;
    if (map == null) return true;
    if (!forced && (map.weatherManager.RainRate > 0.1f || map.weatherManager.SnowRate > 0.1f)) return true;

    var dirt = map.GetComponent<SkylightCoating>();
    return dirt == null || dirt.ActiveSkylightCellsSet.Count == 0;
  }

  public override IEnumerable<IntVec3> PotentialWorkCellsGlobal(Pawn pawn)
  {
    var map = pawn.Map;
    if (map == null || !Stratum.Settings.enableSkylightCoating) return System.Array.Empty<IntVec3>();
    if (map.weatherManager.RainRate > 0.1f || map.weatherManager.SnowRate > 0.1f) return System.Array.Empty<IntVec3>();

    var dirt = map.GetComponent<SkylightCoating>();
    var home = map.areaManager?.Home;
    if (dirt == null || home == null) return System.Array.Empty<IntVec3>();

    var skylights = dirt.ActiveSkylightCellsSet;
    if (skylights.Count == 0) return System.Array.Empty<IntVec3>();

    List<IntVec3>? results = null;
    var indices = map.cellIndices;
    foreach (int idx in skylights)
    {
      if (!home[idx]) continue;
      if (dirt.GetCoatingOpacity(idx) > SkylightCoating.CleanThreshold)
      {
        results ??= [];
        results.Add(indices.IndexToCell(idx));
      }
    }

    return results ?? (IEnumerable<IntVec3>)System.Array.Empty<IntVec3>();
  }

  public override bool HasJobOnCell(Pawn pawn, IntVec3 cell, bool forced = false)
  {
    var map = pawn.Map;
    if (map == null) return false;

    if (pawn.Faction == Faction.OfPlayer && !map.areaManager.Home[cell] && !forced)
    {
      JobFailReason.Is("NotInHomeArea".Translate());
      return false;
    }

    if (!forced && (map.weatherManager.RainRate > 0.1f || map.weatherManager.SnowRate > 0.1f))
    {
      return false;
    }

    var dirt = map.GetComponent<SkylightCoating>();
    if (dirt == null)
    {
      return false;
    }

    if (dirt.GetCoatingOpacity(cell) <= SkylightCoating.CleanThreshold)
    {
      return false;
    }

    var roof = map.roofGrid.RoofAt(cell);
    if (roof == null)
    {
      return false;
    }

    if (!Stats.RoofStatCache.IsSkylight(roof))
    {
      return false;
    }

    if (!pawn.CanReserve(cell, 1, -1, null, forced))
    {
      return false;
    }

    if (!RoofReachUtility.CanReachRoofCell(pawn, cell, Danger.Deadly, forced))
    {
      JobFailReason.Is("NoPath".Translate());
      return false;
    }

    return true;
  }

  public override Job? JobOnCell(Pawn pawn, IntVec3 cell, bool forced = false)
  {
    if (!RoofReachUtility.TryFindStandCell(pawn, cell, Danger.Deadly, forced, out IntVec3 standCell))
    {
      return null;
    }
    return JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("SolarWeb-Stratum-CleanSkylight"), cell, standCell);
  }
}
