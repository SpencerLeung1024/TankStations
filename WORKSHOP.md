# Tank Stations — Player Guide (v0.2)

Salvaged gas and liquid tanks are finally worth hauling home. A Tank Station accepts tanks into its hopper and pumps their contents into your ship's tanks. Higher tiers draw across docking clamps and open space, filter atmosphere, and redeem compact equipment vouchers instead of spawning another 3x3 object in a crowded airlock.

## Getting one

| Model | How to get it |
|---|---|
| Ryokka "GX1" Mk I | Supplies kiosks (always stocked, 1–2 units). Also found on derelicts. |
| Ryokka "GX9" Mk II | A 1x1 redemption voucher in supplies-kiosk restocks and, rarely, on derelicts. |
| Ryokka "GX9+" Mk III | A 1x1 redemption voucher carried by NPC cargo haulers. Borrow it. |
| Corsair "Vampire" Mk IV | A 1x1 redemption voucher on a small fraction of Belt Pirate gunboats at Ceres. Take it. |

Right-click a Mk II–IV voucher and choose **Redeem**. The voucher is consumed and the uninstalled 3x3 station appears directly in your drag slot. If redemption cannot place the station, the voucher is preserved. Existing loose stations from older saves still work.

## Using a station

1. Install on clear floor (Mk I: 1x1; Mk II–IV: 3x3) and run a power conduit to any edge tile. Installed stations cannot accidentally be picked up through the inventory UI.
2. Open the hopper and drop in items. Every station uses the same `TIsFitDolly` acceptance rule as a dolly; its own grid dimensions still apply. Non-tank items are allowed and simply sit there doing nothing. The station reads actual gas/liquid contents and physical capacity rather than requiring one exact item ID:
   - Mk I has one slot for a gas pressure vessel.
   - Mk II and up have room for up to nine cans or one large tank, including the stock big N2 tank, He3, and D2O.
   - Generic orange/mixed-gas cans and compatible modded tanks are supported. Gas species move independently.
   - With Ship's Water installed, potable-water and wastewater tanks are also supported, using that mod's configured capacities.
3. Panel: **OFF/AUTO/ON** controls operation. **SLOW** is 10% flow. **TURBO** is 20x flow. **REVERSE** fills hopper tanks from your ship.
4. **Dump Mode** (right-click) keeps draining sources when your tanks are full, venting the excess. Use with care, especially in reverse.
5. **Filter Mode** (right-click, independent of Dump Mode) draws each gas species from the station's room. In an exposed/void room it draws from the exterior atmosphere synced by the game. Leave it off when you do not intend to vacuum a room.
6. Ordinary filling stops at 99.9% of rated pressure. RCS-intake cans retain priority for N2.
7. **Mk III:** also drains tanks aboard non-station ships docked or moored to you.
8. **Mk IV target selection:**
   - **Ship:** remote-siphons N2, He3, D2O, and optional H2O. Full flow to 50 km, then falloff to a 500 km hard stop (configurable). Loaded ships use their real tanks; shallow ships use a persistent drain ledger reconciled when you board.
   - **Planet:** scoops actual atmospheric gases plus D2O-rich condensate, based on your altitude and the body's atmosphere.
   - **Empty space:** collects He3-rich solar wind.
   The orange nav label identifies the current siphon/scoop mode and target. Fuel scoop can be disabled in config independently of ship siphoning.

## Gotchas

- Stations operate on ships you own, including while you are aboard another ship. A station on a ship you do not own will not run.
- A drained can retains a tiny whiff of contents. Dump Mode can deliberately strip sources further and vent whatever has no destination.
- Siphoning a derelict nobody has boarded uses template/save estimates: random break-in fill and combat-destroyed tanks may not be represented. Disable **Siphon Unvisited Derelicts** for stricter salvage.
- A meaningfully mobility-killed remote target is protected from normal AI fuel cleanup so you can board it. Leaving an ATC region can still recycle NPCs; scene teardown and ship destruction are not blocked.
- Reverse + Dump can vent your own ship. Filter + Dump can vacuum a room even after its tanks are full. These are explicit combinations, not safety interlocks.
- Flow rates, spawn chances, ranges, scoop yields/multipliers, unvisited-derelict policy, victim protection, nav labels, and verbose logging are configurable through BepInEx Configuration Manager.
- Selling fuel by dragging refuel-kiosk sliders left is **not** included in v0.2. That is a separate finance/transaction feature, not part of the tank-transfer engine.

## Mod compatibility

Plain data-pack JSON plus a BepInEx plugin, loaded through the community Workshop BepInEx bridge. No FFU dependency and no hard Ship's Water dependency. Resource behavior is stat/capability-based rather than item-ID-based, so compatible modded tanks do not need duplicate Tank Stations definitions.

Nav-map label pattern courtesy of OrbitMarkers (EddieSM); kiosk-injection and derelict-spawn patterns courtesy of Testudo Safe Pump / Ship's Water (Valtora), used with permission.
