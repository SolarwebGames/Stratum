using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

using SolarWeb.RimTestBridge.Testing;
using SolarWeb.Stratum.AI.Designators;
using SolarWeb.Stratum.Graphics;
using SolarWeb.Stratum.MapComponents;
using SolarWeb.Stratum.ThingComps;
using SolarWeb.Stratum.Things;
using SolarWeb.Stratum.Utilities;
using StratumHediffs = SolarWeb.Stratum.DefOf.HediffDefOf;
using StratumRoofs = SolarWeb.Stratum.DefOf.RoofDefOf;

namespace SolarWeb.Stratum.TestBridge;

/// <summary>0.13.16: roof fixtures, broadcast UI, lighting refresh, asset loading and settings.</summary>
public static class RoofFixtureTests
{
  [BridgeTestTearDown]
  public static void TearDown(BridgeTestContext t) => Arena.DisposeLive();

  // ---- Better Architect Menu ---------------------------------------------------------------------

  /// <summary>
  /// Without Better Architect Menu the two rooftop power buildings must sit in vanilla's Power
  /// category; the compatibility patch that moved them to a removed BAM category is covered by the
  /// static check in Stratum.Tests.
  /// </summary>
  [BridgeTest(Category = Cat.Stratum, RequiresMap = false)]
  public static void RooftopPowerBuildings_AreInTheArchitectMenu(BridgeTestContext t)
  {
    foreach (var defName in new[] { "SolarWeb-Stratum-RooftopSolarGenerator", "SolarWeb-Stratum-LightningRod" })
    {
      var def = Arena.Def(defName);
      t.NotNull(def.designationCategory, $"{defName} has a designation category");
      t.Assert(DefDatabase<DesignationCategoryDef>.AllDefs.Contains(def.designationCategory),
        $"{defName}'s category {def.designationCategory.defName} is a loaded DesignationCategoryDef");
      bool listed = def.designationCategory.AllResolvedDesignators
        .OfType<Designator_Build>().Any(d => d.PlacingDef == def);
      t.Assert(listed, $"{defName} has a build designator in {def.designationCategory.defName}");
    }
  }

  // ---- Hanging fixture visibility ----------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum)]
  public static void HangingFixtures_StayHiddenUnderRoofOverlay(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 8);
    var map = a.Map;
    foreach (var c in new CellRect(a.Origin.x + 1, a.Origin.z + 1, 5, 5)) a.Roof(c, RoofDefOf.RoofConstructed);

    var play = Find.PlaySettings;
    bool prevOverlay = play.showRoofOverlay;
    bool prevBuildings = RoofBuildings.showRoofBuildings;
    a.OnDispose(() => { play.showRoofOverlay = prevOverlay; RoofBuildings.showRoofBuildings = prevBuildings; });
    Find.DesignatorManager.Deselect();

    var speaker = a.Spawn("SolarWeb-Stratum-PASpeaker_Hanging", a.At(2, 2));
    play.showRoofOverlay = true;
    RoofBuildings.showRoofBuildings = false;
    t.Assert(!RoofBuildings.ShouldRenderRoofBuilding(speaker), "a hanging fixture is hidden while the fixture toggle is off, even with the roof overlay on");

    var section = map.mapDrawer.SectionAt(speaker.Position);
    var renderer = new CustomRoofBuildingsRenderer(section);
    renderer.Regenerate();
    var subMeshes = renderer.Private<List<LayerSubMesh>>("subMeshes");
    t.AreEqual(0, subMeshes.Count, "the rooftop overlay layer draws no geometry for a hanging fixture");

    // Any roofed neighbour in the speaker's 17x17 render section (arenas can straddle a boundary).
    IntVec3 ventCell = GenAdj.AdjacentCells.Select(d => speaker.Position + d)
      .First(c => c.Roofed(map) && map.mapDrawer.SectionAt(c) == section);
    var vent = a.Spawn("SolarWeb-Stratum-RotaryTurbineVent", ventCell);
    t.AreEqual(section, map.mapDrawer.SectionAt(vent.Position), "the vent shares the speaker's section");
    var withVent = new CustomRoofBuildingsRenderer(section);
    withVent.Regenerate();
    t.Assert(withVent.Private<List<LayerSubMesh>>("subMeshes").Count > 0, "the rooftop overlay layer still draws rooftop buildings");

    // Flipping the fixture toggle must dirty the Buildings mesh layer, which is where hanging
    // fixtures are drawn; dirtying only Things left them stuck on screen.
    var tracker = RoofBuildingTracker.Get(map)!;
    tracker.MapComponentUpdate();
    section.dirtyFlags = 0;
    RoofBuildings.showRoofBuildings = true;
    tracker.MapComponentUpdate();
    t.Assert((section.dirtyFlags & (ulong)MapMeshFlagDefOf.Buildings) != 0, "toggling fixtures dirties the Buildings mesh layer");
    t.Assert((section.dirtyFlags & (ulong)MapMeshFlagDefOf.Things) != 0, "toggling fixtures dirties the Things mesh layer");
    t.Assert(RoofBuildings.ShouldRenderRoofBuilding(speaker), "a hanging fixture shows once the toggle is on");
  }

  // ---- Broadcast station UI ----------------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum)]
  public static void BroadcastStation_ExplainsProgramEffects(BridgeTestContext t)
  {
    var expected = new Dictionary<BroadcastProgram, string>
    {
      { BroadcastProgram.None, "SolarWeb_Stratum_ProgramEffect_None" },
      { BroadcastProgram.Calming, "SolarWeb_Stratum_ProgramEffect_Calming" },
      { BroadcastProgram.Inspirational, "SolarWeb_Stratum_ProgramEffect_Inspirational" },
      { BroadcastProgram.Educational, "SolarWeb_Stratum_ProgramEffect_Educational" },
      { BroadcastProgram.Analytical, "SolarWeb_Stratum_ProgramEffect_Analytical" },
      { BroadcastProgram.SleepAid, "SolarWeb_Stratum_ProgramEffect_SleepAid" },
    };
    t.AreEqual(Enum.GetValues(typeof(BroadcastProgram)).Length, expected.Count, "every program is covered");

    using var a = Arena.Claim(t.RequireMap, 10);
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 6, 6), RoofDefOf.RoofConstructed);
    var transmitter = a.Spawn<BroadcastTransmitter>(Arena.Def("SolarWeb-Stratum-PATransmitter"), interior.Min);
    var speaker = a.Spawn<BroadcastSpeaker>(Arena.Def("SolarWeb-Stratum-PASpeaker_Hanging"), interior.CenterCell);
    a.PowerNet(interior.Min + new IntVec3(5, 0, 0), interior.Min + new IntVec3(1, 0, 0), interior.Min + new IntVec3(2, 0, 0), interior.Min + new IntVec3(3, 0, 0), interior.Min + new IntVec3(4, 0, 0));

    foreach (var (program, key) in expected)
      t.AreEqual(t.Resolved(key), transmitter.GetTranslatedProgramEffect(program), $"effect text for {program}");
    t.Assert(t.Resolved("SolarWeb_Stratum_ProgramEffect_Calming").Contains("+2 mood"), "calming effect states its +2 mood");
    t.Assert(t.Resolved("SolarWeb_Stratum_ProgramEffect_SleepAid").Contains("-5% rest fall rate"), "sleep aid effect states its rest fall rate");

    t.Assert(StratumHediffs.PA_Calming_Hediff.description.Contains("+2 mood"), "calming hediff description names its effect");
    t.Assert(StratumHediffs.PA_SleepAid_Hediff.description.Contains("-5% rest fall rate"), "sleep aid hediff description names its effect");

    transmitter.currentProgram = BroadcastProgram.Analytical;
    transmitter.TickRare(); // links the speakers on its net, as it does every 250 ticks in play
    string effectLine = "SolarWeb_Stratum_ProgramEffectLine".Translate(transmitter.GetTranslatedProgramEffect(BroadcastProgram.Analytical));
    t.Assert(t.Resolved("SolarWeb_Stratum_ProgramEffectLine").Length > 0, "the effect line key resolves");
    t.Assert(transmitter.GetInspectString().Contains(effectLine), $"transmitter inspect shows the effect:\n{transmitter.GetInspectString()}");
    t.Assert(speaker.GetInspectString().Contains(effectLine), $"speaker inspect shows the effect:\n{speaker.GetInspectString()}");

    // The program picker's float menu options carry the effect as a tooltip.
    var picker = transmitter.GetGizmos().OfType<Command_Action>()
      .FirstOrDefault(g => g.defaultDesc == "SolarWeb_Stratum_BroadcastTransmitterDesc".Translate());
    t.NotNull(picker, "the transmitter offers a program picker gizmo");
    Find.WindowStack.Windows.OfType<FloatMenu>().ToList().ForEach(w => Find.WindowStack.TryRemove(w, false));
    picker!.action();
    var menu = Find.WindowStack.WindowOfType<FloatMenu>();
    t.NotNull(menu, "the program picker opens a float menu");
    try
    {
      var options = menu!.Private<List<FloatMenuOption>>("options");
      t.AreEqual(expected.Count, options.Count, "one option per program");
      foreach (var (program, key) in expected)
      {
        var option = options.FirstOrDefault(o => o.Label == transmitter.GetTranslatedProgramName(program));
        t.NotNull(option, $"an option for {program}");
        t.AreEqual(t.Resolved(key), option!.tooltip?.text, $"tooltip for {program}");
      }
    }
    finally
    {
      Find.WindowStack.TryRemove(menu!, doCloseSound: false);
    }
  }

  // ---- Minified / unspawned buildings ------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum)]
  public static void MinifiedRoofBuildings_TickAndInspectWithoutErrors(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 12);
    var map = a.Map;
    var interior = a.Room(new CellRect(a.Origin.x + 2, a.Origin.z + 2, 7, 7), RoofDefOf.RoofConstructed);
    a.Roof(a.At(10, 10), RoofDefOf.RoofConstructed);

    var buildings = new List<Thing>
    {
      a.Spawn("SolarWeb-Stratum-CeilingFan", interior.Min + new IntVec3(1, 0, 1)),
      a.Spawn("SolarWeb-Stratum-PASpeaker_Hanging", interior.Min + new IntVec3(3, 0, 1)),
      a.Spawn("SolarWeb-Stratum-PATransmitter", interior.Min + new IntVec3(5, 0, 1)),
      a.Spawn("SolarWeb-Stratum-AeroponicsMister_Hanging", interior.Min + new IntVec3(1, 0, 4)),
      a.Spawn("SolarWeb-Stratum-Thermostat", interior.Min + new IntVec3(3, 0, 4)),
      a.Spawn("SolarWeb-Stratum-RetractableRoofConsole", interior.Min + new IntVec3(3, 0, 0), rot: Rot4.South),
      a.Spawn("SolarWeb-Stratum-RooftopSolarGenerator", a.At(10, 10)),
    };
    a.Settle();

    var failures = new List<string>();
    void Try(string what, Action act)
    {
      try { act(); }
      catch (Exception ex) { failures.Add($"{what}: {ex.GetType().Name}: {ex.Message}"); }
    }

    foreach (var b in buildings)
    {
      if (!b.def.Minifiable)
      {
        t.Log($"{b.def.defName} is not minifiable; despawning instead");
        b.DeSpawn();
        Exercise(b);
        continue;
      }
      var minified = b.MakeMinified();
      a.Track(minified);
      t.Assert(!b.Spawned, $"{b.def.defName} is unspawned once minified");
      Exercise(minified.InnerThing);
      // Minified and lying on the ground, like Minify Everything leaves it.
      GenSpawn.Spawn(minified, a.At(11, 1), map);
      Try($"{b.def.defName} minified inspect", () => minified.GetInspectString());
      Exercise(minified.InnerThing);
      minified.DeSpawn();
    }

    void Exercise(Thing inner)
    {
      string n = inner.def.defName;
      Try($"{n}.TickRare", () => inner.TickRare());
      Try($"{n}.GetInspectString", () => inner.GetInspectString());
      Try($"{n}.GetGizmos", () => inner.GetGizmos().ToList());
      if (inner is ThingWithComps twc)
      {
        foreach (var comp in twc.AllComps)
        {
          string c = $"{n}/{comp.GetType().Name}";
          Try($"{c}.CompTickRare", () => comp.CompTickRare());
          Try($"{c}.CompInspectStringExtra", () => comp.CompInspectStringExtra());
          Try($"{c}.CompGetGizmosExtra", () => comp.CompGetGizmosExtra().ToList());
          if (comp is PowerPlantSolarRooftop solar) Try($"{c}.UpdateDesiredPowerOutput", () => solar.UpdateDesiredPowerOutput());
        }
      }
    }

    t.Assert(failures.Count == 0, "unspawned Stratum buildings threw:\n  " + string.Join("\n  ", failures));
  }

  // ---- Skylight lighting refresh -----------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum)]
  public static void ReplacingRoofWithSkylight_RefreshesGroundGlow(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 6);
    var map = a.Map;
    IntVec3 cell = a.At(2, 2);
    var section = map.mapDrawer.SectionAt(cell);
    ulong glow = (ulong)MapMeshFlagDefOf.GroundGlow;
    var glass = StratumRoofs.RoofGlass;
    var shingle = Arena.RoofDef("SolarWeb-Stratum-RoofShingle");

    bool Dirtied(Action change)
    {
      section.dirtyFlags = 0;
      change();
      return (section.dirtyFlags & glow) != 0;
    }

    a.Roof(cell, RoofDefOf.RoofConstructed);
    // No negative control: unlike 1.6, vanilla 1.7's SetRoof dirties lighting on every roof change
    // (glowGrid.DirtyCell), so only the skylight paths are asserted here.
    t.Log($"solid-to-solid dirties GroundGlow in this build: {Dirtied(() => map.roofGrid.SetRoof(cell, shingle))}");
    t.Assert(Dirtied(() => map.roofGrid.SetRoof(cell, glass)), "solid-to-skylight replacement dirties GroundGlow");
    t.Assert(Dirtied(() => map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed)), "skylight-to-solid replacement dirties GroundGlow");

    // The construction path: a finished skylight frame replacing an existing roof.
    var construction = map.GetComponent<RoofConstructionTracker>();
    construction.AddRecord(cell, glass, 100f);
    a.OnDispose(() => construction.RemoveRecordInternal(cell));
    t.Assert(Dirtied(() => construction.CompleteConstruction(cell)), "completing a skylight over an existing roof dirties GroundGlow");
    t.AreEqual<RoofDef>(glass, map.roofGrid.RoofAt(cell), "the skylight was installed");
  }

  // ---- Asset bundle resolution -------------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum, RequiresMap = false)]
  public static void AssetBundle_ResolvesFromModContentPack(BridgeTestContext t)
  {
    var pack = t.NotNull(Stratum.ModContent, "Stratum records its ModContentPack at construction");
    t.AreEqual(LoadedModManager.GetMod<Stratum>().Content, pack, "ModContent is Stratum's own content pack");
    t.NotNull(AssetBundleManager.AssetBundle, "the roofs asset bundle was found");
    t.Assert(pack.assetBundles.loadedAssetBundles.Contains(AssetBundleManager.AssetBundle!), "the bundle is the one loaded from Stratum's own folder");

    // The fallback lookup must accept local copies and suffixed ids that the old exact match missed.
    t.Assert(pack.PackageId.StartsWith(Stratum.Identifier.ToLowerInvariant(), StringComparison.OrdinalIgnoreCase),
      $"running package id {pack.PackageId} is Stratum's");
  }

  // ---- Show roofs without materials ---------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum)]
  public static void ShowRoofsWithoutMaterials_KeepsStuffableRoofsVisible(BridgeTestContext t)
  {
    var map = t.RequireMap;
    using var a = Arena.Claim(map, 4);
    a.Setting(ref Stratum.Settings.showRoofsWithoutMaterials, false, v => Stratum.Settings.showRoofsWithoutMaterials = v);
    bool god = DebugSettings.godMode;
    DebugSettings.godMode = false;
    a.OnDispose(() => DebugSettings.godMode = god);

    var designators = DefDatabase<DesignationCategoryDef>.AllDefs
      .SelectMany(c => c.AllResolvedDesignators).OfType<BuildCustomRoof>()
      .Where(d => d.PlacingDef is ThingDef { MadeFromStuff: true } td &&
                  (td.researchPrerequisites == null || td.researchPrerequisites.All(r => r.IsFinished)))
      .ToList();
    t.Assert(designators.Count > 0, "at least one researched, stuffable roof designator exists");
    var designator = designators[0];
    var thingDef = (ThingDef)designator.PlacingDef;
    var stuffs = GenStuff.AllowedStuffsFor(thingDef).ToList();
    t.Log($"using {thingDef.defName} ({stuffs.Count} allowed stuffs)");

    // Hide every allowed material: forbidden stacks don't count as available.
    var hidden = stuffs.SelectMany(s => map.listerThings.ThingsOfDef(s)).Where(x => !x.IsForbidden(Faction.OfPlayer)).ToList();
    foreach (var x in hidden) x.SetForbidden(true, warnOnFail: false);
    a.OnDispose(() => { foreach (var x in hidden) if (!x.Destroyed) x.SetForbidden(false, warnOnFail: false); });

    t.Assert(!designator.Visible, "setting off: a stuffable roof with no materials on the map is hidden");
    Stratum.Settings.showRoofsWithoutMaterials = true;
    t.Assert(designator.Visible, "setting on: the roof stays visible without materials");

    // With the setting on, clicking lists every allowed material, not only those in stock.
    Find.WindowStack.Windows.OfType<FloatMenu>().ToList().ForEach(w => Find.WindowStack.TryRemove(w, false));
    designator.ProcessInput(new Event());
    var menu = Find.WindowStack.WindowOfType<FloatMenu>();
    try
    {
      if (stuffs.Count > 1)
      {
        t.NotNull(menu, "clicking the designator opens a material menu");
        t.AreEqual(stuffs.Count, menu!.Private<List<FloatMenuOption>>("options").Count, "the menu lists every allowed material");
      }
    }
    finally
    {
      if (menu != null) Find.WindowStack.TryRemove(menu, doCloseSound: false);
      Find.DesignatorManager.Deselect();
    }
  }

  // ---- Smoothed mountain description --------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum, RequiresMap = false)]
  public static void SmoothedMountainRoof_DescriptionMentionsInfestations(BridgeTestContext t)
  {
    var roof = StratumRoofs.RoofOverheadMountainSmoothed;
    t.Assert(roof.isThickRoof, "the smoothed mountain roof is still a thick roof (so infestations can spawn)");
    t.Assert(roof.description.Contains("infestation", StringComparison.OrdinalIgnoreCase), $"roof description mentions infestations: {roof.description}");
    var buildable = Arena.Def("SolarWeb-Stratum-RoofOverheadMountainSmoothed_Buildable");
    t.Assert(buildable.description.Contains("infestation", StringComparison.OrdinalIgnoreCase), $"buildable description mentions infestations: {buildable.description}");
  }
}
