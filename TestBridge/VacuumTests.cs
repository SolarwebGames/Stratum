using System;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

using SolarWeb.RimTestBridge.Testing;
using SolarWeb.Stratum.AI.PlaceWorkers;
using SolarWeb.Stratum.Hooks;
using SolarWeb.Stratum.MapComponents;
using SolarWeb.Stratum.Patches;
using SolarWeb.Stratum.ThingComps;
using SolarWeb.Stratum.Things;
using SolarWeb.Stratum.Utilities;
using StratumHediffs = SolarWeb.Stratum.DefOf.HediffDefOf;

namespace SolarWeb.Stratum.TestBridge;

/// <summary>
/// 0.13.19: vacuum hooks (API), rooftop rotary turbine vents in vacuum (Balance), and air-dependent
/// hanging fixtures in vacuum (Balance). Vacuum is driven through the new ExteriorVacuumCheck and
/// CellVacuumCheck hooks, so the tests run on any map at exact vacuum fractions.
/// </summary>
public static class VacuumTests
{
  [BridgeTestTearDown]
  public static void TearDown(BridgeTestContext t) => Arena.DisposeLive();

  private const string Vent = "SolarWeb-Stratum-RotaryTurbineVent";
  private const string LightningRod = "SolarWeb-Stratum-LightningRod";
  private const string Fan = "SolarWeb-Stratum-CeilingFan";
  private const string Speaker = "SolarWeb-Stratum-PASpeaker_Hanging";
  private const string Transmitter = "SolarWeb-Stratum-PATransmitter";
  private const string Mister = "SolarWeb-Stratum-AeroponicsMister_Hanging";

  // ---- API: ExteriorVacuumCheck / CellVacuumCheck ----------------------------------------------

  [BridgeTest(Category = Cat.Stratum)]
  public static void VacuumHooks_DeferOrderClampAndFallBack(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 10);
    var map = a.Map;
    t.Assert(!map.Biome.inVacuum, "This test expects a non-vacuum quick-test biome.");

    t.AreClose(0, AtmosphereUtility.GetExteriorVacuum(map), 1e-6, "no handlers: a normal biome has no exterior vacuum");

    var deferring = a.ExteriorVacuum(null);
    t.AreClose(0, AtmosphereUtility.GetExteriorVacuum(map), 1e-6, "a null result defers to the default check");

    var mapDial = a.ExteriorVacuum(0.7f);
    t.AreClose(0.7, AtmosphereUtility.GetExteriorVacuum(map), 1e-6, "the first decisive per-map handler wins");
    t.AreClose(0.3, AtmosphereUtility.GetExteriorAirDensity(map), 1e-6, "air density is 1 - vacuum");
    t.Assert(AtmosphereUtility.IsExteriorVacuum(map), "0.7 is at or above the 0.5 vacuum threshold");

    deferring.Value = 0.2f;
    t.AreClose(0.2, AtmosphereUtility.GetExteriorVacuum(map), 1e-6, "handlers run in registration order");
    deferring.Value = null;

    MapHookRegistry.ExteriorVacuumCheckHandler global = m => m == map ? 1.5f : null;
    MapHookRegistry.RegisterGlobal(MapHookRegistry.HookId.ExteriorVacuumCheck, global);
    try
    {
      t.AreClose(1, AtmosphereUtility.GetExteriorVacuum(map), 1e-6, "global handlers run first and results are clamped to [0, 1]");
    }
    finally
    {
      MapHookRegistry.UnregisterGlobal(MapHookRegistry.HookId.ExteriorVacuumCheck, global);
    }
    t.AreClose(0.7, AtmosphereUtility.GetExteriorVacuum(map), 1e-6, "unregistering the global handler restores the per-map result");

    // Cells: an explicit cell handler wins; otherwise open ground takes the exterior value and a
    // sealed, roofed room keeps its air (the non-Odyssey-vacuum fallback).
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 3, 3), RoofDefOf.RoofConstructed);
    IntVec3 inside = interior.CenterCell;
    IntVec3 outside = a.At(8, 8);
    t.AreClose(0.7, AtmosphereUtility.GetCellVacuum(outside, map), 1e-6, "open ground is exposed to the exterior vacuum");
    t.AreClose(0, AtmosphereUtility.GetCellVacuum(inside, map), 1e-6, "a sealed roofed room keeps its atmosphere");

    var cellDial = a.CellVacuum(0.25f, inside);
    t.AreClose(0.25, AtmosphereUtility.GetCellVacuum(inside, map), 1e-6, "a CellVacuumCheck handler overrides the fallback");
    t.AreClose(0.75, AtmosphereUtility.GetCellAirDensity(inside, map), 1e-6, "cell air density is 1 - vacuum");
    t.Assert(!AtmosphereUtility.IsCellInVacuum(inside, map), "0.25 is below the vacuum threshold");
    cellDial.Value = -3f;
    t.AreClose(0, AtmosphereUtility.GetCellVacuum(inside, map), 1e-6, "cell results are clamped to [0, 1]");

    mapDial.Value = null;
    t.AreClose(0, AtmosphereUtility.GetCellVacuum(outside, map), 1e-6, "with no exterior vacuum, open ground is not in vacuum");
  }

  [BridgeTest(Category = Cat.Stratum, FailOnErrorLog = false)]
  public static void VacuumHooks_ThrowingHandlerIsIsolated(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 6);
    var map = a.Map;
    var reg = MapHookRegistry.Get(map)!;

    MapHookRegistry.ExteriorVacuumCheckHandler bad = _ => throw new InvalidOperationException("boom");
    MapHookRegistry.CellVacuumCheckHandler badCell = (_, _) => throw new InvalidOperationException("boom");
    reg.Register(MapHookRegistry.HookId.ExteriorVacuumCheck, bad);
    reg.Register(MapHookRegistry.HookId.CellVacuumCheck, badCell);
    a.OnDispose(() =>
    {
      reg.Unregister(MapHookRegistry.HookId.ExteriorVacuumCheck, bad);
      reg.Unregister(MapHookRegistry.HookId.CellVacuumCheck, badCell);
    });
    a.ExteriorVacuum(0.4f);
    a.CellVacuum(0.6f, a.At(1, 1));

    t.AreClose(0.4, AtmosphereUtility.GetExteriorVacuum(map), 1e-6, "a throwing exterior handler is skipped, not fatal");
    t.AreClose(0.6, AtmosphereUtility.GetCellVacuum(a.At(1, 1), map), 1e-6, "a throwing cell handler is skipped, not fatal");
  }

  // ---- Rotary turbine vent ----------------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum)]
  public static void RotaryVent_CannotBePlacedInVacuum(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 6);
    var map = a.Map;
    IntVec3 cell = a.At(2, 2);
    a.Roof(cell, RoofDefOf.RoofConstructed);

    var vent = Arena.Def(Vent);
    var rod = Arena.Def(LightningRod);
    var placeWorker = vent.PlaceWorkers.OfType<OnRoof>().FirstOrDefault();
    t.NotNull(placeWorker, "the rotary vent uses the OnRoof place worker");
    t.Assert(!RoofBuildings.AllowsVacuum(vent), "the rotary vent is marked allowInVacuum=false");
    t.Assert(RoofBuildings.AllowsVacuum(rod), "the lightning rod keeps the default allowInVacuum=true");

    var dial = a.ExteriorVacuum(0f);
    t.Assert(placeWorker!.AllowsPlacing(vent, cell, Rot4.North, map).Accepted, "placeable under a normal atmosphere");

    dial.Value = 0.4f;
    t.Assert(placeWorker.AllowsPlacing(vent, cell, Rot4.North, map).Accepted, "placeable below the 0.5 vacuum threshold");

    dial.Value = 1f;
    var report = placeWorker.AllowsPlacing(vent, cell, Rot4.North, map);
    t.Assert(!report.Accepted, "a rotary vent must not be placeable in vacuum");
    t.AreEqual(t.Resolved("Stratum_CannotPlaceInVacuum"), report.Reason, "rejection reason");

    var blueprint = vent.blueprintDef;
    if (blueprint != null)
      t.Assert(!placeWorker.AllowsPlacing(blueprint, cell, Rot4.North, map).Accepted, "the vent's blueprint is rejected too");

    t.Assert(rod.PlaceWorkers.OfType<OnRoof>().First().AllowsPlacing(rod, cell, Rot4.North, map).Accepted,
      "rooftop buildings that allow vacuum are still placeable in vacuum");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void RotaryVent_CoolingScalesWithAirDensityAndStopsInVacuum(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 9);
    var map = a.Map;
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 5, 5), RoofDefOf.RoofConstructed);
    var vent = a.Spawn(Vent, interior.CenterCell);
    var comp = vent.TryGetComp<RotaryTurbineVent>();
    t.NotNull(comp, "the vent has its RotaryTurbineVent comp");
    var dial = a.ExteriorVacuum(0f);

    var windField = AccessTools.Field(typeof(WindManager), "cachedWindSpeed");
    float Cool(float? vacuum)
    {
      dial.Value = vacuum;
      var room = interior.CenterCell.GetRoom(map);
      float outdoor = map.mapTemperature.OutdoorTemp;
      room.Temperature = outdoor + 40f;
      windField.SetValue(map.windManager, 1f);
      float before = room.Temperature;
      comp!.CompTickRare();
      return before - room.Temperature;
    }

    float full = Cool(0f);
    float half = Cool(0.5f);
    float none = Cool(1f);
    float edge = Cool(0.995f);
    t.Log($"temperature drop per rare tick: atmosphere {full:F3}, half vacuum {half:F3}, hard vacuum {none:F3}, 99.5% vacuum {edge:F3}");

    t.Assert(full > 0.01f, $"the vent cools a hot room under normal atmosphere (dropped {full})");
    t.AreClose(full * 0.5, half, full * 0.02 + 1e-4, "half the air density gives half the cooling");
    t.AreClose(0, none, 1e-5, "no cooling in hard vacuum");
    t.AreClose(0, edge, 1e-5, "no cooling past the 0.99 full-vacuum cutoff");

    // Inspect readouts.
    dial.Value = 0.5f;
    string partial = comp!.CompInspectStringExtra();
    t.Assert(partial.Contains("SolarWeb_Stratum_VacuumReducedEfficiency".Translate(50).ToString()),
      $"partial vacuum shows the reduced-efficiency notice at 50%:\n{partial}");
    t.Assert(partial.Contains(t.Resolved("SolarWeb_Stratum_BreachesAirtightness")),
      $"partial vacuum notes that the vent breaches airtightness:\n{partial}");

    dial.Value = 1f;
    string vacuum = comp.CompInspectStringExtra();
    t.Assert(vacuum.Contains(t.Resolved("SolarWeb_Stratum_CannotFunctionInVacuum")), $"hard vacuum shows the cannot-function notice:\n{vacuum}");
    t.Assert(!vacuum.Contains(t.Resolved("SolarWeb_Stratum_WindSpeed").Split('{')[0].Trim()), $"hard vacuum hides the wind/cooling readout:\n{vacuum}");

    dial.Value = 0f;
    string normal = comp.CompInspectStringExtra();
    t.Assert(!normal.Contains(t.Resolved("SolarWeb_Stratum_CannotFunctionInVacuum")) &&
             !normal.Contains("SolarWeb_Stratum_VacuumReducedEfficiency".Translate(100).ToString()),
      $"no vacuum notices under normal atmosphere:\n{normal}");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void RotaryVent_BreachesRoomAirtightness(BridgeTestContext t)
  {
    t.Assert(ModsConfig.OdysseyActive, "Odyssey must be active: airtightness is an Odyssey mechanic.");
    using var a = Arena.Claim(t.RequireMap, 8);
    var map = a.Map;
    // Vanilla only treats rooms on substructure (gravship floor) as airtight.
    var floor = new CellRect(a.Origin.x + 1, a.Origin.z + 1, 6, 6);
    foreach (var c in floor) map.terrainGrid.SetFoundation(c, TerrainDefOf.Substructure);
    a.OnDispose(() => { foreach (var c in floor) map.terrainGrid.RemoveFoundation(c, doLeavings: false); });
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 4, 4), RoofDefOf.RoofConstructed);
    IntVec3 ventCell = interior.CenterCell;
    Room Room() => ventCell.GetRoom(map);
    var dial = a.ExteriorVacuum(0f);

    t.Assert(VacuumUtility.IsRoomAirtight(Room()), "a walled, roofed room starts airtight");
    t.Assert(!RoofBuildingTracker.RoomHasAirtightnessBreacher(map, Room()), "no breacher before the vent");

    var vent = a.Spawn(Vent, ventCell);
    t.Assert(RoofBuildings.BreachesAirtightness(vent.def), "the vent is marked breachesAirtightness");
    t.Assert(RoofBuildingTracker.CellHasAirtightnessBreacher(map, ventCell), "the tracker registers the vent's cell");
    t.Assert(RoofBuildingTracker.RoomHasAirtightnessBreacher(map, Room()), "the tracker attributes the vent to the room");
    t.Assert(!VacuumUtility.IsRoomAirtight(Room()), "a rotary vent makes the room non-airtight");

    t.Assert(!Room().ExposedToSpace, "no exterior vacuum: the room is not exposed to space");
    dial.Value = 1f;
    t.Assert(Room().ExposedToSpace, "with exterior vacuum the vent exposes the room to space");
    int exposed = Room().Districts.Sum(d => d.ExposedVacuumCount(10));
    t.Assert(exposed >= 1, $"the vent counts as an exposed vacuum cell for the district (got {exposed})");

    dial.Value = 0f;
    vent.Destroy();
    t.Assert(!RoofBuildingTracker.CellHasAirtightnessBreacher(map, ventCell), "removing the vent deregisters it");
    t.Assert(VacuumUtility.IsRoomAirtight(Room()), "removing the vent makes the room airtight again");
  }

  /// <summary>
  /// Harmony binds postfix arguments by name, so a parameter that names an original parameter must
  /// have the same type; a mismatched by-ref aliases the caller's slot as the wrong type.
  /// </summary>
  [BridgeTest(Category = Cat.Stratum, RequiresMap = false)]
  public static void VacuumPatches_ParametersMatchVanillaSignatures(BridgeTestContext t)
  {
    var problems = typeof(Vacuum_Patch).GetMethods(AccessTools.all)
      .Where(m => m.IsDefined(typeof(HarmonyPatch), false))
      .SelectMany(patch =>
      {
        var attr = patch.GetCustomAttributes(typeof(HarmonyPatch), false).Cast<HarmonyPatch>().First().info;
        var original = attr.methodType == MethodType.Getter
          ? AccessTools.PropertyGetter(attr.declaringType, attr.methodName)
          : AccessTools.Method(attr.declaringType, attr.methodName);
        if (original == null) return new[] { $"{patch.Name}: target {attr.declaringType?.Name}.{attr.methodName} not found" };
        var originalParams = original.GetParameters().ToDictionary(p => p.Name!, p => p.ParameterType);
        return patch.GetParameters()
          .Where(p => !p.Name!.StartsWith("__") && originalParams.ContainsKey(p.Name!))
          .Where(p =>
          {
            var orig = originalParams[p.Name!];
            var origValue = orig.IsByRef ? orig.GetElementType()! : orig;
            var patchValue = p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType;
            // A by-ref original must be taken by ref; a by-value one may be taken either way.
            return patchValue != origValue || (orig.IsByRef && !p.ParameterType.IsByRef);
          })
          .Select(p => $"{patch.Name}: '{p.Name}' is {p.ParameterType} but {original.DeclaringType!.Name}.{original.Name} declares {originalParams[p.Name!]}");
      })
      .ToList();

    t.Assert(problems.Count == 0, "Vacuum_Patch parameter types disagree with vanilla:\n  " + string.Join("\n  ", problems));
  }

  // ---- Air-dependent hanging fixtures -----------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum)]
  public static void CeilingFan_BreezeScalesWithAirDensity(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 9);
    var map = a.Map;
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 5, 5), RoofDefOf.RoofConstructed);
    var fan = a.Spawn<CeilingFan>(Arena.Def(Fan), interior.CenterCell);
    var pawn = a.Colonist(interior.CenterCell + new IntVec3(2, 0, 0));
    var power = fan.GetComp<CompPowerTrader>();
    var dial = a.CellVacuum(0f, fan.Position);
    var breeze = StratumHediffs.CeilingFanBreeze;
    t.Assert(!RoofBuildings.AllowsVacuum(fan.def), "the ceiling fan is marked allowInVacuum=false");

    Hediff? Blow(float vacuum)
    {
      dial.Value = vacuum;
      var existing = pawn.health.hediffSet.GetFirstHediffOfDef(breeze);
      if (existing != null) pawn.health.RemoveHediff(existing);
      power.PowerOn = true;
      fan.TickRare();
      return pawn.health.hediffSet.GetFirstHediffOfDef(breeze);
    }

    float comfyBase = pawn.GetStatValue(StatDefOf.ComfyTemperatureMax, true, -1);

    var full = Blow(0f);
    t.NotNull(full, "a powered fan gives nearby colonists the breeze hediff");
    t.AreClose(1, full!.Severity, 1e-4, "full atmosphere: full-strength breeze");
    float comfyFull = pawn.GetStatValue(StatDefOf.ComfyTemperatureMax, true, -1);

    var partial = Blow(0.4f);
    t.NotNull(partial, "the fan still works in thin air");
    t.AreClose(0.6, partial!.Severity, 1e-4, "breeze severity tracks remaining air density");
    float comfyPartial = pawn.GetStatValue(StatDefOf.ComfyTemperatureMax, true, -1);
    t.AreClose((comfyFull - comfyBase) * 0.6, comfyPartial - comfyBase, 0.05,
      $"the breeze's stat offset scales with severity (base {comfyBase}, full {comfyFull}, 60% {comfyPartial})");

    t.Assert(Blow(0.995f) == null, "past the 0.99 cutoff the fan does nothing");
    t.Assert(Blow(1f) == null, "hard vacuum: no breeze");

    dial.Value = 0.4f;
    t.Assert(fan.GetInspectString().Contains("SolarWeb_Stratum_VacuumReducedEfficiency".Translate(60).ToString()),
      $"inspect shows 60% efficiency:\n{fan.GetInspectString()}");
    dial.Value = 1f;
    t.Assert(fan.GetInspectString().Contains(t.Resolved("SolarWeb_Stratum_CannotFunctionInVacuum")),
      $"inspect shows the cannot-function notice:\n{fan.GetInspectString()}");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void BroadcastSpeaker_StopsInVacuum(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 10);
    var map = a.Map;
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 6, 6), RoofDefOf.RoofConstructed);
    var speaker = a.Spawn<BroadcastSpeaker>(Arena.Def(Speaker), interior.CenterCell);
    var transmitter = a.Spawn<BroadcastTransmitter>(Arena.Def(Transmitter), interior.Min);
    var pawn = a.Colonist(interior.CenterCell + new IntVec3(1, 0, 1));
    a.PowerNet(interior.Min + new IntVec3(5, 0, 0), interior.Min + new IntVec3(1, 0, 0), interior.Min + new IntVec3(2, 0, 0), interior.Min + new IntVec3(3, 0, 0), interior.Min + new IntVec3(4, 0, 0));
    transmitter.currentProgram = BroadcastProgram.Calming;
    transmitter.TickRare(); // links the speakers on its net, as it does every 250 ticks in play
    var dial = a.CellVacuum(0f, speaker.Position);
    var calming = StratumHediffs.PA_Calming_Hediff;

    t.Assert(speaker.GetComp<CompPowerTrader>().PowerOn, "the speaker is powered: " + Arena.PowerState(speaker));
    t.Assert(transmitter.GetComp<CompPowerTrader>().PowerOn, "the transmitter is powered: " + Arena.PowerState(transmitter));

    bool Broadcast(float vacuum)
    {
      dial.Value = vacuum;
      var existing = pawn.health.hediffSet.GetFirstHediffOfDef(calming);
      if (existing != null) pawn.health.RemoveHediff(existing);
      speaker.TickRare();
      return pawn.health.hediffSet.HasHediff(calming);
    }

    t.Assert(Broadcast(0f), "a connected speaker plays the program to nearby colonists");
    t.Assert(Broadcast(0.4f), "the speaker still works below the 0.5 vacuum threshold");
    t.Assert(!Broadcast(0.5f), "the speaker stops at the vacuum threshold");
    t.Assert(!Broadcast(1f), "the speaker stops in hard vacuum");
    t.Assert(speaker.GetInspectString().Contains(t.Resolved("SolarWeb_Stratum_CannotFunctionInVacuum")),
      $"inspect shows the cannot-function notice:\n{speaker.GetInspectString()}");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void AeroponicsMister_StopsBoostingInVacuum(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 12);
    var map = a.Map;
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 5, 5), RoofDefOf.RoofConstructed);
    // Against the east wall, so a plant two cells east sits in range but in another room.
    IntVec3 centre = new(interior.maxX, 0, interior.CenterCell.z);
    var mister = a.Spawn(Mister, centre);
    var booster = mister.TryGetComp<GrowthBooster>();
    t.NotNull(booster, "the mister has its GrowthBooster comp");
    mister.TryGetComp<CompPowerTrader>()!.PowerOn = true;
    var dial = a.CellVacuum(0f, centre);
    booster!.CompTickRare();
    t.Assert(map.GetComponent<GrowthBoosterTracker>().boosters.Contains(booster), "the tracker knows the mister");
    t.Assert(booster.IsActive, "a powered mister in air is active");

    Plant Plant(IntVec3 c) => a.Spawn<Plant>(ThingDefOf.Plant_Potato, c);
    var near = Plant(centre + new IntVec3(-2, 0, 2));   // 2.83 cells: inside the 2.9 radius
    var edge = Plant(centre + new IntVec3(-3, 0, 0));   // 3 cells: outside
    var outsideRoom = Plant(centre + new IntVec3(2, 0, 0)); // 2 cells, across the wall at maxX+1
    t.Assert(outsideRoom.Position.DistanceTo(centre) <= booster.Props!.radius, "the across-the-wall plant is within radius");
    t.Assert(outsideRoom.GetRoom() != mister.GetRoom(), "the across-the-wall plant is in another room");
    float Boost(Plant p)
    {
      float r = 1f;
      Plant_Patch.GrowthRate_Postfix(p, ref r);
      return r;
    }

    var props = booster.Props!;
    t.AreClose(props.growthRateFactor, Boost(near), 1e-5, "a plant inside the radius gets the mister's growth factor");
    t.AreClose(1, Boost(edge), 1e-5, "a plant just outside the radius is not boosted");
    t.AreClose(1, Boost(outsideRoom), 1e-5, "a plant outside the room is not boosted");
    float zero = 0f;
    Plant_Patch.GrowthRate_Postfix(near, ref zero);
    t.AreClose(0, zero, 1e-6, "a plant that is not growing stays at zero");
    string desc = "";
    Plant_Patch.GrowthRateCalcDesc_Postfix(near, ref desc);
    t.Assert(desc.Contains($"+{(props.growthRateFactor - 1f) * 100f:F0}%"), $"the growth explanation lists the mister: '{desc}'");

    dial.Value = 1f;
    booster.CompTickRare();
    t.Assert(!booster.IsActive, "a mister in vacuum goes inactive on its next rare tick");
    t.AreClose(1, Boost(near), 1e-5, "no growth boost in vacuum");
    t.Assert(mister.GetInspectString().Contains(t.Resolved("SolarWeb_Stratum_CannotFunctionInVacuum")),
      $"inspect shows the cannot-function notice:\n{mister.GetInspectString()}");

    dial.Value = 0f;
    booster.CompTickRare();
    t.AreClose(props.growthRateFactor, Boost(near), 1e-5, "the boost returns when the air does");
  }
}
