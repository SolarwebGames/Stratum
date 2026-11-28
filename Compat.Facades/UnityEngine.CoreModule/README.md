# `UnityEngine.CoreModule` facade

A compile-time-only assembly named `UnityEngine.CoreModule` containing nothing but
`[assembly: TypeForwardedTo(...)]` entries pointing at the game's `UnityStubs.dll`.

## Why it exists

The `Source_Compat/<pkg>/1.7` shims compile against the upstream mods' **1.6** assemblies —
CombatExtended, RealTiltMod, MultiFloors — because none of those mods has a 1.7 release yet. Those
assemblies were built against real Unity, so their public signatures are expressed in terms of
`[UnityEngine.CoreModule]UnityEngine.Vector3`, `Color32`, `Material` and so on.

For a `net10.0` project to call into them, the compiler must both resolve an assembly by that name
*and* resolve those typerefs to the **same** `Vector3` that `UnityStubs` provides. Otherwise the
upstream API and Stratum's own code are using two unrelated types and every call site is a mismatch.
Type forwarding is precisely that mechanism.

Referencing `Krafs.Rimworld.Ref`'s real `UnityEngine.CoreModule` does **not** work: it defines its own
`Vector3`, which produces exactly the mismatch described above.

## It is never shipped

Every reference to it is `Private=False`, so it does not land in any `Assemblies/` folder. Nothing
needs it at runtime: `WaylithClr.AssemblyNameRedirects` in `RimWorld.runtimeconfig.json` already maps
`UnityEngine*` to `UnityStubs`, which is where the forwarders point.

Each upstream mod that ships a 1.7 build removes the need for this on that shim. When all of them
have, delete the facade and this folder.

## Regenerating

`Forwarders.g.cs` is generated — do not hand-edit. It covers every public, top-level type in any
`UnityEngine*` namespace of `UnityStubs.dll` (473 at the time of writing; nested types are covered by
their declaring type's forwarder, and non-public types are skipped).

```
dotnet run --project ../FacadeGen/FacadeGen.csproj -- \
  "D:\Steam\steamapps\common\RimWorld\UnityStubs.dll" UnityEngine > Forwarders.g.cs
```

Regenerate after a game update that changes `UnityStubs`. A type that disappears upstream becomes a
compile error here, which is the intended early warning.

## If another module name is demanded

The upstream assemblies also reference `UnityEngine.IMGUIModule`, `UnityEngine.TextRenderingModule`,
`UnityEngine.InputLegacyModule` and `UnityEngine.UI`, but only `CoreModule` has ever been *demanded* —
the compiler only needs an assembly it can resolve for typerefs that actually cross into our code.
If a future change makes it ask for one of the others, add a sibling facade project for that name.
Give each facade a disjoint set of forwarders rather than duplicating entries across them, so there is
never a question about which assembly a type comes from.
