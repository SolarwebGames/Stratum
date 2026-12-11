using HarmonyLib;
using SaveOurShip2;
using Verse;

using SolarWeb.Stratum.Hooks;

namespace SolarWeb.Stratum.SOS2;

[StaticConstructorOnStartup]
internal static class HarmonyPatcher
{
  static HarmonyPatcher()
  {
    var harmony = new Harmony("com.SolarWeb.Stratum.SOS2");
    harmony.PatchAll(typeof(HarmonyPatcher).Assembly);

    MapHookRegistry.RegisterGlobal<MapHookRegistry.ExteriorVacuumCheckHandler>(
      MapHookRegistry.HookId.ExteriorVacuumCheck,
      map => map != null && map.IsSpace() ? 1f : (float?)null
    );
  }
}
