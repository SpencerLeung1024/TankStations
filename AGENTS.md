# Tank Stations development

Read `docs/OSTRANAUTS.md` first, then `docs/ARCHITECTURE.md` and the relevant current source/decompiled types. The retired v0.1 `DESIGN.md` exists only in git history; do not use it as an API reference.

## Boundaries

- This repo is **source only** and must never be loaded as a mod. It is inside the `Ostranauts` folder so that I can tab between stock JSON data, decompiled C# code, and new TankStations material when I have VSCode open. The game only loads `Ostranauts/Ostranauts_Data`.
- Game: `/mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts`.
- Deployed test payload: `/mnt/c/Program Files (x86)/Steam/steamapps/workshop/content/1022980/3781525653`.
- v0.2 targets Ostranauts v1.1.0.0. Compile against installed DLLs and verify Harmony targets in a current decompilation.
- Do not commit or upload `src/bin`, `src/obj`, `reference/decompiled`, or `artifacts`.

## Commands

```bash
tools/decompile.sh   # timestamped game + all installed managed mod DLL snapshots
tools/validate.py    # JSON, v1.1 schemas/references, mod invariants
tools/build.sh       # validation + Release build against installed game
tools/deploy.sh      # build + clean deployment + exactly-one-DLL/hash verification
```

Environment overrides are documented in `docs/OSTRANAUTS.md`. Close the game before deployment; after deployment, fully restart Ostranauts and inspect both `BepInEx/LogOutput.log` and `Player.log`. Follow `docs/TESTING.md`; compilation is not runtime proof.

## Design invariants

- `src/Resources.cs` is the only resource registry. Never recreate parallel resource arrays in transfer, shallow-fuel, scoop, or UI code.
- `src/TankIO.cs` owns bounded native-unit I/O: mols for gas, kg for liquid, 99.9% pressure ceiling, and mixture-wide headroom.
- Detect contents/capability through stats and `GasContainer`, not item IDs. Support mixed/modded tanks and the stock big N2 tank. Every station hopper uses vanilla `TIsFitDolly`; do not add custom fit triggers. Non-tank items are valid inert cargo.
- Ship's Water is a soft data dependency; never require its assembly or data records. Preserve its configured tank-capacity integration.
- Filter Mode is opt-in and separate from Dump Mode. Void-room flow uses partial pressure, not enormous room volume.
- T2–T4 acquisition spawns vouchers, not loose stations. Consume vouchers only after successful drag-slot placement. Installed stations have `IsHiddenInv`.
- Do not modify refuel sliders in v0.2. `docs/REFUEL_SELLING.md` explains the transaction, tutorial, and cross-mod costs.
- Keep changes minimal, run offline gates, and record runtime results honestly. Do not make git commits or Workshop uploads unless the user explicitly asks.
