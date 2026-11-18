# Tank Stations v0.2 architecture

## Requirements, not v0.1 compatibility

- **T1+:** move supported contents between the station hopper and the player ship; optionally filter the current room or exposed exterior atmosphere when Filter Mode is explicitly enabled. Reverse Mode sends ship contents to hopper tanks instead. Every hopper uses vanilla `TIsFitDolly`; non-tank items are allowed inert cargo and custom fit CTs are forbidden.
- **T2+:** add large pressure vessels and condition-based liquids, including He3, D2O, and optional Ship's Water resources.
- **T3+:** include real tanks on docked non-station ships.
- **T4:** include the selected non-station ship (real tanks when loaded, shallow inventory/ledger otherwise), selected planetary atmosphere (D2O-rich condensate plus actual atmospheric gases), or selected empty space (He3-rich solar wind).
- **Acquisition:** T1 remains a loose item. New T2–T4 spawns are 1x1 vouchers; redemption atomically consumes the voucher only after the corresponding loose station enters the drag slot. Existing loose stations remain valid.
- **Safety:** installed stations have `IsHiddenInv`; pressure fills stop at 99.9%; withdrawals are bounded; Filter Mode is independent of Dump Mode; optional resources are inert when their data is absent.

Slider-left fuel selling is deliberately **not** part of v0.2. See `REFUEL_SELLING.md`.

## Code boundaries

### `Resources.cs` — one resource registry

`ResourceDefinition` is the only place that binds a resource's display name, phase, species, content condition, vessel role, destination CT name, density, tier, remote policy, ledger condition, molar-mass conversion, and atmosphere field. `ResourceCatalog` contains every gas and liquid list used by all features. Do not add parallel O2/N2/He3/D2O arrays to a feature.

Optional mods are data-driven. `Available` checks `DataHandler.GetCond(Stat)`, so Ship's Water is not a compile-time or load-time dependency. Resource IDs are not item IDs: any physically compatible vanilla or modded tank can participate.

### `TankIO.cs` — bounded native-unit I/O

Gas is measured in mols, liquid in kg. This class owns capability detection, source/destination policy, pressure headroom, temperature, liquid capacity, withdrawal, and destination filling. Gas withdrawal uses partial pressure, which works for finite tanks, finite rooms, and enormous void-room volumes. Destination headroom is mixture-wide.

`ShipsWaterIntegration` is the narrow optional compatibility hook. Reflection asks the loaded water mod for its configured tank capacity; failure or absence falls back to `StatVolume * density`. No ShipsWater assembly reference exists.

### `TransferSources.cs` — source adapters

All sources implement available amount and bounded take operations:

- `CoTransferSource`: hopper, ship, docked, loaded-remote, and room COs.
- `ShallowTransferSource`: template/shallow state plus persistent drain ledger.
- `ScoopTransferSource`: infinite planetary or solar-wind yield, separate from ship ledgers.

`RemoteShipOnly` preserves the v0.1 remote-ship resource policy (N2, He3, D2O, and optional H2O); hopper, docked, room, and scoop operations can use the full registry.

### `TankStation.cs` — scheduler only

Each powered installed station builds sources and destinations for the current tick. Each eligible source/resource pair becomes one operation and all operations share the tier's flow budget. Shared gas headroom prevents multiple species operations from over-withdrawing when they fill the same pressure vessels. Dump Mode deliberately permits venting; ordinary mode does not request unlimited flow.

The scheduler scans on the existing configurable real-time timer, uses clamped `StarSystem.fEpoch` deltas for game-time flow, and catches exceptions per station. It does not run an all-ships scan every frame.

### `ShallowFuel.cs` — shallow state and reconciliation

Template/save contents estimate otherwise unloaded fuel. Previously visited ships use their saved inventory; an absent saved content stat means empty, never a reset to definition-full. Exact/saved N2 is never inflated with N2-equivalent RCS capacity or whole-mixture remass. Capacity estimation is reserved for genuinely unvisited targets, where the existing config explicitly permits approximation. Liquid cargo does not require a torch-burn model.

N2 updates `fShallowRCSRemass`; He3/D2O update torch seconds through their burn rates; all remote withdrawals record kg on the target `ShipCO`. `Ship.InitShip` invalidates the cache at every load state and subtracts each available-resource ledger exactly once from real tanks belonging to that ship. Optional-resource ledgers remain intact when their mod is absent. Resource identity comes from `ResourceCatalog`, including legacy O2 cleanup. Loaded remote targets use the same range falloff and receive mobility-kill evaluation/protection from actual reserves.

### Data and small Harmony patches

- `Patch_Ship_InitShip`: acquisition, ledger reconciliation, and `IsHiddenInv` migration. `HarmonyAfter("com.ostranauts.shipswater")` lets optional water-tank salvage spawn before reconciliation, without requiring that mod.
- `Patch_UnregisterShip`: v1.1 despawn protection through private `AIShipManager.UnregisterShip(AIShip)` and `BaseCommand.TryInstantCleanup`.
- `NavLabel`: ship siphon, planet scoop, and solar-wind readouts.
- `Vouchers`: postfix on `Interaction.ApplyEffects` for the drag-slot transaction.
- `KioskStock`: additive loot-pool injection, with T2 voucher stock.

## Deployment boundary

The repository is not a mod and must never be placed on a mod load path. `tools/deploy.sh` builds, validates the Workshop ID, replaces only the deployed payload, and proves exactly one `TankStations*.dll` remains at `BepInEx/plugins/TankStations.dll`. Build artifacts and API snapshots are local-only.
