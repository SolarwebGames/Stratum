using RimWorld;
using UnityEngine;
using Verse;

using SolarWeb.Stratum.Utilities;

namespace SolarWeb.Stratum.ThingComps;

public class RotaryTurbineVent : ThingComp
{
  private CompProperties.RotaryTurbineVent? cachedProps;

  public CompProperties.RotaryTurbineVent? Props =>
    cachedProps ??= props as CompProperties.RotaryTurbineVent;

  public override void CompTickRare()
  {
    base.CompTickRare();
    if (parent == null || !parent.Spawned || parent.Map == null) return;

    float airDensity = RoofBuildings.AllowsVacuum(parent.def) ? 1f : AtmosphereUtility.GetExteriorAirDensity(parent.Map);
    if (airDensity <= 1f - AtmosphereUtility.FullVacuumCutoff) return;

    Room room = parent.Position.GetRoom(parent.Map);
    if (room == null || room.UsesOutdoorTemperature) return;

    float outdoorTemp = parent.Map.mapTemperature.OutdoorTemp;
    float roomTemp = room.Temperature;

    if (roomTemp > outdoorTemp)
    {
      float baseCooling = Props != null ? Props.baseCoolingCapacity : 12f;
      float windSpeed = parent.Map.windManager.WindSpeed;
      float cooling = baseCooling * windSpeed * airDensity;
      float actualHeat = -cooling * 4.1666665f;

      float tempChange = actualHeat / (room.CellCount * 1.2f);
      if (roomTemp + tempChange < outdoorTemp)
      {
        actualHeat = (outdoorTemp - roomTemp) * (room.CellCount * 1.2f);
      }

      GenTemperature.PushHeat(parent.Position, parent.Map, actualHeat);
    }
  }

  public override string CompInspectStringExtra()
  {
    if (parent == null || !parent.Spawned || parent.Map == null) return base.CompInspectStringExtra();

    var sb = new System.Text.StringBuilder();
    string baseExtra = base.CompInspectStringExtra();
    if (!string.IsNullOrEmpty(baseExtra))
    {
      sb.AppendLine(baseExtra);
    }

    float exteriorVacuum = RoofBuildings.AllowsVacuum(parent.def) ? 0f : AtmosphereUtility.GetExteriorVacuum(parent.Map);
    bool breachesAirtightness = RoofBuildings.BreachesAirtightness(parent.def);

    if (exteriorVacuum >= AtmosphereUtility.FullVacuumCutoff)
    {
      sb.Append("SolarWeb_Stratum_CannotFunctionInVacuum".Translate());
      if (breachesAirtightness)
      {
        sb.AppendLine();
        sb.Append("SolarWeb_Stratum_BreachesAirtightness".Translate());
      }
      return sb.ToString().TrimEndNewlines();
    }

    float airDensity = 1f - exteriorVacuum;
    float windSpeed = parent.Map.windManager.WindSpeed;
    sb.AppendLine("SolarWeb_Stratum_WindSpeed".Translate(windSpeed.ToString("F2")));

    Room room = parent.Position.GetRoom(parent.Map);
    if (room != null && !room.UsesOutdoorTemperature)
    {
      float outdoorTemp = parent.Map.mapTemperature.OutdoorTemp;
      float roomTemp = room.Temperature;
      if (roomTemp > outdoorTemp)
      {
        float baseCooling = Props != null ? Props.baseCoolingCapacity : 12f;
        float cooling = baseCooling * windSpeed * airDensity;
        sb.Append("SolarWeb_Stratum_RotaryTurbineVent_CoolingRate".Translate(cooling.ToStringTemperatureOffset("F1")));
      }
      else
      {
        sb.Append("SolarWeb_Stratum_RotaryTurbineVent_NoCooling".Translate(0f.ToStringTemperatureOffset("F1")));
      }
    }
    else
    {
      sb.Append("SolarWeb_Stratum_RotaryTurbineVent_NoRoom".Translate(0f.ToStringTemperatureOffset("F1")));
    }

    if (exteriorVacuum > AtmosphereUtility.PartialVacuumNoticeThreshold)
    {
      sb.AppendLine();
      sb.Append("SolarWeb_Stratum_VacuumReducedEfficiency".Translate(Mathf.RoundToInt(airDensity * 100f)));
      if (breachesAirtightness)
      {
        sb.AppendLine();
        sb.Append("SolarWeb_Stratum_BreachesAirtightness".Translate());
      }
    }

    return sb.ToString().TrimEndNewlines();
  }
}
