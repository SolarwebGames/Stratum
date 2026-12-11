using UnityEngine;
using Verse;

using SolarWeb.Stratum.Hooks;

namespace SolarWeb.Stratum.Utilities;

public static class AtmosphereUtility
{
  /// <summary>
  /// Vacuum fraction at or above which discrete vacuum-incompatible features stop functioning
  /// (matches RimWorld's ThingComp_VacuumAware threshold).
  /// </summary>
  public const float VacuumThreshold = 0.5f;

  /// <summary>
  /// Vacuum fraction at or above which continuously scaled air-dependent devices drop to zero.
  /// </summary>
  public const float FullVacuumCutoff = 0.99f;

  /// <summary>
  /// Minimum vacuum fraction before showing reduced-effectiveness UI notices.
  /// </summary>
  public const float PartialVacuumNoticeThreshold = 0.01f;

  /// <summary>
  /// Returns the exterior vacuum fraction in [0, 1] above roofs on <paramref name="map"/>
  /// (0 = full atmosphere, 1 = hard vacuum).
  /// </summary>
  public static float GetExteriorVacuum(Map? map)
  {
    if (map == null) return 0f;

    var hookResult = MapHookRegistry.CheckExteriorVacuum(map);
    if (hookResult.HasValue) return hookResult.Value;

    if (map.Biome != null)
    {
      return map.Biome.inVacuum ? 1f : 0f;
    }

    if (map.Tile.Valid && map.Tile.LayerDef?.isSpace == true)
    {
      return 1f;
    }

    return 0f;
  }

  /// <summary>
  /// Returns the interior vacuum fraction in [0, 1] at <paramref name="cell"/> on <paramref name="map"/>
  /// (0 = full atmosphere, 1 = hard vacuum).
  /// </summary>
  public static float GetCellVacuum(IntVec3 cell, Map? map)
  {
    if (map == null || !cell.InBounds(map)) return 0f;

    var hookResult = MapHookRegistry.CheckCellVacuum(map, cell);
    if (hookResult.HasValue) return hookResult.Value;

    float exterior = GetExteriorVacuum(map);
    if (exterior <= 0f) return 0f;

    if (map.regionAndRoomUpdater == null || !map.regionAndRoomUpdater.Enabled) return 0f;

    if (ModsConfig.OdysseyActive && map.Biome != null && map.Biome.inVacuum)
    {
      return Mathf.Clamp01(VacuumUtility.GetVacuum(cell, map));
    }

    // Fallback for non-Odyssey or SOS2 space maps where Odyssey's VacuumComponent is inactive.
    var room = cell.GetRoom(map);
    if (room == null || room.TouchesMapEdge || room.OpenRoofCount > 0)
    {
      return exterior;
    }

    return 0f;
  }

  public static float GetExteriorAirDensity(Map? map) => 1f - GetExteriorVacuum(map);

  public static float GetCellAirDensity(IntVec3 cell, Map? map) => 1f - GetCellVacuum(cell, map);

  public static bool IsExteriorVacuum(Map? map) => GetExteriorVacuum(map) >= VacuumThreshold;

  public static bool IsCellInVacuum(IntVec3 cell, Map? map) => GetCellVacuum(cell, map) >= VacuumThreshold;
}
