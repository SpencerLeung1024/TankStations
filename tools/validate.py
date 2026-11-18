#!/usr/bin/env python3
"""Offline v0.2 checks: JSON, current-game schemas, local references, and key invariants."""
from __future__ import annotations

import json
import os
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
DATA = REPO / "data"
GAME = Path(os.environ.get(
    "OSTRANAUTS_DIR",
    r"/mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts",
))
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
        if record.get("LootCondsThem") and record["LootCondsThem"] not in loots:
            errors.append(f"{path.name} {record['strName']}: missing loot {record['LootCondsThem']}")

condowners = records[DATA / "condowners" / "condowners_tankstations.json"] or []
by_name = {record["strName"]: record for record in condowners}
for name, record in by_name.items():
    if name.startswith("ItmTankStation") and not name.endswith("Voucher") and record.get("strContainerCT") != "TIsFitDolly":
        errors.append(f"{name}: hopper must use vanilla TIsFitDolly")
for path in (DATA / "condtrigs").glob("*.json"):
    for record in records.get(path) or []:
        name = record.get("strName", "")
        if "TankStationFit" in name or "FitTankStation" in name:
            errors.append(f"custom hopper fit trigger is forbidden: {name}")
for tier in range(1, 5):
    name = f"ItmTankStationT{tier}"
    record = by_name.get(name, {})
    if "IsHiddenInv=1.0x1" not in record.get("aStartingConds", []):
        errors.append(f"{name}: constructed station is missing IsHiddenInv")
for tier in range(2, 5):
    name = f"ItmTankStationT{tier}Voucher"
    record = by_name.get(name)
    if not record:
        errors.append(f"missing {name}")
    elif f"TankStationRedeemT{tier}" not in record.get("aInteractions", []):
        errors.append(f"{name}: missing redemption interaction")

if errors:
    print("\n".join(f"ERROR: {error}" for error in errors), file=sys.stderr)
    sys.exit(1)
print(f"OK: {len(records)} JSON files; v1.1 schemas/references and Tank Stations invariants passed.")
