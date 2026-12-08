using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

using SolarWeb.Stratum.DefModExtensions;
using SolarWeb.Stratum.MapComponents;
using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.Patches;

[HarmonyPatch]
public static class Skyfaller_Patch
{
  /// <summary>
  /// Skyfallers this patch has already deflected once, by thingIDNumber.
  /// </summary>
  /// <remarks>
  /// A cell is picked because the roof there is predicted not to stop the skyfaller, but for roofs
  /// on other map levels that prediction goes through a compat hook that can only report raw hit
  /// points -- it cannot see the destination's damage threshold or armour. A pod deflected onto
  /// such a roof can therefore be deflected again. One deflection per skyfaller; after that it
  /// punches through, so a wrong prediction can never turn into a pod bouncing around the map.
  ///
  /// HitRoof runs exactly once per skyfaller, and this prefix runs ahead of every one of its early
  /// returns, so entries are always consumed and the set cannot grow without bound.
  /// </remarks>
  private static readonly HashSet<int> alreadyDeflected = [];
  private static readonly HashSet<int> decoySkyfallers = [];

  public static void RegisterDecoy(int thingIDNumber)
  {
    decoySkyfallers.Add(thingIDNumber);
  }

  [HarmonyPatch(typeof(Skyfaller), "HitRoof")]
  [HarmonyPrefix]
  public static bool HitRoof_Prefix(Skyfaller __instance)
  {
    bool wasDeflectedBefore = alreadyDeflected.Remove(__instance.thingIDNumber);
    bool isDecoy = decoySkyfallers.Remove(__instance.thingIDNumber);

    if (!Stratum.Settings.enableDropPodInterception) return true;
    if (__instance.def?.skyfaller == null || !__instance.def.skyfaller.hitRoof) return true;
    var map = __instance.Map;
    if (map == null) return true;

    var integrityGrid = map.GetComponent<RoofIntegrityGrid>();
    if (integrityGrid == null) return true;

    var pos = __instance.Position;
    var skyfallerHealth = RoofInterceptionUtility.GetSkyfallerHitPoints(__instance.def);

    int effectiveHp = 0;
    bool intercepted = Hooks.MapHookRegistry.InterceptDropPodByRoof(map, pos, skyfallerHealth, ref effectiveHp);

    if (intercepted && effectiveHp > 0)
    {
      return BounceOff(__instance, map, pos, skyfallerHealth, wasDeflectedBefore, isDecoy);
    }

    // Match vanilla Skyfaller.HitRoof(): if none of the skyfaller's own footprint is roofed, it
    // never hits a roof and must not expand outward to damage neighboring roof edges.
    CellRect cr = __instance.OccupiedRect();
    bool footprintRoofed = false;
    foreach (IntVec3 c in cr.Cells)
    {
      if (c.InBounds(map) && c.Roofed(map))
      {
        footprintRoofed = true;
        break;
      }
    }
    if (!footprintRoofed) return true;

    CellRect cellRect = cr.ExpandedBy((!__instance.def.skyfaller.minimalRoofDestruction) ? 1 : 0).ClipInsideMap(map);

    bool anyBuildableRoof = false;

    foreach (IntVec3 c in cellRect.Cells)
    {
      var roofAtC = map.roofGrid.RoofAt(c);
      if (roofAtC != null && roofAtC.HasModExtension<BuildableRoofExtension>())
      {
        anyBuildableRoof = true;
        integrityGrid.TakeDamage(c, skyfallerHealth);
      }
    }

    if (anyBuildableRoof && integrityGrid.GetHitPoints(pos) > 0)
    {
      return BounceOff(__instance, map, pos, skyfallerHealth, wasDeflectedBefore, isDecoy);
    }

    return true;
  }

  /// <summary>
  /// The roof held. Slam into it, then put whatever the skyfaller was carrying down somewhere it
  /// can survive.
  /// </summary>
  /// <returns>
  /// False once the skyfaller has been dealt with, true to fall through to vanilla HitRoof and
  /// punch through the roof instead.
  /// </returns>
  /// <remarks>
  /// This used to be a bare Destroy(), and Skyfaller.Destroy calls
  /// innerContainer.ClearAndDestroyContents() -- so an intercepted pod deleted its colonists and
  /// their gear with no corpse, no letter and no log entry. Nothing a roof does may destroy cargo.
  /// </remarks>
  private static bool BounceOff(Skyfaller skyfaller, Map map, IntVec3 pos, int skyfallerHealth, bool wasDeflectedBefore, bool isDecoy)
  {
    // Only a Stratum-spawned decoy may be destroyed without relocating. A non-decoy skyfaller
    // whose innerContainer appears empty could be a modded skyfaller storing pawns or cargo in
    // custom fields, so let it punch through rather than risk deleting its contents.
    bool hasTransferableContents = skyfaller.innerContainer != null && skyfaller.innerContainer.Any;
    if (!isDecoy && !hasTransferableContents)
    {
      StratumLog.Warning($"Cannot safely relocate {skyfaller.def.defName} at {pos} on {map} (no transferable innerContainer contents); letting it punch through the roof rather than risking hidden cargo loss.");
      return true;
    }

    IntVec3 safeCell = IntVec3.Invalid;
    bool canRelocate = !isDecoy
      && !wasDeflectedBefore
      && RoofInterceptionUtility.TryFindSafeCell(map, pos, skyfallerHealth, out safeCell);

    if (!isDecoy && !canRelocate)
    {
      // Nowhere left to put it. Better to breach the roof than to delete the cargo.
      StratumLog.Warning($"Cannot relocate {skyfaller.def.defName} carrying cargo at {pos} on {map} "
                       + (wasDeflectedBefore ? "(already deflected once); " : "(no landable cell on the map); ")
                       + "letting it punch through the roof rather than destroying its contents.");
      return true;
    }

    for (int i = 0; i < 6; i++)
    {
      FleckMaker.ThrowDustPuff(pos.ToVector3Shifted() + Gen.RandomHorizontalVector(1f), map, 1.2f);
    }
    FleckMaker.ThrowLightningGlow(pos.ToVector3Shifted(), map, 2f);
    GenClamor.DoClamor(skyfaller, 15f, ClamorDefOf.Impact);

    if (canRelocate && skyfaller.innerContainer != null)
    {
      // Relaunch the same skyfaller type at the safe cell and hand the cargo over before
      // destroying the original, so ClearAndDestroyContents finds nothing left to destroy.
      Skyfaller relocated = SkyfallerMaker.MakeSkyfaller(skyfaller.def);
      skyfaller.innerContainer.TryTransferAllToContainer(relocated.innerContainer, canMergeWithExistingStacks: false);
      if (skyfaller.questTags != null)
      {
        relocated.questTags = [.. skyfaller.questTags];
      }
      GenSpawn.Spawn(relocated, safeCell, map, skyfaller.Rotation);
      alreadyDeflected.Add(relocated.thingIDNumber);
    }

    skyfaller.Destroy();
    return false;
  }
}
