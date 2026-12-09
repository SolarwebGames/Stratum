using RimWorld;
using UnityEngine;
using Verse;
using HediffDefOf = SolarWeb.Stratum.DefOf.HediffDefOf;
using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.Things;

public class CeilingFan : Building
{
  public const float MaxEffectRadius = 4.9f;
  private CompPowerTrader? powerComp;

  public override void SpawnSetup(Map map, bool respawningAfterLoad)
  {
    base.SpawnSetup(map, respawningAfterLoad);
    powerComp = GetComp<CompPowerTrader>();
  }

  public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
  {
    base.DeSpawn(mode);
    powerComp = null;
  }

  public override void TickRare()
  {
    base.TickRare();
    if (!Spawned || Map == null) return;
    if (powerComp == null || !powerComp.PowerOn) return;

    float effectiveness = RoofBuildings.AllowsVacuum(def) ? 1f : AtmosphereUtility.GetCellAirDensity(Position, Map);
    if (effectiveness <= 1f - AtmosphereUtility.FullVacuumCutoff) return;

    Room room = Position.GetRoom(Map);
    if (room == null) return;

    var roomPawns = room.ContainedThings<Pawn>();
    foreach (var pawn in roomPawns)
    {
      if (pawn.GetRoom() == room && pawn.RaceProps.Humanlike && !pawn.Dead)
      {
        if (pawn.Position.DistanceTo(Position) <= MaxEffectRadius && GenSight.LineOfSight(Position, pawn.Position, Map))
        {
          ApplyBreezeHediff(pawn, HediffDefOf.CeilingFanBreeze, 350, effectiveness);
        }
      }
    }
  }

  private void ApplyBreezeHediff(Pawn pawn, HediffDef hediffDef, int durationTicks, float severity)
  {
    if (pawn.health == null || pawn.health.hediffSet == null) return;

    Hediff existing = pawn.health.hediffSet.GetFirstHediffOfDef(hediffDef);
    if (existing == null)
    {
      Hediff hediff = HediffMaker.MakeHediff(hediffDef, pawn);
      hediff.Severity = severity;
      var disappearsComp = hediff.TryGetComp<HediffComp_Disappears>();
      if (disappearsComp != null)
      {
        disappearsComp.ticksToDisappear = durationTicks;
      }
      pawn.health.AddHediff(hediff);
    }
    else
    {
      existing.Severity = severity;
      var disappearsComp = existing.TryGetComp<HediffComp_Disappears>();
      if (disappearsComp != null)
      {
        disappearsComp.ticksToDisappear = durationTicks;
      }
    }
  }

  public override string GetInspectString()
  {
    string baseText = base.GetInspectString();
    if (!Spawned || Map == null || RoofBuildings.AllowsVacuum(def)) return baseText;

    float vacuum = AtmosphereUtility.GetCellVacuum(Position, Map);
    string? notice = null;
    if (vacuum >= AtmosphereUtility.FullVacuumCutoff)
    {
      notice = "SolarWeb_Stratum_CannotFunctionInVacuum".Translate();
    }
    else if (vacuum > AtmosphereUtility.PartialVacuumNoticeThreshold)
    {
      int pct = Mathf.RoundToInt((1f - vacuum) * 100f);
      notice = "SolarWeb_Stratum_VacuumReducedEfficiency".Translate(pct);
    }

    if (string.IsNullOrEmpty(notice)) return baseText;
    return string.IsNullOrEmpty(baseText) ? notice! : baseText + "\n" + notice;
  }

  public override void DrawExtraSelectionOverlays()
  {
    base.DrawExtraSelectionOverlays();
    if (!Spawned || Map == null) return;
    GenDraw.DrawRadiusRing(Position, MaxEffectRadius);
  }
}
