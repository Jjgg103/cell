#!/usr/bin/env bash
# Calibración completa: alterna el cálculo de flujos (calibrate.py) con el ajuste termodinámico del
# estado de referencia (adjust_reference.py) y termina escribiendo las Vmax.
set -e
cd "$(dirname "$0")/.."
TMP=$(mktemp)
for i in 1 2 3 4; do
  echo "== iteración $i"
  python3 scripts/calibrate.py --flux-out "$TMP" | grep -E "IMPOSIBLES|holgura|sin solución|liberar" || true
  python3 scripts/adjust_reference.py "$TMP" | tail -1
done
python3 scripts/calibrate.py --write | grep -E "escritas|No se|IMPOSIBLES|holgura"
rm -f "$TMP"
