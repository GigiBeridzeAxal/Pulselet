#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
tag=${1:-v1.5.0}
if [[ ! "$tag" =~ ^v(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$ ]]; then
  echo "Expected a stable version tag such as v1.5.0" >&2
  exit 1
fi
version=${tag#v}
out="$PWD/dist/mac"
mkdir -p "$out"
work=$(mktemp -d "$out/build.XXXXXXXX")
app="$work/Pulselet.app"
resources="$app/Contents/Resources"
executable="$app/Contents/MacOS/Pulselet"
mkdir -p "$resources" "$app/Contents/MacOS" "$out/previews"
cp macOS/Info.plist "$app/Contents/"
plutil -replace CFBundleShortVersionString -string "$version" "$app/Contents/Info.plist"
plutil -replace CFBundleVersion -string "$version" "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist"
cp macOS/Resources/*.png assets/Theme.wav assets/LICENSE-lobe-icons.txt "$resources/"
icon="$work/Pulselet.iconset"
mkdir -p "$icon"
for s in 16 32 128 256 512; do
  sips -z "$s" "$s" macOS/Resources/Icon.png --out "$icon/icon_${s}x${s}.png" >/dev/null
  sips -z "$((2*s))" "$((2*s))" macOS/Resources/Icon.png --out "$icon/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$icon" -o "$resources/Pulselet.icns"
opts=(-parse-as-library -swift-version 5)
if [[ "${2:-}" == "--test" ]]; then
  bash macOS/test.sh
  xcrun swiftc "${opts[@]}" -target "$(uname -m)-apple-macos13.0" -D CHECKS macOS/Sources/*.swift macOS/Tests/UI.swift -o "$executable"
  "$executable" "$out/previews"
  cp "$executable" "$work/PackageChecks"
fi
for cpu in arm64 x86_64; do
  xcrun swiftc "${opts[@]}" -target "$cpu-apple-macos13.0" -Osize -whole-module-optimization macOS/Sources/*.swift -o "$work/$cpu"
done
xcrun lipo -create "$work/arm64" "$work/x86_64" -output "$executable"
xcrun lipo "$executable" -verify_arch arm64 x86_64
xcrun lipo "$executable" -archs
codesign --force --sign - --timestamp=none "$app"
codesign --verify --strict --verbose=2 "$app"
zip="Pulselet-$version-macos-universal.zip"
ditto -c -k --norsrc --keepParent "$app" "$work/$zip"
if [[ "${2:-}" == "--test" ]]; then
  mkdir "$work/unpacked"
  "$work/PackageChecks" --package "$work/$zip" "$work/unpacked" "$version"
fi
cp "$work/$zip" "$out/$zip"
cd "$out"
shasum -a 256 "$zip" > "$zip.sha256"
shasum -a 256 -c "$zip.sha256"
echo "Built $out/$zip"
