#!/bin/sh
set -eu

root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd)
build_dir="$root/build/native-macos"
artifact_dir="$root/artifacts/native-macos"

cmake -S "$root/Native" -B "$build_dir" -DCMAKE_BUILD_TYPE=Release -DCMAKE_OSX_ARCHITECTURES=arm64
cmake --build "$build_dir" --config Release

mkdir -p "$artifact_dir"
cp "$build_dir/libr8brain-gp200.dylib" "$artifact_dir/libr8brain-gp200.dylib"
cp "$build_dir/GP200ConversionWorker" "$artifact_dir/GP200ConversionWorker"
