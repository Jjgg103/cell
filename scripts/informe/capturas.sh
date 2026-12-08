#!/bin/bash
# Capturas de las rutas para el informe (necesita la compilación de Linux y un servidor X).
# Uso: scripts/informe/capturas.sh [ruta...]   (sin argumentos: todas)
set -e
cd "$(dirname "$0")/../.."
APP=unity/Build/Linux/Hepatocito.x86_64
OUT=docs/informe/figuras
export DISPLAY=${DISPLAY:-:0.0}
RUTAS=${*:-$(python3 -c "import json;print(' '.join(p['id'] for p in json.load(open('data/hepatocyte.json'))['pathways']))")}
shot() { # salida modo ruta [extra]
  pkill -f Hepatocito.x86_64 || true; sleep 1
  "$APP" -screen-fullscreen 0 -screen-width 1920 -screen-height 1080 -cellPresent "$3" "$2" ${4:-} -logFile /dev/null >/dev/null 2>&1 &
  sleep 15
  w=$(xdotool search --name Hepatocito | head -1)
  import -window "$w" /tmp/captura_informe.png
  pkill -f Hepatocito.x86_64 || true
  # recorta la cabecera de la vista de presentación y los bordes oscuros
  convert /tmp/captura_informe.png -crop 1886x820+14+194 +repage -bordercolor "rgb(6,8,14)" -border 2 -fuzz 4% -trim +repage "$1"
}
# diagramas 2D: exportados por la propia aplicación a su tamaño natural (escala 2)
pkill -f Hepatocito.x86_64 || true; sleep 1
"$APP" -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -cellExportDiagrams "$PWD/$OUT" 2 -logFile /tmp/exportar_diagramas.log >/dev/null 2>&1 || true
grep '\[diagramas\]' /tmp/exportar_diagramas.log || { echo "la exportación falló: /tmp/exportar_diagramas.log"; exit 1; }
for r in pdh_tca fosforilacion_oxidativa lanzaderas beta_oxidacion; do
  [ -z "$*" ] || [[ " $* " == *" $r "* ]] || continue
  shot "$OUT/${r}_3d.png" 3d "$r"
  echo "== $r (3D)"
done
# a JPEG (más ligero en el repositorio y en el PDF), como mucho 3000 px de lado
for f in "$OUT"/*.png; do
  convert "$f" -resize '3000x3000>' -quality 88 "${f%.png}.jpg" && rm -f "$f"
done
echo "== figuras en $OUT"
