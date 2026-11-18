# Tank Stations v0.2 verification

## Offline gate (run every change)

```bash
tools/build.sh          # tools/validate.py runs first, then compiles against installed v1.1 DLLs
tools/deploy.sh         # clean payload replacement + single-DLL/hash check
```

`tools/validate.py` checks JSON syntax, current-game schemas for condowners/interactions/items/conditions, local data references, voucher wiring, and `IsHiddenInv`. `tools/decompile.sh` creates a new timestamped API snapshot after game or mod updates; inspect `manifest.tsv` and `failures.log` rather than reusing old line references.

## Runtime smoke test (full game restart after every deploy)

1. Check `BepInEx/LogOutput.log` and `Player.log`: Tank Stations 0.2.0 loads, every Harmony target resolves, mod JSON loads, and no per-station exceptions appear.
2. Spawn each station and a T2, T3, and T4 voucher. Redeem each voucher: it disappears exactly once and the correct loose station appears in the drag slot. Test with another item already dragged.
3. Install/uninstall a station. With Inventory open, the installed station cannot be picked up or rotated; its hopper and control interactions still work. Loose stations remain draggable.

## Transfer matrix

Record species mols or liquid kg before and after; pressure alone is not sufficient.

- **T1 hopper:** O2 and N2 cans into installed tanks and RCS cans; reverse direction; empty, partial, and full destinations; dump off/on; slow/turbo modes. Confirm every station variant uses `TIsFitDolly`, and an accepted non-tank item remains inert without errors.
- **Generic gases:** orange mixed-gas can and a mixed RCS can. Confirm each species moves independently and no unsupported item-ID rule rejects the can. Repeat with a modded pressure vessel.
- **T2 large tanks:** new stock big N2 tank, He3, and D2O. Check large-tank capacity and no gas/liquid type confusion.
- **Ship's Water absent/present:** optional water and wastewater only appear with the mod. Fill each special tank only to its configured capacity, then test reverse transfer. No ShipsWater DLL/type load error may occur when absent. A water drain ledger must survive a load with Ship's Water disabled so it can reconcile when the mod is re-enabled.
- **Pressure safety:** mixed destinations cannot exceed 99.9% rated pressure; repeated ticks never produce negative mols or diverge between conditions and `mapGasMols1`.
- **T3 docked:** drain a derelict and a crewed ship, including installed tanks and loose RCS cans. No source comes from the wrong side of an airlock, a station, or the station hopper. RCS cans under multiple intakes are counted once.

## Filter and scoop

- **Interior filter:** with Filter Mode off, room mols do not change from this feature. With it on, each room species decreases while compatible ship tanks fill. Disable it before the room becomes unbreathable. Dump Mode is independently tested.
- **Exterior filter:** in a void/exposed room inside planetary atmosphere, flow follows actual partial pressure despite huge void volume; in true vacuum, no gas is created.
- **T4 selected ship:** loaded and shallow targets, range cutoff/falloff for both, map label, and target-dry behavior. Include loaded mobility kills and liquid cargo on a non-torch ship. For shallow targets, verify empty saved tanks stay empty, mixed-gas RCS never becomes bonus N2, non-torch liquid cargo remains drainable, and reconciliation touches only the target ship's cans. Drain, dock/load, verify one reconciliation, then save/load and unload/reload. A mobility-killed target neither phantom-burns nor disappears before boarding; normal scene teardown still works.
- **T4 selected planet:** at a real atmosphere, map label shows altitude/composition, actual gas species and D2O-rich condensate fill compatible tanks, range/altitude cutoff works, and no ship drain ledger is written. Offsetting the crosshair away from the body must not change the body-center atmosphere or range.
- **T4 empty space:** He3 fills only with Fuel Scoop enabled and powered T4; disabling the config stops scooping without disabling selected-ship siphoning. Selecting your own ship, a station, or a docked ship must not accidentally select the solar-wind fallback.

## Regression pass

- Save/load with installed stations, vouchers, hopper contents, Dump/Filter states, and shallow drain ledgers.
- Player off-ship, aboard a derelict, docked at a station, paused, normal time, FFWD, and long catch-up.
- Ship's Water absent/present; any additional tank mods enabled; no load-order-sensitive duplicate resource definitions.
- No slider-left selling behavior was changed: ordinary kiosk purchase and the active docking/refuel tutorial still work.

See `REFUEL_SELLING.md` before expanding kiosk scope.
