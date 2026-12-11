using System.Collections;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

using SolarWeb.RimTestBridge.Testing;
using SolarWeb.Stratum.MapComponents;
using SolarWeb.Stratum.Things;
using Givers = SolarWeb.Stratum.AI.WorkGivers;
using StratumJobs = SolarWeb.Stratum.DefOf.JobDefOf;
using StratumRoles = SolarWeb.Stratum.DefOf.RoomRoleDefOf;
using StratumRoofs = SolarWeb.Stratum.DefOf.RoofDefOf;

namespace SolarWeb.Stratum.TestBridge;

/// <summary>
/// 0.13.16 performance work rewrote the roof hauling AI, Greenhouse Gazing, and the skylight
/// cleaning scan (aeroponics is covered in VacuumTests). These pin the behaviour the rewrites had
/// to keep.
/// </summary>
public static class PerformanceRegressionTests
{
  [BridgeTestTearDown]
  public static void TearDown(BridgeTestContext t) => Arena.DisposeLive();

  // ---- Roof ingredient hauling -------------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 8000)]
  public static IEnumerator DeliverRoofIngredients_FillsNearbyFrames(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 10);
    var map = a.Map;
    var shingle = Arena.RoofDef("SolarWeb-Stratum-RoofShingle");
    var tracker = map.GetComponent<RoofConstructionTracker>();
    var frames = new List<RoofFrame>();
    foreach (var c in new[] { a.At(6, 6), a.At(7, 6), a.At(6, 7) })
    {
      tracker.AddRecord(c, shingle, 200f, ThingDefOf.Steel);
      var cell = c;
      a.OnDispose(() => tracker.RemoveRecordInternal(cell));
      var frame = (RoofFrame)ThingMaker.MakeThing(SolarWeb.Stratum.DefOf.ThingDefOf.RoofFrame);
      frame.targetRoofDef = shingle;
      frame.targetRoofStuff = ThingDefOf.Steel;
      frame.SetFaction(Faction.OfPlayer);
      GenSpawn.Spawn(frame, c, map);
      a.Track(frame);
      frames.Add(frame);
    }
    var cost = frames[0].TotalMaterialCost();
    t.Assert(cost.Count > 0 && cost.All(c => c.count > 0), "a shingle roof frame needs materials");

    foreach (var need in cost)
    {
      var stack = ThingMaker.MakeThing(need.thingDef);
      stack.stackCount = need.count * frames.Count + 5;
      GenSpawn.Spawn(stack, a.At(2, 2), map);
      a.Track(stack);
    }
    var pawn = a.Colonist(a.At(3, 3));

    var giver = Arena.Giver<Givers.DeliverRoofIngredients>();
    t.Assert(!giver.ShouldSkip(pawn), "frames exist, so the giver does not skip");
    var job = giver.JobOnThing(pawn, frames[0], forced: true);
    t.NotNull(job, "the giver hauls materials to a frame");
    t.AreEqual(StratumJobs.DeliverRoofIngredients, job!.def, "job def");
    t.Assert(job.targetA.Thing is { } src && cost.Any(c => c.thingDef == src.def), "the job picks up a needed material");
    t.Assert(job.count > 0, "the job carries a positive count");

    // Run the colonist's own work loop over all three frames.
    Arena.Order(pawn, job);
    yield return t.Until(() => frames.All(f => f.HasAllMaterials()) || (pawn.CurJob?.def != StratumJobs.DeliverRoofIngredients && !TryNext()),
      7000, "all three frames receive their materials");
    t.Assert(frames.All(f => f.HasAllMaterials()), "every frame is fully supplied: " +
      string.Join(", ", frames.Select(f => $"{f.Position}:{(f.HasAllMaterials() ? "ok" : "short")}")));

    bool TryNext()
    {
      var next = frames.FirstOrDefault(f => !f.HasAllMaterials());
      if (next == null) return false;
      var j = giver.JobOnThing(pawn, next, forced: true);
      if (j == null) return false;
      Arena.Order(pawn, j);
      return true;
    }
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void DeliverRoofIngredients_SkipsWhenNoFrames(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 4);
    var pawn = a.Colonist(a.At(1, 1));
    bool anyFrames = a.Map.listerThings.ThingsOfDef(SolarWeb.Stratum.DefOf.ThingDefOf.RoofFrame).Any();
    t.AreEqual(!anyFrames, Arena.Giver<Givers.DeliverRoofIngredients>().ShouldSkip(pawn), "the giver skips exactly when the map has no frames");
  }

  // ---- Greenhouse gazing -------------------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum)]
  public static void GreenhouseGaze_PicksSkylitCellsAndJoinsCompanions(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 10);
    var map = a.Map;
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 6, 6), StratumRoofs.RoofGlass);
    var zone = new Zone_Growing(map.zoneManager);
    map.zoneManager.RegisterZone(zone);
    a.OnDispose(() => { if (zone.cells.Count > 0 || map.zoneManager.AllZones.Contains(zone)) zone.Delete(false); });
    var bed = new CellRect(interior.minX, interior.minZ, 6, 2);
    foreach (var c in bed) zone.AddCell(c);
    var plants = bed.Cells.Take(4).Select(c => a.Spawn<Plant>(ThingDefOf.Plant_Potato, c)).ToList();

    var room = interior.CenterCell.GetRoom(map);
    room.Notify_RoofChanged();
    t.AreEqual(StratumRoles.Greenhouse, room.Role, "a skylit room with a growing zone is a greenhouse");

    var giverDef = DefDatabase<JoyGiverDef>.AllDefs.FirstOrDefault(d => d.Worker is JoyGivers.GreenhouseGaze);
    t.NotNull(giverDef, "the Greenhouse Gazing joy giver is loaded");
    var joy = giverDef!.Worker;

    var gazer = a.Colonist(interior.CenterCell + new IntVec3(0, 0, 2));
    if (gazer.story?.traits?.HasTrait(TraitDefOf.Undergrounder) == true)
      gazer.story.traits.RemoveTrait(gazer.story.traits.GetTrait(TraitDefOf.Undergrounder));

    for (int i = 0; i < 20; i++)
    {
      var job = joy.TryGiveJob(gazer);
      t.NotNull(job, "a colonist can gaze in the greenhouse");
      IntVec3 c = job!.targetA.Cell;
      t.Assert(c.GetRoom(map) == room, $"gaze cell {c} is in the greenhouse");
      t.Assert(c.Standable(map), $"gaze cell {c} is standable");
      t.Assert(!c.GetThingList(map).Any(th => th is Building or Plant), $"gaze cell {c} is unoccupied");
      t.Assert(map.roofGrid.RoofAt(c) == StratumRoofs.RoofGlass, $"gaze cell {c} is under the skylight");
    }

    // A companion joins next to someone already gazing.
    var first = joy.TryGiveJob(gazer)!;
    Arena.Order(gazer, first);
    var companion = a.Colonist(interior.CenterCell + new IntVec3(1, 0, 2));
    if (companion.story?.traits?.HasTrait(TraitDefOf.Undergrounder) == true)
      companion.story.traits.RemoveTrait(companion.story.traits.GetTrait(TraitDefOf.Undergrounder));
    var join = joy.TryGiveJob(companion);
    t.NotNull(join, "a second colonist gets a gazing job");
    t.Assert(join!.targetA.Cell.AdjacentToCardinal(gazer.Position), $"the companion lies next to the gazer ({join.targetA.Cell} vs {gazer.Position})");

    // No plants: no gazing.
    gazer.jobs.StopAll();
    foreach (var p in plants) p.Destroy();
    zone.Delete(false);
    room = interior.CenterCell.GetRoom(map);
    room.Notify_RoofChanged();
    t.Assert(!room.ContainedAndAdjacentThings.Any(th => th is Plant && th.GetRoom() == room), "the room has no plants left");
    t.Assert(joy.TryGiveJob(gazer) == null, "no greenhouse with plants means no gazing job");
  }

  // ---- Skylight cleaning scan --------------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 4000)]
  public static IEnumerator CleanSkylight_ScansOnlyActiveDirtySkylightsInHome(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 8);
    var map = a.Map;
    a.ClearWeather();
    var coating = map.GetComponent<SkylightCoating>();
    var giver = Arena.Giver<Givers.CleanSkylight>();
    int activeBefore = coating.ActiveSkylightCells.Count;

    IntVec3 dirtyHome = a.At(2, 2), dirtyAway = a.At(4, 2), cleanHome = a.At(2, 4), solid = a.At(4, 4);
    foreach (var c in new[] { dirtyHome, dirtyAway, cleanHome }) a.Roof(c, StratumRoofs.RoofGlass);
    a.Roof(solid, RoofDefOf.RoofConstructed);
    a.Home(dirtyHome);
    a.Home(cleanHome);
    a.Home(solid);
    coating.SetDirtLevel(dirtyHome, 0.8f);
    coating.SetDirtLevel(dirtyAway, 0.8f);
    coating.SetDirtLevel(cleanHome, 0f);
    var pawn = a.Colonist(a.At(6, 6));

    int Index(IntVec3 c) => map.cellIndices.CellToIndex(c);
    var active = coating.ActiveSkylightCells;
    t.AreEqual(activeBefore + 3, active.Count, "the three new skylights are tracked as active");
    t.Assert(new[] { dirtyHome, dirtyAway, cleanHome }.All(c => active.Contains(Index(c))), "each skylight cell is active");
    t.Assert(!active.Contains(Index(solid)), "a solid roof is not an active skylight");
    t.Assert(!giver.ShouldSkip(pawn), "with skylights on the map the giver does not skip");

    var cells = giver.PotentialWorkCellsGlobal(pawn).ToList();
    t.Assert(cells.Contains(dirtyHome), "a dirty skylight in the home area is offered");
    t.Assert(!cells.Contains(dirtyAway), "a dirty skylight outside the home area is not scanned");
    t.Assert(!cells.Contains(cleanHome), "a clean skylight is not offered");
    t.Assert(!cells.Contains(solid), "a solid roof is not offered");

    t.Assert(!giver.HasJobOnCell(pawn, dirtyAway, forced: false), "outside the home area: no unforced job");
    t.Assert(giver.HasJobOnCell(pawn, dirtyAway, forced: true), "outside the home area: a forced job is allowed");

    var job = giver.JobOnCell(pawn, dirtyHome, forced: true);
    t.NotNull(job, "a cleaning job for the dirty skylight");
    Arena.Order(pawn, job!);
    yield return t.Until(() => coating.GetCoatingOpacity(dirtyHome) <= SkylightCoating.CleanThreshold, 3000, "the skylight is cleaned");

    foreach (var c in new[] { dirtyHome, dirtyAway, cleanHome }) a.Roof(c, null);
    t.AreEqual(activeBefore, coating.ActiveSkylightCells.Count, "removing the skylights drops them from the active set");
    if (activeBefore == 0) t.Assert(giver.ShouldSkip(pawn), "with no skylights left the giver skips in O(1)");
  }
}
