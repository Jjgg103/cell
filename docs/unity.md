# Aplicación Unity

El proyecto está en `unity/` y usa Unity 6000.3.3f1 con el *render pipeline* integrado.
La interfaz está hecha con UI Toolkit.

## Puesta en marcha

1. `scripts/build.sh` compila el motor y copia:
   - `libcellengine.so` → `unity/Assets/Plugins/x86_64/`; su `.meta` lo habilita para el editor
     y para Linux64;
   - `data/hepatocyte.json` → `unity/Assets/StreamingAssets/`.
2. Abre `unity/` en Unity Hub. La primera importación tarda unos minutos.
3. Ejecuta **Cell ▸ Generar modelos 3D (prefab)**. Esto guarda:
   - las mallas en `Assets/Resources/Models/Meshes/`;
   - los materiales en `Assets/Resources/Models/Materials/`;
   - el prefab en `Assets/Resources/Models/Hepatocito.prefab`.

   Desde ese momento los modelos son recursos normales de Unity: se pueden abrir, retocar en el
   editor y reemplazar por modelos propios (por ejemplo, de Blender), siempre que conserven los
   componentes `OrganelleTag` y `AnchorPoint`.
4. Ejecuta **Cell ▸ Crear escena principal**, que crea `Assets/Scenes/Hepatocito.unity`, y pulsa
   *Play*.
5. Ejecuta **Cell ▸ Compilar para Linux**, que genera `unity/Build/Linux/Hepatocito.x86_64`, o
   **Cell ▸ Compilar para Windows**, que genera `unity/Build/Windows/Hepatocito.exe`. El de
   Windows necesita antes `scripts/build_windows.sh`, ver el README.
   - **Plugins:** el motor está en dos versiones dentro de `Assets/Plugins/x86_64/`:
     `libcellengine.so`, para el editor y los ejecutables de Linux, y `cellengine.dll`, solo para
     Windows x64. Los `.meta` asignan cada una a su plataforma, y `DllImport("cellengine")`
     carga la que corresponde.

> **Licencia:** el modo batch (`-batchmode -executeMethod …`) necesita una licencia de Unity
> activada. Abre Unity Hub, inicia sesión y activa la licencia *Personal* en
> *Preferencias ▸ Licencias* (si no, Unity devuelve «No valid Unity Editor license found»).
>
> - **Inicio de sesión:** en el Hub de Flatpak no uses «Iniciar sesión con Google». La ventana
>   incrustada bloquea el paso de contraseña de Google y se queda congelada. Entra con correo y
>   contraseña de Unity; si la cuenta se creó con Google, crea antes una contraseña en id.unity.com.
> - **Licencia fuera del Flatpak:** el Hub de Flatpak guarda la licencia en
>   `~/.var/app/com.unity.UnityHub/config/unity3d/Unity/licenses/`. Para usar el editor desde la
>   terminal, copia `UnityEntitlementLicense.xml` a `~/.config/unity3d/Unity/licenses/`.

Si no existe el prefab, `CellApp` construye la célula proceduralmente en tiempo de ejecución,
así que la aplicación funciona igual.

## Scripts (`Assets/Scripts/`)

| Archivo | Función |
|---|---|
| `Engine/CellNative.cs` | Declaraciones `DllImport("cellengine")` de la API C; cadenas UTF-8 |
| `Engine/CellEngine.cs` | Envoltorio gestionado (`IDisposable`) del manejador del motor |
| `Engine/MiniJson.cs` | Analizador JSON mínimo para `cell_describe()` |
| `Engine/ModelInfo.cs` | Descripción inmutable del modelo: especies, reacciones, rutas, orgánulos, canales, escenarios |
| `Simulation/SimulationRunner.cs` | Hilo de simulación, cola de órdenes, doble búfer de instantáneas, historial en anillo |
| `World/ProceduralMeshes.cs` | Icoesfera con ruido, caja redondeada, cápsula, crestas, tubos, cisternas, casquetes |
| `World/CellBuilder.cs` | Anatomía del hepatocito (ver abajo) |
| `World/CellMaterials.cs` | Materiales a partir de los sombreadores de `Resources/Shaders` |
| `World/OrganelleTag.cs`, `AnchorPoint.cs`, `CellRoot.cs` | Etiquetas de selección y anclajes de partículas |
| `World/FluxParticleSystem.cs` | Partículas de flujo en GPU (compute shader) |
| `World/GlycogenRenderer.cs` | Rosetas de glucógeno instanciadas |
| `World/CellVisuals.cs` | Estado metabólico → brillo, tinte y tamaño de los orgánulos |
| `World/OrbitCamera.cs` | Cámara orbital y vuelo a un orgánulo |
| `UI/CellUI.cs` | Interfaz completa (paneles, pestañas, fichas de enzima y metabolito, vista de enfoque) |
| `UI/PathwayView.cs` | Diagrama 2D de ruta (Painter2D): bandas de compartimentos, bicapas, pasos enzimáticos, cosustratos, vitaminas, H⁺, zoom y desplazamiento; utilidades de formato |
| `UI/PathwayGraph.cs` | Grafo de una ruta (nodos, aristas por paso enzimático, compartimentos) común al 2D y al 3D |
| `UI/Stage3DView.cs` | Vista 3D de la ruta: imagen de la cámara propia, etiquetas proyectadas, enzimas numeradas y leyenda |
| `World/PathwayStage.cs` | Escena 3D de la ruta: compartimentos, bicapas lipídicas, proteínas, tubos, partículas de flujo, arcos de cofactores y corrientes de H⁺ |
| `Engine/Didactic.cs` | Carga la capa didáctica `biochem.json` (StreamingAssets) |
| `UI/DiagramExporter.cs` | Exporta los diagramas de todas las rutas a PNG a su tamaño natural (`-cellExportDiagrams`) |
| `Engine/StructureLibrary.cs` | Carga las estructuras químicas (`Resources/Structures`) y su índice |
| `Editor/StructureTextureImporter.cs` | Ajustes de importación de las imágenes de estructuras |
| `UI/TimeSeriesChart.cs` | Gráfica temporal multiserie con autoescala |
| `CellApp.cs` | Arranque: monta motor, célula, luces, cámara e interfaz; selección por raycast |
| `Editor/CellProjectSetup.cs` | Menú «Cell» y entrada batch |

### Sombreadores (`Assets/Resources/Shaders/`)

| Archivo | Función |
|---|---|
| `CellOrganelle.shader` | Superficie Standard (PBR) + luz de borde + emisión que late con `_Activity` |
| `CellMembrane.shader` | Membranas translúcidas con opacidad Fresnel y tinte de actividad |
| `FluxParticles.compute` | Mueve cada partícula por una Bézier cuadrática entre dos anclajes, en el sentido del flujo, con agitación térmica; visibles = ⌊activo⌋ por canal |
| `FluxParticle.shader` | Quads orientados a la cámara generados desde `SV_VertexID` (sin malla), mezcla aditiva |

## Anatomía 3D (escala 1 unidad = 1 µm)

| Orgánulo | Representación |
|---|---|
| Membrana plasmática | Célula poliédrica de 26 × 20 × 22 µm. Cara sinusoidal (−X) con ~320 microvellosidades |
| Sinusoide | Capilar de 6,4 µm de diámetro junto a la cara sinusoidal |
| Canalículo biliar | Tubo de 1,8 µm en la cara lateral (+X) |
| Núcleo | Envoltura translúcida de 8,6 µm con nucléolo y cromatina |
| Retículo rugoso | 9 láminas concéntricas alrededor del núcleo con ~1300 ribosomas |
| Retículo liso | 14 túbulos aleatorios en la zona sinusoidal, entre el glucógeno |
| Golgi | 6 cisternas curvas apiladas con vesículas, junto al canalículo |
| Mitocondrias | 80 cápsulas translúcidas con crestas internas emisivas |
| Gotas lipídicas | 7. Su tamaño ∝ TAG^(1/3) |
| Peroxisomas y lisosomas | 28 y 10. Los lisosomas están cerca del polo biliar |
| Glucógeno | Hasta 5000 rosetas en 10 nubes. Su número ∝ concentración |

**Anclajes de partículas:** `sinusoide`, `citosol`, `mitocondria` (uno por mitocondria),
`nucleo`, `rel`, `golgi`, `gotas`, `glucogeno` y `canaliculo`. Los canales del JSON los unen;
por ejemplo, glucosa sinusoide→citosol (GLUT2), piruvato citosol→mitocondria (MPC) y VLDL
Golgi→sinusoide.

## Guía de la interfaz

**Panel izquierdo:**

- **Tiempo:** pausa o continuar (también con la barra espaciadora), reiniciar el escenario y
  velocidad de 1 s a 2,8 h simuladas por segundo (escala logarítmica).
- **Escenario:** 17 estados fisiológicos y patológicos, con su descripción.
- **Hormonas y parámetros:** insulina, glucagón, páncreas automático, demanda de ATP,
  desacoplante, estrés oxidativo e inducción de CYP2E1.
- **Orgánulo:**
  - clic en la célula: nombre, función y rutas del orgánulo, y se abre la **vista de enfoque**
    (abajo);
  - «Acercar» vuelve a volar hasta él; «Vista general» (o la tecla Inicio) vuelve a la célula
    completa y cierra el enfoque.
- **Indicadores:** salida de glucosa, glucógeno, ATP/ADP, carga energética, ΔΨ, O₂, cetonas,
  NADH/NAD⁺, lipogénesis y urea.

**Vista de enfoque (al hacer clic en un orgánulo):**

- La cámara vuela hasta el orgánulo pulsado y lo deja a la izquierda de la pantalla. Se ocultan
  los orgánulos pequeños que quedan entre la cámara y él.
- A su derecha se abre un panel con la ruta principal del orgánulo en tarjetas grandes, con la
  estructura química de cada metabolito. Una línea con un círculo pulsante une el panel con el
  orgánulo en 3D.
- Los botones de la cabecera cambian entre las rutas del orgánulo. En la mitocondria:
  PDH y Krebs, fosforilación oxidativa, β-oxidación, cetogénesis, urea y lanzaderas.
- Clic en un metabolito: su ficha. Clic en una enzima: su ficha de cinética en el panel derecho.
- **Esc** o ✕ cierra el panel.
- Para abrirlo al arrancar (demostraciones):
  `./Hepatocito.x86_64 -cellFocus mitocondria [id_de_ruta]`.

**Estructuras químicas:**

- Los SMILES de los 74 compuestos están en `data/structures.json`, con la forma iónica
  predominante a pH 7 y los azúcares en su forma cíclica, como en las figuras del Lehninger.
- **Grupos abreviados:** se dibujan en naranja (S‑CoA, ADP‑ribosa del NAD, cola isoprenoide de
  la ubiquinona, R₁–R₃ de los triacilgliceroles, cadenas del glucógeno).
- **Generación:** `scripts/structures.py` las dibuja con RDKit en `Resources/Structures/*.png`,
  con trazos claros sobre fondo transparente y recortadas a su contenido. También escribe el
  índice especie → estructura y fórmula.
  - Requiere `pip install rdkit pillow`, mejor en un entorno virtual.
  - Para añadir o cambiar una molécula: editar el JSON y volver a ejecutar el script.
- **Especies sin estructura** (ΔΨ, AMPc‑PKA, programas génicos): la tarjeta muestra su símbolo.
- `Editor/StructureTextureImporter.cs` importa las imágenes sin compresión, con alfa limpio.

**Paneles ocultables:** los botones « y » de la cabecera de cada panel lateral lo ocultan y
dejan una franja estrecha con el botón para volver a mostrarlo. Así la célula 3D o la vista de
presentación ocupan toda la pantalla.

**Vista de presentación (rutas en 2D y 3D):**

- Se abre con «Ampliar 2D» o «Ver en 3D» bajo el selector de ruta, o al pulsar un orgánulo.
- Botones: **2D / 3D**, **− / +** (zoom), **Ver todo / Ajustar al ancho**, **Girar** (giro
  automático en 3D), **Pantalla completa / Restaurar** (también la tecla F) y **×** (Esc).
- **2D:** los compartimentos son franjas (sangre arriba, matriz abajo) separadas por bicapas;
  los transportadores son cajas violetas sobre la membrana; cada flecha lleva su enzima, sus
  insignias de vitaminas (B1, B2, B3, B5, B6, B7, C) y una etiqueta naranja con los
  cosustratos que entran y los coproductos que salen; los complejos respiratorios muestran los
  H⁺ bombeados. La rueda acerca hacia el punto bajo el cursor, arrastrar desplaza en los dos
  ejes y Mayús + rueda sube y baja.
- **3D:** la ruta dentro de su compartimento, con las proteínas de membrana atravesando la
  bicapa, partículas que avanzan en el sentido del flujo, arcos de cofactores que salen del plano
  y corrientes de protones. Las enzimas son números; la leyenda de la izquierda da su nombre,
  cofactores y vitaminas. Arrastrar gira, el botón derecho desplaza y la rueda acerca hacia el
  punto bajo el cursor.
- **Enlaces entre rutas:** bajo un compuesto que sigue en otra ruta aparece «continúa en …» (y
  bajo un sustrato inicial, «procede de …»); la insignia «↔ n» despliega todas las rutas que lo
  comparten. Al pulsar una se abre esa ruta con el compuesto resaltado y centrado, y su ficha en
  el panel derecho; «← Volver» regresa a la anterior. Una ruta «continúa» en otra si esta tiene
  una reacción propia que consume el compuesto y no comparte con ella la mitad de sus reacciones
  (así no se enlazan, por ejemplo, glucólisis y gluconeogénesis en cada intermediario).
- Para abrirla al arrancar: `-cellPresent <id_de_ruta> 2d|3d [-cellFitAll]`.

**Panel derecho, pestaña Ruta:**

- Selector de las 17 rutas, su descripción y su **ecuación global**.
- **Ocurre en:** los orgánulos donde transcurre la ruta. En la célula se iluminan y un anillo
  amarillo con su nombre los señala (con una línea hasta el panel durante unos segundos o al
  pasar el ratón por la fila). Un clic en un lugar acerca la cámara hasta él y abre la ruta a su
  lado. Si ninguno se ve al elegir la ruta, la cámara vuelve a la vista general.
- Cada ficha empieza con «↑ Ver la ruta completa», que sube al diagrama.
- Diagrama animado:
  - nodo = tarjeta con la estructura del metabolito, su nombre y su concentración (sufijo ᵐ en
    la matriz, ˢ en la sangre);
  - flecha = reacción: grosor ∝ log|flujo|, color = ΔG, puntos en el sentido neto;
  - escalas horizontal y vertical independientes: el ancho lo fija el panel y la altura crece
    lo necesario para que no se solapen las tarjetas.
- Clic en un metabolito: su ficha, con la estructura grande, la fórmula, el compartimento, la
  concentración en vivo, las reacciones en que participa y el botón «Graficar en el tiempo».
- Clic en una enzima: abre su ficha:
  - nombre, gen y EC;
  - ecuación balanceada, con «Consume», «Produce», «Cofactores», «Vitaminas» y «Protones»;
  - pasos enzimáticos de las reacciones agrupadas (β-oxidación, FAS, colesterol…), cada uno
    con su ecuación y sus vitaminas;
  - nota bioquímica;
  - flujo y ΔG en vivo;
  - ΔG°' y V_max;
  - activadores, inhibidores y control hormonal;
  - referencia al Lehninger;
  - deslizador de actividad, de deficiencia total a ×5;
  - botón **Control de flujo**: calcula los coeficientes C^J_E de todas las enzimas sobre esa
    reacción.
- Al seleccionar una ruta se resaltan sus canales de partículas en 3D.

**Panel derecho, otras pestañas:**

- **Gráficas:** hasta 5 series (observables o especies), con preajustes Glucosa, Energía, Redox,
  Lípidos y Nitrógeno. Clic en la leyenda para quitar una serie.
- **Observables:** las 30 salidas del modelo y las 8 señales.
- **Ayuda:** controles y significado visual.

**Controles 3D:**

| Acción | Control |
|---|---|
| Girar | Botón derecho, o Alt + izquierdo |
| Acercar | Rueda |
| Desplazar | Botón central |
| Vista general | Inicio |
| Seleccionar | Clic izquierdo |

La cámara gira sola hasta la primera interacción y de nuevo tras un minuto sin usarla.

## Comprobaciones realizadas

**Con el editor (modo batch):**

- Los scripts compilan sin errores.
- Se generan el prefab (16 mallas y 16 materiales) y la escena.
- El reproductor Linux compila: 85 MB, 0 errores.

**En ejecución** (Intel Iris Xe, OpenGL Mesa):

- ~60 fps con ~5800 partículas de flujo en la GPU.
- El integrador tarda ~1,5 ms por paso en su hilo.
- El modelo se carga desde el prefab.

**Antes de tener licencia,** fuera del editor:

- **Compilación:** todos los scripts compilan con `dotnet build` contra los ensamblados de Unity
  6000.3.3f1 (`Editor/Data/Managed/UnityEngine/*.dll`), con 0 errores y 0 advertencias.
- **Interoperabilidad:** un programa de consola .NET 8 con `CellNative`, `CellEngine` y
  `MiniJson` carga `libcellengine.so`:
  - lee la descripción (112 especies, 109 reacciones, 16 rutas, 18 canales y 30 observables);
  - simula 4 h de ayuno en 220 ms;
  - cambia factores enzimáticos;
  - recibe correctamente los mensajes de error.

Tras ver la primera ejecución se corrigieron tres problemas visuales:

- **Diagramas:** los nodos se superponían en las rutas largas. Ahora la altura se adapta para
  que no se solapen y el panel se desplaza.
- **Desplegables:** su texto tenía poco contraste.
- **Microvellosidades:** eran demasiado gruesas y opacas.
