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

  public override IEnumerable<IntVec3> PotentialWorkCellsGlobal(Pawn pawn)
  {
    var map = pawn.Map;
    if (map == null) yield break;

    if (map.weatherManager.RainRate > 0.1f || map.weatherManager.SnowRate > 0.1f) yield break;

    var dirt = map.GetComponent<SkylightCoating>();
    if (dirt == null) yield break;

    foreach (var cell in map.areaManager.Home.ActiveCells)
    {
      var roof = map.roofGrid.RoofAt(cell);
      if (roof != null && Stats.RoofStatCache.IsSkylight(roof))
      {
        if (dirt.GetCoatingOpacity(cell) > SkylightCoating.CleanThreshold)
        {
          yield return cell;
        }
      }
    }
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
