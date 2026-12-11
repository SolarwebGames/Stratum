using System.Collections.Generic;
using Verse;

namespace SolarWeb.Stratum.MapComponents;

public class GrowthBoosterTracker(Map map) : MapComponent(map)
{
  public readonly HashSet<ThingComps.GrowthBooster> boosters = [];
  internal readonly List<ThingComps.GrowthBooster> boostersList = [];

  public void Register(ThingComps.GrowthBooster b)
  {
    if (boosters.Add(b))
    {
      boostersList.Add(b);
    }
  }

  public void Deregister(ThingComps.GrowthBooster b)
  {
    if (boosters.Remove(b))
    {
      boostersList.Remove(b);
    }
  }
}
