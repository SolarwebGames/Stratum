using System.Collections.Generic;
using UnityEngine;
using Verse;
using RimWorld;

namespace SolarWeb.Stratum.ThingComps;

[StaticConstructorOnStartup]
public class PowerPlantSolarRooftop : CompPowerPlantSolar
{
  private static readonly Material PowerPlantSolarBarFilledMat = SolidColorMaterials.SimpleSolidColorMaterial(new Color(0.5f, 0.475f, 0.1f));
  private static readonly Material PowerPlantSolarBarUnfilledMat = SolidColorMaterials.SimpleSolidColorMaterial(new Color(0.15f, 0.15f, 0.15f));

  // Map-wide cache: Key is (map.uniqueID << 32) | def.index. Value stores (tick, calculatedPowerOutput).
  private static readonly Dictionary<long, KeyValuePair<int, float>> globalOutputCache = [];

  private float cachedPowerOutput;

  protected override float DesiredPowerOutput
  {
    get
    {
      if (parent == null || parent.Map == null || Find.TickManager == null) return 0f;
      var map = parent.Map;

      long key = ((long)map.uniqueID << 32) | (uint)parent.def.index;
      int currentTick = Find.TickManager.TicksGame;

      if (globalOutputCache.TryGetValue(key, out var cached) && cached.Key == currentTick)
      {
        return cached.Value;
      }

      float value = Mathf.Lerp(0f, 0f - base.Props.PowerConsumption, map.skyManager.CurSkyGlow);
      globalOutputCache[key] = new KeyValuePair<int, float>(currentTick, value);
      return value;
    }
  }

  public override void PostSpawnSetup(bool respawningAfterLoad)
  {
    base.PostSpawnSetup(respawningAfterLoad);
    UpdatePowerOutputForce();
  }

  /// <summary>Drops the cached output for a map that is going away.</summary>
  public static void ClearCacheForMap(Map map)
  {
    if (map == null) return;
    long prefix = (long)map.uniqueID << 32;
    var stale = new List<long>();
    foreach (var key in globalOutputCache.Keys)
    {
      if ((key & ~0xFFFFFFFFL) == prefix) stale.Add(key);
    }
    for (int i = 0; i < stale.Count; i++)
    {
      globalOutputCache.Remove(stale[i]);
    }
  }

  public override void UpdateDesiredPowerOutput()
  {
    if (parent == null || !parent.Spawned || parent.Map == null || Find.TickManager == null) return;

    if ((parent.thingIDNumber + Find.TickManager.TicksGame) % 30 == 0)
    {
      UpdatePowerOutputForce();
    }
    else
    {
      base.PowerOutput = cachedPowerOutput;
    }
  }

  private void UpdatePowerOutputForce()
  {
    if ((breakdownableComp != null && breakdownableComp.BrokenDown) || 
        (refuelableComp != null && !refuelableComp.HasFuel) || 
        (flickableComp != null && !flickableComp.SwitchIsOn) || 
        (autoPoweredComp != null && !autoPoweredComp.WantsToBeOn) || 
        (toxifier != null && !toxifier.CanPolluteNow) || 
        !base.PowerOn)
    {
      cachedPowerOutput = 0f;
    }
    else
    {
      cachedPowerOutput = DesiredPowerOutput;
    }
    base.PowerOutput = cachedPowerOutput;
  }

  public override void PostDraw()
  {
    if (parent == null || !parent.Spawned || parent.Map == null || parent.def == null) return;

    Vector2 drawSize = parent.def.graphicData != null ? parent.def.graphicData.drawSize : Vector2.one;
    Vector2 relativeBarSize = new Vector2(drawSize.x * 0.575f, drawSize.y * 0.035f);

    GenDraw.FillableBarRequest r = new GenDraw.FillableBarRequest
    {
      center = parent.DrawPos + Vector3.up * 0.1f,
      size = relativeBarSize,
      fillPercent = base.PowerOutput / (0f - base.Props.PowerConsumption),
      filledMat = PowerPlantSolarBarFilledMat,
      unfilledMat = PowerPlantSolarBarUnfilledMat,
      margin = 0.15f * (drawSize.x / 4f)
    };

    Rot4 rotation = parent.Rotation;
    rotation.Rotate(RotationDirection.Clockwise);
    r.rotation = rotation;
    GenDraw.DrawFillableBar(r);
  }
}
