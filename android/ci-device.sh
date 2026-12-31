#!/usr/bin/env bash
# Never select a developer's default device or reuse a persistent AVD.
set -euo pipefail
[[ $GITHUB_ACTIONS == true && $RUNNER_ENVIRONMENT == github-hosted && $RUNNER_OS == Linux ]]
[[ $APK_VERSION =~ ^[0-9]+\.[0-9]+\.[0-9]+-preview$ && $EXPECTED_SHA256 =~ ^[a-f0-9]{64}$ ]]
apk="../outputs/EEVEE-Android-$APK_VERSION.apk"
check_apk() { printf '%s  %s\n' "$EXPECTED_SHA256" "$apk" | sha256sum --check --strict; }
check_apk
# Some hosted KVM machines lose the emulator process with SIGSEGV while
# exercising graphics. Only a confirmed emulator crash (exit 86 below)
# permits a new device. Never retry a failed test or reuse its report.
if [[ $# == 0 ]]; then
    # The GUI version probe loads audio libraries absent on a headless VM.
    grep '^Pkg.Revision' "$ANDROID_HOME/emulator/source.properties" || true
    for renderer in lavapipe swangle swiftshader; do
        echo "Starting a fresh API 35 device with $renderer"
        if bash "$0" "$renderer"; then exit 0; else status=$?; fi
        [[ $status == 86 ]] || exit "$status"
    done
    exit 86
fi
[[ $# == 1 && $1 =~ ^(lavapipe|swangle|swiftshader)$ ]]
renderer=$1
ulimit -c 0
test -c /dev/kvm
sudo chgrp "$(id -gn)" /dev/kvm
sudo chmod g+rw /dev/kvm

export ANDROID_AVD_HOME
ANDROID_AVD_HOME=$(mktemp -d "$RUNNER_TEMP/eevee-avd.XXXXXXXX")
serial=emulator-5580
adb start-server
if adb -s "$serial" get-state >/dev/null 2>&1; then
    echo "Emulator port is already in use." >&2
    exit 1
fi
avdmanager create avd --name eevee_ci --package "$DEVICE_IMAGE" --device pixel_6 <<< no
log="$ANDROID_AVD_HOME/emulator.log"
# Run the same WebGL and native scenes with a software renderer on KVM.
df -h "$ANDROID_AVD_HOME"
free -h
"$ANDROID_HOME/emulator/emulator" -avd eevee_ci -port 5580 -accel on -cores 2 -memory 3072 \
    -no-window -no-audio -no-boot-anim -no-snapshot -camera-back none -camera-front none \
    -gpu "$renderer" -no-metrics > "$log" 2>&1 &
pid=$!
cleanup() {
    local status=$?
    local emulator_status=0
    trap - EXIT
    if (( status != 0 )); then
        echo "Device checks exited with status $status"
        df -h "$ANDROID_AVD_HOME" || true
        free -h || true
        if kill -0 "$pid" 2>/dev/null; then
            timeout 8 adb -s "$serial" get-state || true
            timeout 8 adb -s "$serial" logcat -d -t 80 'AndroidRuntime:E' 'libc:F' '*:S' || true
        else
            wait "$pid" || emulator_status=$?
            echo "Emulator process exited with status $emulator_status"
        fi
        grep -Ei 'fatal|error|warning|crash|renderer|adapter|boot completed' "$log" | tail -40 || true
    fi
    if kill -0 "$pid" 2>/dev/null; then
        kill "$pid" || true
    fi
    if (( status == 255 && emulator_status == 139 )) &&
        [[ -n ${report:-} && -f "$report" && ! -s "$report" ]]; then
        echo "::warning::Host emulator crashed before reporting any test result ($renderer)"
        exit 86
    fi
    if (( status == 86 )); then exit 1; fi
    exit "$status"
}
trap cleanup EXIT
device() { timeout 150 adb -s "$serial" "$@"; }
deadline=$((SECONDS+360))
until [[ "$(timeout 8 adb -s "$serial" shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')" == 1 ]]; do
    if ! kill -0 "$pid" 2>/dev/null || (( SECONDS >= deadline )); then
        tail -80 "$log" >&2
        exit 1
    fi
    sleep 3
done
[[ "$(device shell getprop ro.kernel.qemu | tr -d '\r')" == 1 ]]
[[ "$(device shell getprop ro.product.cpu.abi | tr -d '\r')" == x86_64 ]]
device shell wm dismiss-keyguard
device shell cmd connectivity airplane-mode enable
device shell svc wifi disable
device shell svc data disable
device install "$apk"
device install app/build/outputs/apk/androidTest/debug/app-debug-androidTest.apk

# With a "stream" result, formatted output can hide the final status code.
# Raw mode keeps both the test report and RESULT_OK. adb alone may exit 0
# even on failure, so neither check is optional.
report="$ANDROID_AVD_HOME/device-checks.txt"
timeout 480 adb -s "$serial" shell am instrument -w -r \
    -e grayUi true -e creativeUi true -e webUi true ime.eevee.test/ime.eevee.DeviceChecks \
    | tr -d '\r' | tee "$report"
grep -Eq '^(INSTRUMENTATION_RESULT: stream=)?PASS: ' "$report"
grep -qx 'INSTRUMENTATION_CODE: -1' "$report"
if grep -Eq '^((INSTRUMENTATION_RESULT: stream=)?FAIL:|INSTRUMENTATION_FAILED:|INSTRUMENTATION_ABORTED:)' "$report"; then
    exit 1
fi

# Exercise the actual activity/result boundary. A successful Binder handoff cannot
# be inferred from a serializer-only test or from the exit status of adb.
large="$ANDROID_AVD_HOME/large-project.txt"
timeout 120 adb -s "$serial" shell am instrument -w -r \
    -e studioTest large71 ime.eevee.test/ime.eevee.DeviceChecks \
    | tr -d '\r' | tee "$large"
grep -Eq '^(INSTRUMENTATION_RESULT: stream=)?PASS 320000 UTF-16 characters' "$large"
grep -qx 'INSTRUMENTATION_CODE: -1' "$large"
check_apk
