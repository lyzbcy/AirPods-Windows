#!/bin/sh
set -eu

if [ "$#" -ne 1 ] || [ "$(uname -s)" != Darwin ]; then
    echo "Usage on macOS: sh build-motion-probe.sh /absolute/path/HeadphoneMotionProbe.app" >&2
    exit 2
fi
case "$1" in
    /*.app) target=$1 ;;
    *) echo "Choose a new absolute .app output path" >&2; exit 2 ;;
esac
if [ -e "$target" ]; then
    echo "Output already exists; choose a new directory" >&2
    exit 2
fi
source_dir=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
mkdir "$target"
mkdir -p "$target/Contents/MacOS"
cp "$source_dir/MotionProbe-Info.plist" "$target/Contents/Info.plist"
xcrun swiftc -swift-version 5 -O -sdk "$(xcrun --sdk macosx --show-sdk-path)" -target "$(uname -m)-apple-macos14.0" -framework CoreMotion "$source_dir/HeadphoneMotionSource.swift" "$source_dir/MotionProbe.swift" -o "$target/Contents/MacOS/HeadphoneMotionProbe"
codesign --force --sign - "$target"
codesign --verify --strict "$target"
echo "Built $target"
