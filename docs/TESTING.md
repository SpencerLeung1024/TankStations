# Tank Stations v0.2 verification

## Offline gate (run every change)

```bash
tools/test.sh           # validator + Release build + 43 rule checks + 21 water fault checks
tools/check_compat.sh   # Mono.Cecil check of the built DLL against installed assemblies
tools/deploy.sh         # clean payload replacement + single-DLL/hash check
```

`tools/validate.py` checks JSON syntax, current-game schemas, local references, exact voucher mode-switch wiring, and `IsHiddenInv`. `tools/decompile.sh` creates a new timestamped API snapshot after game or mod updates; inspect `manifest.tsv` and `failures.log` rather than reusing old line references.

The pure-rule runner compiles the actual `src/TransferRules.cs` and checks generic-container acceptance, pressure/altitude scaling, inverse-square solar falloff, and configured daily yields. The water runner loads the actual plugin and injects synthetic `ShipsWater` assemblies to test absent/late/duplicate assemblies, missing/wrong/ambiguous methods, valid invocation, exceptions, and non-finite/nonpositive capacities. These are offline unit/fault checks, not substitutes for Unity runtime tests. See `tools/compat/README.md` for the Cecil checker's static-analysis limitations.

## Runtime smoke test (full game restart after every deploy)

1. Check `BepInEx/LogOutput.log` and `Player.log`: Tank Stations 0.2.0 loads, each of the five Harmony classes registers, mod JSON loads, and no per-station exceptions appear. One optional patch failure must not prevent the others or kiosk injection from loading.
2. Confirm supply-kiosk stock appears in every current station-specific supply pool, with no furnishings or Testudo trader stock. Reinjecting after data reload must not duplicate entries.
3. Redeem T2, T3, and T4 vouchers. Each voucher is consumed exactly once and the correct loose station exists exactly once. Test vouchers on the floor, in a small/large container, in an available slot, and with another item already dragged. Also test a full container, a corner, and no valid nearby floor: the output must have a valid inventory/world home and remain pickupable, not merely pass a log check. Native placement is not transactional and these are release-blocking runtime checks.
4. Apply known damage to a voucher, redeem it, and verify raw `StatDamage` and age carry to the station while `StatDamageMax` remains the station's own value.
5. Install/uninstall a station. Installed behavior and `IsHiddenInv` must survive save/load. Loose stations remain draggable.
6. Force derelict acquisition chances to 100% and revisit the ship that previously reported a false no-floor result. Confirm native-fit placement, deterministic non-duplication after reload, near-portal fallback, and no leaked CO after a genuinely failed placement. A failed won roll should emit one compact rejection summary, not per-tile spam.

## Transfer matrix

Record species mols or liquid kg before and after; pressure alone is not sufficient.

- **T1 hopper:** O2 and N2 cans into installed tanks and RCS cans; reverse direction; empty, partial, and full destinations; dump off/on; slow/turbo modes. Confirm every station variant uses `TIsFitContainerAll`, and an accepted non-tank item remains inert without errors.
- **Dedicated roles:** put trace O2 in an N2 can, trace CO2 in a D2O tank, and trace O2 in a Cryo Reservoir. None may become a destination for the incidental gas. Their actual mixed contents may still be sources to compatible destinations.
- **Generic None:** an empty or full `IsVessel01` can is never a gas destination, but existing contents can still drain into compatible dedicated tanks. No gas is deleted.
- **Generic Current Contents (default):** an empty generic can is not a destination. A mixed generic can accepts every species with any positive recorded amount, including traces; the separate 0.01 mol source-drain floor still applies. Stock orange cans under ordinary air pumps retain their existing-mixture behavior without becoming unrelated dedicated-tank destinations.
- **Generic Pollutants:** empty generic cans accept exactly CO, H2SO4, NH3, and Smoke. They do not accept O2, N2, or CO2 under this option; liquid acceptance is unchanged. Dedicated pollutant vessels, if supplied by another mod, retain their designated behavior under every generic option.
- **No name parsing:** rename a generic can to `CO,H2SO4,NH3,Smoke` and confirm the name has no effect under any policy.
- **T2 large tanks:** stock big N2 tank, He3, and D2O. Check large-tank capacity and no gas/liquid type confusion.
- **Pressure safety:** mixed destinations cannot exceed 99.9% rated pressure; repeated ticks never produce negative mols or diverge between conditions and `mapGasMols1`. Ineligible tanks must not contribute shared headroom.
- **T3 docked forward/reverse:** drain a derelict and a crewed ship in forward mode, then fill the same docked tanks from your ship in Reverse ON. Reverse also fills the hopper but never the local room or a T4 remote/scoop target. No source/destination comes from the wrong side of an airlock or a station. RCS cans under multiple intakes are counted once. Use redundant dock connections/a converging dock graph and a nearly full docked liquid tank: duplicate entries must not inflate capacity or destroy undelivered He3/D2O/water with Dump off.
- **Ship's Water absent/present:** optional water and wastewater appear only with the mod. Fill each special tank only to its configured capacity, then test reverse transfer. No ShipsWater DLL/type load error may occur when absent. Data-only water records without the plugin use the documented `StatVolume * density` fallback, which can differ from configured capacities.

## Filter and scoop

- **Interior filter:** with Filter Mode off, room mols do not change from this feature. With it on, each supported room species decreases while compatible ship tanks fill. Disable it before the room becomes unbreathable. Dump Mode is independently tested.
- **Exterior filter:** in a void/exposed room inside planetary atmosphere, flow follows actual partial pressure despite huge void volume; in true vacuum, no gas is created.
- **T4 selected ship:** loaded and shallow targets, range cutoff/falloff for both, map label, and target-dry/full-destination behavior. Only resources with actual positive delivered kg/s receive a row; ship rows show finite remaining kg, excluding N2 cans owned by the target's own docked ships. The aggregate L/s must fall when a nearly empty source or small destination caps delivery; a 300 L request capped to 1 L delivered must not display 300 L/s. For shallow targets, verify empty saved tanks stay empty, mixed-gas RCS never becomes bonus N2, non-torch liquid cargo remains drainable, and reconciliation touches only the target ship's cans. Drain, dock/load, verify one reconciliation, then save/load and unload/reload. A mobility-killed target neither phantom-burns nor disappears before boarding; normal scene teardown still works.
- **T4 selected planet:** the label and transfer both use the ground-level atmosphere. Verify ground kPa, actual supported gases, He3 and D2O rows, and finite destination headroom. At 100 kPa and full altitude flow, expect 0.0375 kg/s He3 and 0.5 kg/s D2O before caps; 50 kPa halves them. Test 50/100/500/>500 km altitude and ensure range falloff applies once.
- **T4 solar wind:** at 1, 2, and 10 AU, expect inverse-square He3/D2O rates. Defaults at 10 AU total 129.6 kg/day He3 and 4.32 kg/day D2O. The small D2O rate must be displayed rather than suppressed or rounded to zero. Travel beyond any former remote-ship range: there is no AU cutoff. Own-ship, station, docked-ship, body, and stellar-object selections must not accidentally select the empty-space solar fallback.
- **Independent bonuses:** changing Tier 4 Flow L/s, SLOW, or TURBO changes ordinary atmospheric gas flow but not the four condensed-fuel kg/s rates. He3/D2O bonuses do not reduce gas operations' swept-liter share. Full or absent compatible tanks produce no delivered bonus telemetry. Reverse never scoops. With Dump ON, collected-but-vented mass may count as pumping activity but must not appear as delivered kg/s.
- **Multiple stations/ships:** two T4 stations on one ship each receive their configured bonus; telemetry aggregates only for that pumping ship and source. Stations on another owned ship must not contaminate the current label.

## Failure isolation and profiling

- Enable **Profile Station Ticks** and confirm one summary per scheduler run with real milliseconds, station count, ship scans, returned CO counts, and Ship's Water timing. Disable it and confirm those summaries stop; default operation does not log every frame.
- In a development/fault-injection build, break docked collection, selected-ship siphoning, scooping, and nav drawing independently. Only the affected optional feature should log once and disable until restart; core hopper/ship gas/liquid transfer must continue. For reverse docked delivery, verify capacity preflight falls back to hopper-only transfer before withdrawal, and an injected native add failure restores only the measured undelivered remainder to a CO source with Dump off, then aborts without trying further destinations or operations.
- Verify Harmony registration independently by breaking one optional target in a test build. Other patch classes and kiosk stock must still initialize.

## Regression pass

- Save/load with installed stations, vouchers, hopper contents, Dump/Filter states, damage, and shallow drain ledgers.
- Player off-ship, aboard a derelict, docked at a station, paused, normal time, FFWD, and long catch-up.
- Ship's Water absent/present; any additional tank mods enabled; no load-order-sensitive duplicate resource definitions.
- No slider-left selling behavior was changed: ordinary kiosk purchase and the active docking/refuel tutorial still work.
- Container destruction, orphaned children after uninstall, and stock running-total phantom mass are explicitly outside Tank Stations v0.2 scope (wontfix), not regressions claimed as fixed by this pass.

See `REFUEL_SELLING.md` before expanding kiosk scope.
