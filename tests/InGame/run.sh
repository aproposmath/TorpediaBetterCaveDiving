#!/bin/sh
# In-game probe on display :97 (start Xvfb :97 first) with a sandboxed HOME, so real saves stay untouched.
# usage: run.sh <world.save> [seconds] [speed]   env: PROBE_MODS="<built mod dir> ..." further mods to install and enable,
#   PROBE_QUICKSAVE_AT=<seconds> quicksaves then (left in $PROBE_DIR/home/.../Saves/Probe)
# Continues the given save, logs every harvest yield and where it went, and the loose stacks at the end.
set -e
HERE=$(cd "$(dirname "$0")" && pwd)
GAME=${TORPEDIA_DIR:-$HOME/Games/Ahwoo/Torpedia}
TML=$HERE/../../../TorpediaML/dist/TorpediaML
T=${PROBE_DIR:-/tmp/bcdprobe}
G="$T/home/Documents/My Games/Torpedia"
REAL="$HOME/Documents/My Games/Torpedia"

rm -rf "$G" && mkdir -p "$G/Saves/Probe" "$G/Mods"
cp "$REAL/settings.ini" "$G/"
cp "$1" "$G/Saves/Probe/world.save"
cp -r "$HERE/mod" "$G/Mods/BetterCaveDivingProbe"
ENTRIES='\t{ enabled = true, id = "core" },\n\t{ enabled = true, id = "better-cave-diving-probe" },\n'
for dir in $PROBE_MODS; do
    id=$(sed -n 's/^id = "\(.*\)"/\1/p' "$dir/mod.toml")
    cp -r "$dir" "$G/Mods/$(basename "$dir")"
    ENTRIES="$ENTRIES\t{ enabled = true, id = \"$id\" },\n"
done
printf "mods = [\n$ENTRIES]\n" > "$G/ModManifest.toml"

cd "$GAME"
env -u WAYLAND_DISPLAY DISPLAY=:97 HOME="$T/home" PROBE_SECONDS=${2:-120} PROBE_SPEED=${3:-4} \
    DOTNET_STARTUP_HOOKS="$TML/TorpediaML.Loader.dll" DOTNET_ReadyToRun=0 \
    ${PROBE_QUICKSAVE_AT:+PROBE_QUICKSAVE_AT=$PROBE_QUICKSAVE_AT} nice ./torpedia --mute --nosplash > "$T/game.out" 2>&1 &
pid=$!
for _ in $(seq 1 600); do
    sleep 1
    [ -f "$G/Mods/BetterCaveDivingProbe/done" ] && break
    kill -0 $pid 2>/dev/null || break
done
DISPLAY=:97 import -window root "$T/shot.png" 2>/dev/null || true
kill $pid 2>/dev/null; sleep 2; kill -9 $pid 2>/dev/null || true
cat "$G/Logs/TorpediaML.log"
