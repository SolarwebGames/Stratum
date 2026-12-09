using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;
using RimWorld;

using SolarWeb.Stratum.DefModExtensions;
using SolarWeb.Stratum.Hooks;

namespace SolarWeb.Stratum.Utilities;

[StaticConstructorOnStartup]
public static class RoofBuildings
{
  public static bool showRoofBuildings = false;
  public static bool isDeconstructingRoof = false;

  private static readonly System.Collections.Generic.Dictionary<ThingDef, RoofDef> buildableToRoof = new();
  private static readonly System.Collections.Generic.Dictionary<ThingDef, BuildableRoofExtension> buildableToExtension = new();

  static RoofBuildings()
  {
    foreach (var roofDef in DefDatabase<RoofDef>.AllDefs)
    {
      var ext = roofDef.GetModExtension<BuildableRoofExtension>();
      if (ext != null && ext.buildableDef != null)
      {
        buildableToRoof[ext.buildableDef] = roofDef;
        buildableToExtension[ext.buildableDef] = ext;
      }
    }
  }

  public static BuildableRoofExtension? GetBuildableRoofExtension(BuildableDef def)
  {
    if (def is ThingDef thingDef)
    {
      if (thingDef.entityDefToBuild is ThingDef buildDef)
      {
        thingDef = buildDef;
      }
      if (buildableToExtension.TryGetValue(thingDef, out var ext))
      {
        return ext;
      }
    }
    return null;
  }

  private static Texture2D? showRoofBuildingsIcon;
  public static Texture2D ShowRoofBuildingsIcon => showRoofBuildingsIcon ??= CreateDefaultToggleIcon();

  public static bool ShouldRenderRoofBuilding(Thing t)
  {
    if (t == null || t.def == null || t.Map == null) return false;
    var map = t.Map;
    if (Find.CurrentMap != null && map != Find.CurrentMap) return false;
    var hookResult = MapHookRegistry.CheckRoofBuildingRender(t, map);
    if (hookResult.HasValue) return hookResult.Value;

    var attachmentType = GetAttachmentType(t);
    if (attachmentType == RoofAttachmentType.Rooftop)
    {
      return Find.PlaySettings != null && (Find.PlaySettings.showRoofOverlay || IsPlacingOrDesignatingRoofs(t.Map) || t is Blueprint || t is Frame);
    }
    else
    {
      return showRoofBuildings || IsPlacingOrDesignatingRoofs(t.Map);
    }
  }

  public static bool IsPlacingOrDesignatingRoofs(Map map)
  {
    if (map == null || Find.DesignatorManager == null) return false;
    var designator = Find.DesignatorManager.SelectedDesignator;
    if (designator != null)
    {
      if (designator is Designator_Build buildDesignator)
      {
        var entDef = buildDesignator.PlacingDef;
        if (entDef is ThingDef thingDef && thingDef.HasModExtension<RoofBuilding>())
        {
          return true;
        }
      }
      if (designator is AI.Designators.BuildCustomRoof)
      {
        return true;
      }
      if (designator is Designator_AreaNoRoof || designator is Designator_AreaBuildRoof)
      {
        return true;
      }
    }
    return false;
  }

  private static bool?[] isRoofBuildingCache = new bool?[ushort.MaxValue + 1];

  public static bool IsRoofBuildingOrBlueprintOrFrame(Thing t)
  {
    if (t == null || t.def == null) return false;

    ushort hash = t.def.shortHash;
    bool? cached = isRoofBuildingCache[hash];
    if (cached.HasValue) return cached.Value;

    bool result = false;
    if (t.def.HasModExtension<RoofBuilding>()) result = true;
    else if (t is Blueprint blueprint && blueprint.def != null && blueprint.def.entityDefToBuild is ThingDef buildDef && buildDef.HasModExtension<RoofBuilding>()) result = true;
    else if (t is Frame frame && frame.def != null && frame.def.entityDefToBuild is ThingDef frameDef && frameDef.HasModExtension<RoofBuilding>()) result = true;

    isRoofBuildingCache[hash] = result;
    return result;
  }

  private static RoofAttachmentType?[] attachmentTypeCache = new RoofAttachmentType?[ushort.MaxValue + 1];

  public static RoofAttachmentType GetAttachmentType(Thing t)
  {
    if (t == null || t.def == null) return RoofAttachmentType.Hanging;

    ushort hash = t.def.shortHash;
    var cached = attachmentTypeCache[hash];
    if (cached.HasValue) return cached.Value;

    RoofAttachmentType type = RoofAttachmentType.Hanging;
    var ext = t.def.GetModExtension<RoofBuilding>();
    if (ext != null) type = ext.attachmentType;
    else if (t is Blueprint blueprint && blueprint.def != null && blueprint.def.entityDefToBuild is ThingDef buildDef)
    {
      var buildExt = buildDef.GetModExtension<RoofBuilding>();
      if (buildExt != null) type = buildExt.attachmentType;
    }
    else if (t is Frame frame && frame.def != null && frame.def.entityDefToBuild is ThingDef frameDef)
    {
      var frameExt = frameDef.GetModExtension<RoofBuilding>();
      if (frameExt != null) type = frameExt.attachmentType;
    }

    attachmentTypeCache[hash] = type;
    return type;
  }

  public static RoofAttachmentType GetAttachmentType(BuildableDef def)
  {
    if (def == null) return RoofAttachmentType.Hanging;
    if (def is ThingDef thingDef)
    {
      if (thingDef.entityDefToBuild is ThingDef buildDef)
      {
        thingDef = buildDef;
      }
      var ext = thingDef.GetModExtension<RoofBuilding>();
      if (ext != null) return ext.attachmentType;
    }
    return RoofAttachmentType.Hanging;
  }

  private static readonly bool?[] allowsVacuumCache = new bool?[ushort.MaxValue + 1];
  private static readonly bool?[] breachesAirtightnessCache = new bool?[ushort.MaxValue + 1];

  public static bool AllowsVacuum(BuildableDef? def)
  {
    if (def == null) return true;

    ushort hash = def.shortHash;
    bool? cached = allowsVacuumCache[hash];
    if (cached.HasValue) return cached.Value;

    bool allows = true;
    if (def is ThingDef thingDef)
    {
      if (thingDef.entityDefToBuild is ThingDef buildDef)
      {
        thingDef = buildDef;
      }
      var ext = thingDef.GetModExtension<RoofBuilding>();
      if (ext != null) allows = ext.allowInVacuum;
    }

    allowsVacuumCache[hash] = allows;
    return allows;
  }

  public static bool BreachesAirtightness(ThingDef? def)
  {
    if (def == null) return false;

    ushort hash = def.shortHash;
    bool? cached = breachesAirtightnessCache[hash];
    if (cached.HasValue) return cached.Value;

    var ext = def.GetModExtension<RoofBuilding>();
    bool breaches = ext != null && ext.breachesAirtightness;
    breachesAirtightnessCache[hash] = breaches;
    return breaches;
  }

  public static bool HasAirtightnessBreachingBuildingAt(Map map, IntVec3 cell)
  {
    return MapComponents.RoofBuildingTracker.CellHasAirtightnessBreacher(map, cell);
  }


  public static bool HasRoofBuildingAt(Map map, IntVec3 cell)
  {
    if (map == null || !cell.InBounds(map)) return false;
    var thingList = cell.GetThingList(map);
    if (thingList == null) return false;
    for (int i = 0; i < thingList.Count; i++)
    {
      if (IsRoofBuildingOrBlueprintOrFrame(thingList[i]))
      {
        return true;
      }
    }
    return false;
  }

  public static bool IsRoofValidForExistingBuildings(RoofDef roofDef, Map map, IntVec3 cell)
  {
    if (roofDef == null || map == null || !cell.InBounds(map)) return true;
    var thingList = cell.GetThingList(map);
    if (thingList == null) return true;

    for (int i = 0; i < thingList.Count; i++)
    {
      var thing = thingList[i];
      if (IsRoofBuildingOrBlueprintOrFrame(thing))
      {
        var attachmentType = GetAttachmentType(thing);
        if (roofDef.isNatural && attachmentType == RoofAttachmentType.Rooftop)
        {
          return false;
        }

        var roofExt = roofDef.GetModExtension<BuildableRoofExtension>();
        if (roofExt != null)
        {
          if (attachmentType == RoofAttachmentType.Hanging && !roofExt.allowHangingAttachments)
          {
            return false;
          }
          if (attachmentType == RoofAttachmentType.Rooftop && !roofExt.allowRooftopAttachments)
          {
            return false;
          }
        }
      }
    }
    return true;
  }

  public static bool HasNonMinifiableRoofBuildingAt(Map map, IntVec3 cell)
  {
    return GetRoofRemovalBlocker(map, cell) != null;
  }

  public static bool HasConstructedRoofBuildingAt(Map map, IntVec3 cell)
  {
    if (map == null || !cell.InBounds(map)) return false;
    var thingList = cell.GetThingList(map);
    if (thingList == null) return false;
    for (int i = 0; i < thingList.Count; i++)
    {
      var t = thingList[i];
      if (t != null && t.def != null && t is Building && t.def.HasModExtension<RoofBuilding>())
      {
        return true;
      }
    }
    return false;
  }


  public static void DirtyAllRoofBuildingCells(Map map)
  {
    if (map?.mapDrawer == null || map.listerThings?.AllThings == null) return;
    ulong flags = (ulong)MapMeshFlagDefOf.Things | (ulong)MapMeshFlagDefOf.Buildings;
    foreach (var thing in map.listerThings.AllThings)
    {
      if (IsRoofBuildingOrBlueprintOrFrame(thing))
      {
        foreach (var cell in thing.OccupiedRect())
        {
          map.mapDrawer.MapMeshDirty(cell, flags);
        }
      }
    }
  }

  /// <summary>What roof loss does to a single roof building.</summary>
  public enum RoofLossAction
  {
    Uninstall,
    Destroy
  }

  /// <summary>One resolved roof-loss decision, held until it is safe to act on.</summary>
  /// <remarks>
  /// The decision has to be made while the roof change is still on the stack, because that is the
  /// only point where <see cref="isDeconstructingRoof"/> still describes what caused it. Acting on
  /// it is deferred: this used to destroy buildings from inside the <c>RoofGrid.SetRoof</c>
  /// postfix, which re-enters roof collapse while it is still walking its own cell buffer, and
  /// mutates the hook list <see cref="Hooks.MapHookRegistry.NotifyRoofChanged"/> is iterating.
  /// </remarks>
  public readonly struct PendingRoofLoss
  {
    public readonly Thing thing;
    public readonly RoofLossAction action;
    public readonly DestroyMode destroyMode;

    public PendingRoofLoss(Thing thing, RoofLossAction action, DestroyMode destroyMode)
    {
      this.thing = thing;
      this.action = action;
      this.destroyMode = destroyMode;
    }
  }

  /// <summary>Resolves what each roof building in a cell should do now that its roof is gone.</summary>
  public static void CollectRoofLoss(Map map, IntVec3 cell, List<PendingRoofLoss> into)
  {
    if (map == null || into == null || !cell.InBounds(map)) return;
    var thingList = cell.GetThingList(map);
    if (thingList == null) return;

    for (int i = thingList.Count - 1; i >= 0; i--)
    {
      var thing = thingList[i];
      if (thing == null || thing.def == null) continue;

      var ext = thing.def.GetModExtension<RoofBuilding>();
      if (ext == null) continue;

      if (CanUninstallOnRoofLoss(thing.def, ext))
      {
        into.Add(new PendingRoofLoss(thing, RoofLossAction.Uninstall, DestroyMode.Vanish));
      }
      else if (ext.destroyOnRoofLoss || ext.minifyOnRoofLoss)
      {
        // destroyOnRoofLoss, or a def that asks to be minified but has no minified form.
        into.Add(new PendingRoofLoss(thing, RoofLossAction.Destroy,
          isDeconstructingRoof ? DestroyMode.Deconstruct : DestroyMode.KillFinalize));
      }
      // Neither flag set: the def opts out of roof loss and stays where it is. Roof removal is
      // blocked over it (see GetRoofRemovalBlocker), so this only happens to a roof lost violently.
    }
  }

  /// <summary>Carries out one decision from <see cref="CollectRoofLoss"/>.</summary>
  public static void ApplyRoofLoss(PendingRoofLoss pending)
  {
    var thing = pending.thing;
    // By drain time the building may already be gone -- crushed by the same collapse, or taken by
    // whatever else the roof change set off.
    if (thing == null || thing.Destroyed || !thing.Spawned) return;

    if (pending.action == RoofLossAction.Uninstall)
    {
      thing.Uninstall();
    }
    else
    {
      thing.Destroy(pending.destroyMode);
    }
  }

  /// <summary>Whether roof loss can put this building back in the stockpile intact.</summary>
  private static bool CanUninstallOnRoofLoss(ThingDef def, RoofBuilding ext)
  {
    return ext.minifyOnRoofLoss && def.Minifiable;
  }

  /// <summary>
  /// The first roof building in a cell that stops the roof under it being removed, if any.
  /// </summary>
  /// <remarks>
  /// Deliberate roof removal is only allowed where the building above survives it, which means it
  /// has to come away as a minified item. Anything else would either be destroyed for no stated
  /// reason or be left standing on nothing, so the designation is refused instead.
  /// </remarks>
  public static Thing? GetRoofRemovalBlocker(Map map, IntVec3 cell)
  {
    if (map == null || !cell.InBounds(map)) return null;
    var thingList = cell.GetThingList(map);
    if (thingList == null) return null;
    for (int i = 0; i < thingList.Count; i++)
    {
      var t = thingList[i];
      if (t == null || t.def == null || t is not Building) continue;

      var ext = t.def.GetModExtension<RoofBuilding>();
      if (ext != null && !CanUninstallOnRoofLoss(t.def, ext))
      {
        return t;
      }
    }
    return null;
  }

  private static Texture2D CreateDefaultToggleIcon()
  {
    var customTex = ContentFinder<Texture2D>.Get("UI/Buttons/ShowRoofBuildings", false);
    if (customTex != null) return customTex;

    Texture2D tex = new Texture2D(32, 32, TextureFormat.RGBA32, false);
    for (int x = 0; x < 32; x++)
    {
      for (int y = 0; y < 32; y++)
      {
        tex.SetPixel(x, y, Color.clear);
      }
    }
    for (int x = 4; x <= 28; x++)
    {
      int targetY = 24 - Math.Abs(x - 16);
      tex.SetPixel(x, targetY, Color.white);
      tex.SetPixel(x, targetY - 1, Color.white);
    }
    for (int x = 12; x <= 20; x++)
    {
      for (int y = 25; y <= 29; y++)
      {
        if (x == 12 || x == 20 || y == 29)
        {
          tex.SetPixel(x, y, Color.white);
        }
      }
    }
    tex.Apply();
    return tex;
  }

  public static bool? CheckBlocksConstruction(Thing constructible, Thing existingThing)
  {
    if (constructible == null || existingThing == null || constructible.def == null || existingThing.def == null) return null;
    if (existingThing == constructible) return null;

    var defConstructible = constructible.def.entityDefToBuild as ThingDef ?? constructible.def;
    var defExisting = existingThing.def;

    bool isConstructibleRoofBuilding = defConstructible != null && defConstructible.HasModExtension<RoofBuilding>();
    bool isExistingRoofBuilding = defExisting.HasModExtension<RoofBuilding>();

    if (isConstructibleRoofBuilding && isExistingRoofBuilding)
    {
      var typeConstructible = GetAttachmentType(constructible);
      var typeExisting = GetAttachmentType(existingThing);

      if (typeConstructible == typeExisting)
      {
        return true;
      }
      else
      {
        return false;
      }
    }

    if (isConstructibleRoofBuilding || isExistingRoofBuilding)
    {
      var roofDef = isConstructibleRoofBuilding ? defConstructible : defExisting;
      var ext = roofDef?.GetModExtension<RoofBuilding>();
      var attachmentType = ext != null ? ext.attachmentType : RoofAttachmentType.Hanging;
      var floorDef = isConstructibleRoofBuilding ? defExisting : defConstructible;

      if (floorDef != null)
      {
        var roofExt = GetBuildableRoofExtension(floorDef);
        if (roofExt != null)
        {
          if (attachmentType == RoofAttachmentType.Hanging && !roofExt.allowHangingAttachments)
          {
            return true;
          }
          if (attachmentType == RoofAttachmentType.Rooftop && !roofExt.allowRooftopAttachments)
          {
            return true;
          }
        }
        else
        {
          if (attachmentType == RoofAttachmentType.Hanging)
          {
            var builtFloorDef = floorDef.entityDefToBuild as ThingDef ?? floorDef;
            if (builtFloorDef != null && builtFloorDef.building != null && !builtFloorDef.building.canBuildNonEdificesUnder)
            {
              return true;
            }
          }
          bool isImpassable = floorDef.IsEdifice() && (floorDef.passability == Traversability.Impassable || floorDef.Fillage == FillCategory.Full);
          if (isImpassable && attachmentType != RoofAttachmentType.Rooftop)
          {
            return true;
          }
        }
      }

      return false;
    }

    return null;
  }

  public static bool? CheckCanPlaceBlueprintOver(BuildableDef newDef, ThingDef oldDef)
  {
    if (newDef == null || oldDef == null) return null;

    bool isNewRoofBuilding = newDef.HasModExtension<RoofBuilding>();
    bool isOldRoofBuilding = oldDef.HasModExtension<RoofBuilding>();

    if (isNewRoofBuilding && isOldRoofBuilding)
    {
      var typeNew = newDef.GetModExtension<RoofBuilding>().attachmentType;
      var typeOld = oldDef.GetModExtension<RoofBuilding>().attachmentType;
      if (typeNew == typeOld)
      {
        return false;
      }
      return true;
    }
    else if (isNewRoofBuilding || isOldRoofBuilding)
    {
      var roofDef = isNewRoofBuilding ? newDef : oldDef;
      var attachmentType = roofDef.GetModExtension<RoofBuilding>().attachmentType;
      var floorDef = isNewRoofBuilding ? oldDef : (newDef as ThingDef);

      if (floorDef != null)
      {
        var roofExt = GetBuildableRoofExtension(floorDef);
        if (roofExt != null)
        {
          if (attachmentType == RoofAttachmentType.Hanging && !roofExt.allowHangingAttachments)
          {
            return false;
          }
          if (attachmentType == RoofAttachmentType.Rooftop && !roofExt.allowRooftopAttachments)
          {
            return false;
          }
          return true;
        }
        else
        {
          if (attachmentType == RoofAttachmentType.Hanging)
          {
            var builtFloorDef = floorDef.entityDefToBuild as ThingDef ?? floorDef;
            if (builtFloorDef != null && builtFloorDef.building != null && !builtFloorDef.building.canBuildNonEdificesUnder)
            {
              return false;
            }
          }
          bool isImpassable = floorDef.IsEdifice() && (floorDef.passability == Traversability.Impassable || floorDef.Fillage == FillCategory.Full);
          if (isImpassable && attachmentType != RoofAttachmentType.Rooftop)
          {
            return false;
          }
        }
        return true;
      }
    }

    return null;
  }

  public static bool? CheckRoofBuildingSelectable(Thing thing)
  {
    if (thing != null && IsRoofBuildingOrBlueprintOrFrame(thing))
    {
      if (!ShouldRenderRoofBuilding(thing))
      {
        return false;
      }
    }
    return null;
  }

  public static bool? CheckRoofBuildingRender(Thing thing, Map map)
  {
    if (thing != null && IsRoofBuildingOrBlueprintOrFrame(thing))
    {
      var attachmentType = GetAttachmentType(thing);
      if (attachmentType == RoofAttachmentType.Rooftop)
      {
        return Find.PlaySettings != null && (Find.PlaySettings.showRoofOverlay || IsPlacingOrDesignatingRoofs(map));
      }
      else
      {
        return showRoofBuildings || IsPlacingOrDesignatingRoofs(map);
      }
    }
    return null;
  }

  public static bool DropDebris(Thing thing, Map targetMap)
  {
    int debrisCount = Rand.RangeInclusive(1, 2);
    for (int i = 0; i < debrisCount; i++)
    {
      var slag = ThingMaker.MakeThing(RimWorld.ThingDefOf.ChunkSlagSteel);
      GenPlace.TryPlaceThing(slag, thing.Position, targetMap, ThingPlaceMode.Near);
    }
    return true;
  }

  public static Vector3? GetRoofBuildingTrueCenter(Thing thing, Vector3 originalTrueCenter)
  {
    if (IsRoofBuildingOrBlueprintOrFrame(thing))
    {
      var attachmentType = GetAttachmentType(thing);
      if (attachmentType == RoofAttachmentType.Rooftop)
      {
        float roofAltitude = AltitudeLayer.MapDataOverlay.AltitudeFor() + 0.1f;
        var modified = originalTrueCenter;
        modified.y = roofAltitude;
        return modified;
      }
      else if (attachmentType == RoofAttachmentType.Hanging)
      {
        float hangingAltitude = AltitudeLayer.MapDataOverlay.AltitudeFor() - 0.1f;
        var modified = originalTrueCenter;
        modified.y = hangingAltitude;
        return modified;
      }
    }
    return null;
  }

  public static Vector3? GetRoofBuildingDrawPos(Thing thing, Vector3 originalDrawPos)
  {
    if (IsRoofBuildingOrBlueprintOrFrame(thing))
    {
      var attachmentType = GetAttachmentType(thing);
      if (attachmentType == RoofAttachmentType.Rooftop)
      {
        float roofAltitude = AltitudeLayer.MapDataOverlay.AltitudeFor() + 0.1f;
        var modified = originalDrawPos;
        modified.y = roofAltitude;
        return modified;
      }
      else if (attachmentType == RoofAttachmentType.Hanging)
      {
        float hangingAltitude = AltitudeLayer.MapDataOverlay.AltitudeFor() - 0.1f;
        var modified = originalDrawPos;
        modified.y = hangingAltitude;
        return modified;
      }
    }
    return null;
  }

  public static void DoMapControls(WidgetRow row)
  {
    row.ToggleableIcon(ref showRoofBuildings, ShowRoofBuildingsIcon, "ShowRoofBuildingsToggleButton".Translate(), RimWorld.SoundDefOf.Mouseover_ButtonToggle);
  }
}
