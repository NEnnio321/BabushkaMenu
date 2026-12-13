#!/usr/bin/env bash
# Builds BabushkaMenuSetup.exe with MinGW-w64 (Linux, or the MSYS2 "MINGW64" shell on Windows).
# Needs BabushkaMenu.dll (the built mod) next to this script; it gets embedded into the exe.
set -euo pipefail
cd "$(dirname "$0")"
CXX=${CXX:-x86_64-w64-mingw32-g++}
WINDRES=${WINDRES:-x86_64-w64-mingw32-windres}
command -v "$CXX" >/dev/null || { CXX=g++; WINDRES=windres; }          # MSYS2 MINGW64 shell names

if [ ! -f BabushkaMenu.dll ]; then
  for c in ../mod/bin/Release/net6.0/BabushkaMenu.dll ../mod/bin/Release/BabushkaMenu.dll; do
    [ -f "$c" ] && cp "$c" BabushkaMenu.dll && break
  done
fi
[ -f BabushkaMenu.dll ] || { echo "Build the mod first (see BUILDING.md), then run this again."; exit 1; }
[ -f click.wav ] && [ -f swosch.wav ] || python3 ../tools/make_sounds.py

"$WINDRES" app.rc -O coff -o app.res
"$CXX" -std=c++17 -O2 -municode -mwindows -static -static-libgcc -static-libstdc++ \
  main.cpp app.res -o BabushkaMenuSetup.exe \
  -lgdiplus -ldwmapi -luxtheme -lwininet -lshell32 -lole32 -luuid -lwinmm -lcomctl32
echo "Built $(pwd)/BabushkaMenuSetup.exe"
