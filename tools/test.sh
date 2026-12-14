#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
GAME_ROOT=${OSTRANAUTS_DIR:-/mnt/c/Program\ Files\ \(x86\)/Steam/steamapps/common/Ostranauts}
DOTNET=${DOTNET:-dotnet}
DLL="$REPO_ROOT/src/bin/Release/netstandard2.1/TankStations.dll"

CONFIGURATION=Release "$REPO_ROOT/tools/build.sh"
"$DOTNET" run --project "$REPO_ROOT/tools/tests/TransferRulesTests.csproj" --configuration Release
"$DOTNET" run --project "$REPO_ROOT/tools/water_tests/ShipsWaterIntegrationTests.csproj" --configuration Release -- "$DLL" "$GAME_ROOT"
