#!/usr/bin/env bash
# Test only the signed public APK. No project checkout, test APK, account,
# production credentials, developer device or persistent AVD is needed.
set -euo pipefail

fail() { echo "::error::$1" >&2; exit 1; }
[[ $GITHUB_ACTIONS == true && $RUNNER_ENVIRONMENT == github-hosted && $RUNNER_OS == Linux ]] ||
    fail "Run on a disposable GitHub-hosted Linux runner."
[[ $# == 1 && -f "$1" && ! -L "$1" ]] || fail "Expected one regular signed APK."
apk=$(realpath -- "$1")
package=ime.eevee
image='system-images;android-35;google_apis;x86_64'
serial=emulator-5580
export PATH="$ANDROID_HOME/cmdline-tools/latest/bin:$ANDROID_HOME/platform-tools:$PATH"
[[ -c /dev/kvm ]] || fail "KVM unavailable."
sudo chgrp "$(id -gn)" /dev/kvm
sudo chmod g+rw /dev/kvm
sdkmanager --install emulator platform-tools "$image"

export ANDROID_AVD_HOME
ANDROID_AVD_HOME=$(mktemp -d "$RUNNER_TEMP/eevee-smoke.XXXXXXXX")
adb start-server
if adb -s "$serial" get-state >/dev/null 2>&1; then
    fail "Emulator port is already occupied."
fi
avdmanager create avd --name eevee_smoke --package "$image" --device pixel_6 <<< no
"$ANDROID_HOME/emulator/emulator" -avd eevee_smoke -port 5580 -accel on -cores 2 -memory 3072 \
    -no-window -no-audio -no-boot-anim -no-snapshot -camera-back none -camera-front none \
    -gpu swiftshader_indirect -no-metrics > "$ANDROID_AVD_HOME/emulator.log" 2>&1 &
emulator_pid=$!
trap 'kill "$emulator_pid" 2>/dev/null || true' EXIT

device() { timeout 120 adb -s "$serial" "$@" | tr -d '\r'; }
deadline=$((SECONDS + 360))
until [[ "$(timeout 8 adb -s "$serial" shell getprop sys.boot_completed 2>/dev/null | tr -d '\r')" == 1 ]]; do
    kill -0 "$emulator_pid" 2>/dev/null || fail "Emulator stopped during boot."
    (( SECONDS < deadline )) || fail "Emulator boot timed out."
    sleep 3
done
[[ "$(device shell getprop ro.kernel.qemu)" == 1 || "$(device shell getprop ro.boot.qemu)" == 1 ]] ||
    fail "Unexpected device."
[[ "$(device shell getprop ro.product.cpu.abi)" == x86_64 && "$(device shell getprop ro.build.version.sdk)" == 35 ]] ||
    fail "Unexpected emulator ABI or Android version."
device shell wm dismiss-keyguard
device shell cmd connectivity airplane-mode enable
device shell svc wifi disable
device shell svc data disable
[[ "$(device shell settings get global airplane_mode_on)" == 1 ]] || fail "Airplane mode did not activate."

# Some adb commands report an Android-side failure with a zero host exit
# status. Check the resulting state, not just the command's exit code.
result=$(device install "$apk")
grep -qx 'Success' <<< "$result" || fail "Package installation failed."
paths=$(device shell pm path "$package")
grep -Eq '^package:/.*\.apk$' <<< "$paths" || fail "Expected app was not installed."
echo "Installed the signed APK on a fresh Android 35 x86_64 emulator."

# Resolve both component names from the OS. Do not interpolate unvalidated
# package output in a subsequent adb shell command.
component() {
    awk -v app="$package" 'index($0, app "/") == 1 && /^[a-z0-9.]+\/[.]?[A-Za-z_][A-Za-z0-9_.]*$/ && !seen++ {print}'
}
ime=
for attempt in {1..30}; do
    ime=$(device shell ime list -a -s | component)
    [[ -n "$ime" ]] && break
    sleep 1
done
[[ -n "$ime" ]] || fail "Android did not register the keyboard service."
device shell ime enable "$ime" >/dev/null
enabled=$(device shell ime list -s)
grep -Fxq "$ime" <<< "$enabled" || fail "Input method was not enabled."
device shell ime set "$ime" >/dev/null
[[ "$(device shell settings get secure default_input_method)" == "$ime" ]] ||
    fail "Input method could not be selected."
echo "Android registered, enabled and selected the keyboard."

launcher=$(device shell cmd package resolve-activity --brief --user current \
    -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -p "$package" | component)
[[ -n "$launcher" ]] || fail "Launcher component not found."
started=$(device shell am start -W -a android.intent.action.MAIN \
    -c android.intent.category.LAUNCHER -n "$launcher")
grep -Eq '^Status: ok[[:space:]]*$' <<< "$started" || fail "Launcher failed to start."
pid=$(device shell pidof -s "$package")
[[ "$pid" =~ ^[0-9]+$ ]] || fail "App process missing after startup."
for attempt in {1..3}; do
    sleep 3
    [[ "$(device shell pidof -s "$package")" == "$pid" ]] || fail "App exited or restarted."
    activities=$(device shell dumpsys activity activities)
    grep -Eq '(topResumedActivity|mResumedActivity|ResumedActivity).* ime[.]eevee/' <<< "$activities" ||
        fail "The app did not retain a resumed activity."
done
events=$(device logcat -b events -d -s am_crash:I am_anr:I)
if grep -Eq '(^|[,[:space:]])ime[.]eevee([,:[:space:]]|$)' <<< "$events"; then
    fail "Android recorded an app crash or ANR."
fi
echo "PASS: installed APK, selected keyboard, resumed launcher and stable process."
