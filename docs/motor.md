# Motor biofisicoquímico (C++)

Está en `engine/`: C++17 sin dependencias externas. Contiene:

- un lector y escritor JSON propio (`json.hpp`);
- el modelo (`model.hpp`);
- el integrador (`solver.hpp`);
- el simulador (`simulator.hpp`);
- la API C (`cell_api.h`).

Se compila con CMake:

```bash
cmake -S engine -B engine/build -DCMAKE_BUILD_TYPE=Release
cmake --build engine/build -j
engine/build/cell_tests          # 767 comprobaciones
```

| Objetivo | Tipo | Uso |
|---|---|---|
| `cell_core` | biblioteca estática | CLI y pruebas |
| `cellengine` | biblioteca compartida (`libcellengine.so`, libstdc++ enlazada estáticamente) | Unity (P/Invoke) y cualquier FFI |
| `cell_cli` | ejecutable | Simulación, informes, CSV, calibración |
| `cell_tests` | ejecutable | Pruebas |

## 1. Sistema de ecuaciones

El estado y tiene tres partes:

- las concentraciones (mM) de las especies internas;
- el potencial de membrana mitocondrial ΔΨ (mV);
- 4 variables de señalización: AMPc, fosforilación φ, programa de ayuno y programa lipogénico.

Las especies de la sangre (`b`) son condiciones de frontera: las fija el escenario o el usuario.

$$
\frac{dc_i}{dt} = \frac{1}{V_{comp(i)}} \sum_j n_{ij}\, v_j(\mathbf{c}, \Delta\Psi, \mathbf{s}),
\qquad
\frac{d\Delta\Psi}{dt} = \frac{1}{C_m}\sum_j z_j\, v_j
$$

- Las velocidades v_j están en mM/s **por litro de citosol**.
- Las concentraciones de la matriz se dividen por su volumen relativo (V_m = 0,3).
- C_m = 6,75·10⁻³ mM/mV es la capacidad efectiva de la membrana interna (Beard, 2005).
- z_j es la carga positiva neta que la reacción lleva de la matriz al espacio intermembrana.

## 2. Ley de velocidad modular reversible

Para una reacción reversible S₁ + S₂ ⇌ P₁ + P₂, con coeficientes estequiométricos n:

$$
v = V_{max}\;
\frac{\prod_s (s/K_s)^{n_s} \;-\; \prod_p p^{n_p} \,/\, \big(K'_{eq,ef}\prod_s K_s^{n_s}\big)}
     {\prod_s (1+s/K_s)^{n_s} + \prod_p (1+p/K_p)^{n_p} - 1}
\;\cdot\; \prod_m f_m \;\cdot\; \prod_\sigma g_\sigma \;\cdot\; \phi_E
$$

Es la ley «modular común» (Liebermeister y Klipp, 2006). Equivale a la ecuación de
Michaelis-Menten reversible con la **relación de Haldane** (Lehninger cap. 6.3), de modo que
el sentido neto lo dicta siempre la termodinámica: v·ΔG ≤ 0.

- **Reacciones irreversibles** (`->`): v = V_max Π (s/K)^h/(1 + (s/K)^h). El exponente de
  Hill h vale 1 salvo que se indique, como en la glucoquinasa con h = 1,7.
- **Modificadores alostéricos f_m:**
  - activador: f = b + (1−b)·xⁿ/(1+xⁿ);
  - inhibidor: f = b + (1−b)/(1+xⁿ);
  - x = c/K, o el cociente de dos especies, como NADH/NAD⁺ o acetil-CoA/CoA;
  - x puede llevar una especie que alivia la inhibición: x/(1 + r/K_r), como la F1P sobre la GKRP;
  - b es la actividad basal.
- **Señales g_σ:**
  - modo «on»: g = 1 − w + w·σ;
  - modo «off»: g = 1 − w·σ;
  - σ ∈ [0, 1] es PKA-fosforilación, AMPK, insulina, PDH activa o un programa génico.
- **Factor de enzima φ_E:** deficiencias genéticas, inhibidores e inducción. Se aplica por id
  de reacción o por gen.
- **Escala:** algunos flujos se multiplican por un parámetro global, como la demanda de ATP o
  la inducción de CYP2E1.
- **Fuga de protones:** v = g · Δp · desacoplante, con Δp = ΔΨ + 2,303 RT/F · ΔpH.

## 3. Termodinámica

La constante de equilibrio se obtiene de ΔG°' (kJ/mol, pH 7) o directamente de K'eq:

$$
K'_{eq}\,[\text{unidades mM}] = e^{-\Delta G'^{\circ}/RT}\cdot 1000^{\Delta n}
$$

- Δn es el cambio en el número de moléculas.
- T = 310,15 K.
- Las especies **polímero** (glucógeno) no cuentan en Δn ni en Q: su actividad es constante.

Para las reacciones de membrana, la energía de transporte desplaza el equilibrio:

$$
K'_{eq,ef} = K'_{eq}\cdot \exp\!\left(-\frac{z F \Delta\Psi + n_H \ln(10)\,RT\,\Delta pH}{RT}\right)
$$

El motor informa en cada instante del ΔG de cada reacción:

$$
\Delta G = \Delta G'^{\circ} + RT\ln Q + zF\Delta\Psi + n_H \ln(10)\, RT\,\Delta pH
$$

Q se calcula en molar. Este ΔG es el que colorea los diagramas.

Cuando una K'eq no está en Lehninger se marca `"estimated": true`. Algunas se tomaron de
otras fuentes clásicas:

- Williamson et al., 1967, para LDH, GPD y β-hidroxibutirato DH;
- la enolasa usa ΔG°' = 1,8 kJ/mol (K'eq ≈ 0,5; Berg et al.), coherente con los cocientes
  PEP/2PG medidos en el hígado. Ver la bitácora.

## 4. Bioenergética mitocondrial

| Reacción | z | n_H | Comentario |
|---|---|---|---|
| CI: NADH + Q ⇌ NAD⁺ + QH₂ | 4 | 4 | 4 H⁺ bombeados |
| CIII+IV: QH₂ + ½O₂ ⇌ Q | 6 | 6 | Ciclo Q + citocromo oxidasa |
| ATPS: ADP + Pᵢ ⇌ ATP (matriz) | −3 | −3 | F₀F₁ |
| ANT: ATP_m + ADP_c ⇌ ATP_c + ADP_m | −1 | 0 | Intercambio electrogénico |
| PIC: Pᵢ_c ⇌ Pᵢ_m | 0 | −1 | Simporte con H⁺ |
| AGC: Asp_m + Glu_c ⇌ Asp_c + Glu_m | −1 | −1 | Citrina |
| LEAK | 1 | — | Fuga ∝ Δp × desacoplante |

En el estado de referencia sale ΔΨ ≈ 145 mV, P/O ≈ 1,7 (el máximo teórico es 2,5 con NADH) y
ATP/ADP citosólico ≈ 3,8.

## 5. Señalización

Las variables algebraicas se calculan en cada evaluación de la derecha de las ecuaciones:

- **Ocupación de receptores:** insulina/(insulina + 200 pM) y glucagón/(glucagón + 30 pM).
- **PKA** = AMPc²/(AMPc² + K²).
- **AMPK** = r²/(r² + K²), con r = AMP/ATP.
- **PDH activa** = k_PDP/(k_PDP + k_PDK), donde:
  - k_PDK = (0,5 + 3·ayuno)·(1 + acetil-CoA/CoA)·(1 + NADH/NAD⁺)/(1 + piruvato/0,1);
  - k_PDP = 0,5 + 2·insulina.

Las variables dinámicas y sus ecuaciones están en [teoria.md](teoria.md) §15. El parámetro
`pancreas_auto` sustituye las hormonas fijadas por la respuesta sigmoide de las células β y α
a la glucemia portal.

## 6. Integración numérica

El sistema es **rígido**: las constantes de tiempo van de ~1 ms (equilibrios rápidos como la
adenilato quinasa o la LDH) a horas (glucógeno, programas génicos). Por eso se usa un método
implícito:

- **Rosenbrock ode23s** (Shampine y Reichelt, 1997), de orden 2 con estimador de orden 3 y paso
  adaptativo (tolerancias por defecto: relativa 10⁻⁴ y absoluta 10⁻⁷ mM; se pueden cambiar en la sección "solver" del modelo).
- **Jacobiano** por diferencias centrales: 2·N evaluaciones con N ≈ 116.
- **Factorización LU** densa con pivoteo parcial. La permutación se aplica completa antes de la
  sustitución, véase la bitácora.
- Se rechazan los pasos que dan concentraciones negativas.

Rendimiento: unas 2 h simuladas en ~0,2 s (≈ 35 000× tiempo real). La interfaz puede ir a 1 h
simulada por segundo sin perder fluidez.

## 7. API C

Definida en `engine/include/cell/cell_api.h`. Es segura con P/Invoke: solo usa tipos
primitivos, `double*` y cadenas UTF-8.

```c
cell_handle h = cell_create("data/hepatocyte.json");     // o cell_create_from_string(json)
cell_apply_scenario(h, "ayuno");
cell_set_parameter(h, "insulin", 30.0);                   // pM
cell_set_enzyme_factor(h, "G6PC", 0.0);                   // por gen o por id de reacción
cell_advance(h, 3600.0, 100000);                          // s simulados, pasos máximos
double obs[64]; cell_get_observables(h, obs, cell_observable_count(h));
const char* json = cell_describe(h);                      // especies, reacciones, rutas, escenarios…
double C = cell_flux_control(h, target, enzyme, 1800.0);  // coeficiente de control de flujo
cell_destroy(h);
```

Un manejador no debe usarse desde dos hilos a la vez. Unity lo usa exclusivamente desde el hilo
de simulación. `cell_last_error()` es local de cada hilo.

## 8. Línea de órdenes

```text
cell_cli [--model RUTA] [--scenario ID] [--time S] [--report S] [--csv archivo]
         [--species a,b,c] [--set id=valor] [--enzyme id=factor]
         [--fluxes] [--dg] [--control REACCIÓN] [--list] [--unit-rates]
```

- `--csv` guarda la serie completa: especies, observables y flujos `v_ID`.
- `--unit-rates` da v/V_max y ΔG de cada reacción en el estado inicial; lo usa la calibración.

## 9. Pruebas (`engine/tests/test_engine.cpp`)

1. **JSON:** análisis, comentarios, escapes, números y escritura de ida y vuelta.
2. **Conservación de restos:**
   - los totales de adenilatos (citosol + matriz), uridina, NAD(H) citosólico y mitocondrial,
     NADP(H), ubiquinona, CoA y ornitina son constantes durante la simulación;
   - el error relativo es inferior a 10⁻⁵.
3. **Segunda ley:** v·ΔG ≤ 0 en toda reacción reversible con flujo apreciable, en cada escenario.
4. **API C:** creación, escenarios, errores, avance y lectura.
5. **Fisiología (10 escenarios):**
   - en el estado alimentado se capta glucosa y se acumula glucógeno;
   - el estado postabsortivo libera glucosa con ΔΨ, ATP/ADP y P/O fisiológicos;
   - en el ayuno hay gluconeogénesis y cetogénesis;
   - el etanol eleva el cociente lactato/piruvato;
   - un desacoplante baja ΔΨ y P/O;
   - la hipoxia eleva el NADH, produce lactato y baja el ATP;
   - en von Gierke no sale glucosa;
   - en la IFH se acumula F1P;
   - en la MCAD hay hipocetosis;
   - en la deficiencia de OTC hay hiperamonemia.
