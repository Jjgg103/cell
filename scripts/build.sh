#!/usr/bin/env bash
# Compila el motor C++ (Release), ejecuta las pruebas y copia la biblioteca y el modelo al
# proyecto de Unity:
#   unity/Assets/Plugins/x86_64/libcellengine.so
#   unity/Assets/StreamingAssets/hepatocyte.json y biochem.json (capa didáctica)
# Uso: scripts/build.sh [--no-tests]
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT=$(pwd)

cmake -S engine -B engine/build -DCMAKE_BUILD_TYPE=Release >/dev/null
cmake --build engine/build -j"$(nproc)"

if [[ "${1:-}" != "--no-tests" ]]; then
  echo "== pruebas del motor"
  ./engine/build/cell_tests | tail -1
fi

PLUG="$ROOT/unity/Assets/Plugins/x86_64"
STREAM="$ROOT/unity/Assets/StreamingAssets"
mkdir -p "$PLUG" "$STREAM"
cp engine/build/libcellengine.so "$PLUG/"
cp data/hepatocyte.json data/biochem.json "$STREAM/"
echo "== copiados libcellengine.so, hepatocyte.json y biochem.json al proyecto de Unity"
