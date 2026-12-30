#!/bin/bash
# Exercise the packaged artifact and installer without touching real input sources.
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ $(uname -s) != Darwin ]]; then
    echo "需要 macOS 运行原生输入法测试。" >&2
    exit 1
fi

version=$(plutil -extract CFBundleShortVersionString raw macos/Info.plist)
work=$(mktemp -d "${TMPDIR:-/tmp}/eevee-tests.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
package="$work/EEVEE preview"
ditto -x -k "outputs/macos/EEVEE-$version-macOS-universal.zip" "$package"
test -x "$package/install.sh"
test -s "$package/LICENSE.md"
test -x "$package/Install EEVEE.command"
cmp "$package/install.sh" "$package/Install EEVEE.command"
test -x "$package/verify.sh"
test -x "$package/manage.sh"
bash -n "$package/manage.sh"
bash -n "$package/verify.sh"
test -s "$package/README.md"
app="$package/EEVEE.app"
resources="$app/Contents/Resources"
exe="$app/Contents/MacOS/EEVEE"
codesign --verify --strict --all-architectures "$app"
xcrun lipo "$exe" -verify_arch arm64 x86_64
plist="$app/Contents/Info.plist"
test "$(plutil -extract TISInputSourceID raw "$plist")" = "$(plutil -extract CFBundleIdentifier raw "$plist")"
test "$(plutil -extract TISIntendedLanguage raw "$plist")" = zh-Hans
test -s "$resources/EEVEE.icns"
test -s "$resources/Menu.tiff"
test -s "$resources/pinyin/licenses/jieba-LICENSE.txt"
test -s "$resources/pinyin/SharedChat.tsv"

xcrun --sdk macosx clang++ -std=c++17 -mmacosx-version-min=13.0 -O2 \
    -Iportable/pinyin portable/pinyin/Engine.cpp portable/pinyin/Tests.cpp \
    -o "$work/PinyinTests"
"$work/PinyinTests" "$resources/pinyin"
xcrun --sdk macosx clang++ -std=c++17 -mmacosx-version-min=13.0 -O2 \
    -Imacos/App -Iportable/pinyin portable/pinyin/Engine.cpp macos/Tests/Quick.cpp -o "$work/Quick"
"$work/Quick" "$resources/pinyin"

xcrun --sdk macosx clang -fobjc-arc -fblocks -mmacosx-version-min=13.0 -c \
    macos/Model/EEProvider.m -o "$work/EEProvider.o"
xcrun --sdk macosx clang -fobjc-arc -fblocks -mmacosx-version-min=13.0 -framework Foundation \
    "$work/EEProvider.o" macos/Model/ProviderTests.m -o "$work/ProviderTests"
# Report independent offline failures together. Do not install when any suite failed.
failed=0
"$work/ProviderTests" || failed=1
xcrun --sdk macosx clang -fobjc-arc -fblocks -mmacosx-version-min=13.0 \
    -framework Foundation -framework Security -DEE_MODEL_TESTS \
    macos/Model/EEModel.m "$work/EEProvider.o" macos/Model/ModelTests.m -o "$work/ModelTests"
"$work/ModelTests" || failed=1
test_flags=(-std=c++17 -fobjc-arc -fblocks -mmacosx-version-min=13.0 -Imacos/App -framework Foundation)
xcrun --sdk macosx clang++ "${test_flags[@]}" -DEE_LEXICON_TESTS \
    macos/App/EELexicon.mm macos/Tests/Lexicon.mm -framework AppKit -o "$work/Lexicon" && "$work/Lexicon" || failed=1
xcrun --sdk macosx clang++ "${test_flags[@]}" -DEE_TASK_TESTS \
    macos/App/EETasks.mm macos/Tests/Tasks.mm -o "$work/Tasks" && "$work/Tasks" || failed=1
xcrun --sdk macosx clang++ "${test_flags[@]}" -DEE_CAPTURE_TESTS \
    macos/App/EECapture.mm macos/Tests/Capture.mm -framework AppKit -framework ScreenCaptureKit -framework Carbon \
    -framework CoreGraphics -framework ImageIO -o "$work/Capture" && "$work/Capture" || failed=1
xcrun --sdk macosx clang++ "${test_flags[@]}" \
    macos/App/EEInquiry.mm macos/Tests/Inquiry.mm -framework AppKit -o "$work/Inquiry" && "$work/Inquiry" || failed=1
xcrun --sdk macosx clang -fobjc-arc -fblocks -mmacosx-version-min=13.0 -DEE_CHAT_TESTS -c \
    macos/Model/EEModel.m -o "$work/EEModel.o"
xcrun --sdk macosx swiftc -parse-as-library -target "$(uname -m)-apple-macosx13.0" \
    -emit-object macos/App/EESealer.swift -o "$work/EESealer.o"
swiftlibs="$(dirname "$(xcrun --find swiftc)")/../lib/swift/macosx"
bash macos/compile.sh "$work/chat-objects" -mmacosx-version-min=13.0 -Imacos/App -Imacos/Model -- \
    macos/App/{EEChat,EEAttachments,EEReview,EEAddressTarget,EEAddressRecent,EEInquiry,EEWork,EETasks,EECapture,EEWorkspace,EEProfilesIntent}.mm macos/Tests/Chat.mm \
    macos/App/{EEContext,EECompletion,EEProjects,EEPageCapture,EEWeb,EEMemory,EEVault}.mm \
    macos/App/{EEProjectAssets,EEProjectDocuments,EEProjectPeople,EEProjectGit,EEProjectResearch}.mm
xcrun --sdk macosx clang++ -mmacosx-version-min=13.0 -framework Foundation \
    "$work/chat-objects"/*.o "$work/EEModel.o" "$work/EEProvider.o" "$work/EESealer.o" -lxml2 -lcurl -lz \
    -L"$swiftlibs" -L"$(xcrun --sdk macosx --show-sdk-path)/usr/lib/swift" \
    -framework CryptoKit -framework UniformTypeIdentifiers -framework InputMethodKit -framework Carbon -framework WebKit -framework ApplicationServices \
    -framework AppKit -framework Security -framework ScreenCaptureKit -framework CoreGraphics -framework ImageIO -o "$work/Chat"
"$work/Chat" || failed=1
"$exe" --self-test
test "$failed" == 0

# Render the six native previews without capturing the runner's desktop.
xcrun --sdk macosx clang++ "${test_flags[@]}" macos/App/EEEffectsCanvas.mm \
    macos/Tests/EffectsPreview.mm -framework AppKit -framework QuartzCore -framework CoreGraphics \
    -o "$work/EffectsPreview"
"$work/EffectsPreview" "outputs/macos/EEVEE-$version-Effects.png"

# Install twice into an isolated home, checking both the new and backed-up copies.
test_home="$work/test user"
if HOME="$test_home" bash "$package/install.sh" --no-activate </dev/null >/dev/null; then exit 1; fi
test ! -e "$test_home/Library"
printf 'y\n' | HOME="$test_home" bash "$package/Install EEVEE.command" --no-activate >/dev/null
test -d "$test_home/Library/Application Support/EEVEE/Welcome"
if printf 'n\n' | HOME="$test_home" bash "$package/install.sh" --no-activate >/dev/null; then exit 1; fi
test ! -e "$test_home/Library/Application Support/EEVEE/Backups"
HOME="$test_home" bash "$package/install.sh" --no-activate --accept-license
codesign --verify --strict "$test_home/Library/Input Methods/EEVEE.app"
codesign --verify --strict "$test_home/Library/Application Support/EEVEE/Backups/"*/EEVEE.app

# Check rollback from a known backup, requiring explicit consent. Keep the
# user's mock workspace intact, even after removing and restoring the app.
manage() { HOME="$test_home" bash "$package/manage.sh" "$@"; }
sentinel="$test_home/Library/Application Support/EEVEE/keep"
touch "$sentinel"
first=$(manage list | awk 'NR==1 {print $1}')
test -n "$first"
if manage remove || manage restore "$first" || manage restore ../outside --confirm; then
    echo "管理脚本意外接受了未确认的请求或越界路径。" >&2
    exit 1
fi
test -x "$test_home/Library/Input Methods/EEVEE.app/Contents/MacOS/EEVEE"
manage restore "$first" --confirm
test "$(manage list | wc -l)" -eq 2
manage remove --confirm
test ! -e "$test_home/Library/Input Methods/EEVEE.app"
manage restore "$first" --confirm
test -f "$sentinel"
codesign --verify --strict --all-architectures "$test_home/Library/Input Methods/EEVEE.app"

# A similarly named directory must never be replaced on installation.
occupied="$work/other user/Library/Input Methods/EEVEE.app"
mkdir -p "$occupied"
touch "$occupied/keep"
if HOME="$work/other user" bash "$package/install.sh" --no-activate --accept-license 2>"$work/expected-error"; then
    echo "安装程序覆盖了同名目录。" >&2
    exit 1
fi
test -f "$occupied/keep"
if HOME="$work/other user" bash "$package/manage.sh" remove --confirm 2>"$work/expected-error"; then
    echo "管理脚本移出了同名目录。" >&2
    exit 1
fi
test -f "$occupied/keep"
echo "EEVEE macOS $version 检查通过。"
