# Cell — simulador bioquímico de un hepatocito

Simulación del metabolismo de un **hepatocito** (célula del parénquima hepático) con sus rutas
bioquímicas principales, fundamentada en *Lehninger. Principios de Bioquímica* (Nelson y Cox).
El proyecto tiene tres capas:

1. **Motor biofisicoquímico en C++** (`engine/`). Es un sistema de 127 especies y 123 reacciones
   en 3 compartimentos (sangre portal, citosol y matriz mitocondrial). Incluye:
   - cinética modular reversible y termodinámica de cada reacción (ΔG = ΔG°' + RT ln Q);
   - potencial de membrana mitocondrial dinámico;
   - regulación alostérica, hormonal (insulina, glucagón, PKA, AMPK) y transcripcional;
   - un integrador implícito de Rosenbrock.

   Se distribuye como biblioteca compartida con API C (`libcellengine.so`).
2. **Modelo de datos** (`data/hepatocyte.json`): especies, reacciones con su referencia al
   Lehninger, 17 rutas, orgánulos, canales de tráfico 3D y 17 escenarios fisiológicos y
   patológicos. La **capa didáctica** (`data/biochem.json`) añade, sin afectar al motor, la
   química completa de cada reacción: ecuación balanceada, cosustratos y coproductos,
   cofactores, vitaminas, protones bombeados, pasos enzimáticos de las reacciones agrupadas y la
   disposición de cada ruta por compartimentos.
3. **Aplicación Unity** (`unity/`, Unity 6000.3, C#). Carga el motor por P/Invoke y lo ejecuta
   en un hilo propio. Ofrece:
   - un modelo 3D procedural de la célula y sus orgánulos;
   - partículas de flujo metabólico calculadas en la GPU (compute shader + dibujo procedural);
   - gránulos de glucógeno instanciados;
   - una interfaz UI Toolkit para estudiar cada ruta: diagramas animados por compartimentos
     (sangre, citosol, espacio intermembrana, membrana, matriz) coloreados por ΔG, con
     cofactores, vitaminas y H⁺; una **escena 3D de cada ruta** dentro de su orgánulo; una vista
     de presentación a pantalla completa; ficha de cada enzima, deficiencias enzimáticas,
     análisis de control metabólico y gráficas temporales.
4. **Informe** (`docs/informe/informe.pdf`, LaTeX): cada ruta explicada en detalle, con tablas
   generadas a partir de los mismos datos del simulador, figuras de los diagramas y resultados
   de todos los escenarios.

```
cell/
├── engine/            Motor C++17 (CMake): biblioteca, CLI y pruebas
│   ├── include/cell/  json.hpp, model.hpp, solver.hpp, simulator.hpp, cell_api.h
│   ├── src/           Implementación
│   ├── apps/          cell_cli (línea de órdenes)
│   └── tests/         cell_tests (conservación, 2.ª ley, API C, fisiología)
├── data/              hepatocyte.json (modelo), biochem.json (capa didáctica), calibration.json
├── scripts/           build.sh, calibración (Python), informes de flujos y escenarios
├── unity/             Proyecto Unity (Assets/Scripts, Resources/Shaders, Resources/UI…)
└── docs/              Documentación (teoría, arquitectura, motor, calibración, Unity, bitácora)
    └── informe/       Informe LaTeX (informe.pdf; scripts/informe/compilar.sh lo regenera)
```

## Inicio rápido

```bash
# 1. Compilar el motor, pasar las pruebas y copiarlo al proyecto de Unity
scripts/build.sh

# 2. Probar el motor desde la terminal
engine/build/cell_cli --list
engine/build/cell_cli --scenario ayuno --time 14400
engine/build/cell_cli --scenario alimentado --enzyme GS=0.1 --fluxes
engine/build/cell_cli --scenario postabsortivo --control GLUT2     # análisis de control metabólico
```

Para la aplicación 3D:

1. Abre `unity/` con Unity Hub (editor 6000.3.3f1).
2. Ejecuta el menú **Cell ▸ Generar modelos 3D (prefab)** y después **Cell ▸ Crear escena principal**.
3. Pulsa *Play* en `Assets/Scenes/Hepatocito.unity`. La aplicación también arranca sola en
   cualquier escena vacía: `CellApp` se instancia con `RuntimeInitializeOnLoadMethod`.
4. Para compilar el ejecutable usa **Cell ▸ Compilar para Linux** (`unity/Build/Linux/`) o
   **Cell ▸ Compilar para Windows** (`unity/Build/Windows/Hepatocito.exe`).

En modo batch, que necesita una licencia de Unity activada en Unity Hub:

```bash
~/Unity/Hub/Editor/6000.3.3f1/Editor/Unity -batchmode -quit -projectPath unity \
    -executeMethod Cell.EditorTools.CellProjectSetup.BatchSetup -cellBuild -logFile -
```

**Ejecutable de Windows,** compilado desde Linux:

```bash
scripts/build_windows.sh --player
```

- Compila el motor como `cellengine.dll` con MinGW‑w64 y pasa las 767 pruebas con Wine.
- Copia la DLL al proyecto y genera `unity/Build/Windows/Hepatocito.exe`, que usa Direct3D 11.
- Requiere el módulo de Unity *Windows Build Support (Mono)*:
  `flatpak run com.unity.UnityHub --headless install-modules --version 6000.3.3f1 -m windows-mono`.
- La DLL solo depende de `KERNEL32` y `msvcrt`, que vienen con Windows.
- Para distribuirlo, basta copiar la carpeta `Build/Windows` completa o el zip
  `unity/Build/Hepatocito-Windows.zip`. No hace falta instalar nada en el equipo de destino.

## Documentación

| Documento | Contenido |
|---|---|
| [docs/teoria.md](docs/teoria.md) | Fundamento bioquímico de cada ruta (Lehninger) y cómo se modela |
| [docs/arquitectura.md](docs/arquitectura.md) | Capas, hilos, flujo de datos y uso de la GPU |
| [docs/motor.md](docs/motor.md) | Ecuaciones del motor, termodinámica, bioenergética, señalización, integrador, API C y CLI |
| [docs/calibracion.md](docs/calibracion.md) | Estado de referencia, programa lineal de flujos y resultados por escenario |
| [docs/unity.md](docs/unity.md) | Proyecto Unity: scripts, sombreadores, interfaz y guía de uso |
| [docs/bitacora.md](docs/bitacora.md) | Bitácora del desarrollo: decisiones, errores y soluciones |
| [docs/informe/informe.pdf](docs/informe/informe.pdf) | **Informe detallado de todas las rutas** (reacciones, enzimas, cofactores, vitaminas, regulación, conexiones e integración) |

## Requisitos

- **Motor:** g++ ≥ 9 o clang con C++17 y CMake ≥ 3.16.
- **Unity:** 6000.3.3f1 con módulo Linux. La GPU debe admitir compute shaders (Vulkan u OpenGL 4.5).
- **Calibración (opcional):** Python 3 con numpy y scipy ≥ 1.9 (usa HiGHS).
- **Estructuras químicas (opcional, ya generadas):** RDKit y Pillow para
  `scripts/structures.py`.

## Licencia

[MIT](LICENSE) © 2026 Juan José García Gil. Unity no está incluido y se usa bajo los
términos de Unity. La bibliografía citada (entre ella, *Lehninger*) es de sus autores y editoriales.

---

Juan José García Gil. Desarrollado con la ayuda de Claude (Anthropic).
