#!/usr/bin/env bash
# Copia la documentación al directorio de una compilación: informe PDF, documentos en HTML
# (legibles con doble clic en Windows) y LEEME.txt.
# Uso: scripts/doc/empaquetar_docs.sh <directorio_de_la_compilacion>
set -euo pipefail
cd "$(dirname "$0")/../.."
DEST="${1:?falta el directorio de destino}/Documentacion"
rm -rf "${DEST:?}" && mkdir -p "$DEST"
cp docs/informe/informe.pdf "$DEST/Informe de rutas metabolicas.pdf"
conv() { # entrada.md salida.html título
  sed -E 's#\(docs/informe/informe\.pdf\)#(Informe%20de%20rutas%20metabolicas.pdf)#g; s#\((docs/)?([a-z_]+)\.md\)#(\2.html)#g; s#\(\.\./README\.md\)#(README.html)#g' "$1" |
    pandoc -f gfm -t html5 -s --toc --toc-depth=2 --metadata title="$3" --metadata lang=es \
      -H scripts/doc/estilo.html -o "$DEST/$2"
}
conv README.md README.html "Cell — simulador bioquímico de un hepatocito"
conv docs/teoria.md teoria.html "Teoría: rutas del hepatocito"
conv docs/unity.md unity.html "Aplicación y guía de la interfaz"
conv docs/motor.md motor.html "Motor de simulación"
conv docs/arquitectura.md arquitectura.html "Arquitectura"
conv docs/calibracion.md calibracion.html "Calibración y escenarios"
conv docs/bitacora.md bitacora.html "Bitácora del desarrollo"
cat > "$DEST/LEEME.txt" <<'TXT'
HEPATOCITO - simulador bioquímico de un hepatocito
==================================================

Ejecutar: doble clic en Hepatocito.exe (Windows 10/11, 64 bits). No requiere instalación.

Documentación (esta carpeta):
  Informe de rutas metabolicas.pdf  Explicación detallada de las 17 rutas: reacciones,
                                    enzimas, cofactores, vitaminas, regulación,
                                    conexiones e integración, y resultados de los escenarios.
  unity.html        Guía de uso de la aplicación (paneles, vista 2D/3D, controles).
  teoria.html       Fundamento bioquímico de cada ruta y cómo se modela.
  calibracion.html  Estado de referencia y resultados por escenario.
  motor.html        Ecuaciones del motor de simulación.
  arquitectura.html Estructura del programa.
  bitacora.html     Decisiones y problemas del desarrollo.
  README.html       Resumen del proyecto.

Controles básicos:
  Clic izquierdo en un orgánulo   abre su ruta (vista de enfoque)
  Botón derecho / Alt + arrastrar girar la célula;  rueda: acercar
  « y »                           ocultar / mostrar los paneles laterales
  F                               pantalla completa en la vista de ruta;  Esc: cerrar
  Espacio                         pausar / continuar la simulación;  Inicio: vista general

Para presentar una ruta directamente desde una consola:
  Hepatocito.exe -cellPresent fosforilacion_oxidativa 3d
  (también 2d; otras rutas: pdh_tca, lanzaderas, beta_oxidacion, glucolisis, ...)
TXT
sed -i 's/$/\r/' "$DEST/LEEME.txt"   # saltos de línea de Windows
echo "== documentación en $DEST ($(ls "$DEST" | wc -l) archivos)"
