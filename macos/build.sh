#!/bin/bash
# Build and locally sign the two-architecture input source using Apple's SDK.
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ $(uname -s) != Darwin ]]; then
    echo "请在装有 Xcode 或 Command Line Tools 的 Mac 上构建。" >&2
    exit 1
fi

out="$PWD/outputs/macos"
mkdir -p "$out"
work=$(mktemp -d "$out/.build.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
app="$work/dist/EEVEE.app"
resources="$app/Contents/Resources"
mkdir -p "$app/Contents/MacOS"
plutil -lint macos/Info.plist macos/Resources/*.lproj/InfoPlist.strings
cp macos/Info.plist "$app/Contents/"
ditto --norsrc macos/Resources "$resources"
xcrun lipo "$resources/Scene.universal" -verify_arch arm64 x86_64
test -s "$resources/Scene.windows.bin"
test -s "$resources/QuickJS-LICENSE.txt"
python3 portable/pinyin/prepare.py "$resources/pinyin"
test -s "$resources/pinyin/SharedChat.tsv"
cp src/grammar.txt src/everyday.txt portable/pinyin/readings.tsv "$resources/pinyin/"

flags=(-arch arm64 -arch x86_64 -mmacosx-version-min=13.0 -O2 -Wall -Wextra
       -Iportable/pinyin -Imacos/Model -Imacos/App)
# Compile each language separately so C++ flags never reach Objective-C.
xcrun --sdk macosx clang "${flags[@]}" -fobjc-arc -fblocks -c \
    macos/Model/EEModel.m -o "$work/EEModel.o"
xcrun --sdk macosx clang "${flags[@]}" -fobjc-arc -fblocks -c \
    macos/Model/EEProvider.m -o "$work/EEProvider.o"
xcrun --sdk macosx clang++ "${flags[@]}" -std=c++17 -c \
    portable/pinyin/Engine.cpp -o "$work/Engine.o"
for cpu in arm64 x86_64; do
    xcrun --sdk macosx swiftc -parse-as-library -O -target "$cpu-apple-macosx13.0" \
        -emit-object macos/App/EESealer.swift -o "$work/sealer-$cpu.o"
done
xcrun lipo -create "$work/sealer-arm64.o" "$work/sealer-x86_64.o" -output "$work/EESealer.o"
swiftlibs="$(dirname "$(xcrun --find swiftc)")/../lib/swift/macosx"
bash macos/compile.sh "$work/app-objects" "${flags[@]}" -- macos/App/*.mm
xcrun --sdk macosx clang++ -arch arm64 -arch x86_64 -mmacosx-version-min=13.0 \
    -lxml2 -lcurl -lz -framework ServiceManagement -framework JavaScriptCore \
    "$work/app-objects"/*.o "$work/EEModel.o" "$work/EEProvider.o" "$work/Engine.o" "$work/EESealer.o" \
    -L"$swiftlibs" -L"$(xcrun --sdk macosx --show-sdk-path)/usr/lib/swift" -framework CryptoKit \
    -framework AppKit -framework Foundation -framework InputMethodKit -framework WebKit -framework CoreText \
    -framework ScreenCaptureKit -framework CoreGraphics -framework ImageIO -framework UniformTypeIdentifiers \
    -framework ApplicationServices -framework CoreMedia -framework CoreVideo -framework AVFoundation \
    -framework Carbon -framework Security -framework QuartzCore -o "$app/Contents/MacOS/EEVEE"

xcrun lipo "$app/Contents/MacOS/EEVEE" -verify_arch arm64 x86_64
codesign --force --sign - --timestamp=none "$app"
codesign --verify --strict --all-architectures "$app"

version=$(plutil -extract CFBundleShortVersionString raw macos/Info.plist)
zip="EEVEE-$version-macOS-universal.zip"
cp macos/{install,verify,manage}.sh "$work/dist/"
chmod 755 "$work/dist/"{install,verify,manage}.sh
cp "$work/dist/install.sh" "$work/dist/Install EEVEE.command"
cp macos/README.md "$work/dist/README.md"
cp macos/PARITY.md LICENSE.md "$work/dist/"
mkdir -p "$work/dist/Model"
cp macos/Model/README.md "$work/dist/Model/"
ditto -c -k --norsrc "$work/dist" "$work/$zip"
# Publish only the completed build. Do not merge old resources into a new app.
if [[ -e "$out/EEVEE.app" || -L "$out/EEVEE.app" ]]; then
    mv "$out/EEVEE.app" "$work/previous.app"
fi
mv "$app" "$out/"
mv "$work/$zip" "$out/"
shasum -a 256 "$out/$zip"
