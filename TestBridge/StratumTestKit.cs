using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

using SolarWeb.Stratum.Hooks;
using SolarWeb.Stratum.MapComponents;
using SolarWeb.RimTestBridge.Testing;

namespace SolarWeb.Stratum.TestBridge;

/// <summary>Category every Stratum in-game test uses.</summary>
internal static class Cat
{
  public const string Stratum = "Stratum";
}

/// <summary>
/// A cleared patch of map one test owns. Everything a test changes through it - things, roofs,
/// terrain, areas, settings, hooks - is undone on <see cref="Dispose"/>, so tests can share one
/// quick-test map. Patches are never handed out twice in a session, so a leftover from a failed
/// cleanup cannot leak into a later test either.
/// </summary>
internal sealed class Arena : IDisposable
{
  private static readonly Dictionary<Map, List<CellRect>> claimed = [];
  private static readonly List<Arena> live = [];

  /// <summary>
  /// Disposes every arena still open. The runner drops a failed coroutine without disposing it, so
  /// a `using` in a test that fails inside a wait never runs; every test class calls this from its
  /// teardown so hooks, settings and things never leak into the next test.
  /// </summary>
  public static void DisposeLive()
  {
    for (int i = live.Count - 1; i >= 0; i--) live[i].Dispose();
    live.Clear();
  }

  public Map Map { get; }
  public CellRect Rect { get; }
  public IntVec3 Origin => Rect.Min;

  private readonly List<Thing> spawned = [];
  private readonly HashSet<IntVec3> roofedCells = [];
  private readonly List<Action> undo = [];
  private bool disposed;

  private Arena(Map map, CellRect rect)
  {
    Map = map;
    Rect = rect;
  }

  /// <summary>Cell at (dx, dz) from the arena's south-west corner.</summary>
  public IntVec3 At(int dx, int dz) => new(Origin.x + dx, 0, Origin.z + dz);

  /// <param name="anyTerrain">Accept any terrain (e.g. open space on an SOS2 ship map).</param>
  public static Arena Claim(Map map, int size = 16, bool anyTerrain = false)
  {
    if (!claimed.TryGetValue(map, out var used))
    {
      used = [];
      claimed[map] = used;
    }

    const int margin = 8;
    const int step = 4;
    // Centre-out, so arenas land near the colony where the map is revealed and flat.
    var origins = new List<IntVec3>();
    for (int x = margin; x + size < map.Size.x - margin; x += step)
      for (int z = margin; z + size < map.Size.z - margin; z += step)
        origins.Add(new IntVec3(x, 0, z));
    IntVec3 centre = map.Center;
    origins.Sort((a, b) => (a - centre).LengthHorizontalSquared.CompareTo((b - centre).LengthHorizontalSquared));

    foreach (var o in origins)
    {
      var rect = new CellRect(o.x, o.z, size, size);
      var padded = rect.ExpandedBy(2);
      if (used.Any(r => r.Overlaps(padded))) continue;
      if (!IsUsable(map, padded, anyTerrain)) continue;

      used.Add(padded);
      var arena = new Arena(map, rect);
      arena.Prepare();
      live.Add(arena);
      return arena;
    }

    throw new BridgeTestFailure($"No free {size}x{size} arena left on {map}.");
  }

  private static bool IsUsable(Map map, CellRect rect, bool anyTerrain)
  {
    foreach (var c in rect)
    {
      if (!c.InBounds(map) || c.Fogged(map)) return false;
      if (map.roofGrid.Roofed(c)) return false;
      var terrain = c.GetTerrain(map);
      if (!anyTerrain)
      {
        if (terrain == null || terrain.IsWater || terrain.passability == Traversability.Impassable) return false;
        if (!terrain.affordances.Contains(TerrainAffordanceDefOf.Heavy)) return false;
      }
      foreach (var t in c.GetThingList(map))
      {
        if (t is Building || t is Pawn || t.def.category == ThingCategory.Building) return false;
      }
      if (map.zoneManager.ZoneAt(c) != null) return false;
    }
    return true;
  }

  /// <summary>Clears plants, items and filth, and takes the cells out of the home area.</summary>
  private void Prepare()
  {
    var toClear = new List<Thing>();
    foreach (var c in Rect.ExpandedBy(1))
    {
      foreach (var t in c.GetThingList(Map))
      {
        if (t is not Pawn && t is not Building) toClear.Add(t);
      }
    }
    foreach (var t in toClear.Distinct())
    {
      if (!t.Destroyed) t.Destroy();
    }
    var home = Map.areaManager.Home;
    foreach (var c in Rect) home[c] = false;
  }

  // ---- things -----------------------------------------------------------------------------------

  public T Spawn<T>(ThingDef def, IntVec3 cell, ThingDef? stuff = null, Rot4? rot = null, Faction? faction = null) where T : Thing
  {
    var thing = ThingMaker.MakeThing(def, stuff ?? (def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null));
    if (thing.def.CanHaveFaction) thing.SetFaction(faction ?? Faction.OfPlayer);
    var result = GenSpawn.Spawn(thing, cell, Map, rot ?? Rot4.North, WipeMode.Vanish);
    Track(result);
    return result as T ?? throw new BridgeTestFailure($"Spawned {def.defName} is a {result.GetType().Name}, not a {typeof(T).Name}.");
  }

  public Thing Spawn(ThingDef def, IntVec3 cell, ThingDef? stuff = null, Rot4? rot = null) => Spawn<Thing>(def, cell, stuff, rot);

  public Thing Spawn(string defName, IntVec3 cell, ThingDef? stuff = null, Rot4? rot = null) =>
    Spawn<Thing>(Def(defName), cell, stuff, rot);

  public void Track(Thing thing) => spawned.Add(thing);

  public static ThingDef Def(string defName) =>
    DefDatabase<ThingDef>.GetNamedSilentFail(defName) ?? throw new BridgeTestFailure($"ThingDef {defName} is not loaded.");

  public Pawn Colonist(IntVec3 cell)
  {
    var request = new PawnGenerationRequest(PawnKindDefOf.Colonist, Faction.OfPlayer, forceGenerateNewPawn: true,
      canGeneratePawnRelations: false, mustBeCapableOfViolence: false, allowFood: false, allowAddictions: false);
    // Tests force work jobs directly, which skips the work-type checks the scheduler makes, so a
    // colonist incapable of construction would trip vanilla's disabled-stat consistency check.
    Pawn pawn = PawnGenerator.GeneratePawn(request);
    for (int attempt = 0; pawn.CombinedDisabledWorkTags != WorkTags.None && attempt < 100; attempt++)
    {
      pawn = PawnGenerator.GeneratePawn(request);
    }
    if (pawn.CombinedDisabledWorkTags != WorkTags.None)
      throw new BridgeTestFailure($"Could not generate a colonist without disabled work ({pawn.CombinedDisabledWorkTags}).");
    GenSpawn.Spawn(pawn, cell, Map);
    Track(pawn);
    // Keep test pawns from wandering off or breaking mid-test.
    pawn.needs?.mood?.thoughts?.memories?.Memories.Clear();
    if (pawn.workSettings != null)
    {
      pawn.workSettings.EnableAndInitialize();
    }
    return pawn;
  }

  public void Wall(IntVec3 cell) => Spawn(ThingDefOf.Wall, cell, ThingDefOf.Steel);

  /// <summary>
  /// Walls the ring around <paramref name="interior"/> (minus <paramref name="omit"/>) and roofs the
  /// interior with <paramref name="roof"/>. Returns the room's cells.
  /// </summary>
  public CellRect Room(CellRect interior, RoofDef? roof, ThingDef? roofStuff = null, bool roofWalls = false, params IntVec3[] omit)
  {
    var ring = interior.ExpandedBy(1);
    foreach (var c in ring.EdgeCells)
    {
      if (omit.Contains(c)) continue;
      Wall(c);
    }
    if (roof != null)
    {
      foreach (var c in roofWalls ? ring : interior)
      {
        if (omit.Contains(c)) continue;
        Roof(c, roof, roofStuff);
      }
    }
    Map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
    return interior;
  }

  // ---- roofs ------------------------------------------------------------------------------------

  public void Roof(IntVec3 cell, RoofDef? def, ThingDef? stuff = null)
  {
    roofedCells.Add(cell);
    Map.roofGrid.SetRoof(cell, def);
    var grid = Map.GetComponent<RoofIntegrityGrid>();
    if (def != null) grid?.InitializeRoof(cell, def, stuff);
    else grid?.RemoveRoof(cell);
  }

  public static RoofDef RoofDef(string defName) =>
    DefDatabase<RoofDef>.GetNamedSilentFail(defName) ?? throw new BridgeTestFailure($"RoofDef {defName} is not loaded.");

  public void Home(IntVec3 cell) => Map.areaManager.Home[cell] = true;

  // ---- power ------------------------------------------------------------------------------------

  /// <summary>
  /// A working power net: conduits on <paramref name="conduitCells"/>, a full battery on
  /// <paramref name="batteryCell"/>, and unlimited power for the length of the test, so every
  /// consumer within 6 cells of a conduit is powered. Call after spawning the consumers.
  /// </summary>
  public void PowerNet(IntVec3? batteryCell, params IntVec3[] conduitCells)
  {
    bool prev = DebugSettings.unlimitedPower;
    DebugSettings.unlimitedPower = true;
    undo.Add(() => DebugSettings.unlimitedPower = prev);

    foreach (var c in conduitCells) Spawn(ThingDefOf.PowerConduit, c);
    if (batteryCell.HasValue) Battery(batteryCell.Value);
    Settle();
  }

  public Thing Battery(IntVec3 cell)
  {
    var battery = Spawn(ThingDefOf.Battery, cell);
    battery.TryGetComp<CompPowerBattery>()?.SetStoredEnergyPct(1f);
    Settle();
    return battery;
  }

  /// <summary>Lets the power net manager and region updater catch up without stepping a game tick.</summary>
  public void Settle()
  {
    Map.powerNetManager.UpdatePowerNetsAndConnections_First();
    Map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
    Map.powerNetManager.PowerNetsTick();
    // Vanilla switches waiting consumers on a few at a time at random; with unlimited power on, do it
    // now so tests start from a powered state.
    if (DebugSettings.unlimitedPower)
    {
      foreach (var t in spawned)
      {
        var c = t.TryGetComp<CompPowerTrader>();
        if (c != null && c.PowerNet != null && !c.PowerOn && FlickUtility.WantsToBeOn(t) && !t.IsBrokenDown()) c.PowerOn = true;
      }
    }
  }

  public static string PowerState(Thing thing)
  {
    var c = thing.TryGetComp<CompPowerTrader>();
    if (c == null) return $"{thing.def.defName}: no CompPowerTrader";
    return $"{thing.def.defName}@{thing.Position}: PowerOn={c.PowerOn} net={(c.PowerNet == null ? "none" : $"{c.PowerNet.powerComps.Count} comps, gain {c.PowerNet.CurrentEnergyGainRate():F0}")} " +
           $"connectParent={c.connectParent?.parent?.def.defName ?? "none"} wantsOn={FlickUtility.WantsToBeOn(thing)} output={c.PowerOutput}";
  }

  // ---- scoped overrides -------------------------------------------------------------------------

  public void OnDispose(Action action) => undo.Add(action);

  /// <summary>
  /// Exterior vacuum for this map, through the 0.13.19 ExteriorVacuumCheck hook. Set
  /// <see cref="Dial.Value"/> to change it mid-test; null defers to the next handler.
  /// </summary>
  public Dial ExteriorVacuum(float? fraction = null)
  {
    var dial = new Dial { Value = fraction };
    MapHookRegistry.ExteriorVacuumCheckHandler handler = m => m == Map ? dial.Value : null;
    var reg = MapHookRegistry.Get(Map) ?? throw new BridgeTestFailure("No MapHookRegistry on the map.");
    reg.Register(MapHookRegistry.HookId.ExteriorVacuumCheck, handler);
    undo.Add(() => reg.Unregister(MapHookRegistry.HookId.ExteriorVacuumCheck, handler));
    return dial;
  }

  /// <summary>Interior vacuum at specific cells, through the 0.13.19 CellVacuumCheck hook.</summary>
  public Dial CellVacuum(float? fraction, params IntVec3[] cells)
  {
    var dial = new Dial { Value = fraction };
    var set = new HashSet<IntVec3>(cells);
    MapHookRegistry.CellVacuumCheckHandler handler = (m, c) => m == Map && set.Contains(c) ? dial.Value : null;
    var reg = MapHookRegistry.Get(Map) ?? throw new BridgeTestFailure("No MapHookRegistry on the map.");
    reg.Register(MapHookRegistry.HookId.CellVacuumCheck, handler);
    undo.Add(() => reg.Unregister(MapHookRegistry.HookId.CellVacuumCheck, handler));
    return dial;
  }

  public sealed class Dial
  {
    public float? Value;
  }

  /// <summary>Clear weather for the test: skylight cleaning is suppressed in rain and snow.</summary>
  public void ClearWeather()
  {
    var wm = Map.weatherManager;
    var (cur, last) = (wm.curWeather, wm.lastWeather);
    wm.curWeather = WeatherDefOf.Clear;
    wm.lastWeather = WeatherDefOf.Clear;
    undo.Add(() => { wm.curWeather = cur; wm.lastWeather = last; });
  }

  public void Setting<T>(ref T field, T value, Action<T> restore)
  {
    T prev = field;
    field = value;
    undo.Add(() => restore(prev));
  }

  // ---- AI ---------------------------------------------------------------------------------------

  public static T Giver<T>() where T : WorkGiver =>
    DefDatabase<WorkGiverDef>.AllDefs.Select(d => d.Worker).OfType<T>().FirstOrDefault()
    ?? throw new BridgeTestFailure($"No WorkGiverDef uses {typeof(T).Name}.");

  /// <summary>Starts <paramref name="job"/> on <paramref name="pawn"/> as a forced player order.</summary>
  public static void Order(Pawn pawn, Job job)
  {
    job.playerForced = true;
    pawn.jobs.StartJob(job, JobCondition.InterruptForced, resumeCurJobAfterwards: false);
  }

  /// <summary>Wraps a wait condition so every job change of <paramref name="pawn"/> is logged.</summary>
  public static Func<bool> LoggingJobs(BridgeTestContext t, Pawn pawn, Func<bool> condition, Func<string>? state = null)
  {
    string? last = null;
    return () =>
    {
      string now = $"{pawn.CurJob?.def.defName ?? "none"} {pawn.CurJob?.targetA} {pawn.CurJob?.targetB} at {pawn.Position}{(pawn.MentalStateDef != null ? " mental:" + pawn.MentalStateDef.defName : "")}{(state != null ? " | " + state() : "")}";
      if (now != last) { t.Log(now); last = now; }
      return condition();
    };
  }

  // ---- teardown ---------------------------------------------------------------------------------

  public void Dispose()
  {
    if (disposed) return;
    disposed = true;
    live.Remove(this);

    for (int i = undo.Count - 1; i >= 0; i--)
    {
      try { undo[i](); }
      catch (Exception ex) { Log.Warning($"[Stratum tests] cleanup step failed: {ex.Message}"); }
    }

    var grid = Map.GetComponent<RoofIntegrityGrid>();
    foreach (var c in roofedCells)
    {
      if (!c.InBounds(Map)) continue;
      Map.roofGrid.SetRoof(c, null);
      grid?.RemoveRoof(c);
    }

    // Anything that ended up in the arena (relocated pods, dropped items, frames) goes too.
    foreach (var c in Rect.ExpandedBy(1))
    {
      foreach (var t in c.GetThingList(Map).ToList())
      {
        if (!spawned.Contains(t) && t is not Pawn) spawned.Add(t);
      }
      foreach (var d in Map.designationManager.AllDesignationsAt(c).ToList())
        Map.designationManager.RemoveDesignation(d);
      Map.areaManager.Home[c] = false;
      Map.areaManager.NoRoof[c] = false;
      Map.areaManager.BuildRoof[c] = false;
    }

    for (int i = spawned.Count - 1; i >= 0; i--)
    {
      var t = spawned[i];
      try
      {
        if (t is Pawn p && !p.Destroyed)
        {
          p.jobs?.StopAll();
          if (p.Spawned) p.DeSpawn();
          if (!p.Destroyed) p.Destroy();
          Find.WorldPawns.RemoveAndDiscardPawnViaGC(p);
        }
        else if (!t.Destroyed)
        {
          t.Destroy();
        }
      }
      catch (Exception ex) { Log.Warning($"[Stratum tests] could not remove {t}: {ex.Message}"); }
    }
    Map.regionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms();
  }
}

internal static class TestExtensions
{
  /// <summary>
  /// A Keyed string that resolved. A missing key comes back as the key itself, which is how a
  /// translation regression shows up in game.
  /// </summary>
  public static string Resolved(this BridgeTestContext t, string key)
  {
    t.Assert(key.CanTranslate(), $"Translation key {key} is missing from Languages/English.");
    return key.Translate();
  }

  public static bool Contains(this string? haystack, string needle, StringComparison cmp) =>
    haystack != null && haystack.IndexOf(needle, cmp) >= 0;

  public static T Private<T>(this object instance, string field) =>
    (T)AccessTools.Field(instance.GetType(), field).GetValue(instance);
}
