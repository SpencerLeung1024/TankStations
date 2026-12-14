# Tank Stations — Player Guide (v0.2)

Tank Stations lets you move gas with a lot less hassle and adds liquid transfers, a capability missing in stock Ostranauts.

Loose cans and tanks placed in the tank station's inventory will have their contents pumped into your ship's tanks. There's even an option to vacuum the room and filter its gases. T2+ can fit He3 and D2O tanks. T3+ draws from docked derelict ships, avoiding the need to uninstall and move tanks. T4 can remotely siphon from ships across open space, scoop planetary atmospheres from orbit, and collect solar wind.

## Getting one

| Model | How to get it |
|---|---|
| Ryokka "GX1" Mk I | Always stocked at supply kiosks. Sometimes spawns on derelicts. |
| Ryokka "GX9" Mk II | Sometimes stocked at supply kiosks. Rarely spawns on derelicts. |
| Ryokka "GX9+" Mk III | Always spawns on NPC haulers. Moor to one and "borrow" it. |
| Corsair "Vampire" Mk IV | Rarely spawns on Belt Pirate gunboats at Ceres. Disable them, board the wreck, and if you're lucky you'll find one to take. |

Spawn chances are configurable.

Right-click a Mk II–IV voucher and choose **Redeem**. The voucher is consumed and mode-switches into the uninstalled 3x3 station using the game's normal slot/container/nearby-drop placement. Persistent voucher damage carries over as raw `StatDamage` (the station has its own larger damage maximum).

Does the voucher make sense lore-wise? No. But this solves an unintended consequence of all valid 3x3 positions possibly being blocked by other loot, causing players to miss out on a spawn.

## Using a station

1. Install on clear floor (Mk I: 1x1; Mk II–IV: 3x3) and run a power conduit to one of the four power inputs along the edge.
2. Open the inventory and drop in items. Stations use the stock `TIsFitContainerAll` acceptance rules, so they can hold dollies and other stations; non-tank items simply sit there doing nothing. The station reads actual gas/liquid contents and physical capacity rather than requiring one exact item ID:
   - Mk I has one slot for a gas can.
   - Mk II and up have room for up to nine cans or one large tank, including the stock big N2 tank, He3, and D2O.
   - Generic orange/mixed-gas cans and compatible modded tanks are supported. Gas species move independently. `IsVessel01` means generic; every more specific vessel marker is dedicated, so trace suit gas cannot turn an N2 can, D2O tank, or Cryo Reservoir into an unrelated destination.
   - **Non-specific Gas Container Policy** controls generic destinations: **None** never accepts gas; **Current Contents** accepts species already present; **Pollutants** accepts only CO, H2SO4, NH3, and Smoke. These options never destroy gas, and item names are not parsed. Dump Mode remains the explicit venting override.
   - With Ship's Water installed, potable-water and wastewater tanks are also supported between real loaded tanks, using that mod's configured capacities.
3. Panel: **OFF/AUTO/ON** controls operation. **AUTO** uses full power (dozens of kW) when there is pumping to do, otherwise idles at 100 W. **SLOW** is 10% ordinary flow and **TURBO** is 20x ordinary flow, neither of which change the power draw. **REVERSE** fills hopper tanks from your ship; on Mk III+ it also fills docked ships. Reverse never fills the local room or T4 remote/scoop targets.
4. **Dump Mode** (right-click) keeps draining sources when your tanks are full, venting the excess. Use with care, especially in reverse.
5. **Filter Mode** (right-click, independent of Dump Mode) draws each gas species from the station's room. In an exposed/void room it draws from the exterior atmosphere synced by the game. Leave it off when you do not intend to vacuum a room.
6. Ordinary filling stops at 99.9% of rated pressure. RCS intake cans have priority over atmospheric cans for N2.
7. **Mk III:** also exchanges tanks with non-station ships docked or moored to you in the selected direction.
8. **Mk IV target selection:**
   - **Ship:** remote-siphons N2, He3, and D2O. Full flow to 50 km, then falloff to a 500 km hard stop (configurable). Loaded ships use their real tanks; shallow ships use a persistent drain ledger reconciled when you board.
   - **Planet:** scoops supported ground-level atmospheric gases through the same altitude-limited conduit. Both He3 and D2O are independent bonuses at every planet: defaults are 0.0375 kg/s He3 and 0.5 kg/s D2O at 100 kPa ground pressure and full altitude flow. Rates scale linearly with ground pressure.
   - **Empty space:** collects both He3 and D2O from solar wind. Defaults at 1 AU are 0.15 kg/s He3 and 0.005 kg/s D2O. Yield follows inverse-square distance to Sol with no maximum AU range (at 10 AU: 129.6 kg/day He3 and 4.32 kg/day D2O).
   - These condensed-fuel bonuses are **kg/s**, not L/s. They do not displace atmospheric gases and do not scale with Tier 4 Flow L/s, SLOW, or TURBO. Draining condensed fuel from ship tanks still uses ordinary L/s flow.
   The orange nav label identifies the current siphon/scoop mode and target. A resource row appears only after actual transfer: ship rows show finite remaining kg; planet/solar rows show `inf kg` and the delivered kg/s rate. Fuel scoop can be disabled in config independently of ship siphoning.

## Gotchas

- Stations operate on ships you own, including while you are aboard another ship. A station on a ship you do not own will not run.
- Reverse and Dump Mode both enabled is an allowed configuration but will irretrievably vent your ship's tanks into space.
- Siphoning a derelict nobody has boarded uses template/save estimates: random break-in fill and combat-destroyed tanks may not be represented. Disable **Siphon Unvisited Derelicts** for stricter salvage.
- A meaningfully mobility-killed remote target is protected from normal AI fuel cleanup so you can board it. Leaving an ATC region can still recycle NPCs; scene teardown and ship destruction are not blocked.
- Flow rates, spawn chances, ranges, four scoop kg/s rates, generic-container policy, unvisited-derelict policy, victim protection, nav labels, verbose logging, and opt-in profiling are configurable through [BepInEx Configuration Manager](https://steamcommunity.com/sharedfiles/filedetails/?id=3745492729).
- Selling fuel by dragging refuel-kiosk sliders left is **not** included in v0.2. That is a separate finance/transaction feature, not part of the tank-transfer engine.

## Mod compatibility

Plain data-pack JSON plus a BepInEx plugin, loaded through [BepInEx Mod Loader](https://steamcommunity.com/sharedfiles/filedetails/?id=3741030124).

If [Ship's Water](https://steamcommunity.com/sharedfiles/filedetails/?id=3757331189) is installed you will be able to move water and waste water between its tanks. This is an optional dependency.

Resource behavior is stat/capability-based rather than item-ID-based, so compatible modded tanks should work.
