using UnityEngine;
using RimWorld;
using Verse;

using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.ThingComps;

public class GrowthBooster : ThingComp
{
  private CompPowerTrader? powerComp;
  private DefModExtensions.GrowthBooster? cachedProps;
  private bool cachedInVacuum;

  public DefModExtensions.GrowthBooster? Props => 
    cachedProps ??= parent.def.GetModExtension<DefModExtensions.GrowthBooster>();

  public bool IsActive => (powerComp == null || powerComp.PowerOn) && parent.Spawned && !cachedInVacuum;

  private void UpdateVacuumState()
  {
    cachedInVacuum = parent != null && parent.Spawned && parent.Map != null
      && !RoofBuildings.AllowsVacuum(parent.def)
      && AtmosphereUtility.IsCellInVacuum(parent.Position, parent.Map);
  }

  public override void PostSpawnSetup(bool respawningAfterLoad)
  {
    base.PostSpawnSetup(respawningAfterLoad);
    powerComp = parent.GetComp<CompPowerTrader>();
    UpdateVacuumState();
    parent.Map.GetComponent<MapComponents.GrowthBoosterTracker>()?.Register(this);
  }

  public override void PostDeSpawn(Map map, DestroyMode mode = DestroyMode.Vanish)
  {
    cachedInVacuum = false;
    map.GetComponent<MapComponents.GrowthBoosterTracker>()?.Deregister(this);
    base.PostDeSpawn(map, mode);
  }

  public override void CompTickRare()
  {
    base.CompTickRare();
    UpdateVacuumState();
    if (IsActive && Props != null && Props.emitMist && parent.Map != null)
    {
      if (Rand.Value < 0.3f)
      {
        for (int i = 0; i < 3; i++)
        {
          var pos = parent.Position + GenRadial.RadialPattern[Rand.Range(0, GenRadial.RadialPattern.Length)];
          if (pos.InBounds(parent.Map))
          {
            FleckMaker.ThrowSmoke(pos.ToVector3Shifted(), parent.Map, Rand.Range(0.6f, 1.0f));
          }
        }
      }
    }
  }

  public override string CompInspectStringExtra()
  {
    string baseText = base.CompInspectStringExtra();
    if (parent == null || !parent.Spawned || parent.Map == null) return baseText;

    if (!RoofBuildings.AllowsVacuum(parent.def) && AtmosphereUtility.IsCellInVacuum(parent.Position, parent.Map))
    {
      string notice = "SolarWeb_Stratum_CannotFunctionInVacuum".Translate();
      return string.IsNullOrEmpty(baseText) ? notice : baseText + "\n" + notice;
    }

    return baseText;
  }

  private static readonly Color RingColor = new Color(0.3f, 0.8f, 0.5f, 0.5f);

  public override void PostDrawExtraSelectionOverlays()
  {
    base.PostDrawExtraSelectionOverlays();
    if (parent == null || !parent.Spawned || parent.Map == null) return;
    if (Props != null && Props.radius > 0f)
    {
      GenDraw.DrawRadiusRing(parent.Position, Props.radius, RingColor);
    }
  }
}
