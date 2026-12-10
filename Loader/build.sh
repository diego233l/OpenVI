#!/bin/sh
# Builds openvi_mods.dll with MinGW-w64 (Linux, WSL or MSYS2).
# Compila openvi_mods.dll con MinGW-w64 (Linux, WSL o MSYS2).
set -eu
cd "$(dirname "$0")"
mkdir -p build
CC=${CC:-x86_64-w64-mingw32-gcc}
CXX=${CXX:-x86_64-w64-mingw32-g++}
for f in buffer hook trampoline hde/hde64; do
  "$CC" -O2 -Iminhook/include -c "minhook/src/$f.c" -o "build/$(basename "$f").o"
done
"$CXX" -O2 -std=c++17 -shared -static -static-libgcc -static-libstdc++ \
  -DNOMINMAX -DWIN32_LEAN_AND_MEAN -Iminhook/include \
  openvi_mods.cpp build/*.o -o build/openvi_mods.dll -Wl,--no-insert-timestamp -s
cp build/openvi_mods.dll ../App/openvi_mods.dll
echo "build/openvi_mods.dll (copied to App/)"
