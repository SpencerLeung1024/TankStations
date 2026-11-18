#!/usr/bin/env bash
# Build and replace only Tank Stations' deployed payload. The source repo is never a mod.
set -euo pipefail

REPO_ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
DEST=${TANK_STATIONS_DEPLOY_DIR:-/mnt/c/Program\ Files\ \(x86\)/Steam/steamapps/workshop/content/1022980/3781525653}
DLL="$REPO_ROOT/src/bin/Release/netstandard2.1/TankStations.dll"

CONFIGURATION=Release "$REPO_ROOT/tools/build.sh"

if [[ ! -f "$DEST/mod_info.json" ]] || ! grep -q '3781525653' "$DEST/mod_info.json"; then
    printf 'error: refusing to deploy; destination is not Tank Stations workshop item 3781525653: %s\n' "$DEST" >&2
    exit 2
fi
if [[ ! -f "$DLL" ]]; then
    printf 'error: build did not produce %s\n' "$DLL" >&2
    exit 1
fi

# Validate before any recursive deletion. These directories contain only this mod's payload.
for required in data images BepInEx; do
    if [[ -e "$DEST/$required" && ! -d "$DEST/$required" ]]; then
        printf 'error: deployment path is not a directory: %s\n' "$DEST/$required" >&2
        exit 2
    fi
done

rm -rf -- "$DEST/data" "$DEST/images" "$DEST/BepInEx"
mkdir -p "$DEST/BepInEx/plugins"
cp -a "$REPO_ROOT/data" "$REPO_ROOT/images" "$DEST/"
cp -a "$REPO_ROOT/mod_info.json" "$REPO_ROOT/preview.png" "$DEST/"
cp -a "$DLL" "$DEST/BepInEx/plugins/TankStations.dll"

# Exactly one code DLL may exist anywhere in the deployed mod. This prevents the
# v0.1 ghost-DLL fallback from silently loading an older local build.
mapfile -t deployed_dlls < <(find "$DEST" -type f -iname 'TankStations*.dll' -print)
if [[ ${#deployed_dlls[@]} -ne 1 || ${deployed_dlls[0]} != "$DEST/BepInEx/plugins/TankStations.dll" ]]; then
    printf 'error: unexpected deployed DLL set:\n%s\n' "${deployed_dlls[*]}" >&2
    exit 1
fi

source_hash=$(sha256sum "$DLL" | cut -d' ' -f1)
dest_hash=$(sha256sum "$DEST/BepInEx/plugins/TankStations.dll" | cut -d' ' -f1)
[[ $source_hash == "$dest_hash" ]]
printf 'Deployed Tank Stations to %s\nSHA-256: %s\n' "$DEST" "$dest_hash"
