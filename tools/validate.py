#!/usr/bin/env python3
"""Offline v0.2 checks: JSON, current-game schemas, local references, and key invariants."""
from __future__ import annotations

import json
import os
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
DATA = REPO / "data"
DEFAULT_GAME = (r"C:\Program Files (x86)\Steam\steamapps\common\Ostranauts" if os.name == "nt"
                else r"/mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts")
GAME = Path(os.environ.get("OSTRANAUTS_DIR", DEFAULT_GAME))
BASE = GAME / "Ostranauts_Data" / "StreamingAssets" / "data"
errors: list[str] = []


def load(path: Path):
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"))
    except Exception as exc:  # report every bad file in one run
        errors.append(f"{path.relative_to(REPO)}: {exc}")
        return None


records = {}
for path in sorted(DATA.glob("*/*.json")) + [REPO / "mod_info.json"]:
    records[path] = load(path)

for kind in ("condowners", "interactions", "items", "conditions"):
    path = DATA / kind / f"{kind}_tankstations.json"
    schema_path = BASE / "schemas" / f"{kind}-schema.json"
    if records.get(path) is None or not schema_path.is_file():
        if not schema_path.is_file():
            errors.append(f"missing current-game schema: {schema_path}")
        continue
    try:
        from jsonschema import Draft7Validator
        schema = json.loads(schema_path.read_text(encoding="utf-8-sig"))
        for error in sorted(Draft7Validator(schema).iter_errors(records[path]), key=lambda e: list(e.path)):
            errors.append(f"{path.relative_to(REPO)} {list(error.path)}: {error.message}")
    except ImportError:
        print("warning: python jsonschema is unavailable; skipped schema validation", file=sys.stderr)
        break


def names(kind: str) -> set[str]:
    result = set()
    for root in (BASE / kind, DATA / kind):
        if not root.is_dir():
            continue
        for path in root.glob("*.json"):
            try:
                data = json.loads(path.read_text(encoding="utf-8-sig"))
            except Exception:
                continue
            if isinstance(data, list):
                result.update(x["strName"] for x in data if isinstance(x, dict) and x.get("strName"))
    return result


condtriggers = names("condtrigs")
interactions = names("interactions")
items = names("items")
loots = names("loot")

for path in (DATA / "condtrigs").glob("*.json"):
    for record in records.get(path) or []:
        for ref in record.get("aTriggers") or []:
            if ref not in condtriggers:
                errors.append(f"{path.name} {record['strName']}: missing CondTrigger {ref}")

for path in (DATA / "condowners").glob("*.json"):
    for record in records.get(path) or []:
        for ref in record.get("aInteractions") or []:
            if ref not in interactions:
                errors.append(f"{path.name} {record['strName']}: missing interaction {ref}")
        if record.get("strItemDef") and record["strItemDef"] not in items:
            errors.append(f"{path.name} {record['strName']}: missing item def {record['strItemDef']}")
        if record.get("strContainerCT") and record["strContainerCT"] not in condtriggers:
            errors.append(f"{path.name} {record['strName']}: missing container CT {record['strContainerCT']}")

for path in (DATA / "interactions").glob("*.json"):
    for record in records.get(path) or []:
        for key in ("CTTestUs", "CTTestThem"):
            if record.get(key) and record[key] not in condtriggers:
                errors.append(f"{path.name} {record['strName']}: missing {key} {record[key]}")
        for key in ("LootCondsThem", "objLootModeSwitch", "objLootModeSwitchThem"):
            if record.get(key) and record[key] not in loots:
                errors.append(f"{path.name} {record['strName']}: missing loot {record[key]}")

condowners = records[DATA / "condowners" / "condowners_tankstations.json"] or []
by_name = {record["strName"]: record for record in condowners}
for tier in range(1, 5):
    name = f"ItmTankStationT{tier}"
    record = by_name.get(name, {})
    if "IsHiddenInv=1.0x1" not in record.get("aStartingConds", []):
        errors.append(f"{name}: constructed station is missing IsHiddenInv")
interaction_records = records[DATA / "interactions" / "interactions_tankstations.json"] or []
interactions_by_name = {record["strName"]: record for record in interaction_records}
loot_records = records[DATA / "loot" / "loot_tankstations.json"] or []
loot_by_name = {record["strName"]: record for record in loot_records}
for tier in range(2, 5):
    name = f"ItmTankStationT{tier}Voucher"
    record = by_name.get(name)
    if not record:
        errors.append(f"missing {name}")
    elif f"TankStationRedeemT{tier}" not in record.get("aInteractions", []):
        errors.append(f"{name}: missing redemption interaction")
    redemption = interactions_by_name.get(f"TankStationRedeemT{tier}", {})
    target = f"ItmTankStationT{tier}Loose"
    if redemption.get("objLootModeSwitchThem") != target:
        errors.append(f"{redemption.get('strName', f'TankStationRedeemT{tier}')}: objLootModeSwitchThem must be {target}")
    target_loot = loot_by_name.get(target, {})
    if target_loot.get("strType") != "item" or target_loot.get("aCOs") != [f"{target}=1.0x1"]:
        errors.append(f"{target}: redemption loot must produce exactly one matching loose station")

if errors:
    print("\n".join(f"ERROR: {error}" for error in errors), file=sys.stderr)
    sys.exit(1)
print(f"OK: {len(records)} JSON files; v1.1 schemas/references and Tank Stations invariants passed.")
