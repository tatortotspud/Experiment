#!/usr/bin/env bash
# Builds Job AutoPilot on Linux / Steam Deck and installs it into the game's Mods folder.
#   bash build.sh                          (finds Derail Valley by itself)
#   bash build.sh "/path/to/Derail Valley" (or tell it where the game is)
#   bash build.sh --test                   (run the simulator tests instead; needs mono)
cd "$(dirname "$0")" || exit 1
if [ "$1" = "--test" ]; then exec bash tests/run.sh; fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
fail() { echo; echo "$1"; exit 1; }
is_game() { [ -f "$1/DerailValley_Data/Managed/Assembly-CSharp.dll" ]; }
candidates=()
[ -n "$1" ] && candidates+=("$1")
for vdf in "$HOME/.local/share/Steam/steamapps/libraryfolders.vdf" "$HOME/.steam/steam/steamapps/libraryfolders.vdf" "$HOME/.steam/root/steamapps/libraryfolders.vdf"; do
    [ -f "$vdf" ] || continue
    while IFS= read -r lib; do candidates+=("$lib/steamapps/common/Derail Valley"); done < <(sed -n 's/^[[:space:]]*"path"[[:space:]]*"\(.*\)"[[:space:]]*$/\1/p' "$vdf")
done
candidates+=("$HOME/.local/share/Steam/steamapps/common/Derail Valley")
for d in /run/media/*/steamapps/common/Derail\ Valley /run/media/*/*/steamapps/common/Derail\ Valley /media/*/steamapps/common/Derail\ Valley /mnt/*/steamapps/common/Derail\ Valley; do candidates+=("$d"); done
DV=""
for c in "${candidates[@]}"; do if is_game "$c"; then DV="$c"; break; fi; done
[ -z "$DV" ] && fail "Couldn't find Derail Valley. Run it again with the game folder, e.g.:  bash build.sh \"/run/media/mmcblk0p1/steamapps/common/Derail Valley\""
echo "Derail Valley: $DV"
[ -f "$DV/DerailValley_Data/Managed/UnityModManager/UnityModManager.dll" ] || fail "Unity Mod Manager isn't installed into the game yet (no UnityModManager.dll). Install UMM first."
DOTNET=""
if command -v dotnet >/dev/null 2>&1 && dotnet --list-sdks 2>/dev/null | grep -q .; then DOTNET="$(command -v dotnet)"
elif [ -x "$HOME/.dotnet/dotnet" ] && "$HOME/.dotnet/dotnet" --list-sdks 2>/dev/null | grep -q .; then DOTNET="$HOME/.dotnet/dotnet"
else
    echo "The .NET SDK isn't installed: downloading it into ~/.dotnet (about 200 MB, only the first time)..."
    installer="$(mktemp)"
    curl -fsSL https://dot.net/v1/dotnet-install.sh -o "$installer" || wget -q https://dot.net/v1/dotnet-install.sh -O "$installer" || fail "Couldn't download the .NET installer."
    bash "$installer" --channel 8.0 --install-dir "$HOME/.dotnet" || fail "Installing the .NET SDK failed."
    rm -f "$installer"; DOTNET="$HOME/.dotnet/dotnet"
fi
export DOTNET_ROOT="$(dirname "$(readlink -f "$DOTNET")")"
echo "Building..."
"$DOTNET" build DVAutoPilot/DVAutoPilot.csproj -c Release "-p:DvInstallDir=$DV" || fail "BUILD FAILED. Copy the lines with 'error' above and send them to Claude."
DLL="DVAutoPilot/bin/Release/net48/DVAutoPilot.dll"
[ -f "$DLL" ] || fail "The build said it worked, but $DLL isn't there."
MODS="$DV/Mods/DVAutoPilot"
mkdir -p "$MODS" && cp -f "$DLL" info.json "$MODS/" || fail "Couldn't copy the mod into $MODS."
echo "Installed into: $MODS"
echo; echo "Done! Start Derail Valley and look for Job AutoPilot in the UMM window (Ctrl+F10)."
