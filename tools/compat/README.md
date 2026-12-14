# Local Mono.Cecil compatibility checker

`tools/check_compat.sh` checks an **existing** Tank Stations DLL against the currently installed game and BepInEx assemblies. It does not compile the plugin, deploy files, or load game code into the checker process.

```bash
# Default: src/bin/Release/netstandard2.1/TankStations.dll and the standard game path
tools/check_compat.sh

# Explicit DLL and game root
tools/check_compat.sh /path/to/TankStations.dll /path/to/Ostranauts

# Environment equivalents; positional arguments take precedence
TANK_STATIONS_DLL=/path/to/TankStations.dll OSTRANAUTS_DIR=/path/to/Ostranauts tools/check_compat.sh

tools/check_compat.sh --help
```

The wrapper requires a .NET 10 SDK or newer and builds only `tools/compat/CompatChecker.csproj`. The project has no `PackageReference` or other NuGet dependency: it references the installed `BepInEx/core/Mono.Cecil.dll` directly. Build output is confined to ignored `tools/compat/bin/` and `tools/compat/obj/` directories.

## What is checked

- Assembly references are resolved with explicit, ordered search directories: current `Ostranauts_Data/Managed`, `BepInEx/core`, the inspected plugin's directory, live BepInEx patcher/plugin/interop trees, then installed Ostranauts Workshop payload trees. Live paths take precedence over Workshop mirrors. Assembly versions are not treated as strict binding requirements because Unity/Mono commonly resolves by simple name; the exact file selected is printed.
- Every metadata `TypeReference` and `MemberReference`, plus generic/type/method specifications and signature references discovered in IL, is walked. Cecil's metadata resolver performs declaring-type and signature-aware field/method resolution, not name-only matching. Method matching includes return type, parameters, and generic arity; field matching includes field type.
- `System.Private.CoreLib` is mapped to the game's `mscorlib` rather than the host .NET runtime. `netstandard` and available Unity framework facades come from `Managed`. Framework assemblies that still cannot be resolved are listed separately as unresolved externals and do not alone cause failure. A type/member missing from a framework assembly that *was* resolved is still an incompatibility.
- Static `HarmonyLib.HarmonyPatch` declarations are checked against public and non-public methods, including exact `Type[]` argument selectors and normal/ref/out/pointer argument variations. Class-level and method-level patch declarations are supported. Multiple unselected overloads produce an ambiguity warning.
- If the IL contains the `ShipsWater.Balance` and `TankCapacity` reflection strings, the checker looks for optional `ShipsWater.dll`. When installed, it validates the type, the single static method visible to the stated binding flags, its exact one-argument `CondOwner` invocation shape, and a `float`/`double` return matching the runtime contract. When absent, this is explicitly a skip because Tank Stations intentionally falls back to `StatVolume`.

Exit status is `0` when no static incompatibility is found, `1` for incompatibilities, and `2` for usage/input/build/tool failures. Warnings and unresolved framework externals do not mask a zero result.

## Limitations

This is static API evidence, not runtime proof. General reflection is undecidable without executing plugin logic. The Ship's Water check recognizes that specific string pair within the plugin (including strings in nested compiler-generated lambda methods); it is not a general string/data-flow analyzer. Dynamically constructed type/member names (including `JsonAtmosphere` atmosphere fields), reflection through variables, `AccessTools`, and runtime `TargetMethod`/`TargetMethods` selection are not fully proven. Such targets should still be verified in a current decompilation and in-game.

Cecil resolves managed metadata, not Unity native methods, scene/data contracts, patch ordering, runtime exceptions, or behavior. Generic/member matching depends on the installed Cecil resolver and may report unsupported dynamic cases as warnings. A clean result therefore supplements rather than replaces `tools/build.sh`, current-decompilation review, and the runtime checklist in `docs/TESTING.md`.
