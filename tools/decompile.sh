#!/usr/bin/env bash
# Decompile the installed game and every managed DLL shipped by installed mods.
# Output is timestamped so an update can never be mistaken for an older API snapshot.
set -uo pipefail

REPO_ROOT=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
GAME_ROOT=${OSTRANAUTS_DIR:-/mnt/c/Program\ Files\ \(x86\)/Steam/steamapps/common/Ostranauts}
WORKSHOP_ROOT=${OSTRANAUTS_WORKSHOP_DIR:-/mnt/c/Program\ Files\ \(x86\)/Steam/steamapps/workshop/content/1022980}
RUN_ID=$(date -u +%Y%m%dT%H%M%SZ)
OUT_ROOT=${1:-${DECOMPILE_DIR:-$REPO_ROOT/reference/decompiled/$RUN_ID}}
MANAGED="$GAME_ROOT/Ostranauts_Data/Managed"

usage() {
    cat <<'EOF'
Usage: tools/decompile.sh [output-directory]

Environment overrides:
  OSTRANAUTS_DIR             Game install directory
  OSTRANAUTS_WORKSHOP_DIR    steamapps/workshop/content/1022980
  DECOMPILE_DIR              Default output directory (ignored if an argument is given)

Requires ilspycmd on PATH (Linux or Windows). WSL falls back to `cmd.exe /c ilspycmd`.
EOF
}

if [[ ${1:-} == -h || ${1:-} == --help ]]; then
    usage
    exit 0
fi
if [[ ! -f "$MANAGED/Assembly-CSharp.dll" ]]; then
    printf 'error: game assembly not found: %s\n' "$MANAGED/Assembly-CSharp.dll" >&2
    exit 2
fi
if ! command -v ilspycmd >/dev/null 2>&1 && ! { command -v cmd.exe >/dev/null 2>&1 && cmd.exe /c where ilspycmd >/dev/null 2>&1; }; then
    printf 'error: ilspycmd was not found on either Linux or Windows PATH\n' >&2
    exit 2
fi

mkdir -p "$OUT_ROOT"
OUT_ROOT=$(cd "$OUT_ROOT" && pwd)
MANIFEST="$OUT_ROOT/manifest.tsv"
FAILURES="$OUT_ROOT/failures.log"
printf 'kind\tsource\toutput\tsha256\n' >"$MANIFEST"
: >"$FAILURES"

# Convert paths passed to a Windows ilspycmd, while leaving options untouched.
ilspy() {
    if command -v ilspycmd >/dev/null 2>&1; then
        command ilspycmd "$@"
        return
    fi
    local converted=() arg
    for arg in "$@"; do
        if [[ $arg == /* && -e $arg ]]; then
            converted+=("$(wslpath -w "$arg")")
        else
            converted+=("$arg")
        fi
    done
    cmd.exe /c ilspycmd "${converted[@]}"
}

decompile_one() {
    local kind=$1 source=$2 destination=$3 log
    mkdir -p "$destination"
    log="$destination/decompile.log"
    printf '[decompile] %s\n' "$source"
    if ilspy --project --ignore-decompilation-errors \
        --referencepath "$MANAGED" \
        --referencepath "$GAME_ROOT/BepInEx/core" \
        --referencepath "$(dirname "$source")" \
        --outputdir "$destination" "$source" </dev/null >"$log" 2>&1; then
        printf '%s\t%s\t%s\t%s\n' "$kind" "$source" "$destination" "$(sha256sum "$source" | cut -d' ' -f1)" >>"$MANIFEST"
    else
        printf '%s\nSee %s\n' "$source" "$log" >>"$FAILURES"
        printf '[decompile] FAILED (continuing): %s\n' "$source" >&2
        return 1
    fi
}

failed=0
for assembly in "$MANAGED"/Assembly-CSharp*.dll; do
    [[ -f $assembly ]] || continue
    name=$(basename "$assembly" .dll)
    decompile_one game "$assembly" "$OUT_ROOT/game/$name" || failed=$((failed + 1))
done

# Workshop code mods live under BepInEx/plugins or patchers. Also inspect local
# data-folder mods. Data-only mods have no DLL and therefore need no decompilation.
while IFS= read -r -d '' assembly; do
    rel=${assembly#"$WORKSHOP_ROOT"/}
    id=${rel%%/*}
    tail=${rel#*/}
    safe=${tail//\//_}
    safe=${safe%.dll}
    decompile_one workshop "$assembly" "$OUT_ROOT/workshop/$id/$safe" || failed=$((failed + 1))
done < <(find "$WORKSHOP_ROOT" -type f -iname '*.dll' \
    \( -ipath '*/BepInEx/plugins/*' -o -ipath '*/BepInEx/patchers/*' \) -print0 2>/dev/null | sort -z)

LOCAL_MODS="$GAME_ROOT/Ostranauts_Data/Mods"
if [[ -d $LOCAL_MODS ]]; then
    while IFS= read -r -d '' assembly; do
        rel=${assembly#"$LOCAL_MODS"/}
        safe=${rel//\//_}
        safe=${safe%.dll}
        decompile_one local-mod "$assembly" "$OUT_ROOT/local-mods/$safe" || failed=$((failed + 1))
    done < <(find "$LOCAL_MODS" -type f -iname '*.dll' -print0 | sort -z)
fi

# Also cover manually installed BepInEx code mods. Skip Workshop mirrors because
# their authoritative workshop copies were already decompiled above.
for area in plugins patchers; do
    root="$GAME_ROOT/BepInEx/$area"
    [[ -d $root ]] || continue
    while IFS= read -r -d '' assembly; do
        rel=${assembly#"$root"/}
        safe=${rel//\//_}
        safe=${safe%.dll}
        decompile_one local-bepinex "$assembly" "$OUT_ROOT/local-bepinex/$area/$safe" || failed=$((failed + 1))
    done < <(find "$root" -type f -iname '*.dll' -not -ipath '*/plugins/Workshop/*' -print0 | sort -z)
done

printf '%s\n' "$OUT_ROOT" >"$REPO_ROOT/reference/decompiled/LATEST"
printf '\nDecompilation snapshot: %s\n' "$OUT_ROOT"
printf 'Assemblies recorded: %s\n' "$(( $(wc -l <"$MANIFEST") - 1 ))"
if (( failed > 0 )); then
    printf 'Failures: %s (see %s)\n' "$failed" "$FAILURES" >&2
    exit 1
fi
printf 'All managed assemblies decompiled successfully.\n'
