#!/bin/bash
# Assembles a minimal "GP200 Studio.app" in app/bin/ for local use. Unsigned and not notarized: build it on the Mac that
# runs it (a copy sent elsewhere is quarantined by Gatekeeper). It does not start the app.
#
#   scripts/make-app.sh                 build if needed, then assemble app/bin/GP200 Studio.app
#   scripts/make-app.sh --no-build      use the existing build output
#   scripts/make-app.sh --build         always build first
#   scripts/make-app.sh --replace       replace an existing bundle (otherwise it refuses)
#   scripts/make-app.sh --icon <file>   .icns to use (default: the first .icns in Studio/Assets, Studio/Resources, ../design/app-logo)
#   scripts/make-app.sh --out <dir>     folder that receives the bundle (default app/bin)
#   CONFIG=Release scripts/make-app.sh  other configuration (default Debug)
#
# Layout: Contents/Info.plist, Contents/MacOS/GP200 Studio (shell launcher: sets DOTNET_ROOT, execs the apphost),
# Contents/Resources/app/ (copy of the build output, including the "GP200 Studio" apphost), Contents/Resources/<icon>.icns.
set -eu

# shellcheck source=studio-common.sh
. "$(dirname -- "$0")/studio-common.sh"

root=$(studio_root)
config=${CONFIG:-Debug}
build_dir="$root/Studio/bin/$config/net10.0"
apphost="$build_dir/GP200 Studio"
out_dir="$root/bin"
icon=""
mode=auto
replace=0

while [ $# -gt 0 ]; do
  case "$1" in
    --no-build) mode=never ;;
    --build) mode=always ;;
    --replace) replace=1 ;;
    --icon) shift; icon=${1:?--icon needs a file} ;;
    --out) shift; out_dir=${1:?--out needs a folder} ;;
    -h|--help) sed -n '2,15p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "unknown option: $1" >&2; exit 2 ;;
  esac
  shift
done

dotnet_root=$(resolve_dotnet_root) || {
  echo "error: no dotnet found. Set DOTNET_ROOT, or install the SDK with mise (mise install) or system-wide." >&2
  exit 1
}

if [ -z "$icon" ]; then
  for folder in "$root/Studio/Assets" "$root/Studio/Resources" "$root/../design/app-logo"; do
    candidate=$(find "$folder" -maxdepth 1 -name '*.icns' -print -quit 2>/dev/null || true)
    if [ -n "$candidate" ]; then icon=$candidate; break; fi
  done
fi
if [ -n "$icon" ] && [ ! -f "$icon" ]; then
  echo "error: icon $icon not found." >&2
  exit 1
fi

build=0
case "$mode" in
  always) build=1 ;;
  auto) if studio_needs_build "$root" "$apphost"; then build=1; fi ;;
esac
if [ "$build" = 1 ]; then
  echo "Building Studio ($config)…"
  studio_build "$dotnet_root" "$root" "$config"
fi
if [ ! -x "$apphost" ]; then
  echo "error: $apphost not found (run without --no-build)." >&2
  exit 1
fi

mkdir -p "$out_dir"
out_dir=$(CDPATH='' cd -- "$out_dir" && pwd)
bundle="$out_dir/GP200 Studio.app"
if [ -e "$bundle" ]; then
  if [ "$replace" != 1 ]; then
    echo "error: $bundle already exists (pass --replace to rebuild it)." >&2
    exit 1
  fi
  # Only ever remove a folder this script made: a *.app named exactly like the bundle.
  case "$bundle" in
    */"GP200 Studio.app") rm -rf -- "$bundle" ;;
    *) echo "error: refusing to remove $bundle" >&2; exit 1 ;;
  esac
fi

mkdir -p "$bundle/Contents/MacOS" "$bundle/Contents/Resources"
cp -R "$build_dir" "$bundle/Contents/Resources/app"

icon_key=""
if [ -n "$icon" ]; then
  cp "$icon" "$bundle/Contents/Resources/$(basename "$icon")"
  icon_key="  <key>CFBundleIconFile</key><string>$(basename "$icon" .icns)</string>"
fi

cat >"$bundle/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>GP200 Studio</string>
  <key>CFBundleDisplayName</key><string>GP200 Studio</string>
  <key>CFBundleIdentifier</key><string>local.gp200.studio</string>
  <key>CFBundleExecutable</key><string>GP200 Studio</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>CFBundleShortVersionString</key><string>0.1</string>
  <key>LSMinimumSystemVersion</key><string>12.0</string>
  <key>NSHighResolutionCapable</key><true/>
$icon_key
</dict>
</plist>
PLIST

# The launcher: Finder starts apps with a minimal environment, so it finds the runtime itself. Order: GP200_DOTNET_ROOT or
# DOTNET_ROOT when they work, the folder found while assembling, the mise install, the system install.
cat >"$bundle/Contents/MacOS/GP200 Studio" <<LAUNCHER
#!/bin/bash
here=\$(CDPATH='' cd -- "\$(dirname -- "\$0")" && pwd)
for candidate in "\${GP200_DOTNET_ROOT:-}" "\${DOTNET_ROOT:-}" '$dotnet_root' "\$HOME"/.local/share/mise/installs/dotnet/* /usr/local/share/dotnet /opt/homebrew/opt/dotnet/libexec; do
  if [ -n "\$candidate" ] && [ -x "\$candidate/dotnet" ]; then
    export DOTNET_ROOT="\$candidate"
    break
  fi
done
exec "\$here/../Resources/app/GP200 Studio" "\$@"
LAUNCHER
chmod +x "$bundle/Contents/MacOS/GP200 Studio"

echo "Bundle: $bundle"
echo "DOTNET_ROOT baked as fallback: $dotnet_root"
[ -n "$icon" ] && echo "Icon: $icon" || echo "Icon: none (no .icns found; pass --icon <file>)"
