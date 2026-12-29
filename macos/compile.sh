#!/bin/bash
# Shared by the universal build and the native offline chat harness.
# Each compiler invocation writes its own object in the caller's temporary tree.
set -euo pipefail
out=$1
shift
mkdir -p "$out"
sdk=$(xcrun --sdk macosx --show-sdk-path)
jobs=$(sysctl -n hw.activecpu 2>/dev/null || printf '2')
case "$jobs" in ''|0|*[!0-9]*) jobs=2 ;; esac
if (( jobs > 4 )); then jobs=4; fi

flags=()
while [[ $1 != -- ]]; do flags+=("$1"); shift; done
shift
(( $# > 0 )) || exit 1

# macOS ships Bash 3.2, which has no wait -n. Retire each batch before
# returning any failure so the caller can safely discard its temporary tree.
failed=0
while (( $# > 0 )); do
    pids=()
    for ((i=0; i<jobs && $#>0; ++i)); do
        source_file=$1
        shift
        object="$out/${source_file##*/}.o"
        xcrun --sdk macosx clang++ "${flags[@]}" -std=c++17 -fobjc-arc -fblocks \
            -isystem "$sdk/usr/include/libxml2" -c "$source_file" -o "$object" &
        pids+=("$!")
    done
    for pid in "${pids[@]}"; do
        wait "$pid" || failed=1
    done
done
exit "$failed"
