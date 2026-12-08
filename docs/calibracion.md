# Calibración del modelo

Un modelo cinético de ~110 reacciones tiene cientos de parámetros. Las constantes de
semisaturación (K_m), las constantes de equilibrio (ΔG°') y la regulación salen de la
literatura (Lehninger y artículos clásicos). Las **V_max**, en cambio, dependen de la
expresión de cada enzima en el hígado y casi nunca se miden in vivo. La calibración
calcula las V_max para que un **estado de referencia** fisiológico sea un **estado
estacionario exacto** del modelo.

## 1. Estado de referencia

Es el estado **postabsortivo**: 12 h tras una comida, con insulina 60 pM y glucagón 20 pM.
Se define con las concentraciones `init` de `data/hepatocyte.json`, tomadas de mediciones en
hígado de rata y humano.

| Magnitud | Valor |
|---|---|
| ATP | 3 mM |
| ATP/ADP citosólico | ≈ 3,8 |
| NADH/NAD⁺ libre citosólico | ~10⁻³ |
| NADH/NAD⁺ mitocondrial | ~0,1 |
| Glucógeno | 250 mM de glucosa |
| ΔΨ | 145 mV |

Los flujos de intercambio con la sangre que se exigen son los de `data/calibration.json`
(mM/s; ×60 para µmol/g/min):

| Flujo | Objetivo | µmol/g/min |
|---|---|---|
| Salida de glucosa (GLUT2) | −0,0075 | 0,45 |
| Glucogenólisis (GP) | 0,008 | 0,48 |
| Captación de lactato | 0,004 | 0,24 |
| Captación de alanina | 0,0015 | 0,09 |
| Captación de ácidos grasos | 0,004 | 0,24 |
| Cuerpos cetónicos (AcAc + βHB) | 0,001 + 0,002 | 0,18 |
| Urea | 0,002 | 0,12 |
| Consumo de O₂ (CIII+IV) | 0,06 | 1,8 |
| VLDL-TAG | 0,0006 | 0,036 |

También hay flujos mínimos, para que ninguna enzima quede «muerta» en la referencia:
GK, PFK-1, PK, GS, PDH, FAS, HMGCR, GPD2 y CS.

## 2. Método (scripts/calibrate.py)

1. **Velocidades unitarias.** `cell_cli --unit-rates` evalúa cada reacción con V_max = 1 en el
   estado de referencia. Da u_j = v_j/V_max,j (saturación, modificadores, señales y fuerza
   protón-motriz incluidos) y el ΔG_j.
2. **Programa lineal (HiGHS).** Se buscan flujos v que cumplan:
   - el balance de masa de las especies internas, S·v = 0;
   - el balance de carga de la membrana interna, Σ z_j v_j = 0, para que ΔΨ sea estacionario;
   - **signo termodinámico:** v_j tiene el signo de u_j, porque la V_max es ≥ 0. Por eso
     v_j·ΔG_j ≤ 0;
   - **cotas:** |v_j| ≤ 50·|u_j|, es decir, ninguna V_max mayor que 50 mM/s, y flujos mínimos
     en las reacciones activas.

   El objetivo minimiza dos desviaciones:
   - de los flujos objetivo, con peso 100;
   - de los flujos que daban las V_max anteriores, en escala relativa.

   Si el problema no tiene solución, se reintenta con holguras en los balances para diagnosticar
   **qué especie** es imposible de equilibrar con las concentraciones de referencia. También se
   prueba a liberar cada flujo mínimo para identificar cuál causa el conflicto.
3. **V_max = v/u** para cada reacción. Las reacciones cuyo flujo en la referencia es casi nulo
   (transporte de fosfato, rutas de la fructosa) llevan una V_max fijada a mano en
   `fixed_vmax`.
4. **Ajuste termodinámico de la referencia (scripts/adjust_reference.py).** Las reacciones de
   equilibrio rápido (`fast_reactions`) deben quedar cerca del equilibrio en la referencia,
   con |ΔG| ≈ 0,5 kJ/mol. Si no, la calibración les da una V_max diminuta y pierden su
   capacidad de reserva.

   Como ΔG es lineal en x = ln c, se resuelve por mínimos cuadrados ponderados la mínima
   corrección de las concentraciones que lleva:
   - las reacciones rápidas a ΔG = −signo(v)·0,5 kJ/mol;
   - las reacciones lentas casi invertidas lejos del equilibrio, en el sentido del flujo.

   Los sentidos fisiológicos (gluconeogénico en el estado postabsortivo) se fijan en
   `directions`. Los cofactores están «anclados» con pesos altos.
5. `scripts/calibrate_all.sh` alterna los pasos 2 y 4 (4 iteraciones) y escribe las V_max.

```bash
scripts/calibrate_all.sh                 # calibración completa
python3 scripts/calibrate.py             # solo diagnóstico (no escribe)
python3 scripts/calibrate.py --hard      # objetivos como restricciones exactas
python3 scripts/set_ref.py glu_m=6 asp_m=0.004   # cambiar concentraciones de referencia
```

**Resultado:** el estado postabsortivo es casi exactamente estacionario: |dy/dt|/y < 0,7 % por
segundo en todas las especies, salvo una traza (acetoacetil-CoA, 2 µM), que se reajusta en
segundos. Además es **estable**: en 2 h de simulación el ATP, el acetil-CoA y el piruvato
varían menos de un 0,5 %. Solo el glucógeno baja, porque la glucogenólisis neta es uno de los
objetivos.

## 3. Validación fisiológica (resultados)

Las V_max se calibran solo en el estado postabsortivo. Los demás estados **emergen** de la
regulación (cinética, alostérica, hormonal y transcripcional). Valores a las 2 h de simulación
(4 h en el ayuno):

| Escenario | Glucosa (µmol/g/min) | Glucógeno (mM) | Lactato (captación) | Cetonas | ATP/ADP | ΔΨ (mV) | Urea | NH₄⁺ₘ (mM) |
|---|---|---|---|---|---|---|---|---|
| postabsortivo | 0,44 | 211 | 0,24 | 0,18 | 3,75 | 145 | 0,12 | 0,05 |
| alimentado | **−0,36** (capta) | **263** ↑ | −0,23 | 0,02 | 9,4 | 146 | 0,04 | 0,31 |
| ayuno 48 h | 0,15 (gluconeogénica) | 0 | 0,27 | **0,37** | 4,6 | 153 | 0,10 | 0,04 |
| ejercicio | **0,68** | 184 ↓ | **0,46** | 0,10 | 3,3 | 156 | 0,08 | 0,09 |
| etanol | 0,17 | 217 | −0,05 | 0,28 | 3,9 | 164 | 0,04 | 0,11 |
| fructosa | −0,41 | 265 | **−0,99** (exporta) | 0,02 | 7,3 | 158 | 0,003 | 0,11 |
| diabetes T1 | 0,17 | 241 | 0,23 | 0,19 | 2,8 | 154 | 0,10 | 0,05 |
| hipoxia | 0,28 | 195 | **−0,37** | 0,05 | **0,55** | **99** | 0,07 | 0,08 |
| desacoplante | 0,37 | 207 | 0,05 | 0,16 | 2,3 | **123** | 0,09 | 0,07 |
| von Gierke | **≈ 0** | 235 | 0,04 | 0,09 | 3,2 | 155 | 0,08 | 0,06 |
| Hers | 0,13 | **255** | 0,29 | 0,24 | 4,5 | 144 | 0,12 | 0,05 |
| IFH | −0,20 | 260 | −0,36 | 0,04 | **1,5** | 162 | 0,03 | 0,09 |
| déficit de OTC | 0,39 | 218 | 0,32 | 0,18 | 4,2 | 145 | 0,05 ↓ | **0,40** ↑ |
| MCAD | 0,56 | 171 | −0,05 | **0,03** | 1,6 | 112 | 0,02 | 0,14 |
| estatina | 0,45 | 211 | 0,24 | 0,17 | 3,9 | 142 | 0,12 | 0,05 |
| fenilcetonuria | 0,44 | 215 | 0,24 | 0,18 | 3,8 | 145 | 0,16 | 0,05 (Phe 1,24 mM ↑) |
| jarabe de arce | 0,44 | 215 | 0,24 | 0,18 | 3,8 | 145 | 0,15 | 0,05 (Leu 1,17 mM ↑) |

Con el catabolismo de aminoácidos (diciembre de 2026) la urea postabsortiva sube a 0,155
µmol/g/min. La tabla completa y actualizada de los 17 escenarios la genera el motor con
`scripts/informe/resultados.py` y está en el informe (`docs/informe/informe.pdf`, tabla 7.2).

En negrita, la firma esperada de cada estado según Lehninger (caps. 14–19 y 23).

**Limitaciones conocidas:**

- **Diabetes T1:** la cetogénesis es menor que la de una cetoacidosis real. Faltan la lipólisis
  masiva del tejido adiposo (los ácidos grasos portales del escenario son 2 mM) y el efecto
  de la acidosis.
- **Síntesis de glucógeno en el estado alimentado:** ~0,1 µmol/g/min, menor que in vivo
  (0,3–0,5). La ruta indirecta (glucosa → lactato → glucógeno) está representada, pero la
  UDP-glucosa pirofosforilasa limita.
- **Lipogénesis:** sus valores son bajos, porque el programa lipogénico (τ = 6 h) tarda en
  inducirse. Para verlo hace falta simular más tiempo.
