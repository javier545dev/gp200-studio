#!/bin/bash
# Builds GP200 Studio when needed and starts it as its own process (detached), with DOTNET_ROOT resolved.
# Local use. It opens the app window and, when you connect, the pedal: only run it for a hardware session you want.
#
#   scripts/run-studio.sh              build if the sources changed, then start
#   scripts/run-studio.sh --no-build   start the existing build (fails if there is none)
#   scripts/run-studio.sh --build      always build first
#   scripts/run-studio.sh --dry-run    print what would happen; build and start nothing
#   CONFIG=Release scripts/run-studio.sh   other configuration (default Debug)
set -eu

# shellcheck source=studio-common.sh
. "$(dirname -- "$0")/studio-common.sh"

root=$(studio_root)
config=${CONFIG:-Debug}
apphost="$root/Studio/bin/$config/net10.0/GP200 Studio"
log_dir="$HOME/Library/Logs/GP200 Editor"
log="$log_dir/studio-launcher.log"
mode=auto
dry=0

for arg in "$@"; do
  case "$arg" in
    --no-build) mode=never ;;
    --build) mode=always ;;
    --dry-run) dry=1 ;;
    -h|--help) sed -n '2,10p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "unknown option: $arg" >&2; exit 2 ;;
  esac
done

dotnet_root=$(resolve_dotnet_root) || {
  echo "error: no dotnet found. Set DOTNET_ROOT, or install the SDK with mise (mise install) or system-wide." >&2
  exit 1
}

build=0
case "$mode" in
  always) build=1 ;;
  auto) if studio_needs_build "$root" "$apphost"; then build=1; fi ;;
esac

if [ "$dry" = 1 ]; then
  echo "DOTNET_ROOT=$dotnet_root"
  echo "apphost=$apphost"
  echo "build=$([ "$build" = 1 ] && echo yes || echo no)"
  echo "log=$log"
  exit 0
fi

if [ "$build" = 1 ]; then
  echo "Building Studio ($config)…"
  studio_build "$dotnet_root" "$root" "$config"
fi

if [ ! -x "$apphost" ]; then
  echo "error: $apphost not found (run without --no-build)." >&2
  exit 1
fi

mkdir -p "$log_dir"
# Own session and no inherited stdio: the app keeps running after this shell or terminal closes.
DOTNET_ROOT=$dotnet_root nohup "$apphost" >>"$log" 2>&1 </dev/null &
pid=$!
disown "$pid" 2>/dev/null || true
echo "GP200 Studio started (pid $pid, DOTNET_ROOT=$dotnet_root). Log: $log"
