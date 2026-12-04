# Stratum source — RimWorld 1.7 fork

This tree is the **RimWorld 1.7** source for Stratum, built by `Stratum.1.7.csproj` into
`Mod/1.7/Assemblies/SolarWeb.Stratum.dll` targeting `net10.0`.

`../1.6/` is the **RimWorld 1.6** tree, built by `Stratum.1.6.csproj` into
`Mod/1.6/Assemblies/SolarWeb.Stratum.dll` targeting `net48`. The two are independent forks: they
started byte-identical and will drift.

Everything for one game version lives under that version's folder, compat shims included:
`Source/<ver>/Compat/<packageId>/` is the compatibility project for that mod on that game version.

**A fix made here is not a fix in 1.6.** Anything that is not specific to one game version needs
applying to both trees. Check `git log --oneline -- Source/1.6 Source/1.7` when you are unsure whether
the trees are in step.

## What 1.7 changed, and why this fork needs so little

RimWorld 1.7 dropped Unity: the game runs on the Brutal engine (Vulkan) under CoreCLR `net10.0`, and
the Unity API is satisfied by `UnityStubs.dll` in the game install, which is a real implementation
rather than throwing stubs.

What that did *not* change is the part Stratum depends on. `SectionLayer`, `LayerSubMesh`,
`MapDrawLayer`, `MapDrawer`, `MatBases`, `RoofGrid`, `Graphic_Shadow`, `SectionLayer_IndoorMask` and
`SectionLayer_LightingOverlay` are all byte-identical between the 1.6 and 1.7 decompiles, every member
Stratum patches has an identical signature, and every Unity graphics API Stratum calls
(`Graphics.DrawMesh`, `Graphics.Blit`, `RenderTexture`, `MaterialPropertyBlock`, `Mesh.colors32`,
`Material`, `Sprite`, `AssetBundle`, `Mathf`) exists in `UnityStubs` with real IL.

So this fork exists for the *build* — framework, references and Harmony version — not because the
rendering code had to be rewritten.

## Things that are not statically provable and are worth suspecting first

- **The asset bundle.** `Mod/Common/AssetBundles/roofs` is a Unity-serialized bundle of `Sprite`s, and
  `Graphics/RoofAtlasManager.Initialize` needs `bundle.LoadAllAssets<Sprite>()` to hand back sprites
  with usable `rect`/`texture`. If roof textures are wrong, look here before anything else.
- **The two transpilers** in `Patches/Transpilers/`. Their target methods are unchanged in 1.7, but the
  IL comes from a different compiler toolchain, and a transpiler that fails to match its pattern fails
  silently.
- **`Graphics/SkylightOverlayCompositor.WriteVertexAlphas`**, which asserts a vertex count against
  vanilla's undocumented lighting-overlay vertex ordering and no-ops if it does not match.
