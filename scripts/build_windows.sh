#!/usr/bin/env bash
# Compila el motor para Windows x64 con MinGW-w64 (compilación cruzada desde Linux), pasa las
# pruebas con Wine si está instalado, copia cellengine.dll al proyecto de Unity y, con --player,
# genera el ejecutable unity/Build/Windows/Hepatocito.exe.
# Requisitos: x86_64-w64-mingw32-g++, módulo de Unity «Windows Build Support (Mono)».
# Uso: scripts/build_windows.sh [--player]
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT=$(pwd)
UNITY=${UNITY:-$HOME/Unity/Hub/Editor/6000.3.3f1/Editor/Unity}

cmake -S engine -B engine/build-win -DCMAKE_BUILD_TYPE=Release \
      -DCMAKE_TOOLCHAIN_FILE="$ROOT/engine/toolchain-mingw64.cmake" >/dev/null
cmake --build engine/build-win -j"$(nproc)"

if command -v wine >/dev/null; then
  echo "== pruebas del motor (Windows, con Wine)"
  (cd engine/build-win && WINEDEBUG=-all wine cell_tests.exe | tail -1)
fi

cp engine/build-win/cellengine.dll unity/Assets/Plugins/x86_64/
mkdir -p unity/Assets/StreamingAssets && cp data/hepatocyte.json data/biochem.json unity/Assets/StreamingAssets/
echo "== copiado cellengine.dll al proyecto de Unity"

if [[ "${1:-}" == "--player" ]]; then
  echo "== compilando el reproductor de Windows con Unity (modo batch)"
  "$UNITY" -batchmode -nographics -quit -projectPath unity \
    -executeMethod Cell.EditorTools.CellProjectSetup.BatchSetup -cellBuildWindows \
    -logFile "$ROOT/unity/Build/unity_windows.log"
  grep -E "Compilación|error CS" "$ROOT/unity/Build/unity_windows.log" || true
  scripts/doc/empaquetar_docs.sh "$ROOT/unity/Build/Windows"
  # paquete para copiar a Windows
  (cd "$ROOT/unity/Build" && rm -f Hepatocito-Windows.zip && zip -qr Hepatocito-Windows.zip Windows -x "*_BurstDebugInformation_DoNotShip*" \
    && echo "== paquete: unity/Build/Hepatocito-Windows.zip ($(du -h Hepatocito-Windows.zip | cut -f1))")
fi
