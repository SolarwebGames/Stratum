using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

using SolarWeb.RimTestBridge.Testing;
using SolarWeb.Stratum.AI.PlaceWorkers;
using SolarWeb.Stratum.MapComponents;
using SolarWeb.Stratum.Stats;
using SolarWeb.Stratum.ThingComps;
using SolarWeb.Stratum.Utilities;
using StratumRoofs = SolarWeb.Stratum.DefOf.RoofDefOf;

namespace SolarWeb.Stratum.TestBridge;

/// <summary>
/// 0.13.19 with Save Our Ship 2: SOS2 space maps are hard exterior vacuum (via the shim's global
/// ExteriorVacuumCheck handler), rotary vents can't be placed there and don't cool, and a room under
/// a vent - or under a non-airtight Stratum roof - counts as open to space (Room.OpenRoofCount).
/// SOS2 is only touched through reflection, so this assembly still loads without it; every test
/// skips unless SOS2 is active.
/// </summary>
public static class Sos2Tests
{
  private const string Sos2 = "kentington.saveourship2";
  private const string Vent = "SolarWeb-Stratum-RotaryTurbineVent";

  [BridgeTestTearDown]
  public static void TearDown(BridgeTestContext t) => Arena.DisposeLive();

  private static Assembly Sos2Assembly =>
    AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "ShipsHaveInsides")
    ?? throw new BridgeTestFailure("SOS2 is active but its ShipsHaveInsides assembly is not loaded.");

  private static bool IsSpace(Map map)
  {
    var method = AccessTools.Method(AccessTools.TypeByName("SaveOurShip2.AccessExtensions"), "IsSpace", [typeof(Map)])
      ?? throw new BridgeTestFailure("SaveOurShip2.AccessExtensions.IsSpace(Map) not found.");
    return (bool)method.Invoke(null, [map])!;
  }

  /// <summary>
  /// The player's orbiting ship map, generated the way SOS2 does when a ship launches. Removed again
  /// (map and world object) when the arena is disposed.
  /// </summary>
  private static Arena ShipArena(BridgeTestContext t, int size)
  {
    var generate = AccessTools.Method(AccessTools.TypeByName("SaveOurShip2.ShipInteriorMod2"), "GeneratePlayerShipMap", [typeof(IntVec3)])
      ?? throw new BridgeTestFailure("SaveOurShip2.ShipInteriorMod2.GeneratePlayerShipMap(IntVec3) not found.");
    var before = Find.Maps.ToList();
    var map = (Map)generate.Invoke(null, [new IntVec3(80, 1, 80)])!;
    t.NotNull(map, "SOS2 generated a ship map");
    bool created = !before.Contains(map);
    map.fogGrid.ClearAllFog();

    var a = Arena.Claim(map, size, anyTerrain: true);
    if (created)
    {
      a.OnDispose(() =>
      {
        var parent = map.Parent;
        Current.Game.DeinitAndRemoveMap(map, notifyPlayer: false);
        if (parent != null && Find.WorldObjects.Contains(parent)) Find.WorldObjects.Remove(parent);
      });
    }
    return a;
  }

  /// <summary>
  /// A hull-plated room as SOS2 expects a ship room: SOS2 only counts a space room as sealed when
  /// every border cell is substructure or a ship hull part, so the floor is laid first.
  /// </summary>
  private static CellRect ShipRoom(Arena a)
  {
    var interior = new CellRect(a.Origin.x + 2, a.Origin.z + 2, 4, 4);
    foreach (var c in interior.ExpandedBy(1)) a.Map.terrainGrid.SetTerrain(c, TerrainDefOf.Substructure);
    return a.Room(interior, StratumRoofs.HullPlating);
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void Shim_LoadsAndPatchesRoomOpenRoofCount(BridgeTestContext t)
  {
    t.RequireMods(Sos2);
    var shim = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "SolarWeb.Stratum.SOS2");
    t.NotNull(shim, "Stratum's SOS2 compatibility assembly is loaded");
    t.Log($"SOS2 {Sos2Assembly.GetName().Version}, shim built against SOS2 " +
          shim!.GetReferencedAssemblies().First(r => r.Name == "ShipsHaveInsides").Version);

    var getter = AccessTools.PropertyGetter(typeof(Room), nameof(Room.OpenRoofCount));
    var owners = Harmony.GetPatchInfo(getter)?.Postfixes.Select(p => p.owner).ToList() ?? [];
    t.Assert(owners.Contains("com.SolarWeb.Stratum.SOS2"), $"the shim postfixes Room.OpenRoofCount (postfix owners: {string.Join(", ", owners)})");

    var planet = t.RequireMap;
    t.Assert(!IsSpace(planet), "the quick-test colony is not a space map");
    t.AreClose(0, AtmosphereUtility.GetExteriorVacuum(planet), 1e-6, "the shim leaves planet maps alone");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void SpaceMap_IsHardVacuum_AndRejectsRotaryVents(BridgeTestContext t)
  {
    t.RequireMods(Sos2);
    using var a = ShipArena(t, 6);
    var map = a.Map;
    t.Assert(IsSpace(map), "SOS2 reports the ship map as space");
    t.AreClose(1, AtmosphereUtility.GetExteriorVacuum(map), 1e-6, "the shim reports SOS2 space as hard exterior vacuum");

    IntVec3 cell = a.At(2, 2);
    a.Roof(cell, StratumRoofs.HullPlating);
    var vent = Arena.Def(Vent);
    var report = vent.PlaceWorkers.OfType<OnRoof>().First().AllowsPlacing(vent, cell, Rot4.North, map);
    t.Assert(!report.Accepted, "a rotary vent cannot be placed on a ship in space");
    t.AreEqual(t.Resolved("Stratum_CannotPlaceInVacuum"), report.Reason, "rejection reason");

    var rod = Arena.Def("SolarWeb-Stratum-LightningRod");
    t.Assert(rod.PlaceWorkers.OfType<OnRoof>().First().AllowsPlacing(rod, cell, Rot4.North, map).Accepted,
      "rooftop buildings that allow vacuum are still placeable in space");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void SpaceMap_VentOpensItsRoomToSpace_AndDoesNotCool(BridgeTestContext t)
  {
    t.RequireMods(Sos2);
    using var a = ShipArena(t, 8);
    var map = a.Map;
    var interior = ShipRoom(a);
    IntVec3 ventCell = interior.CenterCell;
    Room Room() => ventCell.GetRoom(map);

    t.Assert(Room() is { TouchesMapEdge: false }, "the walled room is enclosed");
    t.AreEqual(0, Room().OpenRoofCount, "a hull-plated room starts sealed");
    t.Assert(!Room().ExposedToSpace, "a sealed room is not exposed to space");

    var vent = a.Spawn(Vent, ventCell);
    t.Assert(RoofBuildingTracker.RoomHasAirtightnessBreacher(map, Room()), "the tracker attributes the vent to the room");
    t.AreEqual(1, Room().OpenRoofCount, "under SOS2 the vent counts as an open roof");
    t.Assert(Room().ExposedToSpace, "the vent exposes the room to space");

    var comp = vent.TryGetComp<RotaryTurbineVent>()!;
    var room = Room();
    room.Temperature = map.mapTemperature.OutdoorTemp + 40f;
    float before = room.Temperature;
    comp.CompTickRare();
    t.AreClose(before, room.Temperature, 1e-4, "a vent in space does no cooling");
    t.Assert(comp.CompInspectStringExtra().Contains(t.Resolved("SolarWeb_Stratum_CannotFunctionInVacuum")),
      $"inspect shows the cannot-function notice:\n{comp.CompInspectStringExtra()}");

    vent.Destroy();
    t.AreEqual(0, Room().OpenRoofCount, "removing the vent seals the room again");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void SpaceMap_NonAirtightRoofOpensRoomToSpace(BridgeTestContext t)
  {
    t.RequireMods(Sos2);
    using var a = ShipArena(t, 8);
    var map = a.Map;
    var interior = ShipRoom(a);
    Room Room() => interior.CenterCell.GetRoom(map);
    t.AreEqual(0, Room().OpenRoofCount, "a hull-plated room starts sealed");

    var thatch = StratumRoofs.RoofThatch;
    t.Assert(RoofStatCache.IsCustomRoof(thatch) && !RoofStatCache.GetIsAirtight(thatch), "precondition: thatch is a non-airtight Stratum roof");
    a.Roof(interior.Min, thatch);
    t.AreEqual(1, Room().OpenRoofCount, "one non-airtight roof cell opens the room to space");

    a.Roof(interior.Min, StratumRoofs.HullPlating);
    t.AreEqual(0, Room().OpenRoofCount, "restoring the hull plating seals it again");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void PlanetMap_VentDoesNotOpenRoomUnderSos2(BridgeTestContext t)
  {
    t.RequireMods(Sos2);
    using var a = Arena.Claim(t.RequireMap, 8);
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 4, 4), RoofDefOf.RoofConstructed);
    a.Spawn(Vent, interior.CenterCell);
    var room = interior.CenterCell.GetRoom(a.Map);
    t.AreEqual(0, room.OpenRoofCount, "on a planet the vent leaves OpenRoofCount alone");
    t.Assert(!room.PsychologicallyOutdoors, "the room does not become outdoors");
  }
}
