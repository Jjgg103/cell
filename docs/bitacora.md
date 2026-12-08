# Bitácora del desarrollo

Registro del proceso: decisiones de diseño, problemas encontrados y cómo se resolvieron.

## 0. Punto de partida

- **Encargo:** simular un hepatocito con sus rutas bioquímicas. El requisito era basarse en el
  Lehninger, con un motor en C++, modelos e interfaz en Unity (C#), gráficos fluidos en la GPU
  y todo documentado.
- **Material de partida:** la «base conceptual» de Canva enlazada en el encargo
  (`canva.link/mdm96cp9bhjaa58`) **no fue accesible**: devuelve 403 porque requiere iniciar
  sesión. Por eso el diseño se basó en el Lehninger. Si se comparte el contenido, conviene
  contrastar el alcance del modelo con ese material.
- **Entorno:** Linux, Unity 6000.3.3f1 (módulos Linux y WebGL), GPU Intel Iris Xe, g++,
  CMake 3.21, .NET 8 y Python con scipy.

## 1. Diseño

| Decisión | Motivo |
|---|---|
| Modelo declarativo en JSON | Separar la bioquímica (editable y citable) del código; el motor no tiene rutas cableadas |
| Ley modular reversible con Haldane | Todas las reacciones reversibles obedecen la 2.ª ley por construcción; ΔG coherente con los flujos |
| ΔΨ como variable de estado | Reproduce el control respiratorio, los desacoplantes y la hipoxia sin reglas ad hoc |
| Señalización mínima pero dinámica (AMPc, φ, programas génicos) | Las respuestas a la insulina y al glucagón emergen en lugar de imponerse por escenario |
| Integrador implícito propio (Rosenbrock) | Sistema rígido (ms a horas); sin dependencias externas |
| API C + P/Invoke | Interoperabilidad simple y estable con Unity (y con Python o WebAssembly) |
| Motor en hilo propio + doble búfer | El render nunca espera al integrador |
| Partículas en compute shader, glucógeno instanciado | Decenas de miles de objetos con un puñado de llamadas de dibujo |
| Geometría procedural, guardada como prefab desde el editor | Modelos 3D reproducibles y editables como recursos de Unity |

## 2. Motor C++: problemas y soluciones

1. **Compilación.** Faltaba `#include <string>` en `solver.hpp`.
2. **Integración muy lenta** (pasos de ~2 ms, miles de rechazos).
   - **Causa:** la LU aplicaba los intercambios de filas del pivoteo intercalados con la
     sustitución hacia adelante. Así se permutaba un vector ya parcialmente resuelto.
   - **Verificación:** una prueba aislada daba un error de ‖Ax − b‖ = 4,9.
   - **Solución:** aplicar toda la permutación antes de sustituir. El error bajó a 1,5·10⁻¹⁵ y
     2 h simuladas pasaron a tardar ~0,2 s.
3. **Colapso energético en el estado alimentado.**
   - **Causa:** el glicerol-3-fosfato atrapaba el fosfato y el malato se acumulaba en la matriz.
   - **Solución:** se añadieron el transportador de fosfato mitocondrial (PIC), el de
     dicarboxilatos (DIC) y el de fosfato de la membrana plasmática (PI_T). El glucógeno pasó a
     ser un «polímero» de actividad constante y se corrigió la K'eq de la GPD1 (Williamson).
4. **El ajuste manual de V_max no convergía.** Con más de 100 reacciones acopladas, cada cambio
   rompía otro balance. Se sustituyó por la **calibración sistemática** (ver
   [calibracion.md](calibracion.md)).

## 3. Calibración: problemas y soluciones

1. **`scripts/inspect.py` tapaba el módulo estándar `inspect`** y rompía scipy. Se renombró a
   `flux_report.py`.
2. **Infactibilidades del programa lineal.** Las concentraciones de referencia imponían signos
   termodinámicos incompatibles con los balances. El diagnóstico con holguras señaló la especie
   en cada caso:

   | Problema | Solución |
   |---|---|
   | Aconitasa | Isocitrato a 1,5 µM |
   | Adenilato quinasa | Reequilibrar ATP/ADP/AMP |
   | Glutamato-aspartato (GOT2 invertida) | Glutamato mitocondrial alto, oxalacetato mitocondrial en µM o menos |
   | Tiolasa | Acetoacetil-CoA en µM o menos |
   | LDH y GPD | K'eq de Williamson |
   | Objetivos de exportación incompatibles en masa | Salida de glucosa 0,45 µmol/g/min y urea 0,12 µmol/g/min |

3. **HiGHS devolvía soluciones con holguras falsas** cuando el problema era factible. Ahora se
   resuelve primero el problema estricto, sin holguras, y solo si falla se diagnostica con ellas.
4. **El estado de referencia calibrado no era estacionario:** en 40 min de simulación el ATP
   bajaba de 3 a 0,002 mM.
   - **Causa:** las reacciones con flujo 0 en la solución conservaban su V_max anterior aunque
     su velocidad en la referencia no fuera nula. Por ejemplo, la MDH2 producía
     dOAA/dt = −158 mM/s.
   - **Solución:** se añadieron flujos mínimos en toda reacción activa y se detectó qué mínimo
     concreto impedía la solución (la síntesis de nucleótidos). Desde entonces el estado es
     estacionario y estable.
5. **Enzimas sin capacidad de reserva.** Algunas trabajaban a V_max/v ≈ 1 en la referencia
   (FATP, ATP sintasa, CIII+IV, β-oxidación…), y en el ayuno el sistema se colapsaba.
   - Se aumentaron las K_m irreales y se añadió retroinhibición fisiológica:
     - palmitoil-CoA sobre CPT1 y ACSL;
     - NADH/NAD⁺ sobre ALDH2;
     - carbamoil-fosfato sobre CPS1.
   - El informe de calibración muestra ahora la «reserva» de cada enzima.
6. **Enolasa.** Con el ΔG°' = 7,5 kJ/mol de la tabla 14-2 del Lehninger, el 3-fosfoglicerato se
   acumulaba en el estado alimentado y atrapaba fosfato. Se usa ΔG°' = 1,8 kJ/mol (Berg et al.),
   coherente con los cocientes PEP/2PG medidos en el hígado. La decisión queda anotada en la
   reacción.
7. **Reacciones rápidas lejos del equilibrio.** La calibración les daba V_max diminutas. Se
   escribió `adjust_reference.py`, que corrige las concentraciones por mínimos cuadrados en
   ln c para que las reacciones de equilibrio rápido tengan |ΔG| ≈ 0,5 kJ/mol.
   - En una primera versión tomaba los sentidos de los flujos de soluciones no factibles e
     **invirtió la ALT**: fabricaba alanina en lugar de consumirla.
   - **Solución:** los sentidos fisiológicos se fijan en `calibration.json`.
8. **Ajustes fisiológicos posteriores**, comprobados escenario a escenario:
   - **Estado alimentado sin acumulación de glucógeno:**
     - inhibición cooperativa de la fosforilasa por glucosa (sensor de glucosa);
     - activación de la glucoquinasa por glucosa (liberación de la GKRP);
     - inhibición cooperativa de la FBPasa-1 por F2,6BP;
     - represión transcripcional más fuerte de la G6Pasa;
     - activación de la glucógeno sintasa por insulina;
     - más ciclo GK/G6Pasa y glucógeno sintasa/fosforilasa en la referencia.
   - **Acumulación de piruvato en el estado alimentado:** flujo mínimo de la PDH en la referencia.
   - **Estatina:** el HMG-CoA secuestraba la CoA citosólica. Se añadió retroinhibición de la
     HMGCS1 por su producto.
   - **Fructosa:** el colapso total por atrapamiento de fosfato venía de que el transporte de
     fosfato desde la sangre tenía V_max ≈ 0, porque estaba en equilibrio en la referencia. Se
     fijaron capacidades fisiológicas para PI_T y la fructólisis.
   - **Hipoxia y desacoplante:** los valores de los escenarios se ajustaron a efectos fisiológicos
     (O₂ ≈ 20 µM, desacoplante ×4). Antes había un efecto nulo en la hipoxia y un colapso total
     con el desacoplante.
   - **Déficit de OTC:** actividad residual del 1 %.

Resultado: las 767 comprobaciones de `cell_tests` pasan (conservación, 2.ª ley, API C y 10
escenarios fisiológicos).

## 4. Unity: problemas y soluciones

1. **Licencia en modo batch.** `Unity -batchmode` responde «No valid Unity Editor license
   found», así que no se pudo ejecutar el editor desde la terminal.
   - Para verificar el código C# se usó `dotnet build` contra los ensamblados de Unity 6000.3.3f1
     (`Editor/Data/Managed/UnityEngine/*.dll` y módulos de UnityEditor). El resultado fue 0
     errores y 0 advertencias.
   - La interoperabilidad se probó con un programa de consola .NET que carga
     `libcellengine.so` real.
   - **Inicio de sesión:** el Hub (Flatpak) se quedaba congelado al iniciar sesión con Google.
     Su registro mostraba `blocked navigation to: accounts.google.com/v3/signin/challenge/pwd`:
     la ventana incrustada no admite el paso de contraseña de Google. Se resolvió entrando con
     correo y contraseña de Unity.
   - **Licencia en la terminal:** el editor lanzado desde la terminal, fuera del Flatpak, no
     encontraba la licencia, que el Flatpak guarda en `~/.var/app/…`. Se copió a
     `~/.config/unity3d/Unity/licenses/`. Desde entonces el modo batch genera el prefab y la
     escena y compila el reproductor (0 errores), que corre a ~60 fps.
2. **Un MonoBehaviour por archivo.** Unity solo serializa un MonoBehaviour en un prefab si el
   archivo lleva su nombre, así que se separaron `OrganelleTag`, `AnchorPoint` y `CellRoot`.
3. **`TimeSeriesChart.Clear()` ocultaba `VisualElement.Clear()`.** Habría roto la jerarquía de la
   UI. Se renombró a `ClearSeries()`.
4. **Propiedad `_Activity` instanciada.** Con `RenderMeshInstanced` y un `MaterialPropertyBlock`
   escalar, una propiedad por instancia habría quedado sin definir. Se convirtió en uniforme
   común.
5. **Lectura concurrente del estado.** Leer la instantánea «front» sin copiarla permitía que el
   hilo de simulación la reutilizara como «back» mientras se leía. Ahora `CopyLatest()` copia
   bajo el mismo candado del intercambio.
6. **`DropdownField` con índice −1** en el constructor (selector «añadir serie») podía lanzar una
   excepción. Ahora se crea sin valor y se asignan las opciones después.

## 5. Estructuras químicas y vista de enfoque

- **Petición:** ver las estructuras químicas en las rutas y que, al seleccionar un orgánulo (p. ej.
  una mitocondria), la cámara se acerque y se muestre su ruta con las estructuras.
- **Estructuras:** 74 compuestos en SMILES (`data/structures.json`), dibujados con RDKit en un
  entorno virtual aparte para no tocar el Python del sistema.
  - Los grupos grandes se abrevian con átomos comodín rotulados (S‑CoA, ADP‑ribosa…).
  - Las etiquetas con subíndices Unicode (R₁, (Glc)ₙ) se convierten al marcado `<sub>` de RDKit.
  - El signo ′ no existe en la fuente de RDKit; se usa un apóstrofo.
- **Problemas visibles en las capturas y su solución:**
  1. **Tarjetas superpuestas** en el panel de enfoque, más estrecho. La escala uniforme se
     sustituyó por escalas X e Y independientes, calculadas con el ancho real del panel. La
     altura se calcula para que cada par de tarjetas que se solapa en x quede separado en y.
  2. **Estructuras diminutas** en las tarjetas. Ahora se dibujan con trazo más grueso y longitud
     de enlace fija, y se recortan a su contenido.
  3. **El fondo del panel de enfoque dejaba ver la escena** pese a su alfa de 0,95. Los
     materiales emisivos HDR superan 1, así que basta un 5 % para que se vean. El panel pasó a
     ser opaco.
  4. **Otros orgánulos tapaban la mitocondria enfocada.** Cada fotograma se ocultan los objetos
     pequeños cuya caja corta el segmento cámara–orgánulo.
  5. **La ficha del metabolito quedaba fuera de la vista.** El panel derecho se desplaza solo
     hasta ella.
  6. **Etiquetas de enzima encima de las tarjetas.** La «PC» del ciclo de Krebs tapaba el
     acetil-CoA, porque el punto medio de piruvato → oxalacetato cae sobre esa tarjeta.
     `PathwayView.PlaceEnzymeLabels()` prueba posiciones a lo largo de la flecha y a sus lados, y
     elige la primera que no choca con tarjetas ni con otras etiquetas. Las recoloca al conocerse
     su ancho real.
- **Verificación:** compilación del reproductor con 0 errores y capturas automáticas
  (`-cellFocus mitocondria` y un clic simulado con xdotool). El rendimiento se mantiene a
  60 fps.

## 6. Ejecutable de Windows

- **Evaluación:** Python no afecta, porque solo prepara datos y no va dentro del ejecutable.
  Hacían falta dos cosas:
  1. el motor compilado como DLL de Windows;
  2. el módulo de Unity para compilar en Windows.
- **Motor:**
  - Se compila de forma cruzada con MinGW‑w64 (`engine/toolchain-mingw64.cmake`,
    `scripts/build_windows.sh`).
  - Problemas encontrados:
    1. La macro `CELL_API` comprobaba `_WIN32` antes que `CELL_STATIC_BUILD`. Las pruebas y
       `cell_cli` se enlazan estáticamente, pero sus funciones se marcaban como `dllimport` y
       salían advertencias. Ahora se comprueba primero la compilación estática.
    2. La DLL dependía de `libstdc++-6.dll` y `libgcc_s_seh-1.dll`, que no existen en un Windows
       normal. Se enlazan estáticamente (`-static`), y la DLL queda dependiendo solo de
       `KERNEL32` y `msvcrt`. Se quitó el prefijo `lib`, así que el archivo se llama
       `cellengine.dll`.
  - **Resultado:** las 767 comprobaciones pasan bajo Wine y la DLL exporta las 26 funciones,
    las mismas que la `.so`.
- **Unity:** el módulo *Windows Build Support (Mono)* se instaló con la línea de comandos del Hub
  (`--headless install-modules -m windows-mono`). Se añadieron el menú **Cell ▸ Compilar para
  Windows** y la opción batch `-cellBuildWindows`.
- **Prueba con Wine** (Direct3D 11 traducido a Vulkan, 60 fps): el motor carga, y la vista de
  enfoque, las estructuras y las fichas funcionan.
  - La fuente no tiene los símbolos ✕, ❚❚, ▶, 📖 ni ∝, y en Windows salían como cuadros
    vacíos. Se sustituyeron por ×, texto o «~».

## 6 bis. Revisión de diciembre de 2026

Observaciones de la revisión y respuesta:

- **Flujos poco claros (fosforilación oxidativa) y rutas mal distribuidas.** Los diagramas se
  rehicieron por compartimentos: cada ruta tiene en `data/biochem.json` una disposición en
  franjas (sangre, citosol, espacio intermembrana, membrana interna, matriz) con bicapas
  dibujadas. Los ciclos son anillos y los complejos respiratorios están sobre la membrana con
  sus H⁺.
- **Diagramas pequeños y nombres cortados.** La vista de presentación ocupa toda la pantalla,
  tiene zoom y las etiquetas de enzima ajustan el texto en varias líneas. Se colocan buscando
  un hueco libre.
- **No se podía desplazar el panel derecho.** La rueda se gestiona en la fase de captura, con un
  paso mayor, y las barras de desplazamiento son oscuras y siempre visibles.
- **Cofactores, coproductos y vitaminas.** La capa didáctica describe las 123 reacciones con su
  ecuación balanceada (Lehninger). Para las agrupadas, el motor mantiene una sola reacción
  cinética, pero se dibujan y explican todos sus pasos enzimáticos.
- **Conexión entre rutas.** Cada metabolito muestra «↔ n» con las rutas que lo comparten, y su
  ficha permite saltar a ellas. El informe incluye un mapa y la tabla de metabolitos nudo.
- **Lanzaderas y compuestos aislados.** Se rediseñó la ruta: malato–aspartato a la izquierda y
  glicerol-3-P a la derecha, a ambos lados de la membrana interna. Los nodos sin reacción en la
  ruta ya no se dibujan.
- **Catabolismo de proteínas.** Nueva ruta con proteólisis y seis aminoácidos (alanina,
  aspartato, glutamato, serina, fenilalanina/tirosina y leucina), dos escenarios nuevos
  (fenilcetonuria, jarabe de arce) y recalibración.
- **Visión 3D, paneles minimizables y contraste** (propuestas propias). Se añadieron la escena 3D
  de cada ruta (`PathwayStage`, cámara propia en una RenderTexture), los botones « » para ocultar
  paneles y un panel derecho opaco con texto más claro.
- **Informe detallado.** `docs/informe/informe.pdf` (LaTeX, ~90 páginas). Las tablas se generan
  desde los datos del modelo y las figuras se exportan desde la propia aplicación.

Problemas encontrados:

- **Fuente de la interfaz.** Inter no tiene ⇌, ⇄ ni ▶; se sustituyen al mostrarlos por ⟷ y ↔
  (`Format.Ui`).
- **Material de partículas destruido.** El material de las partículas 3D se destruía al
  reconstruir la escena (excepción por material nulo). Ahora queda fuera de la lista de objetos
  desechables.
- **Etiquetas 3D solapadas.** Se colocan por prioridad, evitando colisiones en pantalla. Las
  enzimas se sustituyeron por insignias numeradas con leyenda.
- **Figuras del informe.** Las capturas de pantalla limitaban la resolución. Ahora cada diagrama
  se dibuja en un panel de UI Toolkit con `targetTexture` a su tamaño natural (escala 2).

## 6 ter. Segunda revisión de diciembre de 2026

- **Zoom hacia el cursor.** La rueda acerca hacia el punto señalado en la célula (`OrbitCamera`:
  objetivo y cámara se escalan respecto al punto que da un rayo, prefiriendo los orgánulos
  internos a la membrana), en la escena 3D de una ruta (`PathwayStage.ZoomAt`, plano del
  diagrama) y en el diagrama 2D (`PathwayView.ZoomAround`). La vista ampliada 2D ya no usa un
  ScrollView: el diagrama se mueve dentro de su marco en los dos ejes.
- **Panel derecho bloqueado tras pulsar un compuesto.** `ScrollView.ScrollTo` dejaba el panel
  abajo, sin poder volver a subir ni con la rueda ni con la barra. El desplazamiento se calcula a
  mano (`ScrollToElement`, `scrollOffset` limitado al contenido) y cada ficha tiene «↑ Ver la
  ruta completa».
- **De la ruta al orgánulo.** Al elegir una ruta se iluminan sus orgánulos y se señalan en la
  célula (fila «Ocurre en» y anillos), en sentido inverso a pulsar un orgánulo.
- **Enlaces entre ciclos.** «continúa en» / «procede de» bajo los compuestos y menú en «↔ n»;
  llevan a la otra ruta con el compuesto resaltado, con historial («← Volver»).

## 7. Trabajo futuro

- Ver la aplicación en el editor (aspecto, rendimiento de la GPU Intel, disposición de la UI) y
  ajustar colores y escalas.
- Mejorar la cetogénesis en la diabetes T1 (lipólisis periférica, equilibrio ácido-base) y la
  velocidad de síntesis de glucógeno en el estado alimentado.
- Añadir rutas: aminoácidos que entran por succinil-CoA (valina, isoleucina, metionina,
  treonina), hemo, bilirrubina y ácidos biliares, gluconeogénesis desde propionato y glutatión.
- Compilar el motor a WebAssembly (el módulo WebGL de Unity está instalado).
