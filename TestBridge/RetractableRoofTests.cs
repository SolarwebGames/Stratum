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

namespace SolarWeb.Stratum.TestBridge;

/// <summary>
/// 0.13.16: "Fixed several causes of retractable roofs getting stuck". A 4x4 room roofed with
/// retractable panels, with a wall-mounted console on the south wall and a conduit row; the
/// battery is optional so the console can be starved.
/// </summary>
public sealed class RetractableRoofTests
{
  private Arena a = null!;
  private RetractableRoofConsole console = null!;
  private CellRect interior;
  private RetractableRoofAnimator animator = null!;

  private const int TransitionBudget = 4000;

  [BridgeTestTearDown]
  public void TearDown(BridgeTestContext t) => Arena.DisposeLive();

  private IEnumerator CanopyRoom(BridgeTestContext t, bool battery = true, bool cutCorners = false)
  {
    a = Arena.Claim(t.RequireMap, 10);
    interior = new CellRect(a.Origin.x + 2, a.Origin.z + 2, 4, 4);
    var ring = interior.ExpandedBy(1);
    var omit = cutCorners ? ring.Corners.ToArray() : [];
    a.Room(interior, Arena.RoofDef("SolarWeb-Stratum-RetractableRoof"), null, false, omit);

    console = a.Spawn<RetractableRoofConsole>(Arena.Def("SolarWeb-Stratum-RetractableRoofConsole"),
      new IntVec3(interior.minX + 1, 0, interior.minZ), rot: Rot4.South);
    var conduits = Enumerable.Range(interior.minX, interior.Width).Select(x => new IntVec3(x, 0, interior.minZ + 1)).ToArray();
    a.PowerNet(battery ? new IntVec3(interior.maxX, 0, interior.maxZ - 1) : null, conduits);
    animator = a.Map.GetComponent<RetractableRoofAnimator>();
    yield return t.Ticks(10);
    t.Assert(console.GetComp<CompPowerTrader>().PowerOn, "the console is powered: " + Arena.PowerState(console));
    t.AreEqual(RetractableRoofConsole.CanopyState.Extended, console.GetCanopyState(), "the canopy starts closed");
  }

  private int PendingCount() => interior.Cells.Count(c => animator.HasPendingRoof(c));

  private IEnumerator Transition(BridgeTestContext t, bool open)
  {
    console.isOpeningRequested = open;
    console.InitiateTransition();
    yield return t.Until(() => !console.isTransitioning, TransitionBudget, open ? "the canopy finishes opening" : "the canopy finishes closing");
    if (!open) yield return t.Until(() => PendingCount() == 0, 600, "closing panels finish landing");
  }

  private void AssertOpen(BridgeTestContext t, string why)
  {
    var closed = interior.Cells.Where(c => a.Map.roofGrid.RoofAt(c) != null || animator.HasPendingRoof(c)).ToList();
    var blocked = console.Private<HashSet<IntVec3>>("blockedCells");
    t.Assert(closed.Count == 0, $"{why}: {closed.Count} canopy cell(s) still closed or about to close: " +
      string.Join(", ", closed.Select(c => $"{c} roof={a.Map.roofGrid.RoofAt(c)?.defName ?? "none"} pending={animator.HasPendingRoof(c)} blocked={blocked.Contains(c)} offset={c - interior.Min}")) +
      $"; console at {console.Position - interior.Min}");
    t.AreEqual(RetractableRoofConsole.CanopyState.Retracted, console.GetCanopyState(), why);
  }

  private void AssertClosed(BridgeTestContext t, string why)
  {
    var open = interior.Cells.Where(c => a.Map.roofGrid.RoofAt(c) == null).ToList();
    t.Assert(open.Count == 0, $"{why}: {open.Count} canopy cell(s) still open: {string.Join(", ", open)}");
    t.AreEqual(RetractableRoofConsole.CanopyState.Extended, console.GetCanopyState(), why);
  }

  // ---- Power ------------------------------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 6000)]
  public IEnumerator LowPower_PausesAtStandbyDraw_ThenResumes(BridgeTestContext t)
  {
    yield return CanopyRoom(t, battery: false);
    var power = console.GetComp<CompPowerTrader>();
    float standby = power.Props.PowerConsumption;
    t.AreClose(-standby, power.PowerOutput, 0.01, "idle: standby draw");

    console.isOpeningRequested = true;
    console.InitiateTransition();
    yield return t.Ticks(30);
    t.Assert(console.isTransitioning, "with no surplus or battery the transition pauses rather than aborting");
    t.AreEqual(RetractableRoofConsole.CanopyState.Extended, console.GetCanopyState(), "no panel moves without power to drive it");
    t.AreClose(-standby, power.PowerOutput, 0.01,
      $"paused: draws standby ({standby} W), not the full transition load ({console.GetActivePowerDraw()} W)");

    a.Battery(new IntVec3(interior.maxX, 0, interior.maxZ - 1));
    yield return t.Until(() => !console.isTransitioning, TransitionBudget, "the transition resumes once a charged battery is connected");
    AssertOpen(t, "the canopy opens fully after resuming");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 2000)]
  public IEnumerator SwitchedOff_DrawsNoPower(BridgeTestContext t)
  {
    yield return CanopyRoom(t);
    var power = console.GetComp<CompPowerTrader>();
    console.GetComp<CompFlickable>().SwitchIsOn = false;
    yield return t.Ticks(5);
    t.Assert(!power.PowerOn, "switched off: the console is unpowered");
    power.PowerOutput = 0f;

    yield return t.Ticks(30);
    t.AreClose(0, power.PowerOutput, 0.01, "an idle console that is switched off must not register a power draw");

    console.isOpeningRequested = true;
    console.InitiateTransition();
    yield return t.Ticks(30);
    t.AreClose(0, power.PowerOutput, 0.01, "a switched-off console with a pending transition must not register a power draw");
    t.AreEqual(RetractableRoofConsole.CanopyState.Extended, console.GetCanopyState(), "nothing moves while switched off");
  }

  // ---- Operation --------------------------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 8000)]
  public IEnumerator WallMountedConsole_OperatedFromAdjacentCell(BridgeTestContext t)
  {
    yield return CanopyRoom(t);
    var pawn = a.Colonist(interior.CenterCell + new IntVec3(1, 0, 1));
    console.isOpeningRequested = true;
    console.jobPending = true;

    var giver = Arena.Giver<Givers.OperateRetractableRoofConsole>();
    t.AreEqual(PathEndMode.Touch, giver.PathEndMode, "the console is approached by touch, not an interaction cell");
    t.Assert(pawn.CanReach(console, PathEndMode.Touch, Danger.Deadly), "the pawn can touch the wall-mounted console");
    t.Assert(giver.HasJobOnThing(pawn, console, forced: true), "the operate work giver offers the job");
    var job = giver.JobOnThing(pawn, console, forced: true);
    t.NotNull(job, "the operate work giver makes a job");

    Arena.Order(pawn, job!);
    yield return t.Until(() => console.isTransitioning || console.GetCanopyState() != RetractableRoofConsole.CanopyState.Extended,
      3000, "the colonist operates the console");
    yield return t.Until(() => !console.isTransitioning, TransitionBudget, "the canopy finishes opening");
    AssertOpen(t, "operating the console opens the canopy");
  }

  // ---- Re-toggling ------------------------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum, RequiresMap = true)]
  public void Animator_DeduplicatesAndCancelsPendingRoofs(BridgeTestContext t)
  {
    a = Arena.Claim(t.RequireMap, 4);
    var anim = a.Map.GetComponent<RetractableRoofAnimator>();
    var def = Arena.RoofDef("SolarWeb-Stratum-RetractableRoof");
    IntVec3 cell = a.At(1, 1);
    anim.AddPendingRoof(cell, def, null, UnityEngine.Color.white, 100, 500);
    anim.AddPendingRoof(cell, def, null, UnityEngine.Color.white, 100, 500);
    a.OnDispose(() => anim.CancelPendingRoof(cell));
    var pending = anim.Private<IList>("pendingRoofs");
    int forCell = pending.Cast<object>().Count(p => (IntVec3)p.GetType().GetField("cell")!.GetValue(p)! == cell);
    t.AreEqual(1, forCell, "re-adding a pending roof for a cell replaces the stale one");
    t.Assert(anim.HasPendingRoof(cell), "the cell has a pending roof");
    anim.CancelPendingRoof(cell);
    t.Assert(!anim.HasPendingRoof(cell), "cancelling clears it");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 12000)]
  public IEnumerator Reopening_MidClose_EndsFullyOpen(BridgeTestContext t)
  {
    yield return CanopyRoom(t);
    yield return Transition(t, open: true);
    AssertOpen(t, "precondition");

    console.isOpeningRequested = false;
    console.InitiateTransition();
    yield return t.Until(() => PendingCount() > 0, 1000, "closing panels are in flight");
    t.Log($"re-opening with {PendingCount()} panel(s) in flight, ring {console.currentRingIndex}");
    t.Assert(console.GetCanopyState() != RetractableRoofConsole.CanopyState.Retracted,
      "in-flight panels count as closed, so the canopy can be re-opened");

    yield return Transition(t, open: true);
    yield return t.Ticks(600);
    AssertOpen(t, "after re-opening mid-close, stale panels must not land");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 12000)]
  public IEnumerator Reopening_AsLastPanelsLand_EndsFullyOpen(BridgeTestContext t)
  {
    yield return CanopyRoom(t);
    yield return Transition(t, open: true);

    console.isOpeningRequested = false;
    console.InitiateTransition();
    yield return t.Until(() => !console.isTransitioning, TransitionBudget, "the close sequence finishes issuing panels");
    int inFlight = PendingCount();
    t.Log($"re-opening with {inFlight} panel(s) still landing");
    t.Assert(inFlight > 0, "precondition: the innermost panels are still in flight");

    yield return Transition(t, open: true);
    yield return t.Ticks(600);
    AssertOpen(t, "after re-opening while the last panels land, they must not close the canopy");
  }

  // ---- Ring count / geometry --------------------------------------------------------------------

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 12000)]
  public IEnumerator ShrinkingRingCount_WhileClosing_DoesNotAbort(BridgeTestContext t)
  {
    yield return CanopyRoom(t);
    yield return Transition(t, open: true);

    console.isOpeningRequested = false;
    console.InitiateTransition();
    // The rings were rebuilt with fewer entries than the index the close had reached.
    console.currentRingIndex = 99;
    yield return t.Until(() => !console.isTransitioning, TransitionBudget, "the close completes");
    yield return t.Until(() => PendingCount() == 0, 600, "closing panels finish landing");
    AssertClosed(t, "the canopy closes fully despite the stale ring index");
  }

  [BridgeTest(Category = Cat.Stratum, MaxTicks = 6000)]
  public IEnumerator CutCornerRoom_OpensCornerTiles(BridgeTestContext t)
  {
    yield return CanopyRoom(t, cutCorners: true);
    var room = interior.CenterCell.GetRoom(a.Map);
    t.Assert(!room.TouchesMapEdge && !room.PsychologicallyOutdoors, "precondition: the cut-corner room is still enclosed");
    t.AreEqual(interior.Area, room.CellCount, "precondition: the room is exactly the interior");

    yield return Transition(t, open: true);
    var blocked = console.Private<HashSet<IntVec3>>("blockedCells");
    t.Assert(blocked.Count == 0, $"no canopy cells blocked: {string.Join(", ", blocked)}");
    AssertOpen(t, "cells diagonal to a missing corner wall still open");
  }
}
