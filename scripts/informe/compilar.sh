#!/bin/bash
# Compila el informe: tablas desde los datos del modelo, resultados de los escenarios con el
# motor y dos pasadas de lualatex. Las figuras se regeneran con scripts/informe/capturas.sh.
# Uso: scripts/informe/compilar.sh [--sin-simular]
set -e
cd "$(dirname "$0")/../.."
python3 scripts/informe/generar_tablas.py
[ "$1" = "--sin-simular" ] || python3 scripts/informe/resultados.py
cd docs/informe
for i in 1 2; do lualatex -interaction=nonstopmode -halt-on-error informe.tex > /tmp/informe_lualatex.log || { tail -40 /tmp/informe_lualatex.log; exit 1; }; done
grep -E "Warning|Overfull" informe.log | grep -v "Font shape" | sort | uniq -c | sort -rn | head -5 || true
echo "== docs/informe/informe.pdf ($(du -h informe.pdf | cut -f1), $(pdfinfo informe.pdf 2>/dev/null | grep Pages | awk '{print $2}') páginas)"
