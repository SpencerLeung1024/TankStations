#!/usr/bin/env bash
set -euo pipefail

REPO_ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
DEFAULT_GAME_ROOT='/mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts'

if [[ ${1:-} == '--help' || ${1:-} == '-h' ]]; then
    cat <<'EOF'
Tank Stations local Mono.Cecil compatibility checker

Usage:
  tools/check_compat.sh [plugin-dll] [game-root]
  tools/check_compat.sh --help

Arguments (both optional; positional arguments override environment):
  plugin-dll  Existing plugin DLL to inspect.
              Default: $TANK_STATIONS_DLL, if set, otherwise
              <repo>/src/bin/Release/netstandard2.1/TankStations.dll
  game-root   Current Ostranauts installation.
              Default: $OSTRANAUTS_DIR, if set, otherwise
              /mnt/c/Program Files (x86)/Steam/steamapps/common/Ostranauts

Environment:
  TANK_STATIONS_DLL  Overrides only the default plugin DLL.
  OSTRANAUTS_DIR     Overrides only the default game root.
  DOTNET             dotnet executable to use (default: dotnet).

The wrapper builds tools/compat/CompatChecker.csproj with the installed
$game-root/BepInEx/core/Mono.Cecil.dll. It has no NuGet package dependencies,
does not rebuild the plugin, and does not deploy or modify the game.

Checks include signature-aware type/field/method resolution, static Harmony
attribute targets and argument selectors, and the recognized Ship's Water
Balance.TankCapacity reflection contract. Unresolved framework references are
reported separately. Dynamic reflection/target selection has limitations; see
tools/compat/README.md.

Exit codes:
  0  No statically detected incompatibility
  1  One or more incompatibilities
  2  Usage, input, build, or tool error
EOF
    exit 0
fi

if (( $# > 2 )); then
    printf 'error: expected at most plugin-dll and game-root; use --help for usage\n' >&2
    exit 2
fi
if [[ ${1:-} == -* || ${2:-} == -* ]]; then
    printf 'error: unknown option; use --help for usage\n' >&2
    exit 2
fi

PLUGIN_DLL=${1:-${TANK_STATIONS_DLL:-$REPO_ROOT/src/bin/Release/netstandard2.1/TankStations.dll}}
GAME_ROOT=${2:-${OSTRANAUTS_DIR:-$DEFAULT_GAME_ROOT}}
DOTNET=${DOTNET:-dotnet}
PROJECT=$REPO_ROOT/tools/compat/CompatChecker.csproj
OUTPUT=$REPO_ROOT/tools/compat/bin/Release/net10.0/TankStations.CompatChecker.dll

if [[ ! -f $PLUGIN_DLL ]]; then
    printf 'error: plugin DLL not found: %s\n' "$PLUGIN_DLL" >&2
    exit 2
fi
if [[ ! -f $GAME_ROOT/Ostranauts_Data/Managed/Assembly-CSharp.dll ]]; then
    printf 'error: current game assembly not found; set OSTRANAUTS_DIR or pass game-root: %s\n' \
        "$GAME_ROOT/Ostranauts_Data/Managed/Assembly-CSharp.dll" >&2
    exit 2
fi
if [[ ! -f $GAME_ROOT/BepInEx/core/Mono.Cecil.dll ]]; then
    printf 'error: installed Mono.Cecil.dll not found: %s\n' "$GAME_ROOT/BepInEx/core/Mono.Cecil.dll" >&2
    exit 2
fi
if ! command -v "$DOTNET" >/dev/null 2>&1; then
    printf 'error: dotnet SDK not found (set DOTNET); .NET 10 SDK or newer is required\n' >&2
    exit 2
fi

export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
if ! "$DOTNET" build "$PROJECT" --configuration Release --nologo \
    -p:GameRoot="$GAME_ROOT"; then
    printf 'error: compatibility checker build failed\n' >&2
    exit 2
fi

exec "$DOTNET" "$OUTPUT" "$PLUGIN_DLL" "$GAME_ROOT"
