using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

using SolarWeb.Stratum.Things;
using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.AI.WorkGivers;

public class DeliverRoofIngredients : WorkGiver_Scanner
{
  private const float NearbyStackScanRadius = 5f;
  private const float NearbyNeederScanRadius = 8f;

  // Main-thread scratch buffers and cached stack validator to avoid per-cycle GC allocations.
  private static readonly List<Thing> tmpStacks = [];
  private static readonly List<RoofFrame> tmpNearbyNeeders = [];
  private static Pawn? activeSearchPawn;
  private static readonly Predicate<Thing> StackValidator =
    r => activeSearchPawn != null && !r.IsForbidden(activeSearchPawn) && activeSearchPawn.CanReserve(r);

  public override PathEndMode PathEndMode => PathEndMode.ClosestTouch;

  public override bool AllowUnreachable => true;

  public override ThingRequest PotentialWorkThingRequest
    => ThingRequest.ForDef(DefOf.ThingDefOf.RoofFrame);

  public override bool ShouldSkip(Pawn pawn, bool forced = false)
    => pawn.Map.listerThings.ThingsOfDef(DefOf.ThingDefOf.RoofFrame).NullOrEmpty();

  public override Job? JobOnCell(Pawn pawn, IntVec3 cell, bool forced = false)
  {
    var frame = cell.GetFirstThing<RoofFrame>(pawn.Map);
    if (frame == null) return null;
    return JobOnThing(pawn, frame, forced);
  }

  public override Job? JobOnThing(Pawn pawn, Thing t, bool forced = false)
  {
    if (t is not RoofFrame frame) return null;
    if (frame.Faction != pawn.Faction) return null;
    if (!pawn.CanReserve(frame, 1, -1, null, forced)) return null;
    if (!RoofReachUtility.CanReachRoofCell(pawn, frame.Position, Danger.Deadly, forced))
    {
      JobFailReason.Is("NoPath".Translate());
      return null;
    }
    if (frame.HasAllMaterials()) return null;

    var map = pawn.Map;
    var costs = frame.TotalMaterialCost();

    for (int c = 0; c < costs.Count; c++)
    {
      var cost = costs[c];
      int needed = frame.GetSpaceRemainingWithEnroute(cost.thingDef, pawn);
      if (needed <= 0) continue;

      if (!map.itemAvailability.ThingsAvailableAnywhere(cost.thingDef, needed, pawn))
      {
        JobFailReason.Is("MissingMaterials".Translate(cost.thingDef.label));
        continue;
      }

      Thing firstStack;
      activeSearchPawn = pawn;
      try
      {
        firstStack = GenClosest.ClosestThingReachable(
          pawn.Position, map,
          ThingRequest.ForDef(cost.thingDef),
          PathEndMode.ClosestTouch,
          TraverseParms.For(pawn),
          9999f,
          StackValidator);
      }
      finally
      {
        activeSearchPawn = null;
      }

      if (firstStack == null)
      {
        JobFailReason.Is("NoPath".Translate());
        continue;
      }

      tmpStacks.Clear();
      tmpNearbyNeeders.Clear();
      try
      {
        int carryCapacity = pawn.carryTracker.MaxStackSpaceEver(cost.thingDef);
        tmpStacks.Add(firstStack);
        int totalAvailable = Mathf.Min(firstStack.stackCount, carryCapacity);

        if (totalAvailable < carryCapacity)
        {
          foreach (var nearby in GenRadial.RadialDistinctThingsAround(
            firstStack.PositionHeld, firstStack.MapHeld, NearbyStackScanRadius, useCenter: false))
          {
            if (totalAvailable >= carryCapacity) break;
            if (nearby.def == cost.thingDef && GenAI.CanUseItemForWork(pawn, nearby))
            {
              tmpStacks.Add(nearby);
              totalAvailable += nearby.stackCount;
              totalAvailable = Mathf.Min(totalAvailable, carryCapacity);
            }
          }
        }

        int totalNeeded = needed;
        if (totalNeeded < totalAvailable)
        {
          foreach (var other in GenRadial.RadialDistinctThingsAround(
            frame.Position, map, NearbyNeederScanRadius, useCenter: false))
          {
            if (totalNeeded >= totalAvailable) break;
            if (other is not RoofFrame otherFrame || otherFrame == frame ||
                otherFrame.Faction != pawn.Faction || otherFrame.IsForbidden(pawn)) continue;

            if (!pawn.CanReserve(otherFrame, 1, -1, null, forced) ||
                !RoofReachUtility.CanReachRoofCell(pawn, otherFrame.Position, Danger.Deadly, forced)) continue;

            int otherNeeded = otherFrame.GetSpaceRemainingWithEnroute(cost.thingDef, pawn);
            if (otherNeeded <= 0) continue;
            tmpNearbyNeeders.Add(otherFrame);
            totalNeeded += otherNeeded;
          }
        }

        int maxPickUp = Mathf.Min(totalAvailable, totalNeeded);
        int toPickUp = 0;
        int keepCount = 0;
        for (int i = 0; i < tmpStacks.Count; i++)
        {
          toPickUp += tmpStacks[i].stackCount;
          if (toPickUp > maxPickUp) toPickUp = maxPickUp;
          keepCount = i + 1;
          if (toPickUp >= maxPickUp) break;
        }

        RoofFrame primaryNeeder = frame;
        int primaryIndex = -1;
        int bestDist = IntVec3Utility.ManhattanDistanceFlat(firstStack.Position, frame.Position);
        for (int i = 0; i < tmpNearbyNeeders.Count; i++)
        {
          RoofFrame candidate = tmpNearbyNeeders[i];
          int dist = IntVec3Utility.ManhattanDistanceFlat(firstStack.Position, candidate.Position);
          if (dist < bestDist)
          {
            bestDist = dist;
            primaryNeeder = candidate;
            primaryIndex = i;
          }
        }

        var job = JobMaker.MakeJob(DefOf.JobDefOf.DeliverRoofIngredients, firstStack, primaryNeeder);
        job.count = toPickUp;

        if (keepCount > 1)
        {
          var queueA = new List<LocalTargetInfo>(keepCount - 1);
          for (int i = 1; i < keepCount; i++)
          {
            queueA.Add(tmpStacks[i]);
          }
          job.targetQueueA = queueA;
        }

        if (tmpNearbyNeeders.Count > 0)
        {
          var queueB = new List<LocalTargetInfo>(tmpNearbyNeeders.Count);
          for (int i = 0; i < tmpNearbyNeeders.Count; i++)
          {
            queueB.Add(i == primaryIndex ? frame : tmpNearbyNeeders[i]);
          }
          job.targetQueueB = queueB;
        }

        return job;
      }
      finally
      {
        tmpStacks.Clear();
        tmpNearbyNeeders.Clear();
      }
    }

    return null;
  }
}
