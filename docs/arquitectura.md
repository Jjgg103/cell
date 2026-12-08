# Arquitectura

```mermaid
flowchart LR
    subgraph Datos
        J[data/hepatocyte.json<br/>especies · reacciones · rutas<br/>orgánulos · canales · escenarios]
        CAL[data/calibration.json]
    end
    subgraph Motor C++ [engine/ — C++17]
        M[Model<br/>carga y valida el JSON]
        S[Simulator<br/>cinética · termodinámica<br/>ΔΨ · señalización]
        R[RosenbrockSolver<br/>ode23s, jacobiano, LU]
        API[API C<br/>libcellengine.so]
        CLI[cell_cli]
        T[cell_tests]
    end
    subgraph Python [scripts/]
        CP[calibrate.py · adjust_reference.py<br/>programa lineal HiGHS]
    end
    subgraph Unity [unity/ — C#]
        N[CellNative P/Invoke<br/>CellEngine]
        SR[SimulationRunner<br/>hilo de simulación]
        V[CellVisuals · FluxParticleSystem<br/>GlycogenRenderer]
        UI[CellUI · PathwayView<br/>TimeSeriesChart]
        GPU[(GPU<br/>compute shader · instancing)]
    end
    J --> M --> S --> R
    S --> API --> N --> SR
    S --> CLI
    CAL --> CP
    CLI -- --unit-rates --> CP -- V_max --> J
    SR -- instantáneas --> V --> GPU
    SR -- instantáneas + historial --> UI
    UI -- órdenes --> SR
```

## Principios

- **Un solo modelo, declarativo.** Toda la bioquímica está en `data/hepatocyte.json`:
  - estequiometría, K_m, ΔG°', regulación y referencias bibliográficas;
  - rutas con su disposición en los diagramas, orgánulos, canales 3D y escenarios.

  El motor no tiene rutas «cableadas». Añadir una reacción solo requiere editar el JSON y
  recalibrar. La única excepción es la señalización, cuyas ecuaciones están en
  `simulator.cpp` con constantes configurables en la sección `signaling`.
- **Motor sin dependencias y con API C.** Se puede usar desde Unity, Python (ctypes), una
  aplicación web (compilándolo a WebAssembly) o cualquier otro lenguaje.
- **La interfaz nunca espera al integrador.** La simulación corre en su propio hilo y la
  visualización corre en la GPU.

## Hilos en Unity

```
Hilo principal (60–120 fps)                  Hilo de simulación (≤ 60 Hz)
───────────────────────────                  ─────────────────────────────
CellUI: deslizador → runner.SetParameter ──► ConcurrentQueue<órdenes>
                                              ├─ ejecuta las órdenes (escenario, hormonas, enzimas)
                                              ├─ engine.Advance(velocidad × Δt_real)
                                              ├─ Capture(back): concentraciones, flujos, ΔG, señales…
                                              ├─ History.Add (≈ 25 muestras/s reales)
runner.CopyLatest(snap) ◄── lock ──────────── └─ swap(front, back) bajo candado
CellVisuals / FluxParticleSystem / CellUI leen snap
```

- **Doble búfer.** El hilo de simulación escribe solo en `back`; el principal copia `front` bajo
  el mismo candado del intercambio. Ningún hilo lee un estado a medio escribir.
- **Cola de órdenes.** Todo acceso al motor (no reentrante) ocurre en su hilo. Las operaciones
  lentas, como el análisis de control metabólico (≈ 110 simulaciones cortas), también van ahí,
  y entregan el resultado con un callback que la UI recoge en su `Update`.
- **Paso de tiempo.** Cada iteración avanza `velocidad × Δt_real` segundos simulados, con
  Δt_real ≤ 0,1 s: si el sistema se congela, no se saltan horas. El integrador adapta su paso
  internamente.

## GPU

| Elemento | Técnica | Coste en CPU |
|---|---|---|
| Partículas de flujo (hasta 18 × 1024) | Compute shader `FluxParticles.compute` + `Graphics.RenderPrimitives` (quads generados desde `SV_VertexID` en el vértice) | Subir 18 × 48 bytes por fotograma y 1 dispatch + 1 llamada de dibujo |
| Rosetas de glucógeno (hasta 5000) | `Graphics.RenderMeshInstanced` (lotes de 1023) | Ninguno: matrices precalculadas |
| Microvellosidades, ribosomas, cromatina, túbulos del REL, cisternas | Mallas combinadas en la construcción | Una llamada de dibujo por grupo |
| Mitocondrias (80) | Malla compartida + material con instanciado | Lotes automáticos |
| Actividad de los orgánulos | `MaterialPropertyBlock` (`_Activity`, `_Tint`) en sombreadores propios | Unas pocas asignaciones por fotograma |
| Diagramas y gráficas | UI Toolkit `Painter2D` (geometría vectorial en la GPU) | Regeneración al cambiar el estado |

## Estructura del modelo JSON

```jsonc
{
  "meta": { "name": "Hepatocito", "version": "0.1.0", "description": "…", "author": "…" },
  "constants": { "temperature": 310.15, "delta_pH": 0.5, "membrane_capacitance": 0.00675 },
  "solver": { "rtol": 1e-4, "atol": 1e-7, "hmax": 30.0 },
  "signaling": { … constantes del módulo de señalización … },
  "compartments": [ { "id": "c", "name": "Citosol", "volume": 1.0 }, … ],
  "species": [ { "id": "g6p", "name": "Glucosa-6-fosfato", "comp": "c", "init": 0.127, "formula": "C6H11O9P²⁻" }, … ],
  "parameters": [ { "id": "insulin", "name": "Insulina portal", "unit": "pM", "value": 60, "min": 0, "max": 1000 }, … ],
  "reactions": [ {
      "id": "PFK1", "name": "Fosfofructoquinasa-1", "gene": "PFKL", "ec": "2.7.1.11",
      "pathways": ["glucolisis", "gluconeogenesis"],
      "eq": "f6p + atp_c -> f16bp + adp_c", "vmax": 0.143,
      "km": { "f6p": 0.2, "atp_c": 0.1 },
      "act": [ { "s": "f26bp", "K": 0.001, "basal": 0.1 }, { "s": "amp_c", "K": 0.1, "basal": 0.6 } ],
      "inh": [ { "s": "atp_c", "K": 3.0, "n": 2 }, { "s": "cit_c", "K": 1.0 } ],
      "sig": [ … ], "ref": "Lehninger cap. 14.1 y 15.3" }, … ],
  "pathways": [ { "id": "glucolisis", "name": "Glucólisis", "chapter": "Lehninger cap. 14.1", "organelle": "citosol",
                  "color": "#f2c94c", "layout": { "glc_c": [0, 0], "g6p": [0, 1.2], … } }, … ],
  "organelles": [ { "id": "mitocondria", "name": "Mitocondrias", "pathways": [ … ], "description": "…" }, … ],
  "channels": [ { "id": "piruvato", "reaction": "MPC", "from": "citosol", "to": "mitocondria", "color": "#7ee787", "gain": 100 }, … ],
  "scenarios": [ { "id": "ayuno", "species": { … }, "parameters": { … }, "enzymes": { "G6PASE": 0.005 } }, … ]
}
```
