using System.Collections;
using System.Linq;
using RimWorld;
using Verse;

using SolarWeb.RimTestBridge.Testing;
using SolarWeb.Stratum.Hooks;
using SolarWeb.Stratum.MapComponents;
using SolarWeb.Stratum.Patches;
using SolarWeb.Stratum.Utilities;
using StratumRoofs = SolarWeb.Stratum.DefOf.RoofDefOf;

namespace SolarWeb.Stratum.TestBridge;

/// <summary>0.13.16: drop pods beside roofs, and hardened skyfaller interception.</summary>
public static class SkyfallerTests
{
  [BridgeTestTearDown]
  public static void TearDown(BridgeTestContext t) => Arena.DisposeLive();

  private static Skyfaller Pod(Arena a, IntVec3 cell, Thing? cargo, params string[] questTags)
  {
    var transporter = (ActiveTransporter)ThingMaker.MakeThing(ThingDefOf.ActiveDropPod);
    transporter.Contents = new ActiveTransporterInfo();
    if (cargo != null) transporter.Contents.innerContainer.TryAdd(cargo);
    var pod = SkyfallerMaker.SpawnSkyfaller(ThingDefOf.DropPodIncoming, transporter, cell, a.Map);
    if (questTags.Length > 0) pod.questTags = questTags.ToList();
    a.Track(pod);
    return pod;
  }

  /// <summary>Makes the roof at <paramref name="cell"/> intercept every skyfaller, independent of roof stats.</summary>
  private static void InterceptAt(Arena a, IntVec3 cell)
  {
    MapHookRegistry.DropPodRoofInterceptionHandler handler = (Map m, IntVec3 c, int dmg, ref int hp) =>
    {
      if (m != a.Map || c != cell) return false;
      hp = 10_000;
      return true;
    };
    var reg = MapHookRegistry.Get(a.Map)!;
    reg.Register(MapHookRegistry.HookId.DropPodRoofInterception, handler);
    a.OnDispose(() => reg.Unregister(MapHookRegistry.HookId.DropPodRoofInterception, handler));
    a.Setting(ref Stratum.Settings.enableDropPodInterception, true, v => Stratum.Settings.enableDropPodInterception = v);
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 1500)]
  public static IEnumerator DropPod_BesideRoofedBuilding_LeavesRoofEdgesIntact(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 8);
    var map = a.Map;
    var grid = map.GetComponent<RoofIntegrityGrid>();
    var roofed = new CellRect(a.Origin.x + 1, a.Origin.z + 1, 3, 3);
    foreach (var c in roofed) a.Roof(c, StratumRoofs.HullPlating);
    IntVec3 landing = new(roofed.maxX + 1, 0, roofed.CenterCell.z);
    t.Assert(!landing.Roofed(map), "the pod lands on open ground");
    var edges = roofed.Cells.Where(c => c.AdjacentTo8Way(landing)).ToList();
    t.AreEqual(3, edges.Count, "three roof cells border the landing cell");
    var before = edges.ToDictionary(c => c, c => grid.GetHitPoints(c));

    var steel = ThingMaker.MakeThing(ThingDefOf.Steel);
    steel.stackCount = 10;
    var pod = Pod(a, landing, steel);
    t.Assert(Skyfaller_Patch.HitRoof_Prefix(pod), "an unroofed footprint falls through to vanilla (which hits nothing)");
    foreach (var c in edges) t.AreEqual(before[c], grid.GetHitPoints(c), $"roof at {c} undamaged by the prefix");

    // And for real: let it land.
    yield return t.Until(() => pod.Destroyed, 1200, "the drop pod lands");
    foreach (var c in edges)
    {
      t.AreEqual<RoofDef>(StratumRoofs.HullPlating, map.roofGrid.RoofAt(c), $"roof at {c} still there");
      t.AreEqual(before[c], grid.GetHitPoints(c), $"roof at {c} undamaged by the landing");
    }
  }

  [BridgeTest(Category = Cat.Stratum, RequiresMap = false)]
  public static void SkyfallerHitPoints_FallBackForUnpatchedDefs(BridgeTestContext t)
  {
    t.AreEqual(300, RoofInterceptionUtility.GetSkyfallerHitPoints(null), "null def uses the drop pod default");
    int podHp = ThingDefOf.DropPodIncoming.BaseMaxHitPoints;
    t.Assert(podHp > 0, "vanilla drop pods are patched with hit points");
    t.AreEqual(podHp, RoofInterceptionUtility.GetSkyfallerHitPoints(ThingDefOf.DropPodIncoming), "a patched def keeps its own hit points");

    // A modded skyfaller that does not inherit SkyfallerBase has no MaxHitPoints stat base. The stat
    // floors at 1 (default 100), so BaseMaxHitPoints is never <= 0 for such a def.
    var unpatched = new ThingDef { defName = "StratumTest_UnpatchedSkyfaller" };
    t.Log($"unpatched BaseMaxHitPoints = {unpatched.BaseMaxHitPoints}");
    t.AreEqual(300, RoofInterceptionUtility.GetSkyfallerHitPoints(unpatched),
      "a skyfaller without patched hit points uses the drop pod default (300)");
  }

  [BridgeTest(Category = Cat.Stratum, RequiresMap = false)]
  public static void PatchedSkyfallers_KeepTheirOwnHitPoints(BridgeTestContext t)
  {
    var official = DefDatabase<ThingDef>.AllDefs
      .Where(d => d.skyfaller != null && d.modContentPack is { IsOfficialMod: true })
      .ToList();
    t.Assert(official.Count > 0, "official skyfaller defs are loaded");
    var changed = official
      .Where(d => RoofInterceptionUtility.GetSkyfallerHitPoints(d) != d.BaseMaxHitPoints)
      .Select(d => $"{d.defName}: {RoofInterceptionUtility.GetSkyfallerHitPoints(d)} vs own {d.BaseMaxHitPoints}")
      .ToList();
    t.Assert(changed.Count == 0, "Stratum's MaxHitPoints patch covers every official skyfaller, so none falls back: " + string.Join("; ", changed));
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void ZeroHitPointPods_DoNotBounceOffWeakRoofs(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 4);
    IntVec3 cell = a.At(1, 1);
    a.Roof(cell, StratumRoofs.RoofThatch);
    RoofIntegrityGrid? grid = null;
    t.Assert(RoofInterceptionUtility.WouldRoofStopSkyfaller(a.Map, cell, 0, ref grid),
      "precondition: with 0 HP any roof would stop the pod (the old behaviour)");
    var unpatched = new ThingDef { defName = "StratumTest_UnpatchedSkyfaller2" };
    t.Assert(!RoofInterceptionUtility.WouldRoofStopSkyfaller(a.Map, cell, RoofInterceptionUtility.GetSkyfallerHitPoints(unpatched), ref grid),
      "a thatch roof does not stop a zero-HP modded pod once the fallback applies");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void InterceptedPod_RelocatesCargoAndKeepsQuestTags(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 6);
    var map = a.Map;
    IntVec3 cell = a.At(2, 2);
    a.Roof(cell, StratumRoofs.ReinforcedHullPlating);
    InterceptAt(a, cell);

    var steel = ThingMaker.MakeThing(ThingDefOf.Steel);
    steel.stackCount = 25;
    var pod = Pod(a, cell, steel, "StratumTest_Quest");
    var transporter = pod.innerContainer.OfType<ActiveTransporter>().Single();
    var podsBefore = map.listerThings.ThingsOfDef(ThingDefOf.DropPodIncoming).ToList();

    t.Assert(!Skyfaller_Patch.HitRoof_Prefix(pod), "an intercepted pod is handled by Stratum");
    t.Assert(pod.Destroyed, "the original pod is gone");
    t.Assert(!transporter.Destroyed, "its cargo was not destroyed with it");
    t.Assert(!steel.Destroyed, "the cargo's contents were not destroyed");

    var relocated = map.listerThings.ThingsOfDef(ThingDefOf.DropPodIncoming).OfType<Skyfaller>()
      .Where(s => !podsBefore.Contains(s)).ToList();
    t.AreEqual(1, relocated.Count, "exactly one replacement pod was launched");
    a.Track(relocated[0]);
    t.Assert(relocated[0].innerContainer.Contains(transporter), "the replacement pod carries the original cargo");
    t.Assert(relocated[0].questTags?.Contains("StratumTest_Quest") == true, "quest tags carry over to the replacement pod");
    t.Assert(relocated[0].Position != cell, "the replacement lands somewhere else");
    t.AreEqual(pod.Rotation, relocated[0].Rotation, "the replacement keeps the pod's rotation");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void InterceptedSkyfallerWithoutTransferableCargo_PunchesThrough(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 6);
    IntVec3 cell = a.At(2, 2);
    a.Roof(cell, StratumRoofs.ReinforcedHullPlating);
    InterceptAt(a, cell);

    // Looks empty to Stratum - e.g. a modded skyfaller keeping its payload in its own fields.
    var pod = SkyfallerMaker.SpawnSkyfaller(ThingDefOf.DropPodIncoming, cell, a.Map);
    a.Track(pod);
    t.Assert(!pod.innerContainer.Any, "precondition: nothing in innerContainer");

    t.Assert(Skyfaller_Patch.HitRoof_Prefix(pod), "a non-decoy with no transferable cargo is left to vanilla (punches through)");
    t.Assert(!pod.Destroyed, "it was not silently destroyed");
  }

  [BridgeTest(Category = Cat.Stratum)]
  public static void InterceptedDecoy_VanishesWithoutRelocation(BridgeTestContext t)
  {
    using var a = Arena.Claim(t.RequireMap, 6);
    var map = a.Map;
    IntVec3 cell = a.At(2, 2);
    a.Roof(cell, StratumRoofs.ReinforcedHullPlating);
    InterceptAt(a, cell);

    var decoy = Pod(a, cell, cargo: null);
    Skyfaller_Patch.RegisterDecoy(decoy.thingIDNumber);
    int podsBefore = map.listerThings.ThingsOfDef(ThingDefOf.DropPodIncoming).Count;

    t.Assert(!Skyfaller_Patch.HitRoof_Prefix(decoy), "a registered decoy is handled by Stratum");
    t.Assert(decoy.Destroyed, "the decoy is destroyed at the roof");
    t.AreEqual(podsBefore - 1, map.listerThings.ThingsOfDef(ThingDefOf.DropPodIncoming).Count, "no replacement pod is launched for a decoy");
  }
}
