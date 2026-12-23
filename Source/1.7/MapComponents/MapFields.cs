using System;
using SolarWeb.Stratum.Hooks;
using Verse;
using Waylith.Injection;

namespace SolarWeb.Stratum.MapComponents;

// The game can keep an emptied map after a save is loaded; a table keyed by map would keep its components too.
internal static class MapFields
{
  private const string MissingField = "Stratum: a field injected into Map is missing; see the injection error in the log.";

  [InjectedField]
  internal static ref MapHookRegistry? HookRegistry(this Map map) => throw new InvalidOperationException(MissingField);

  [InjectedField]
  internal static ref RoofBuildingTracker? BuildingTracker(this Map map) => throw new InvalidOperationException(MissingField);

  [InjectedField]
  internal static ref SkylightCoating? CachedCoating(this Map map) => throw new InvalidOperationException(MissingField);

  [InjectedField]
  internal static ref RoofIntegrityGrid? CachedIntegrityGrid(this Map map) => throw new InvalidOperationException(MissingField);

  [InjectedField]
  internal static ref GrowthBoosterTracker? CachedGrowthBoosters(this Map map) => throw new InvalidOperationException(MissingField);
}
