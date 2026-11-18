# Selling fuel through the v1.1 refuel sliders

## Recommendation

**Defer slider-left selling from Tank Stations v0.2.** Removing the lower clamp is trivial, but a correct transaction is not. The vanilla submit path has only two explicit negative-transfer branches, pays/credits before it verifies the transferred quantity, emits generic ledger/tutorial events, and interacts badly with Ship's Water. A production-safe version is a small transaction feature with cross-mod compatibility work, not a one-line Harmony patch.

Keep the T2–T4 station-acquisition voucher flow mod-owned and separate from `GUIStationRefuel.OnSubmit`; those vouchers do not implement fuel selling. Revisit exact slider-left selling only as its own scoped task.

## Sources checked

Current v1.1 snapshot:

- `reference/decompiled/20261118T023526Z/game/Assembly-CSharp/GUIStationRow.cs`
- `.../GUIStationRefuel.cs`
- `.../Ledger.cs` and `LedgerLI.cs`
- `.../GasContainer.cs`
- `.../Ostranauts.Core.Tutorials/RefuelAtKiosk.cs` and `PayDockingFee.cs`
- `.../Ship.cs` for RCS tank discovery and gas-mass semantics

Current Ship's Water snapshot:

- `reference/decompiled/20261118T023526Z/workshop/3757331189/BepInEx_plugins_ShipsWater_ShipsWater/ShipsWater/KioskPatch.cs`
- `.../Balance.cs`

The installed base CTs/strings are in `Ostranauts_Data/StreamingAssets/data/condtrigs/condtrigs.json` and `strings/strings.json`.

## 1. What the slider actually does

`GUIStationRow.OnSliderChanged` (`GUIStationRow.cs:165`) begins with:

```csharp
if (slider.value < fOnBoard / fMax)
    slider.value = fOnBoard / fMax;
```

The slider's normalized range is 0–1, but that clamp prevents going below the fraction already aboard. For a normal resource row (`nType == 0`):

```text
fPurchased = fMax * slider.value - fOnBoard
fTotal     = fPurchased * fPrice
```

Thus the current UI guarantees `fPurchased >= 0`. Removing the clamp makes the mathematical range:

```text
-fOnBoard  <= fPurchased <= fMax - fOnBoard
```

so negative totals represent a sale/refund at exactly the same unit price as a purchase. There is no separate sell price, spread, station stock update, or sell-transaction type.

A global patch to `GUIStationRow.OnSliderChanged` affects every refuel slider, including ABL repair, battery power, and the row Ship's Water repurposes for potable water. `GUIStationRow` has no resource ID or parent `GUIStationRefuel` reference, so selectively enabling left movement requires mapping row instances or adding another guard; matching localized labels would be fragile.

Also guard `fMax > 0` and finite ratios. Vanilla blackwater initializes with zero onboard and zero max, producing the NaN initialization path in `GUIStationRow.Init`; a naive clamp edit should not turn that into an arbitrary sell range.

## 2. Negative-transfer support in `GUIStationRefuel.OnSubmit`

`GUIStationRefuel.OnSubmit` is at `GUIStationRefuel.cs:499`. Support is uneven:

| Row | Tank list used by vanilla | Negative transfer branch? | Result if the clamp alone is removed |
|---|---|---:|---|
| He3 | `TIsCanisterLHe02Installed` | **No** | Uses the positive-fill formula with a negative amount. |
| D2O | `TIsCanisterLH02Installed` | **No** | Same problem. |
| RCS N2 | `ship.GetRCSCans()` | **No** | Same problem, through `GasContainer.AddGasMols`. |
| Life-support O2 | `TIsRTAO2Installed` | **Yes**, `flag = num < 0` at lines 601–634 | Has a per-tank withdrawal loop. |
| Life-support N2 | `aAirpumpN2Cans`, built from air-pump `GasInput...` points and `TIsValidRCSTankInstalled` | **Yes**, lines 635–666 | Has a per-tank withdrawal loop. |
| ABL wall service | `TIsFusionReactorCore01Installed` | **No** | Negative amount enters the repair/wall-stat formula. |
| Battery power | `TIsShipBatteryInstalled` | **No** | Negative amount enters the charge formula. |
| Vanilla blackwater | No transfer code in `OnSubmit` | **No** | Normally max is zero; there is still a ledger row. |
| Ship's Water potable water | Ship's Water reuses `rowLifeBlack` | **No** | Creates a particularly direct credit-without-drain exploit; see below. |

### The three missing fuel branches are not harmless fallbacks

He3 and D2O use this pattern:

```csharp
total = Mathf.Min(capacity - current, num); // num is negative when selling
item.AddCondAmount(contentStat, total);
num -= total;
if (num <= 0f) break;
```

With `num < 0`, `total` is negative on the first tank. The subsequent subtraction drives `num` to zero if the full requested amount was assigned, so the loop stops after that tank. `AddCondAmount` clamps the actual condition at zero, but `num` tracks the requested amount, not the amount really removed. The player can therefore be credited for more He3/D2O than was withdrawn.

RCS N2 has the same positive-fill structure, but calls `AddGasMols`. An unbounded over-withdrawal is worse than a simple visual clamp: `GasContainer.Run` clamps the CO condition while applying the original delta to `mapGasMols1`. Its internal mols/mass/pressure mirror can consequently become invalid. A safe sell path must bound each withdrawal before calling the component.

### The two existing gas branches still need hardening

O2 and life-support N2 calculate current species kg as:

```text
rated pure-species kg * (StatGasPressure / StatGasPressureMax)
```

That assumes a pure, correctly filled vessel. In a mixed or repurposed can, total pressure is not the species partial pressure. The negative branch can therefore request more O2/N2 than `StatGasMolO2`/`StatGasMolN2` actually contains, recreating the component-mirror overdraw problem.

RCS adds another semantic problem: `Ship.GetRCSRemain()` is total `GasContainer.Mass`, not N2 mass, and `GetRCSCans()` can contain generic mixed-gas containers. A correct implementation should read exact `StatGasMol<X>` and use `GasContainer.GetGasMass`, deduplicate cans, and filter `can.ship` because RCS scans allow docked ships.

**Maintenance consequence:** all five fuel rows need attention. Three need new withdrawal implementations; the two existing gas branches need species-exact accounting to be safe in generic containers. ABL and power also need explicit rejection or their own correct implementations because the slider patch otherwise enables them too.

## 3. Ledger, payment, and refund problems

The financial code runs **before** resource mutation (`GUIStationRefuel.cs:505–535`).

### Negative line items do credit the player, but as malformed bills

For each row, vanilla constructs a `LedgerLI` with the port as payee, the player as payor, and `row.fTotal` as the amount. `Ledger.AddLI` rejects only amounts whose absolute value is below `0.005`; it accepts negative amounts.

The payment loop then does:

```csharp
if (unpaidLI.fAmount <= objThem.GetCondAmount("StatUSD"))
{
    objThem.AddCondAmount("StatUSD", -unpaidLI.fAmount);
    Ledger.PayLI(unpaidLI);
}
```

A negative line therefore passes the affordability test regardless of cash and adds money to the player. `PayLI` marks that negative bill paid. This is not a deliberate station-to-player sale API:

- the paid record remains a negative player-payor/port-payee line item and is serialized that way;
- there is no explicit station inventory or station cash debit;
- purchase and sale use the same price and static displayed inventory;
- no code checks that the quantity sold equals the quantity paid for;
- net sale proceeds can offset unrelated fees in the affordability calculation while actual line settlement remains iteration-order dependent.

For example, with no cash, an earlier positive docking fee can fail its individual affordability check, then a later negative fuel line can credit the player and be marked paid. The single Submit does not necessarily settle every charge that its net total suggested was covered.

### No actual-quantity reconciliation or atomic refund

Payment and `PayLI` events have already happened when He3/D2O/RCS transfer code starts. If a tank is empty, a requested withdrawal exceeds actual contents, a list is stale, or an exception occurs mid-submit, there is no rollback or adjustment of the credit to actual kilograms moved. Calling the negative amount a “refund” does not create refund machinery; it merely reverses the sign on the same bill path.

A safe implementation must calculate and apply bounded actual transfers and make money movement/ledger recording agree with those actual amounts. It must also define how mixed purchases, sales, preexisting fees, insufficient funds, and partial failures are settled. Simply adding a postfix that credits `fTotal` again would double-pay; simply zeroing rows after vanilla has added their ledger entries is too late.

### Plot/tutorial and finance side effects

These are observable behavior changes, not just cosmetic accounting concerns:

- `GUIStationRefuel.OnSubmit` ends with `OnGUIRefuelSuccess.Invoke()` without checking that fuel was bought. `Ostranauts.Core.Tutorials.RefuelAtKiosk` listens and marks itself finished, so a sale-only Submit can satisfy “Refuel at a Fuel Kiosk.”
- Every negative line paid through `Ledger.PayLI` fires `Ledger.onLedgerPaid`. `PayDockingFee` listens without checking the line or payment source and marks its tutorial beat finished, despite its instruction to pay through the finances window.
- Negative paid LIs persist in `Ledger.GetJSONSave` and participate in monthly cash-flow sign calculations. They need save/load and finance-UI testing; they should not be left unpaid as a way to represent “station owes player.” `Ledger.HasUnpaidDockingFees` intentionally considers only positive unpaid amounts.

No evidence is needed to claim a broader plot break: the two tutorial completions above are already sufficient regression risk. Test the entire active tutorial chain before releasing any patch.

## 4. Ship's Water makes the naive patch an exploit

Current Ship's Water `KioskPatch` does the following:

1. A postfix on `GUIStationRefuel.SetupFields` replaces `rowLifeBlack` with **Potable Water (kg)**, computes water/capacity from `TIsWaterVesselInstalled`, and reinitializes the slider.
2. Vanilla `UpdateFields` and `GetTotal` still include `rowLifeBlack.fTotal`, and vanilla `OnSubmit` adds that total under the localized **blackwater** service description.
3. Ship's Water's `OnSubmit` prefix captures water only when `rowLifeBlack.fPurchased > 0`. Its postfix deposits water only after detecting that the payer's USD decreased.

With slider-left enabled and no extra patch:

- water gets a negative `fPurchased` and negative `rowLifeBlack.fTotal`;
- vanilla creates a negative blackwater ledger line and credits the player;
- Ship's Water deliberately ignores the nonpositive purchase and does not remove any water.

That is direct money creation without losing water. It occurs even if Tank Stations' own optional H2O support is disabled, because the shared slider patch affects Ship's Water independently.

Any safe implementation must either disable negative water movement or implement water withdrawal and compatibility explicitly. Detect the optional data (`StatLiqH2O`, `TIsWaterVesselInstalled`) at runtime, coordinate prefix/postfix ordering and `SetupFields` refreshes, and never double-credit/double-transfer. Use the water mod's capacity behavior as the compatibility contract: `Balance.TankCapacity` has configurable special-tank values and only otherwise falls back to `StatVolume * 1000`.

## 5. What a safe exact-slider implementation would require

At minimum, this is **two coordinated Harmony areas plus shared transfer/accounting code and a compatibility test matrix**:

1. **Selective UI change.** Enable the 0–onboard range only on explicitly supported row instances. Keep ABL, power, blackwater, and unsupported water rows clamped. Preserve initialization behavior, subtotal refreshes, audio, and `fMax == 0`/NaN handling.
2. **One transaction owner.** Coordinate or replace the relevant part of `OnSubmit`; do not let vanilla and Tank Stations independently post negative LIs and transfer the same rows. Preserve ordinary positive purchases and Ship's Water's positive path.
3. **Five correct fuel debit paths.** He3 and D2O bounded kg per tank; RCS N2 and life O2/N2 bounded species mols per deduplicated tank. Rewrite the two existing pressure-ratio withdrawal calculations for mixed-gas safety. Add water only as a separately tested optional sixth path.
4. **Actual-quantity accounting.** Snapshot the requested rows, calculate available/actual quantities, and credit only completed sales. Decide sell price/spread and station-stock policy rather than silently treating static buy inventory as infinite two-way liquidity.
5. **Deliberate money and ledger semantics.** Handle gross charges, sale proceeds, old fees, and zero-cash cases deterministically. Credit USD exactly once and record a positive, correctly oriented paid station-to-player transaction (or a carefully wrapped Ledger equivalent), not a negative player bill. If using `Ledger.RecordTransaction`, note that it records/logs but does not itself move `StatUSD`.
6. **Failure behavior.** Prevalidate what can be validated and either make transfer/payment atomic or reconcile partial results. An exception must not leave full credit with no resource debit or duplicate credit after `SetupFields`/retry.
7. **Compatibility and plot guards.** Test with Ship's Water absent/present and with different Harmony patch order. Decide whether sale-only submissions should fire refuel-success or generic ledger-paid tutorial events; do not let them happen accidentally.

A smaller “only O2 and life N2” scope avoids writing three fuel branches, but still requires selective UI control, mixed-gas corrections, transaction/ledger handling, tutorial decisions, and Ship's Water protection. It is not a safe quick patch either.

A separate mod-owned sell interaction would avoid most of the shared-slider and `OnSubmit` ordering hazards and is the lower-maintenance alternative if it satisfies the gameplay requirement. The existing station-acquisition vouchers do not remove the need for this analysis if fuel liquidation is desired.

## 6. Required regression tests before reconsidering release

- Every supported resource across multiple partially filled tanks; empty first tank; last tank with less than the requested amount; exact zero after sale.
- Generic and mixed-gas cans, including N2/O2 mixtures and a can under multiple RCS intakes; assert species mols and `GasContainer.Mass` remain nonnegative and consistent.
- Simultaneous buys and sells, outstanding docking/service fees, zero cash, insufficient cash, repeated Submit, and a forced exception; compare actual kg/mols, USD, and paid LIs.
- Buy-back/sell-again loops and station switching to expose arbitrage, duplicated payment, or stale tank lists.
- Save/load finance history and monthly cash-flow display; undocking clearance with positive and negative entries.
- Active `PayDockingFee` → `RefuelAtKiosk` tutorial chain; sale-only and purchase-only submissions.
- Ship's Water absent and present: ordinary water purchase, attempted water sale, other-resource sale, repeated `SetupFields`, and both Harmony orders.
- Docked vessel dropdown changes and stale/destroyed tanks during Submit.

Until those behaviors are implemented and tested, retaining the vanilla lower clamp is the safer choice.
