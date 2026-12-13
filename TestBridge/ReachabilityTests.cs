using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

using SolarWeb.RimTestBridge.Testing;
using SolarWeb.Stratum.MapComponents;
using SolarWeb.Stratum.Things;
using SolarWeb.Stratum.Utilities;
using Givers = SolarWeb.Stratum.AI.WorkGivers;
using StratumDesignations = SolarWeb.Stratum.DefOf.DesignationDefOf;
using StratumRoofs = SolarWeb.Stratum.DefOf.RoofDefOf;

namespace SolarWeb.Stratum.TestBridge;

/// <summary>
/// 0.13.16: colonists reported "No Path" for roof work over room corner walls. The colonist is
/// sealed in a 3x3 room; the roof cell over the room's corner wall is reachable only diagonally,
/// which vanilla's Touch path end mode refuses because both cardinal neighbours are walls.
/// </summary>
public sealed class ReachabilityTests
{
  private Arena a = null!;
  private Pawn pawn = null!;
  private IntVec3 corner;
  private IntVec3 stand;
  private RoofDef shingle = null!;
  private static RoofDef Shingle => Arena.RoofDef("SolarWeb-Stratum-RoofShingle");

  private void CornerRoom(BridgeTestContext t, RoofDef? cornerRoof, ThingDef? stuff = null)
  {
    a = Arena.Claim(t.RequireMap, 8);
    shingle = Arena.RoofDef("SolarWeb-Stratum-RoofShingle");
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 3, 3), shingle, ThingDefOf.Steel);
    corner = interior.Min + new IntVec3(-1, 0, -1);
    stand = interior.Min;
    a.Roof(corner, cornerRoof, stuff);
    foreach (var c in interior.ExpandedBy(1)) a.Home(c);
    pawn = a.Colonist(interior.CenterCell);
    a.Settle();

    t.Assert(corner.GetEdifice(a.Map) is Building { def: var d } && d == ThingDefOf.Wall, "the corner cell is a wall");
    t.Assert(!pawn.CanReach(corner, PathEndMode.Touch, Danger.Deadly), "precondition: vanilla Touch cannot reach the corner diagonally");
    t.Assert(RoofReachUtility.TryFindStandCell(pawn, corner, Danger.Deadly, false, out var found), "RoofReachUtility finds a stand cell for the corner");
    t.AreEqual(stand, found, "the stand cell is the diagonal room corner");
  }

  [BridgeTestTearDown]
  public void TearDown(BridgeTestContext t) => Arena.DisposeLive();

  private void AssertJobUsesStandCell(BridgeTestContext t, Job? job, string what)
  {
    t.NotNull(job, $"{what}: the work giver returns a job instead of No Path");
    t.AreEqual(stand, job!.targetB.Cell, $"{what}: the job stands on the diagonal cell");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 6000)]
  public IEnumerator RemoveRoof_OverCornerWall(BridgeTestContext t)
  {
    CornerRoom(t, Shingle, ThingDefOf.Steel);
    a.Map.areaManager.NoRoof[corner] = true;
    var giver = Arena.Giver<WorkGiver_RemoveRoof>();
    t.Assert(giver.AllowUnreachable, "the remove-roof scanner accepts cells vanilla thinks are unreachable");
    t.Assert(giver.HasJobOnCell(pawn, corner, forced: true), "the remove-roof work giver has a job on the corner");
    var job = giver.JobOnCell(pawn, corner, forced: true);
    AssertJobUsesStandCell(t, job, "remove roof");

    Arena.Order(pawn, job!);
    yield return t.Until(() => !a.Map.roofGrid.Roofed(corner), 5000, "the corner roof is removed");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 6000)]
  public IEnumerator BuildRoof_OverCornerWall(BridgeTestContext t)
  {
    CornerRoom(t, null);
    var frame = PlaceFrame(corner, withMaterials: true);
    t.Assert(frame.IsCompleted(), "the frame has all its materials");

    var job = Arena.Giver<Givers.BuildCustomRoof>().JobOnThing(pawn, frame, forced: true);
    AssertJobUsesStandCell(t, job, "build roof");

    Arena.Order(pawn, job!);
    yield return t.Until(() => a.Map.roofGrid.RoofAt(corner) == shingle, 5000, "the corner roof is built");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 6000)]
  public IEnumerator DeliverRoofIngredients_OverCornerWall(BridgeTestContext t)
  {
    CornerRoom(t, null);
    var frame = PlaceFrame(corner, withMaterials: false);
    foreach (var cost in frame.TotalMaterialCost())
    {
      var stack = ThingMaker.MakeThing(cost.thingDef);
      stack.stackCount = cost.count;
      GenPlace.TryPlaceThing(stack, stand + new IntVec3(2, 0, 0), a.Map, ThingPlaceMode.Near);
      a.Track(stack);
    }

    var job = Arena.Giver<Givers.DeliverRoofIngredients>().JobOnThing(pawn, frame, forced: true);
    t.NotNull(job, "the hauling work giver returns a job instead of No Path");

    Arena.Order(pawn, job!);
    yield return t.Until(() => frame.HasAllMaterials(), 5000, "the corner frame receives its materials");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 6000)]
  public IEnumerator RepairRoof_OverCornerWall(BridgeTestContext t)
  {
    CornerRoom(t, Shingle, ThingDefOf.Steel);
    var grid = a.Map.GetComponent<RoofIntegrityGrid>();
    grid.SetHitPoints(corner, (short)(grid.GetMaxHitPoints(corner) / 2));
    t.Assert(grid.IsDamaged(corner), "the corner roof is damaged");

    var giver = Arena.Giver<Givers.RepairCustomRoof>();
    t.Assert(giver.HasJobOnCell(pawn, corner, forced: true), "the repair work giver has a job on the corner");
    var job = giver.JobOnCell(pawn, corner, forced: true);
    AssertJobUsesStandCell(t, job, "repair roof");

    Arena.Order(pawn, job!);
    yield return t.Until(Arena.LoggingJobs(t, pawn, () => !grid.IsDamaged(corner), () => $"hp {grid.GetHitPoints(corner)}/{grid.GetMaxHitPoints(corner)}"), 5000, "the corner roof is repaired");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 12000)]
  public IEnumerator SmoothRoof_OverCornerWall(BridgeTestContext t)
  {
    CornerRoom(t, RoofDefOf.RoofRockThin);
    a.Map.designationManager.AddDesignation(new Designation(corner, StratumDesignations.SmoothRoof));

    var giver = Arena.Giver<Givers.SmoothRoof>();
    t.Assert(giver.HasJobOnCell(pawn, corner, forced: true), "the smoothing work giver has a job on the corner");
    var job = giver.JobOnCell(pawn, corner, forced: true);
    AssertJobUsesStandCell(t, job, "smooth roof");

    Arena.Order(pawn, job!);
    yield return t.Until(() => a.Map.roofGrid.RoofAt(corner) == StratumRoofs.RoofThinRockSmoothed, 11000, "the corner roof is smoothed");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 6000)]
  public IEnumerator CleanSkylight_OverCornerWall(BridgeTestContext t)
  {
    CornerRoom(t, StratumRoofs.RoofGlass);
    a.ClearWeather();
    var coating = a.Map.GetComponent<SkylightCoating>();
    coating.SetDirtLevel(corner, 0.8f);
    t.Assert(coating.GetCoatingOpacity(corner) > SkylightCoating.CleanThreshold, "the corner skylight is dirty");

    var giver = Arena.Giver<Givers.CleanSkylight>();
    t.Assert(giver.HasJobOnCell(pawn, corner, forced: true), "the cleaning work giver has a job on the corner");
    var job = giver.JobOnCell(pawn, corner, forced: true);
    AssertJobUsesStandCell(t, job, "clean skylight");

    Arena.Order(pawn, job!);
    yield return t.Until(() => coating.GetCoatingOpacity(corner) <= SkylightCoating.CleanThreshold, 5000, "the corner skylight is cleaned");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 6000)]
  public IEnumerator CleanSkylight_OverHydroponicsBasins(BridgeTestContext t)
  {
    a = Arena.Claim(t.RequireMap, 10);
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 4, 5), StratumRoofs.RoofGlass);
    for (int dx = 0; dx < 3; dx++)
    {
      a.Spawn("HydroponicsBasin", new IntVec3(interior.minX + dx, 0, interior.minZ + 1), rot: Rot4.North);
    }
    foreach (var c in interior) a.Home(c);
    pawn = a.Colonist(new IntVec3(interior.maxX, 0, interior.maxZ));
    a.ClearWeather();
    a.Settle();

    var target = new IntVec3(interior.minX + 1, 0, interior.minZ + 1);
    t.Assert(!target.Standable(a.Map), "precondition: hydroponics basin cell is not Standable");
    t.Assert(target.WalkableBy(a.Map, pawn), "precondition: hydroponics basin cell is walkable");
    foreach (var offset in GenAdj.AdjacentCells)
    {
      t.Assert(!(target + offset).Standable(a.Map), "precondition: no adjacent cell is Standable");
    }

    var coating = a.Map.GetComponent<SkylightCoating>();
    coating.SetDirtLevel(target, 0.8f);
    t.Assert(coating.GetCoatingOpacity(target) > SkylightCoating.CleanThreshold, "the skylight over the hydroponics basin is dirty");

    var giver = Arena.Giver<Givers.CleanSkylight>();
    t.Assert(giver.HasJobOnCell(pawn, target, forced: true), "the cleaning work giver has a job over the hydroponics basin");
    var job = giver.JobOnCell(pawn, target, forced: true);
    t.NotNull(job, "clean skylight over hydroponics basin returns a job instead of No Path");

    Arena.Order(pawn, job!);
    yield return t.Until(() => coating.GetCoatingOpacity(target) <= SkylightCoating.CleanThreshold, 5000, "the skylight over the hydroponics basin is cleaned");
  }


  private RoofFrame PlaceFrame(IntVec3 cell, bool withMaterials)
  {
    var map = a.Map;
    var tracker = map.GetComponent<RoofConstructionTracker>();
    tracker.AddRecord(cell, shingle, 200f, ThingDefOf.Steel);
    a.OnDispose(() => tracker.RemoveRecordInternal(cell));
    var frame = (RoofFrame)ThingMaker.MakeThing(SolarWeb.Stratum.DefOf.ThingDefOf.RoofFrame);
    frame.targetRoofDef = shingle;
    frame.targetRoofStuff = ThingDefOf.Steel;
    frame.SetFaction(Faction.OfPlayer);
    GenSpawn.Spawn(frame, cell, map);
    a.Track(frame);
    if (withMaterials)
    {
      foreach (var cost in frame.TotalMaterialCost())
      {
        var stack = ThingMaker.MakeThing(cost.thingDef);
        stack.stackCount = cost.count;
        frame.resourceContainer.TryAdd(stack);
      }
    }
    return frame;
  }
}
