#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
GAME_ROOT=${OSTRANAUTS_DIR:-/mnt/c/Program\ Files\ \(x86\)/Steam/steamapps/common/Ostranauts}
CONFIGURATION=${CONFIGURATION:-Release}

if [[ ! -f "$GAME_ROOT/Ostranauts_Data/Managed/Assembly-CSharp.dll" ]]; then
    printf 'error: set OSTRANAUTS_DIR to a valid Ostranauts install\n' >&2
    exit 2
fi

if command -v python3 >/dev/null 2>&1; then
    OSTRANAUTS_DIR="$GAME_ROOT" python3 "$REPO_ROOT/tools/validate.py"
fi

dotnet build "$REPO_ROOT/src/TankStations.csproj" \
    --configuration "$CONFIGURATION" \
    --nologo \
    -p:GameRoot="$GAME_ROOT" \
    "$@"
