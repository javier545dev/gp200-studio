#!/bin/bash
# Shared helpers of run-studio.sh and make-app.sh (sourced, not run). Local use only.

# app/ (the folder that holds Studio/, Ai/, Core/, scripts/).
studio_root() {
  CDPATH='' cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd
}

# Prints the folder that holds the `dotnet` executable (what DOTNET_ROOT must point at), or nothing.
# Order: DOTNET_ROOT when it already works, the mise dotnet of this repo (mise.toml), the dotnet on PATH, the usual
# system installs. The apphost "GP200 Studio" needs it because it finds the runtime through DOTNET_ROOT.
resolve_dotnet_root() {
  local candidate resolved
  if [ -n "${DOTNET_ROOT:-}" ] && [ -x "$DOTNET_ROOT/dotnet" ]; then
    printf '%s\n' "$DOTNET_ROOT"
    return 0
  fi
  if command -v mise >/dev/null 2>&1; then
    candidate=$(cd "$(studio_root)" && mise where dotnet 2>/dev/null || true)
    if [ -n "$candidate" ] && [ -x "$candidate/dotnet" ]; then
      printf '%s\n' "$candidate"
      return 0
    fi
  fi
  if resolved=$(command -v dotnet 2>/dev/null); then
    # PATH entries are often symlinks (Homebrew): follow them to the real install. mise shims are not
    # (they are scripts), so a folder without shared/ is skipped.
    while [ -L "$resolved" ]; do
      candidate=$(readlink "$resolved")
      case "$candidate" in
        /*) resolved=$candidate ;;
        *) resolved="$(dirname -- "$resolved")/$candidate" ;;
      esac
    done
    resolved=$(CDPATH='' cd -- "$(dirname -- "$resolved")" 2>/dev/null && pwd || true)
    if [ -n "$resolved" ] && [ -x "$resolved/dotnet" ] && [ -d "$resolved/shared" ]; then
      printf '%s\n' "$resolved"
      return 0
    fi
  fi
  for candidate in /usr/local/share/dotnet /opt/homebrew/opt/dotnet/libexec /usr/share/dotnet; do
    if [ -x "$candidate/dotnet" ]; then
      printf '%s\n' "$candidate"
      return 0
    fi
  done
  return 1
}

# True when the apphost is missing or any Studio/Ai/Core source is newer than it.
studio_needs_build() {
  local root=$1 apphost=$2
  [ -x "$apphost" ] || return 0
  [ -n "$(find "$root/Studio" "$root/Ai" "$root/Core" -type f \
      \( -name '*.cs' -o -name '*.axaml' -o -name '*.csproj' -o -name '*.json' \) \
      -not -path '*/obj/*' -not -path '*/bin/*' -newer "$apphost" -print -quit 2>/dev/null)" ]
}

# Builds Studio with the given configuration, using the dotnet found in $1 (DOTNET_ROOT).
studio_build() {
  local dotnet_root=$1 root=$2 config=$3
  DOTNET_ROOT=$dotnet_root PATH="$dotnet_root:$PATH" "$dotnet_root/dotnet" build "$root/Studio" -c "$config" -v q --nologo
}
