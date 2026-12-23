using RimWorld;
using UnityEngine;
using Verse;

namespace SolarWeb.Stratum.Graphics;

[StaticConstructorOnStartup]
internal static class SkylightShadowFrame
{
  private const float OffsetPerShadowLength = 0.12f;
  private const float NightStrengthFactor = 0.3f;
  private const float MinVisibleStrength = 0.01f;

  // DrawMesh copies the values, so the block can be changed and reused after each call.
  private static readonly MaterialPropertyBlock propertyBlock = new();

  private static int lastFrame = -1;
  private static int lastMapId = -1;
  private static Vector2 offset;
  private static float strength;

  public static Vector2 GetOffset(Map map)
  {
    Update(map);
    return offset;
  }

  public static bool TryGetPropertyBlock(Map map, out MaterialPropertyBlock block)
  {
    Update(map);
    block = propertyBlock;
    return strength > MinVisibleStrength;
  }

  public static CellRect ExpandView(Map map, CellRect view)
  {
    Vector2 shadowOffset = GetOffset(map);

    if (shadowOffset.x < 0f)
    {
      view.maxX -= Mathf.FloorToInt(shadowOffset.x);
    }
    else
    {
      view.minX -= Mathf.CeilToInt(shadowOffset.x);
    }

    if (shadowOffset.y < 0f)
    {
      view.maxZ -= Mathf.FloorToInt(shadowOffset.y);
    }
    else
    {
      view.minZ -= Mathf.CeilToInt(shadowOffset.y);
    }

    return view.ClipInsideMap(map);
  }

  private static void Update(Map map)
  {
    int currentFrame = RealTime.frameCount;
    if (lastFrame == currentFrame && lastMapId == map.uniqueID) return;

    lastFrame = currentFrame;
    lastMapId = map.uniqueID;
    offset = GenCelestial.GetLightSourceInfo(map, GenCelestial.LightType.Shadow).vector * OffsetPerShadowLength;

    strength = GenCelestial.CurShadowStrength(map);
    if (!GenCelestial.IsDaytime(GenCelestial.CurCelestialSunGlow(map)))
    {
      strength *= NightStrengthFactor;
    }

    propertyBlock.SetColor("_Color", new Color(1f, 1f, 1f, strength));
  }
}
