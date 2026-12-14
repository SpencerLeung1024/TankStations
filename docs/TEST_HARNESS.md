# Optional .NET test harness: what it does and does not prove

## Why this document exists

The Tank Stations v0.2 work added two optional developer-only .NET console harnesses. They are **not Unity tests, playtests, or release approval**. They were added proactively to pin a small number of arithmetic and reflection-failure behaviors while the implementation was being changed.

If these harnesses are later removed from `master`, this document explains what was removed and how to recover it from Git history.

The project’s actual release standard remains:

1. Validate data and compile against the installed game.
2. Statically check an old plugin DLL against updated game assemblies when needed.
3. Read the changed code and current decompilation.
4. Playtest every affected path in Ostranauts and inspect the logs.
5. Do not upload an untested fix.

Unity does have edit-mode and play-mode testing frameworks, but **neither is used here**. No Unity scene is created, no game is launched, and no gameplay result is asserted by these console programs.

## The different kinds of checks, without conflating them

| Check | What it actually establishes | What it cannot establish |
|---|---|---|
| `tools/validate.py` | JSON syntax, installed-game schemas, selected references, voucher wiring, and mod invariants | That the data behaves correctly in a live scene |
| `tools/build.sh` | The current C# source compiles against installed game/BepInEx DLLs | Runtime behavior or unchanged semantics |
| `tools/check_compat.sh` | An **existing** DLL's managed type/member signatures and static Harmony targets resolve against installed assemblies; includes a specific Ship's Water signature check | Runtime behavior, general reflection, changed method meaning, JSON semantics, or Unity behavior |
| `tools/tests/` | 43 assertions about pure C# policy/math functions | Unity objects, scheduler wiring, actual resource conservation, or gameplay |
| `tools/water_tests/` | 21 assertions about `ShipsWaterIntegration` using synthetic assemblies | Real Ship's Water capacity results, Unity/Mono behavior, or live tank transfers |
| `docs/TESTING.md` | A manual playtesting matrix | Nothing automatically; a human must perform it |

The Mono.Cecil compatibility tool was requested tooling. The two console harnesses were additional work and are optional.

## How to run the optional harnesses

From the repository root in WSL:

```bash
tools/test.sh
```

That script does exactly three things:

1. Runs `tools/build.sh` in Release mode, which also runs JSON validation.
2. Runs `tools/tests/TransferRulesTests.csproj` with `dotnet run`.
3. Runs `tools/water_tests/ShipsWaterIntegrationTests.csproj`, passing it:
   - the just-built `src/bin/Release/netstandard2.1/TankStations.dll`;
   - the Ostranauts game root (`OSTRANAUTS_DIR` or the standard WSL path).

Both console programs print `PASS` or `FAIL` per assertion, print a final count, and return exit code 0 only when all their assertions pass. Argument/usage errors return nonzero. Neither uses xUnit, NUnit, MSTest, Unity Test Framework, or a downloaded NuGet package.

`DOTNET` can override the dotnet executable. `OSTRANAUTS_DIR` can override the game path for the water harness.

## Harness 1: pure policy and arithmetic checks

### Files

- `tools/tests/TransferRulesTests.csproj`
- `tools/tests/Program.cs`
- Production source under test: `src/TransferRules.cs`

The test project contains this compile link:

```xml
<Compile Include="../../src/TransferRules.cs" Link="TransferRules.cs" />
```

Therefore it compiles the **same production source file** that the plugin uses, not a copied implementation. It does not reference the main plugin project, Ostranauts, BepInEx, or Unity.

`src/TransferRules.cs` contains only static functions operating on strings, Booleans, and doubles. `Program.cs` supplies inputs and compares outputs. `Check` asserts a Boolean; `Close` compares doubles with a small tolerance.

### Coverage: 43 checks

| Group | Count | Inputs and expected behavior |
|---|---:|---|
| Generic gas policy | 12 | `None` rejects ordinary gases and pollutants; `Current Contents` rejects zero but accepts positive contents, including 0.0001; `Pollutants` accepts only the pollutant flag; an unknown policy fails closed |
| Solar inverse-square falloff | 6 | 1 AU gives 1, 2 AU gives 0.25, 10 AU gives 0.01, the stellar-radius clamp works, a very large AU value is not cut off, NaN fails closed |
| Planetary bonus arithmetic | 8 | Defaults at 100 kPa, linear pressure scaling, altitude scaling, combined pressure/altitude scaling, and zero/negative inputs |
| Failed-delivery measurement | 6 | No observed mutation means zero delivered; condition/mirror/pending representations are not summed; the greatest positive delta wins; completed and pending gas additions each count once; negative deltas do not count; results are capped at the attempted amount |
| Delivered swept liters | 5 | Full delivery, a 300-unit request capped to 1, partial delivery, over-delivery clamped, and zero native demand |
| Documented daily-yield checkpoints | 6 | 12,960/432 kg/day at 1 AU, 129.6/4.32 kg/day at 10 AU, and 3,240/43,200 kg/day for planetary He3/D2O at 100 kPa |

The daily-yield checks are arithmetic checkpoints for the values stated in the design. Two of them multiply literal configured rates directly. These checks do **not** read BepInEx configuration or prove that the scheduler uses those defaults correctly.

### What this harness deliberately does not test

- No `CondOwner`, `GasContainer`, ship, room, dock, planet, save, or UI object exists.
- It does not prove dedicated `IsVessel…` role precedence on real items.
- It does not prove the resource registry contains exactly the intended species.
- It does not prove T3 reverse destinations, duplicate-dock handling, or native voucher behavior.
- It does not prove bonuses stay independent of `FlowT4`, SLOW, TURBO, or the scheduler's operation divisor.
- It does not prove real gas/liquid conservation, native `AddGasMols` behavior, pressure safety, or telemetry labels.
- It does not compare the game's input/output state. It only checks the listed pure functions.

Those remain code-review and manual-playtest responsibilities.

## Harness 2: Ship's Water reflection fault injection

### Files

- `tools/water_tests/ShipsWaterIntegrationTests.csproj`
- `tools/water_tests/Program.cs`
- Production code under test: `ShipsWaterIntegration` in `src/TankIO.cs`

This harness is more invasive than the pure checks and should be understood before being trusted.

### How it works

1. It starts as an ordinary **.NET 10 console process**, not as Ostranauts or Unity Mono.
2. It registers an `AssemblyResolve` handler that looks for dependencies in:
   - `Ostranauts_Data/Managed`;
   - `BepInEx/core`.
3. It loads the installed managed `Assembly-CSharp.dll` and gets the `CondOwner` **type object**. It does not instantiate a CondOwner.
4. It loads the newly built `TankStations.dll` and finds the private static `ShipsWaterIntegration` methods by reflection.
5. It uses `System.Reflection.Emit` to create synthetic in-memory assemblies named `ShipsWater`. Their optional `ShipsWater.Balance.TankCapacity` methods have deliberately selected signatures and bodies.
6. It passes those assemblies directly to the integration's one-argument private `Discover(IEnumerable<Assembly>)` overload. This avoids depending on whatever happens to be loaded in the test process's global AppDomain.
7. Before each case, `Reset` directly resets the integration's private discovery, cache, logging, and timing fields. It sets `_loggedFailure = true` to keep expected fault cases quiet.
8. It calls `TankCapacity(null)`. The synthetic valid methods return constants and do not dereference the null tank. The integration's result and private state are then checked.

Returning 0 from `TankCapacity` in this harness means **use the normal `StatVolume * density` fallback**. It does not mean a real water tank has zero capacity in gameplay.

### Coverage: 21 checks

| Case | Count | What is asserted |
|---|---:|---|
| No ShipsWater assembly | 3 | Fallback result, absence remains retryable, no invocation occurs |
| Late-loaded valid assembly | 4 | Initial fallback, later discovery succeeds, discovery timing exists, invocation count/timing exists |
| Duplicate assemblies | 2 | Integration disables/falls back and never invokes a method |
| Missing `Balance` | 1 | Clean fallback with discovery marked complete |
| Missing `TankCapacity` | 1 | Clean fallback and no invocation |
| Wrong parameter list | 1 | Rejected before invocation |
| Instance instead of static method | 1 | Rejected before invocation |
| Ambiguous overloads | 1 | Rejected before invocation |
| Throwing implementation | 2 | First call falls back; second call does not invoke the broken method again |
| NaN result | 2 | First call falls back; second call does not invoke the broken method again |
| Positive infinity | 1 | Rejected and integration disabled |
| Zero | 1 | Rejected and integration disabled |
| Negative capacity | 1 | Rejected and integration disabled |

### What this harness deliberately does not test

- It does not load or invoke the real `ShipsWater.dll` implementation. The installed mod's exact signature is checked separately by `tools/check_compat.sh`.
- It does not verify Valtora's actual 75/600/2000 L settings or any configured capacity.
- It does not create a water tank, call a real Unity method, run Unity Mono, or measure game-frame performance.
- It does not prove timing numbers in Ostranauts, log wording in BepInEx, load order in a real mod manager, or save/load behavior.
- It manipulates private state specifically for fault injection. Passing these checks does not make that a supported production API.
- The harness relies on the current private field/property names and will itself need maintenance if the integration changes.

This is a focused reflection-state test, not a Ship's Water gameplay test.

## The Cecil checker is different

`tools/check_compat.sh` and `tools/compat/` are not a gameplay test harness. They use Mono.Cecil to inspect managed metadata without executing the plugin or game. This is the tool intended for checking an old Tank Stations DLL after an Ostranauts update.

A clean result means the statically checked signatures line up. It does not prove correctness or runtime compatibility.

For one negative tool check, a temporary DLL copy had the ASCII method name `GetRCSCans` changed to `GetRCSXXXX`. The checker correctly reported the missing member and exited 1. That altered DLL was a temporary `/tmp/opencode` artifact, not a mod payload and not part of the repository.

See `tools/compat/README.md` for its exact coverage and limitations.

## What is and is not deployed

`tools/deploy.sh` copies only the mod's data, images, BepInEx payload, metadata, and preview. The console harness projects and their output are not deployed as part of Tank Stations.

`src/TransferRules.cs` is different: **it is production plugin code**, used by `TankIO`, `TankStation`, and `TransferSources`. It is included in `TankStations.dll`. The pure-test project merely links to it.

## Removing the optional harnesses from master

If you want the historical commit to contain the harnesses but do not want them on `master`, the optional files are:

```text
tools/test.sh
tools/tests/
tools/water_tests/
```

Also remove or revise references to `tools/test.sh` and the harnesses in:

- `AGENTS.md`
- `README.md`
- `docs/OSTRANAUTS.md`
- `docs/TESTING.md`

**Do not delete `src/TransferRules.cs` merely because its name appears in the tests.** Production code calls it. Remove it only if you deliberately inline or relocate those production functions.

The following are separate and can remain:

- `tools/check_compat.sh` and `tools/compat/` — the requested static compatibility tool;
- `tools/validate.py` — JSON/schema/invariant validation;
- `tools/build.sh`, `tools/decompile.sh`, and `tools/deploy.sh`;
- `docs/TESTING.md` — the manual playtesting checklist;
- `src/TransferRules.cs` — production math/policy code;
- this document — an explanation of what existed and its limitations.

After removal, the normal offline workflow is simply:

```bash
tools/validate.py
tools/build.sh
# Optionally, for an old DLL after a game update:
tools/check_compat.sh /path/to/old/TankStations.dll
# Before a full game restart and manual playtesting:
tools/deploy.sh
```

Use the historical commit to restore the console harnesses if they are ever wanted again.

## Bottom line

The passing 43 + 21 assertions are narrow regression evidence for arithmetic and reflection failure handling. They are not automated Unity testing and were never a substitute for reading the code or playtesting Ostranauts.

The meaningful release checks are still the ones you described: matching signatures, careful code review, actual gameplay verification, log inspection, and not uploading a fix until you have personally tested it.
