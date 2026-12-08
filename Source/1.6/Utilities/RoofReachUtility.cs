using System;
using RimWorld;
using Verse;
using Verse.AI;

namespace SolarWeb.Stratum.Utilities;

/// <summary>
/// Reachability helpers for roof work that may target cells over room or cave corner walls, where
/// RimWorld's <see cref="PathEndMode.Touch"/> and <see cref="PathEndMode.ClosestTouch"/> reject
/// diagonal access when both cardinal neighbors are impassable.
/// </summary>
public static class RoofReachUtility
{
  public static bool CanReachRoofCell(Pawn pawn, IntVec3 targetCell, Danger maxDanger, bool forced)
  {
    return TryFindStandCell(pawn, targetCell, maxDanger, forced, out _);
  }

  public static bool TryFindStandCell(Pawn pawn, IntVec3 targetCell, Danger maxDanger, bool forced, out IntVec3 standCell)
  {
    standCell = IntVec3.Invalid;
    if (pawn == null || pawn.Map == null || !targetCell.InBounds(pawn.Map)) return false;
    Map map = pawn.Map;

    if (IsValidStandCell(pawn, map, targetCell, maxDanger, forced))
    {
      standCell = targetCell;
      return true;
    }

    IntVec3 best = IntVec3.Invalid;
    int bestScore = int.MaxValue;
    for (int i = 0; i < 8; i++)
    {
      IntVec3 adj = targetCell + GenAdj.AdjacentCells[i];
      if (!IsValidStandCell(pawn, map, adj, maxDanger, forced)) continue;

      int distSq = (adj - pawn.Position).LengthHorizontalSquared;
      // Prefer cardinal over diagonal at equal distance, while still allowing diagonal corner access.
      int score = distSq * 2 + (i >= 4 ? 1 : 0);
      if (score < bestScore)
      {
        bestScore = score;
        best = adj;
      }
    }

    if (best.IsValid)
    {
      standCell = best;
      return true;
    }

    return false;
  }

  public static Toil MakeGotoRoofCellToil(Func<IntVec3> getTargetCell, Danger maxDanger = Danger.Deadly)
  {
    Toil toil = ToilMaker.MakeToil("GotoRoofCell");
    toil.initAction = () =>
    {
      Pawn actor = toil.actor;
      IntVec3 targetCell = getTargetCell();
      bool forced = actor.CurJob?.playerForced ?? false;

      if (actor.Position.AdjacentTo8WayOrInside(targetCell))
      {
        actor.pather.StopDead();
        actor.jobs.curDriver.ReadyForNextToil();
        return;
      }

      if (TryFindStandCell(actor, targetCell, maxDanger, forced, out IntVec3 standCell))
      {
        actor.pather.StartPath(standCell, PathEndMode.OnCell);
      }
      else
      {
        actor.jobs.EndCurrentJob(JobCondition.Incompletable);
      }
    };
    toil.defaultCompleteMode = ToilCompleteMode.PatherArrival;
    return toil;
  }

  private static bool IsValidStandCell(Pawn pawn, Map map, IntVec3 c, Danger maxDanger, bool forced)
  {
    return c.InBounds(map)
      && c.Standable(map)
      && (forced || !c.IsForbidden(pawn))
      && pawn.CanReach(c, PathEndMode.OnCell, maxDanger);
  }
}
