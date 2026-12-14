# Tank Stations v0.2 architecture

## Requirements, not v0.1 compatibility

- **T1+:** move supported contents between the station hopper and the player ship; optionally filter the current room or exposed exterior atmosphere when Filter Mode is explicitly enabled. Reverse Mode sends ship contents to hopper tanks instead. Every hopper uses vanilla `TIsFitContainerAll`; non-tank items are allowed inert cargo and custom fit CTs are forbidden.
- **T2+:** add large pressure vessels and condition-based liquids, including He3, D2O, and optional Ship's Water resources.
- **T3+:** include real tanks on docked non-station ships. Forward mode drains them; Reverse Mode fills them from the player ship.
- **T4:** include the selected non-station ship (real tanks when loaded, shallow inventory/ledger otherwise), selected planetary ground atmosphere, or solar wind when empty space is selected. Planetary and solar sources both provide independent He3/D2O kg/s bonuses in addition to ordinary atmospheric gas flow.
- **Acquisition:** T1 remains a loose item. New T2–T4 spawns are 1x1 vouchers; native `objLootModeSwitchThem` redemption consumes the voucher and mode-switches it into the corresponding loose station with raw persistent damage/age transfer. Existing loose stations remain valid.
- **Safety:** installed stations have `IsHiddenInv`; pressure fills stop at 99.9%; withdrawals are bounded; Filter Mode is independent of Dump Mode; optional resources are inert when their data is absent.

Slider-left fuel selling is deliberately **not** part of v0.2. See `REFUEL_SELLING.md`.

## Code boundaries

### `Resources.cs` — one resource registry

`ResourceDefinition` is the only place that binds a resource's display name, phase, species, content condition, vessel role, destination CT name, density, tier, remote policy, pollutant flag, ledger condition, molar-mass conversion, and atmosphere field. `ResourceCatalog` contains every gas and liquid list used by all features. Do not add parallel O2/N2/He3/D2O arrays to a feature.

Optional mods are data-driven. `Available` checks `DataHandler.GetCond(Stat)`, so Ship's Water is not a compile-time or load-time dependency. Resource IDs are not item IDs: any physically compatible vanilla or modded tank can participate.

### `TankIO.cs` — bounded native-unit I/O

Gas is measured in mols, liquid in kg. This class owns capability detection, source/destination policy, pressure headroom, temperature, liquid capacity, withdrawal, and destination filling. Gas withdrawal uses partial pressure, which works for finite tanks, finite rooms, and enormous void-room volumes. Destination headroom is mixture-wide and computed only from eligible, deduplicated destinations. Liquid need also deduplicates COs so redundant dock graphs cannot inflate capacity.

`IsVessel01` marks a generic vessel; every other `IsVessel*` marker is dedicated. Dedicated roles override incidental traces. Generic gas destinations accept nothing, existing contents, or only CO/H2SO4/NH3/Smoke according to the configured policy. These policies never destroy gas and do not inspect item names.

`ShipsWaterIntegration` is the narrow optional compatibility hook. Guarded reflection asks the loaded water mod for its configured tank capacity; absence, discovery/signature/invocation failure, or invalid results fall back to `StatVolume * density`. Discovery runs once; an absent assembly uses the fallback without polling, and a broken implementation is disabled until restart. Discovery and invocation timing feed opt-in profiling. No ShipsWater assembly reference exists.

### `TransferSources.cs` — source adapters

All sources implement available amount, uncapped native demand, and bounded take operations. Demand and delivered amount drive the aggregate delivered-sweep L/s display:

- `CoTransferSource`: hopper, ship, docked, loaded-remote, and room COs.
- `ShallowTransferSource`: template/shallow state plus persistent drain ledger.
- `ScoopTransferSource`: infinite planetary or solar-wind yield, separate from ship ledgers.

`RemoteShipOnly` limits remote-ship resources to N2, He3, and D2O; hopper, docked, room, and scoop operations can use the full registry. O2 and Ship's Water are not remote-siphon resources.

### `TankStation.cs` — scheduler only

Each powered installed station builds sources and destinations for the current tick. Each eligible ordinary source/resource pair becomes one operation and those operations share the tier's flow budget. Scoop He3/D2O bonuses are executed separately at their configured kg/s rates, so they neither divide nor consume that swept-liter budget and ignore SLOW/TURBO. Planetary bonuses scale with ground pressure and altitude falloff; solar bonuses scale by inverse-square AU distance. Shared gas headroom prevents multiple species operations from over-withdrawing when they fill the same pressure vessels. Dump Mode deliberately permits venting; ordinary mode does not request unlimited flow.

The scheduler scans on the existing configurable real-time timer, uses clamped `StarSystem.fEpoch` deltas for game-time flow, and catches exceptions per station. Docked transfer, selected-ship siphoning, scooping, and nav UI fail independently and disable only the affected optional feature until restart. Optional docked capacities are preflighted before withdrawal; native add exceptions measure condition/mirror/pending deltas, restore only the measured undelivered remainder to a real CO source when Dump is off, and abort the current operation rather than continuing to another destination. Opt-in profiling reports real elapsed milliseconds, station count, ship scans, returned CO counts, and Ship's Water integration timing. It does not run an all-ships scan every frame.

Actual delivered kg/s telemetry is keyed by pumping ship and source target for ship, planet, and solar readouts. Finite remaining amounts are shown for ships; infinite sources display `inf`. A resource row appears only after actual delivery, never merely because a source contains it or a nominal scoop rate is configured. Aggregate L/s is likewise based on delivered source sweep, not the uncapped request.

### `ShallowFuel.cs` — shallow state and reconciliation

Template/save contents estimate otherwise unloaded fuel. Previously visited ships use their saved inventory; an absent saved content stat means empty, never a reset to definition-full. Exact/saved N2 is never inflated with N2-equivalent RCS capacity or whole-mixture remass. Capacity estimation is reserved for genuinely unvisited targets, where the existing config explicitly permits approximation. Liquid cargo does not require a torch-burn model.

N2 updates `fShallowRCSRemass`; He3/D2O update torch seconds through their burn rates; all remote withdrawals record kg on the target `ShipCO`. `Ship.InitShip` invalidates the cache at every load state and subtracts each available-resource ledger exactly once from real tanks belonging to that ship. Resource identity comes from `ResourceCatalog.ShallowResources`, which contains only N2, He3, and D2O. Loaded remote targets use the same range falloff and receive mobility-kill evaluation/protection from actual reserves.

### Data and small Harmony patches

- `Patch_Ship_InitShip`: acquisition, ledger reconciliation, and `IsHiddenInv` migration. Native item-fit placement uses deterministic FNV-seeded ordering and logs rejection diagnostics. `HarmonyAfter("com.ostranauts.shipswater")` lets optional water-tank salvage spawn before reconciliation, without requiring that mod.
- `Patch_UnregisterShip`: v1.1 despawn protection through private `AIShipManager.UnregisterShip(AIShip)` and `BaseCommand.TryInstantCleanup`.
- `NavLabel`: common actual-transfer ship, planet, and solar readouts.
- Voucher redemption is entirely interaction/loot JSON through `objLootModeSwitchThem`; there is no `Vouchers.cs` or interaction postfix.
- `KioskStock`: additive injection into every `^Itm\w*SupplyKiosk\w*Inv$` pool, with deterministic sorted logging and no furnishings/trader pools.
- `Plugin.RegisterPatches`: independent per-class Harmony registration so one broken target cannot abort all patches.

## Deployment boundary

The repository is not a mod and must never be placed on a mod load path. `tools/deploy.sh` builds, validates the Workshop ID, replaces only the deployed payload, and proves exactly one `TankStations*.dll` remains at `BepInEx/plugins/TankStations.dll`. Build artifacts and API snapshots are local-only.
