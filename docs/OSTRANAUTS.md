# Ostranauts v1.1 orientation for Tank Stations v0.2

This is the fresh-session map for the v0.2 rework. It describes the installed **v1.1.0.8** API, not the retired v0.1 `DESIGN.md` (available only in git history). Read this file first, then the current source and the specific decompiled types before changing anything.

## 1. Source of truth

Path aliases used below:

| Alias | Absolute path |
|---|---|
| `REPO` | `/mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts/TankStations` |
| `GAME` | `/mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts` |
| `SNAP` | `REPO/reference/decompiled/20261214T052455Z` |
| `ASM` | `SNAP/game/Assembly-CSharp` |
| `DATA` | `GAME/Ostranauts_Data/StreamingAssets/data` |
| `WATER` | `SNAP/workshop/3757331189/BepInEx_plugins_ShipsWater_ShipsWater/ShipsWater` |

Trust these inputs in this order:

1. **Installed runtime and data:** `GAME/Ostranauts_Data/Managed/Assembly-CSharp.dll` and `DATA/`.
2. **Current decompilation:** `ASM/`. `SNAP/manifest.tsv` records the input DLLs and hashes. Its game row has SHA-256 `db6b1a14b8a3ff630205c72ac3d11387b20f4d5b4f2e4b5eef3afd4417f261d2`, which matches the installed DLL; `SNAP/failures.log` is empty. `reference/decompiled/LATEST` points to this snapshot.
3. **Current Ship's Water decompilation:** `WATER/` (workshop item `3757331189`). Its source DLL and hash are also in the manifest. In particular, read `KioskPatch.cs`, `Balance.cs`, `Plumbing.cs`, and `ModData.cs`; do not rely on memories of an older water API.
4. **Tank Stations source:** `REPO/src/`, `REPO/data/`, and `REPO/tools/`. The retired v0.1 `DESIGN.md` is git history, not an API reference. The deployed workshop DLL's decompilation is a comparison artifact, not the source of new changes.

The repo is source-only. **Never add the repo itself as a mod.** The live payload is Workshop item `3781525653`.

Useful starting files:

- Resource and transfer model: `src/Resources.cs`, `src/TankIO.cs`, `src/TransferSources.cs`, `src/TankStation.cs`.
- Shallow ships and acquisition: `src/ShallowFuel.cs`, `src/Patch_Ship_InitShip.cs`, `data/interactions/interactions_tankstations.json`.
- Despawn protection: `src/Patch_UnregisterShip.cs`.
- Game object model: `ASM/CondOwner.cs`, `Condition.cs`, `CondTrigger.cs`, `Ship.cs`, `Room.cs`.
- Fluids: `ASM/GasContainer.cs`, `FluidStrings.cs`, `GUIStationRefuel.cs`.
- Navigation: `ASM/GUIOrbitDraw.cs`, `ASM/Ostranauts.ShipGUIs.Utilities/NavPOI.cs`, `ASM/BodyOrbit.cs`, `ASM/StarSystem.cs`.

## 2. Decompile, build, deploy

Run from the repo in WSL:

```bash
cd "/mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts/TankStations"

# New timestamped snapshot of the installed game and installed managed mod DLLs.
# Requires ilspycmd on Linux PATH or Windows PATH (the script handles cmd.exe/wslpath).
tools/decompile.sh
cat reference/decompiled/LATEST

# Compile against the installed game/BepInEx DLLs, not the decompiled csproj.
tools/build.sh

# Rebuild and run offline policy/scoop tests plus Ship's Water fault injection.
tools/test.sh

# Statically check an already-built old or new plugin DLL against installed assemblies.
tools/check_compat.sh

# Close the game first. Build Release and replace only this mod's deployed payload.
tools/deploy.sh
```

`tools/decompile.sh [output-directory]` accepts an explicit destination. Environment overrides are `OSTRANAUTS_DIR`, `OSTRANAUTS_WORKSHOP_DIR`, and `DECOMPILE_DIR`. Always inspect the new `manifest.tsv` and `failures.log`; a timestamp or an old line-number citation alone does not prove API currency.

`tools/build.sh` accepts normal `dotnet build` arguments and supports `CONFIGURATION`; its output defaults to `src/bin/Release/netstandard2.1/TankStations.dll`. The project chooses a Windows `C:\...` `GameRoot` under MSBuild on Windows and `/mnt/c/...` elsewhere; an explicit `-p:GameRoot=...` from the build script remains authoritative. `tools/check_compat.sh` separately checks an existing DLL with Mono.Cecil; see `tools/compat/README.md` for coverage and limitations. `tools/deploy.sh` always builds Release and deploys to:

```text
/mnt/c/Program Files (x86)/Steam/steamapps/workshop/content/1022980/3781525653
```

(`C:\Program Files (x86)\Steam\steamapps\workshop\content\1022980\3781525653`). Override with `TANK_STATIONS_DEPLOY_DIR` only for a valid Tank Stations destination. The script checks the Workshop ID, replaces only `data/`, `images/`, `BepInEx/`, metadata, and preview, verifies the DLL hash, and rejects extra `TankStations*.dll` copies. That last check prevents an old ghost DLL from silently winning plugin load.

The Workshop BepInEx bridge mirrors the pack's `BepInEx/plugins/...` payload under live `BepInEx/plugins/Workshop/3781525653/` for entries in `Ostranauts_Data/Mods/loading_order.json` (see the snapshot's Workshop `3741030124` preloader, `WorkshopBepInExBridgePreloader.SyncWorkshopPayloads`). Restart the game after code/data deployment; there is no hot reload. Check `GAME/BepInEx/LogOutput.log` for data-load errors, Harmony patch failures, and the Tank Stations GUID `com.ostranauts.tankstations`.

## 3. Conditions and data objects

### `CondOwner`, `Condition`, and persistence

A **`CondOwner` (CO)** is the game's state-bearing object: an item, person, container, room atmosphere, or ship-level CO. Important members in `ASM/CondOwner.cs` are:

- `strName`/`strCODef` (definition identity), `strID` (instance identity), `ship`, `bDestroyed`;
- `mapConds: Dictionary<string, Condition>`;
- `GetCondAmount`, `SetCondAmount`, `AddCondAmount`, `ZeroCondAmount`, `HasCond`;
- `objCOParent` for containment ancestry and `GetCOsSafe` for contents;
- `GasContainer`, present only on objects with that Unity component.

A **`Condition`** is both flags and numeric state. `IsInstalled`, `IsTankStationT4`, and `IsVesselN2` are conventions using the same mechanism as numeric `StatVolume`, `StatGasMolN2`, or `StatUSD`. `Condition.fCount` is the amount. `bPersists` controls save persistence, including remembered zeroes; it does not make a zero amount queryable as a present map entry. `CondOwner.UpdateCondRecords` removes nonpositive conditions from `mapConds`, so `GetCondAmount` returning zero cannot distinguish “empty” from “not supported.” Inspect definitions/starting conditions or a role CT when that distinction matters.

`DATA/conditions/` and `conditions_simple/` define condition behavior/display; `DATA/condowners/` defines CO templates and `aStartingConds`. Condition strings use forms such as `StatVolume=1.0x0.787` (multiplier × amount). Use invariant-culture parsing if reading them in code.

### `CondTrigger` (CT)

A **CT** is a reusable predicate/trigger definition (`ASM/CondTrigger.cs`, `DATA/condtrigs/`):

- `aReqs` and `aForbids` test conditions;
- `aTriggers` and `aTriggersForbid` nest other CTs;
- `bAND` controls AND versus OR composition;
- `strCondName`, `fCount`, and `fChance` are used when a CT is applied as an effect, not merely queried.

Use `DataHandler.GetCondTrigger(name)` and `ct.Triggered(co)`, or pass the CT to ship/container scans. Useful vanilla role CTs include `TIsRTAO2Installed`, `TIsRTAN2Installed`, `TIsCanisterLHe02Installed`, `TIsCanisterLH02Installed`, and `TIsRCSValidInput`. They are filters, not proof of the actual fluid currently inside a CO.

### Items, installables, interactions, and loot

The JSON files are arrays of records keyed by `strName`; later loads replace a same-named record rather than deep-merging it (`DataHandler.JsonToData`). Tank Stations deliberately uses plain records, not FFU `--ADD--` extensions.

- **Condowners:** starting conditions, interactions, container dimensions/fit CT, update commands, power/ticker/GUI links.
- **Items (`DATA/items/`):** art and placement/footprint. `nCols` and the socket add/require/forbid arrays describe tile occupancy, not fluid behavior.
- **Installables (`DATA/installables/`):** work recipes and state transitions. `strInteractionTemplate` selects install/uninstall/repair/undamage/dismantle behavior; `CTThem`, inputs/tools, output CO/loot, progress stat, and job type connect the recipe to a CO variant.
- **Interactions (`DATA/interactions/`):** right-click actions and GUI opening. Eligibility CTs, inverse interactions, `strRaiseUI`, and `LootCondsThem`/loot outputs implement toggles and effects. A GUI capability condition and the persistent state condition read by C# are separate; compare vanilla `IsReverse` versus `IsReverseOn`.
- **Loot (`DATA/loot/`):** item, ship, condition, trigger, and text tables. Entries encode chance and quantity; `GasPrices` is the condition table read by `GasContainer.GetGasPrice`. Tank Stations also injects selected stock pools in `src/KioskStock.cs` after data load.

Schemas for several formats are under `DATA/schemas/`; otherwise copy the current installed record, not an old design excerpt.

## 4. Ships, rooms, docking, and load state

### Load states and ship-level state

`Ship.Loaded` is ordered `None < Shallow < Edit < Full` (`ASM/Ship.cs`):

- **Shallow and below:** ordinary item COs are not instantiated. `json.aItems` is only added to the spawn list at `Edit+`. Remote access must use serialized/template data and shallow fields, not `GetICOs1`/`GetRCSCans` as if tanks existed.
- **Edit+:** real items and rooms exist and `CrewSim.AddLoadedShip` is called. `Full` is normal active gameplay; `Edit` is also a real-CO state used by ship editing/loading flows.
- Shallow fuel state includes `fShallowRCSRemass` (kg), `fShallowRCSRemassMax` (kg), `fShallowFusionRemain` (**seconds of torch burn**, not kg), and `fShallowMass`. There is no shallow O2 field.

`Ship.ShipCO` is a persistent CO for ship-level conditions. It is created even for shallow ships and `Ship.GetJSON` writes `shipCO` while cloning the template for a shallow save. This makes it suitable for drain ledgers/markers, but save/load, unload/reload, and preexisting `IsStale` still need runtime tests.

`StarSystem.GetAllLoadedShips()` is misleadingly named: it returns every ship in `dictShips`, including shallow ones. `CrewSim.GetAllLoadedShips()` returns the separate `aLoadedShips` list populated at `Edit+`. Filter by `LoadState`, destruction, ownership, and station status explicitly.

`src/ShallowFuel.cs` shows the legacy ledger approach: estimate template/save contents, update available shallow state, record kg on `ShipCO`, and reconcile when real tanks appear. `Ship.SyncFuel()` only drains realized RCS gas down toward `fShallowRCSRemass`; it is not a general He3/D2O reconciliation mechanism. Remote shallow resources are only N2, He3, and D2O.

### Rooms and `Room.CO`

A **`Room`** is a tile-connected compartment (`ASM/Room.cs`), with `aTiles`, installed `aCos`, and `Void`/`bOuter` state. `Room.CO` is its atmosphere CO (normally a `Compartment`), with a `GasContainer`, species mol stats, pressure, temperature, and aggregate volume. It is not an installed can.

Never treat every `GasContainer` as a finite tank: void rooms use enormous volume (`1E99`; `GasContainer.IsVoid` checks room volume above `1E50`). The v0.2 room-filter toggle adds the station's `Room.CO` as a gas **source**. In a nonvoid room this removes actual compartment gas; in a void room it draws from the atmosphere the game syncs into that room. Use partial pressure (`Pp/(R*T)`), never `content/StatVolume` for a void room. Room gas must be handled per species rather than calling the whole mixture O2 or N2.

### Docking

`Ship.aDocked` maps port IDs to ships; mooring IDs use the `MP|` prefix. `GetDockedShips()` is direct-only, while `GetAllDockedShips()` is transitive and cached. `Ship.OnDock` is the static docking event. Docking/boarding can realize a formerly shallow ship, so remote ledgers must be reconciled on `Ship.InitShip` and caches invalidated.

Docked scans need special care:

- Filter out stations when the feature is meant for ships/derelicts.
- Deduplicate both ships and COs.
- Check `LoadState`; do not assume a list entry has real tanks.
- RCS spatial scans use `bAllowDocked: true` and can see a neighboring ship's cans near an airlock. Check `co.ship` against the intended owner.

## 5. Gas and liquid model

### Gases: mols, partial pressures, pressure, temperature, volume

`ASM/FluidStrings.cs` defines the gas species list: `CH4`, `CO2`, `H2`, `H2O`, `H2SO4`, `He2`, `N2`, `NH3`, `O2`, `CO`, and `Smoke`. He3 fuel is **not** the `He2` gas species, and D2O liquid is **not** the `H2` gas species.

On a CO with `GasContainer`:

- `StatGasMol<X>`: mols of species X; `StatGasMolTotal`: total mols;
- `StatGasPp<X>`: partial pressure of X in kPa;
- `StatGasPressure`: total pressure in kPa;
- `StatGasTemp`: K;
- `StatVolume`: m³;
- `StatGasPressureMax`: rated pressure in kPa.

The component applies the ideal-gas relations in `GasContainer.Run`:

```text
P  = n_total * R * T / V
Pp = n_species * R * T / V
R  = 0.008314000442624092 kPa·m³/(mol·K)
```

`GasContainer.GetGasMass(species, mols)` supplies kg/mol conversion (N2 `0.0280134`, O2 `0.0319988`). Use `AddGasMols("N2", delta)` with the species name, not the `StatGasMol` prefix. `RemoveGasMass` removes the **whole mixture proportionally**; it is not a species-specific withdrawal.

`mapGasMols1` is the component's internal mirror. Always bound withdrawals to actual species mols before calling `AddGasMols`: CO conditions clamp at zero, but the component applies its own delta to the mirror, so an over-withdrawal can desynchronize it and produce invalid mass/pressure state. For filling, compute total-pressure headroom across the whole mixture and stay below rated max. `CheckPressureDifference` can damage a container and create shrapnel when differential pressure exceeds `StatGasPressureMax + 150 kPa`; Tank Stations uses a 99.9% fill ceiling.

### Liquids: kg and density

Fusion liquids are plain condition amounts, not `GasContainer` contents:

| Resource | Content stat, kg | Capacity from `StatVolume` (m³) |
|---|---|---|
| He3 | `StatSolidHe3` | `StatVolume * 129.11` kg |
| D2O | `StatLiqD2O` | `StatVolume * 1107` kg |

Move bounded kg with `AddCondAmount`. Do not infer liquid mass from gas pressure. `GUIStationRefuel` exposes the same two density constants.

Ship's Water adds `StatLiqH2O` and `TIsWaterVesselInstalled`. Treat it as an optional runtime dependency: test `DataHandler` for those records before enabling code, and do not reference them unconditionally in Tank Stations JSON. `WATER/Balance.cs::TankCapacity` has configurable capacities for special tank classes and only falls back to `StatVolume * 1000`; do not assume every water tank's capacity is volume × 1000. `ShipsWaterIntegration` discovers that internal static method without a compile-time reference, retries an absent assembly, validates duplicates/signature/results, and disables a broken implementation until restart. Fallback capacity is `StatVolume * density`, which can differ from Ship's Water configured small/large capacities. Discovery and invocation timings appear in opt-in station profiling.

### Reliable generic resource detection (v0.2 rule)

**Do not use item IDs such as `ItmRTAN2` or `ItmCanister01` to decide what a tank contains.** IDs exclude modded tanks, reskins, and the vanilla generic mixed-gas can. Keep a resource registry of species/content stat/molar mass or density/tier policy, then:

1. **Physical gas capability:** require `co.GasContainer != null`, positive finite `StatVolume`, valid temperature, and—for a pressure vessel—positive `StatGasPressureMax`. Exclude void rooms and filter installed/docked/contained roles separately.
2. **Actual gas contents:** enumerate supported `StatGasMol<X>` values (or the initialized component mirror). Read/write each species independently. A vessel tag or total pressure does not prove that the contents are pure O2/N2.
3. **Actual liquid contents:** inspect `StatSolidHe3`/`StatLiqD2O` (and optional `StatLiqH2O`) and bound by density-derived capacity.
4. **Empty destinations:** a zero content stat is removed from `mapConds`, so contents alone cannot identify an empty tank's intended liquid. Use role conditions for liquid type. `IsVessel01` is the stock generic gas-can marker; every other `IsVessel*` condition is a dedicated role, including unsupported liquid types such as `IsVesselHe`. Dedicated destinations accept only their designated resource, regardless of trace contents. Generic gas destinations use the configured **None**, **Current Contents**, or **Pollutants** policy; pollutants are exactly CO, H2SO4, NH3, and Smoke. None of these policies destroys gas or parses item names.
5. **Roles versus contents:** CTs such as `TIsRTAO2Installed` are useful for “installed life-support destination” roles, but the transfer itself must still use `GasContainer` and exact stats. RCS discovery is spatial and uses a different role CT.

This also prevents accidental venting of unwanted gases in mixed cans. Destination pressure headroom is mixture-wide; sale/drain amount is species-specific.

## 6. RCS cans

`Ship.GetRCSCans()` scans each installed RCS intake regulator's `GasInput...` `mapPoints` with `TIsRCSValidInput` (`ASM/Ship.cs`). In current data that CT requires `IsAirtight` and forbids only `IsHuman`/`IsSystem`; it does **not** require `IsInstalled`, `IsRTA`, or `IsVesselN2`. Loose generic cans and mixed gas can therefore feed RCS.

Important distinctions:

- `GetRCSCans()` returns an empty list at `Shallow` and does not deduplicate a can found through multiple intakes. Deduplicate before transferring.
- Its scans allow docked ships, so filter `co.ship`.
- `GetRCSRemain()` sums `GasContainer.Mass` (the whole mixture); `GetRCSMax()` computes an N2-equivalent rated capacity using 293 K. Neither is an exact current-N2-mols query.
- The refuel kiosk's **RCS N2** row uses `GetRCSCans()`, but its **life-support N2** row separately scans air-pump `GasInput...` points with `TIsValidRCSTankInstalled`. Do not substitute one tank list for the other.

## 7. Navigation, bodies, and atmospheres

`GUIOrbitDraw.CrossHairTarget` is a static `NavPOI`. Its `Ship`, `bodyOrbit`, and `stellarObj` fields distinguish the selected target. For selected-ship siphoning, require a live `CrossHairTarget.Ship`; a bare coordinate, planet, or stellar object is not a ship. This is distinct from `ship.shipScanTarget` (course/AI state) and `ship.shipCombatTarget`.

Ship/body positions are AU. `ShipSitu.GetRangeTo`/`GetDistance` return AU; multiply by `CrewSim.KM_PER_AU` (`149597870f`) for km. `NavPOI.GetDistance(ship.objSS)` and `GetSXY` are useful for selected POIs.

A **`BodyOrbit`** describes an astronomical body's orbit, parent, radius, mass, and current position/velocity. Its `aAtmospheres` layers contain `JsonAtmosphere` partial pressures in kPa and `fTemp` in K. `GetAtmosphereAtDistance(distanceFromBodyCenterAU)` interpolates those layers and returns a void atmosphere outside them. `RadiusAtmo` uses the `0.05 kPa` threshold. Tank Stations deliberately samples `body.GetAtmosphereAtDistance(body.fRadius)` for its ground-level planetary conduit; ship-to-body-center distance controls only altitude/range falloff. The nav label uses the same ground sample.

Vanilla has no generic fuel-scoop API. In particular, the installed `Sol` body has no `aAtmosphericValues`; solar collection is an explicit mod rule. Find Sol with `CrewSim.system.GetBO("Sol") ?? CrewSim.system.boStar`, update body/ship positions to `StarSystem.fEpoch`, and calculate AU distance with `ship.objSS.GetDistance(sol.dXReal, sol.dYReal)`. He3 and D2O bonuses use inverse-square falloff normalized to 1 AU, with only a stellar-radius singularity clamp and no maximum AU cutoff.

## 8. BepInEx and Harmony

Tank Stations is a `BaseUnityPlugin` (`src/Plugin.cs`). BepInEx loads the deployed DLL, supplies configuration/logging and Unity `Update`; Harmony inserts prefixes/postfixes into game methods. `Plugin.RegisterPatches` invokes `Harmony.CreateClassProcessor` separately for each `[HarmonyPatch]` class and catches registration failures, so one broken optional target does not prevent the others or kiosk stock from loading. Runtime docked/remote/scoop features likewise disable themselves independently after an API failure; core hopper/ship transfer continues.

Guidelines for this rework:

- Patch exact signatures, including namespace, declaring type, visibility, and parameter types. Verify them in `ASM`, not in an old mod decompilation.
- Keep Unity/game-object work on the main thread. Use the existing real-time timer for scans and `StarSystem.fEpoch` deltas for game-time flow; clamp catch-up.
- Prefix `return false` skips the original and all its side effects. That is intentional for despawn protection, dangerous for financial or teardown methods without a complete replacement.
- Postfix load hooks can run before delayed vanilla reconciliation. Test `Ship.InitShip`, docking, `SyncFuel`, save/load, and scene teardown together.
- Multiple mods can patch the same private method. Preserve vanilla behavior and coordinate shared row/ledger state rather than assuming exclusive patch ownership.

## 9. Critical v1.1 changes and verification traps

### Cleanup moved to `BaseCommand`; the useful unregister overload is private

Current `Ostranauts.Ships.Commands.FlyTo` no longer contains the old `TryInstantCleanup` implementation. The method is now:

```csharp
BaseCommand.TryInstantCleanup(IAICharacter ai) // protected
```

at `ASM/Ostranauts.Ships.Commands/BaseCommand.cs:191`. It backdates `ShipCO.IsStale` by 10,800 seconds for a distant, unvisited ship not visible on the nav display. Callers include `SosOutOfFuel`, `TargetNewIfNone`, and `FlyToPatrol`. Patching `FlyTo.TryInstantCleanup` is therefore stale and does nothing.

The actual unregister cleanup is:

```csharp
private static void AIShipManager.UnregisterShip(AIShip aiShip)
```

at `ASM/AIShipManager.cs:1326`. The public `UnregisterShip(Ship)` overload only resolves the `AIShip` and delegates; several internal call sites invoke the private overload directly. The Harmony argument-type selector `new[] { typeof(AIShip) }` in current `src/Patch_UnregisterShip.cs` is required.

The private method stops maneuver/thrust, clears targets, removes the AI from dictionaries **and the v1.1 AI queue**, stamps `IsStale`, and fires `AIShipUnregisteredEvent`. Blocking it leaves the AI registered, so repeated command failures are expected; Tank Stations separately stops phantom acceleration. Never block teardown after the ship has disappeared from `StarSystem.dictShips`, or stale AI references result. Also test a victim that already had `IsStale`: preventing new unregister/backdate calls does not erase an old timestamp. `StarSystem.CleanupStaleShips` independently checks stale age, shallow/undocked state, last visit, and player/plot occupants.

### AI and condition work is frame-budgeted/queued

`AIShipManager.Update` calls `RunAIQueue`. `Ostranauts.Ships.AIShipQueue.Dequeue` yields priority ships plus one ordinary AI per call, rather than guaranteeing every AI command runs on every Unity frame. Proximity/collision paths prioritize ships, and unregister now removes queue entries too.

`Condowner.Utils.Scheduler` separately budgets deferred CO/interaction work using real-time deadlines (`FrameBudgetSeconds` default `0.018`, `WorkManagerBudgetSeconds` default `0.009`, user-configurable through `JsonUserSettings`/`GUIOptions`). Do not add an unbounded all-ships/all-COs scan to every `Update`, and do not expect a condition/AI effect to be observable in the same frame. Verify with several NPCs, low frame rates, pause, normal time, and FFWD.

### Verification checklist for v0.2

- Rebuild against the installed DLL and deploy exactly one payload DLL; inspect a fresh game log after a full restart.
- Exercise generic, reskinned/modded, empty, part-full, and mixed-gas containers; verify exact species mols before and after, not only displayed pressure.
- Verify finite pressure headroom and no `mapGasMols1` negative/desynchronized entries after repeated drains.
- Test nonvoid rooms with the filter on/off, then exposed/void rooms with planetary atmosphere and with true vacuum. Interior gas must decrease only while enabled; void flow must use partial pressure rather than the enormous room volume.
- Test RCS cans shared by multiple intakes and cans on both sides of a dock; there must be no duplication or cross-ship theft.
- Test shallow target → dock/load → delayed `SyncFuel` → save/load/unload/reload. Check ledger idempotence and stale-ship survival/teardown.
- Test with Ship's Water absent and present. Optional code must be inert when its data records are absent.
- Runtime proof is required for AI cleanup and plot/tutorial behavior; a successful compile only proves the signature exists.

## 10. Tank Stations v0.2 requirements map

This is the requirement map and primary API touchpoint list; consult the current source for implementation state.

| Requirement | Tier gate | Implementation touchpoints and constraints |
|---|---|---|
| Hopper transfer | T1+ | `station.GetCOsSafe`; every variant uses vanilla `TIsFitContainerAll`, with no custom fit CTs. Non-tank cargo is inert. Generic stat/`GasContainer` detection drives actual transfers. Gas is T1+, condition-based liquids are T2+. Exclude anything descended from the station via `objCOParent` when collecting ship destinations. |
| Docked-ship transfer | T3+ | `Ship.GetAllDockedShips`, real `Edit+` tanks, dedupe/ownership/station filters, ledger/cache invalidation on dock changes. Forward mode sources from docked ships; Reverse ON fills them from our ship. |
| Selected-ship transfer | T4 | `GUIOrbitDraw.CrossHairTarget.Ship`; loaded real tanks versus shallow inventory/ledger; range in AU→km; current `BaseCommand.TryInstantCleanup` and private `UnregisterShip(AIShip)` patches. |
| Room/outside filter toggle | T1+ | Mod capability condition plus persistent **state** condition read by C#. When enabled, add the station's `Room.CO` as a source; handle mixtures per species and never select room COs as ordinary cans when disabled. Nonvoid rooms are finite; void rooms expose the synced exterior atmosphere. |
| Planetary/solar scoop | T4 | Planetary side: ground-level atmosphere, species partial pressures, altitude falloff, and finite destination headroom. Both environments provide independent He3/D2O kg/s bonuses outside the swept-liter budget; solar uses inverse-square AU falloff without a maximum range. Keep scoop sources separate from selected-ship victims and drain ledgers. |
| Vouchers | T2–T4 | Data interactions use `objLootModeSwitchThem` with one matching loose-station loot record. Native `CondOwner.ModeSwitch` consumes the voucher, transfers raw persistent damage/age, and performs normal slot/container/nearby-drop placement. There is no voucher C# patch and no fuel-selling connection. |
| Optional H2O | Soft dependency | Runtime checks for Ship's Water condition/CT and its guarded capacity integration; no hard JSON or assembly dependency. Water moves only between real loaded tanks; it is neither a shallow nor remote-siphon resource. |

`src/Resources.cs::ResourceCatalog` is the shared resource registry, `src/TankIO.cs` owns bounded native-unit I/O, and `src/TransferSources.cs` adapts CO, shallow-ship, and scoop sources. Keep any later resource addition centralized there rather than reviving parallel per-feature resource lists.
