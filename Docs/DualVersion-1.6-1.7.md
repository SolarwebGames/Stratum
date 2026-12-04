# Stratum on 1.6 and 1.7 at the same time

Stratum ships one mod folder that works on RimWorld 1.6 and 1.7. 1.6 is Unity on `net48`; 1.7 is the
post-Unity Brutal/Vulkan engine on CoreCLR `net10.0`. Neither assembly can load on the other game, so
the mod carries both.

**Status: the whole solution builds clean.** `dotnet build Stratum.sln` succeeds with 0 errors,
repeatably. 1.6 is 0 warnings / 0 errors; 1.7 is 0 errors with nullable-analysis warnings (see Known
issues). All five C# compat shims build on both versions.

## What 1.7 actually changed for Stratum: almost nothing

Stratum is rendering-heavy — 7 custom `SectionLayer` subclasses, 8 `Graphics.DrawMesh` sites, a
`Graphics.Blit` + `RenderTexture.ReadPixels` readback, in-place mutation of vanilla's lighting-overlay
`Mesh.colors32`, two Harmony transpilers — and 1.7 replaced the renderer wholesale. It still needed
**zero source changes**.

- Ludeon swapped the graphics backend and kept the API. `SectionLayer`, `LayerSubMesh`, `MapDrawLayer`,
  `MapDrawer`, `MatBases`, `RoofGrid`, `Graphic_Shadow`, `SectionLayer_IndoorMask` and
  `SectionLayer_LightingOverlay` are **byte-identical** between the 1.6 and 1.7 decompiles.
- Of the 39 vanilla types Stratum patches, 28 are byte-identical and the other 11 changed only in
  members Stratum does not touch. **Every patched member signature is identical**, verified against the
  shipped `Assembly-CSharp.dll` metadata and not only the decompile.
- Every Unity API Stratum calls exists in `UnityStubs.dll` with real IL: all the `Graphics.DrawMesh`
  overloads, `Graphics.Blit(Texture, RenderTexture, Vector2, Vector2)`, `RenderTexture`,
  `MaterialPropertyBlock`, `Mesh.colors32`, `Material(Shader)`, `renderQueue`, `Sprite`, `AssetBundle`
  (35 of 35 methods), and all 13 `Mathf` members.
- `ModAssetBundlesHandler` is identical, so `mod.assetBundles.loadedAssetBundles` behaves the same.
- Harmony 3.0.1.0 keeps every API Stratum uses.

`ShaderDatabase`'s internals did change (shaders resolve via `ShaderDef` + `Shader.CreateLateBound`
instead of `Resources.Load`) and `GlowGrid` gained custom-glower registration, but neither touches
anything Stratum depends on, and Stratum ships no shaders of its own.

## Layout

Everything for one game version lives under that version's folder. The version is the top-level axis
for source, so a given game version's main assembly and all of its compat shims sit together:

```
Source/1.6/                       main 1.6 tree -> Stratum.1.6.csproj -> net48   -> Mod/1.6/Assemblies
Source/1.6/Compat/<packageId>/    1.6 shim      -> net48   -> Mod/Compat/<packageId>/1.6/Assemblies
Source/1.7/                       1.7 fork      -> Stratum.1.7.csproj -> net10.0 -> Mod/1.7/Assemblies
Source/1.7/Compat/<packageId>/    1.7 shim      -> net10.0 -> Mod/Compat/<packageId>/1.7/Assemblies
Compat.Facades/                   1.7-only build support (see below)
Mod/Common/                       Defs, Patches, Languages, AssetBundles - shared
Mod/1.6|1.7/Assemblies/           the only version-specific mod content
```

Note the mod tree keeps the opposite nesting - `Mod/Compat/<packageId>/<ver>/` - because
`LoadFolders.xml` addresses those paths and RimWorld resolves them per game version. Source is
organised for people, output is organised for the game loader.

The two trees are **independent forks**: they started byte-identical and will drift. A fix in one is
not a fix in the other. `Source/1.7/README.md` says so at the top of the fork.

Because `Compat/` sits *inside* each version's source folder, the main assembly's `Compile Include`
carries an explicit `Exclude="Source\<ver>\Compat\**"`. Without it each shim would be compiled into
the main assembly as well as its own.

The two versions are deliberately symmetric. Each has a project named for its version and a targets
file holding its reference set, imported by that version's main project and all five of its shims:

| | 1.6 | 1.7 |
|---|---|---|
| main project | `Stratum.1.6.csproj` | `Stratum.1.7.csproj` |
| shared references | `Stratum.RimWorld16.targets` | `Stratum.RimWorld17.targets` |
| source | `Source/1.6/` | `Source/1.7/` |
| shims | `Source/1.6/Compat/<packageId>/` | `Source/1.7/Compat/<packageId>/` |
| framework | `net48` | `net10.0` |

`Stratum.RimWorld17.targets` carries `Assembly-CSharp`, `UnityStubs`, `Waylith` and `0Harmony` from the
Workshop Harmony mod's 1.7 build, plus `$(RimWorldDir)`, `$(WorkshopDir)` and `$(HarmonyDir)`; it is
also imported by the facade. `Stratum.RimWorld16.targets` is just the two NuGet reference packages,
because 1.6 is the Unity era and still has reference assemblies to compile against. That is the one
asymmetry left between them, and it belongs to the game rather than to this repo.

### `Waylith.dll` is a required reference

Stratum never names a Waylith type, but `UnityStubs`' `Graphics.DrawMesh` overload set includes
overloads whose parameters (`DrawPropertyBlock`, and a `Material` type) live in `Waylith`. Overload
resolution cannot consider — or reject — those candidates without the assembly, so all 8 `DrawMesh`
call sites fail with CS0012 until it is referenced.

## `LoadFolders.xml`

Content lives in `Common/`; version folders hold only `Assemblies/`. Both blocks list `Common` first
and then the version folder, because:

- `ModContentPack.InitLoadFolders` walks each block **in reverse** appending to
  `foldersToLoadDescendingOrder`, and `GetAllFilesForMod` keys files by relative path keeping the first
  hit — so the **last `<li>` wins** on collisions. Listing `Common` first lets a version folder
  override it.
- When a matching `<vX.Y>` block exists, `InitLoadFolders` **returns before** its automatic `Common/`
  and mod-root fallbacks, so `Common` has to be named explicitly even though the engine knows the
  convention (`ModContentPack.CommonFolderName`, present in 1.6 too).

Per-package `Compat/<pkg>/Common/` folders carry the XML-only part of each compat payload.
`ferny.BetterArchitect` and `rebuild.cotr.doorsandcorners` are XML-only and have no version folder.

## Two MSBuild traps this layout walks into

**1. Default item globs let `ReferenceCode/` DLLs hijack assembly resolution.**
`EnableDefaultCompileItems=false` is *not* enough: the SDK still globs `None`/`Content` across the
whole project directory, and MSBuild's `{CandidateAssemblyFiles}` search path resolves references
against those items **before** `HintPath`. With the globs live, the 1.7 project silently bound
`Assembly-CSharp` to CombatExtended's *publicized RimWorld 1.6* assembly and `0Harmony` to
SaveOurShip2's vendored Harmony 2.1, producing ~30 bogus errors — "cannot change access modifiers when
overriding", "`Color` is defined in an assembly that is not referenced: UnityEngine.CoreModule" — that
look exactly like genuine 1.7 API breakage and are not. Every 1.7 project therefore sets
`EnableDefaultItems=false` and lists its sources explicitly.

`Stratum.1.6.csproj` used to rely on default globbing with a `Remove` per sibling folder, which meant
every folder added to the repo silently compiled into the 1.6 assembly until someone remembered to
exclude it. Every project on both sides now lists its sources explicitly, so adding a folder cannot
affect any of them.

**2. The two root projects shared one `obj/`.**
`Stratum.1.6.csproj` and `Stratum.1.7.csproj` live in the same directory, so they shared
`obj/project.assets.json`. Building either alone works because its restore rewrites the file; a
solution build fails with `NETSDK1005` ("assets file doesn't have a target for net10.0") as soon as the
other project's restore wins. `Directory.Build.props` gives each project its own `obj/` and `bin/`, and
must also widen `DefaultItemExcludes` to `obj/**;bin/**` — relocating the intermediate path means the
SDK's default globs no longer exclude the sibling's `obj/<name>/`, and a default-globbing project then
sweeps in its generated `.AssemblyAttributes.cs` and fails on a duplicate `TargetFrameworkAttribute`.

## The compat shims and the `UnityEngine.CoreModule` facade

All five C# shims are built for 1.7 against the upstream mods' **1.6** assemblies, because only Dubs
Skylights has a 1.7 release. The other four (SOS2, MultiFloors, Combat Extended, Tilt the Planet)
therefore build but **cannot load** on 1.7 — their `IfModActive` guards can never be satisfied while
the upstream mods are 1.6-only. The structure is in place for when they update.

Three of them need `Compat.Facades/UnityEngine.CoreModule`: a compile-time-only assembly containing
nothing but type forwarders into `UnityStubs`. The upstream 1.6 assemblies were built against real
Unity, so their public signatures name `[UnityEngine.CoreModule]UnityEngine.Vector3` and friends; the
compiler must resolve an assembly by that name *and* resolve those typerefs to the same `Vector3` that
UnityStubs provides, or every call site is a type mismatch. See that folder's README for why Krafs'
`UnityEngine.CoreModule` cannot be used instead, and how to regenerate the forwarder list.

It is never shipped (`Private=False` everywhere) and nothing needs it at runtime, since
`WaylithClr.AssemblyNameRedirects` already maps `UnityEngine*` to `UnityStubs`.

## Known issues

- **Upstream mods are referenced as prebuilt assemblies, never by `ProjectReference`.** All four
  vendored upstream DLLs are untracked, so a fresh clone has to supply them; in exchange our build
  never builds or cleans anything under `ReferenceCode/`. If one goes missing, Combat Extended can be
  regenerated by building `ReferenceCode/CombatExtended/Source/CombatExtended/CombatExtended.csproj`
  by hand, and the rest are shipped mod assemblies to be copied back in.

  This was not optional. Two concrete failures came from referencing the upstream *projects*:

  - The 1.6 SaveOurShip2 shim could not build at all. Its `ProjectReference` dragged in the whole
    upstream SOS2 build, which needs `SmashTools.dll` and `Vehicles.dll` from a
    `ReferenceCode/Vehicle-Framework/` tree that was never vendored — 386 errors, none of them ours.
    The shim itself only touches the `SaveOurShip2` namespace and reaches non-public members through
    reflection, so the shipped assembly is all it ever needed.
  - The 1.6 Combat Extended shim broke the **1.7** shim intermittently. `CombatExtended.csproj`'s
    `OutputPath` is `ReferenceCode/CombatExtended/Assemblies`, exactly the file the 1.7 shim reads by
    `HintPath` — and a `HintPath` creates no dependency edge. So a solution rebuild would `Clean` that
    DLL away and race to recompile it while the 1.7 shim was already compiling against it, surfacing
    as "The type or namespace name 'CombatExtended' could not be found" in a project nobody had
    touched.
- **`xcopy` staging never deletes.** The post-build step mirrors `Mod/` into the game folder but leaves
  removed files behind. After the `Common/` restructure the deployed folder still held a stale
  `1.6/Defs`, which `<v1.6>` would have loaded at *higher* priority than `Common/Defs`. Delete the
  deployed mod folder before redeploying after any layout change.
- **The 1.7 build reports 20 nullable-analysis warnings where 1.6 reports none**, from identical
  source. 1.6 compiles against `Krafs.Rimworld.Ref`, whose assemblies carry different nullability
  metadata from the real shipped `Assembly-CSharp.dll`. Analysis noise, not a behaviour difference.

## Still to verify in game on 1.7

Static analysis cannot settle these three. Check in this order:

1. **The asset bundle.** `Mod/Common/AssetBundles/roofs` is a Unity-serialized bundle of `Sprite`s, and
   `RoofAtlasManager.Initialize` needs `bundle.LoadAllAssets<Sprite>()` to return sprites with usable
   `rect`/`texture`. `UnityStubs`' `AssetBundle` is fully implemented and the game ships
   `AssetsTools.NET`, `AssetRipper.TextureDecoder` and `Waylith.AssetBake.dll`, so this is plausible
   but unproven. If roof textures are wrong, this is why. (The bundle is named `roofs` with no `_win`
   suffix even though `ModAssetBundlesHandler` filters on an OS suffix — but that handler is identical
   in 1.6 and 1.7, so whatever happens today happens there too.)
2. **The two transpilers** in `Source/1.7/Patches/Transpilers/`. Their target methods are byte-identical
   in 1.7, but the IL comes from a different compiler toolchain, and a transpiler that fails to match
   its pattern fails silently. Neither currently logs a no-match.
3. **`SkylightOverlayCompositor.WriteVertexAlphas`**, which asserts a vertex count against vanilla's
   undocumented lighting-overlay vertex ordering and no-ops if it does not match.

RimWorld logs a mod's load folders when that mod loads no content (`LoadedModManager.cs:228`), which is
the fastest signal that `LoadFolders.xml` is wired wrong.
