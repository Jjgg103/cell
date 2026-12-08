# Fundamento teórico

Referencia principal: D. L. Nelson y M. M. Cox, *Lehninger. Principios de Bioquímica*,
7.ª ed., Omega, 2019. Los capítulos citados aquí y en el campo `ref` de cada reacción de
`data/hepatocyte.json` siguen esa edición:

| Capítulo | Tema |
|---|---|
| 13 | Bioenergética |
| 14 | Glucólisis, gluconeogénesis y pentosas |
| 15 | Regulación y glucógeno |
| 16 | Ciclo del ácido cítrico |
| 17 | Catabolismo de ácidos grasos |
| 18 | Oxidación de aminoácidos y urea |
| 19 | Fosforilación oxidativa |
| 21 | Biosíntesis de lípidos |
| 23 | Regulación hormonal e integración del metabolismo |

Aquí se resume la bioquímica de cada ruta y cómo se representa en el modelo. Las ecuaciones
del motor están en [motor.md](motor.md).

## 1. El hepatocito como órgano de integración metabólica

El hígado recibe por la vena porta todo lo absorbido en el intestino y, junto con el páncreas,
mantiene la glucemia entre ~4 y 8 mM (Lehninger 23.2–23.3). Según el estado nutricional, el
hepatocito:

- **capta glucosa** y la almacena como **glucógeno**, o la convierte en ácidos grasos que exporta
  en **VLDL** (estado alimentado, insulina alta);
- **libera glucosa** por glucogenólisis y **gluconeogénesis** a partir de lactato (ciclo de
  Cori), alanina (ciclo glucosa-alanina) y glicerol (ayuno, glucagón alto);
- **oxida ácidos grasos** y exporta **cuerpos cetónicos** al cerebro y al músculo (ayuno
  prolongado, diabetes no tratada);
- **elimina el nitrógeno** de los aminoácidos como **urea**;
- metaboliza **etanol** y **fructosa**, y sintetiza **colesterol**.

La célula del modelo es poliédrica, de ~25 µm. Tiene una cara **sinusoidal** con
microvellosidades hacia el espacio de Disse, donde ocurren los intercambios con la sangre, y
caras laterales que forman el **canalículo biliar**. Las mitocondrias ocupan ~20 % del volumen;
en el modelo, la matriz mitocondrial tiene un volumen relativo de 0,3 respecto al citosol.

## 2. Compartimentos y especies

| Compartimento | Contenido |
|---|---|
| `b`, sangre sinusoidal | Glucosa, lactato, alanina, glutamina, ácidos grasos, glicerol, cuerpos cetónicos, urea, NH₄⁺, etanol, fructosa, O₂ y fosfato. Son condiciones de frontera: las fija el escenario. |
| `c`, citosol | Intermediarios de glucólisis y gluconeogénesis, glucógeno, pentosas, síntesis de lípidos y colesterol, y parte del ciclo de la urea. |
| `m`, matriz mitocondrial | Ciclo de Krebs, β-oxidación, cetogénesis, CPS1 y OTC, y la cadena respiratoria. El pool de ubiquinona se representa en la matriz. |
| `s`, señalización | AMPc, fosforilación de las dianas de PKA y programas transcripcionales. |

Los cofactores (ATP/ADP/AMP, NAD⁺/NADH, NADP⁺/NADPH, CoA, UTP/UDP) son especies dinámicas.
Sus totales se conservan, y las pruebas lo comprueban.

## 3. Glucólisis (cap. 14.1)

Glucosa → 2 piruvato, con 2 ATP y 2 NADH netos. Las enzimas propias del hígado son:

- **Glucoquinasa (hexoquinasa IV).**
  - K₀.₅ ≈ 8 mM y cooperatividad aparente (n ≈ 1,7); no la inhibe la G6P.
  - La regula la proteína GKRP: la F6P favorece que la secuestre en el núcleo y la
    **fructosa-1-fosfato** la libera.
  - La propia glucosa también favorece su liberación (cap. 15.3).
  - En el modelo: Hill sobre la glucosa, inhibidor F6P con alivio por F1P, activador glucosa e
    inducción por el programa lipogénico.
- **PFK-1.**
  - La activan la **fructosa-2,6-bisfosfato** y el AMP; la inhiben el ATP y el citrato.
  - La F2,6BP la producen la PFK-2 y la degrada la FBPasa-2. Ambas actividades están en la
    misma enzima bifuncional, que **fosforila la PKA**: el glucagón baja la F2,6BP (cap. 15.3).
- **Piruvato quinasa L.**
  - La activa la F1,6BP (proalimentación); la inhiben el ATP y la alanina.
  - La PKA la inactiva por fosforilación.
- El resto de los pasos son reacciones cercanas al equilibrio, con ΔG ≈ 0 en el estado de
  referencia. El diagrama las colorea de azul.

## 4. Gluconeogénesis (cap. 14.4)

Los tres pasos irreversibles de la glucólisis se rodean por otras reacciones:

1. **Piruvato carboxilasa** (mitocondrial) + **PEPCK**. La PC necesita acetil-CoA como
   activador alostérico obligado: la β-oxidación «empuja» la gluconeogénesis. La PEPCK es
   inducible por el programa de ayuno (CREB/FOXO1).
2. **Fructosa-1,6-bisfosfatasa.** La inhiben la F2,6BP y el AMP, al revés que a la PFK-1.
3. **Glucosa-6-fosfatasa.** Está en el retículo liso e induce su síntesis el programa de ayuno.

El oxalacetato sale de la mitocondria como **malato** (MDH2 → transportador de dicarboxilatos →
MDH1), lo que aporta también el NADH citosólico que necesita la GAPDH en sentido inverso; o como
**aspartato** desde lactato. Sustratos modelados:

- lactato (MCT1 + LDH);
- alanina (ALT);
- glicerol (glicerol quinasa + G3P deshidrogenasa).

Con el escenario «ayuno» se observa la gluconeogénesis neta (FBPasa > PFK-1), y con el
escenario «von Gierke» (G6Pasa al 0,5 %), la hipoglucemia.

## 5. Glucógeno (caps. 15.4–15.5)

Sus enzimas:

- **Síntesis:** fosfoglucomutasa → UDP-glucosa pirofosforilasa (la hidrólisis del PPᵢ hace
  irreversible el paso) → **glucógeno sintasa**.
- **Degradación:** la **glucógeno fosforilasa** libera G1P por fosforólisis.

Su regulación recíproca:

- **Glucagón → AMPc → PKA.** Fosforila e inactiva la GS y activa la fosforilasa a través de la
  fosforilasa quinasa.
- **Insulina.** Inhibe la GSK3 y activa la PP1, lo que desfosforila ambas enzimas.
- **Glucosa.** Es el «sensor» hepático: al unirse a la fosforilasa a, favorece que la PP1 la
  desfosforile.
- **G6P.** Activa la GS b.

El glucógeno se modela como **polímero**: su actividad termodinámica es constante y no entra en
Q. Su saturación aparece como un factor cinético aparte. Las rosetas 3D se dibujan en número
proporcional a su concentración.

## 6. Vía de las pentosas fosfato (cap. 14.5)

- **Rama oxidativa** (G6PDH y 6PGD). Produce el NADPH que consumen la síntesis de ácidos grasos
  y de colesterol y la defensa antioxidante, modelada como un sumidero `NADPH_OX` regulable con
  el parámetro *estrés oxidativo*.
- **Rama no oxidativa** (isomerasa, epimerasa y transcetolasa). Conecta las pentosas con la F6P y
  el gliceraldehído-3-P.
- La G6PDH la controla el cociente NADP⁺/NADPH.

## 7. Fructosa (cap. 14.3)

Fructoquinasa (KHK) → **fructosa-1-fosfato** → aldolasa B → DHAP + gliceraldehído →
triosa quinasa. La KHK no está regulada y evita el control de la PFK-1. Por eso una carga de
fructosa tiene estas consecuencias:

- **consume ATP y Pᵢ** muy deprisa;
- alimenta la lipogénesis y la producción de lactato.

Escenarios para estudiarlo:

- **«fructosa»:** se observan la exportación de lactato y la lipogénesis.
- **«ifh»** (intolerancia hereditaria, aldolasa B al 5 %):
  - la F1P se acumula (> 30 mM);
  - cae el ATP (atrapamiento de fosfato);
  - la F1P inhibe la fosforilasa, lo que provoca hipoglucemia.

## 8. PDH y ciclo del ácido cítrico (cap. 16)

- **Complejo piruvato deshidrogenasa.** Su fracción activa es kPDP/(kPDP + kPDK):
  - la PDK la activan el NADH/NAD⁺ y el acetil-CoA/CoA y la inhibe el piruvato;
  - la PDP la activa la insulina.

  Así, en ayuno la β-oxidación apaga la PDH y ahorra piruvato para la gluconeogénesis.
- **Ciclo de Krebs:**
  - citrato sintasa, inhibida por el citrato y el succinil-CoA;
  - aconitasa;
  - isocitrato DH, activada por ADP e inhibida por NADH y ATP;
  - α-cetoglutarato DH;
  - succinil-CoA sintetasa (fosforilación a nivel de sustrato);
  - succinato DH (complejo II, cede los electrones a la ubiquinona);
  - fumarasa y malato DH, con ΔG°' = +29,7 kJ/mol: el oxalacetato se mantiene en
    concentraciones de µM o menos.
- **Anaplerosis y cataplerosis.** La PC repone oxalacetato; en el hígado gluconeogénico el ciclo
  es sobre todo una ruta de paso hacia el malato exportado.

## 9. Fosforilación oxidativa (cap. 19)

| Proceso | Protones | Notas |
|---|---|---|
| Complejo I | bombea 4 H⁺ por NADH | |
| Complejos III + IV | bombean 6 H⁺ por QH₂ → ½ O₂ | Ciclo Q y bomba de la citocromo oxidasa |
| ATP sintasa | consume 3 H⁺ por ATP en la matriz | |
| Translocasa ANT | | Electrogénica: ATP⁴⁻ sale y ADP³⁻ entra; consume ΔΨ |
| Transportador de fosfato | 1 H⁺ | Pᵢ + H⁺ entran juntos |

Con esta estequiometría el P/O teórico es ≈ 2,5 para el NADH y ≈ 1,5 para el succinato, como en
Lehninger.

La **fuerza protón-motriz** es Δp = ΔΨ + 2,303 RT/F · ΔpH; en el estado de referencia,
ΔΨ ≈ 145 mV y ΔpH = 0,5.

- **ΔΨ** es una variable de estado del modelo. Cambia con la carga neta que transportan los
  complejos: dΔΨ/dt = Σ z·v / C_m.
- Cada reacción de membrana incluye el término z·F·ΔΨ + n_H·2,303·RT·ΔpH en su ΔG.

Así se reproducen:

- el **control respiratorio:** el consumo de ATP acelera la respiración;
- el efecto de un **desacoplante** (DNP): cae ΔΨ, sube el O₂ consumido y baja el P/O;
- la **hipoxia:** se reduce el pool de Q, sube el NADH, cae ΔΨ y se exporta lactato.

Las **lanzaderas** (cap. 19.2) completan el sistema:

- **malato-aspartato:** AGC (electrogénico, citrina), OGC, MDH y AST;
- **glicerol-3-fosfato:** GPD1 citosólica + GPD2, que cede los electrones a la ubiquinona.

## 10. β-oxidación y cetogénesis (caps. 17.1–17.3)

**Activación y entrada a la mitocondria:**

- Los ácidos grasos entran por FATP y se activan a acil-CoA (ACSL).
- Atraviesan la membrana por la **carnitina palmitoiltransferasa I**. El **malonil-CoA**
  (cap. 17.2) la inhibe; el paso que se regula es su síntesis por la ACC.

**β-oxidación:**

- El palmitoil-CoA se oxida en bloque. Por vuelta salen FADH₂ (vía ETF hacia el pool Q),
  NADH y acetil-CoA. Las especies del pool Q son `qh2`/`q`.
- La tiolasa (ACAT1) condensa dos acetil-CoA en acetoacetil-CoA.

**Cetogénesis:**

- **HMG-CoA sintasa 2:** es el paso comprometido. La induce el ayuno (programa de ayuno,
  PPARα/PGC-1α).
- HMG-CoA liasa → acetoacetato ⇌ β-hidroxibutirato (BDH1, según el NADH/NAD⁺ mitocondrial).

El hígado **no puede usar** los cuerpos cetónicos porque carece de tioforasa (SCOT); los exporta
(cap. 17.3).

**Escenarios para estudiarlo:**

- **«ayuno»:** ~0,4 µmol/g/min de cuerpos cetónicos.
- **«mcad»** (deficiencia de MCAD): se ven la hipocetosis y el gasto de glucosa.

## 11. Síntesis de ácidos grasos y triacilgliceroles (caps. 21.1–21.2)

**Del citrato al palmitato:**

1. El citrato sale por el transportador de tricarboxilatos (CIC).
2. ATP-citrato liasa → acetil-CoA citosólico.
3. **Acetil-CoA carboxilasa:** la activa el citrato, la inhibe el palmitoil-CoA y la inactivan
   **AMPK y PKA** por fosforilación. La induce SREBP-1c/ChREBP.
4. **Ácido graso sintasa:** consume 7 malonil-CoA y 14 NADPH por palmitato.

El NADPH proviene de la vía de las pentosas y de la **enzima málica**.

**Triacilgliceroles y VLDL:**

- La GPAT esterifica el glicerol-3-fosfato y forma los TAG, que salen en las VLDL.
- La ATGL hidroliza los TAG almacenados.

## 12. Colesterol (cap. 21.4)

- Su síntesis va: acetoacetil-CoA citosólico → HMG-CoA (HMGCS1) → **HMG-CoA reductasa** →
  mevalonato → isoprenoides → escualeno → colesterol.
- La HMGCR es el paso limitante:
  - la inhibe el colesterol, por retroalimentación y vía SREBP-2;
  - la inactivan AMPK y PKA.
- El escenario **«estatina»** reduce su actividad al 10 % (inhibición competitiva). Su efecto
  secundario es que se acumula el HMG-CoA.

## 13. Nitrógeno: transaminación y ciclo de la urea (caps. 18.1–18.2)

- La **alanina** cede su grupo amino al α-cetoglutarato (ALT); el glutamato resultante libera
  NH₄⁺ en la mitocondria por la **glutamato deshidrogenasa**.
- La **glutamina** de la sangre se hidroliza por la glutaminasa hepática.
- El NH₄⁺ entra al ciclo de la urea:

| Paso | Enzima | Lugar | Notas |
|---|---|---|---|
| 1 | **Carbamoil-fosfato sintetasa I** | Mitocondria | 2 ATP. Activador obligado: el N-acetilglutamato (representado por su inductor, la arginina). Inhibida por su producto. |
| 2 | **Ornitina transcarbamilasa** | Mitocondria | La citrulina sale por ORNT1. |
| 3 | **Argininosuccinato sintetasa** | Citosol | El segundo N lo aporta el aspartato, que llega por la citrina (AGC). |
| 4 | Argininosuccinato liasa | Citosol | Fumarato → malato: el **«biciclo» de Krebs**. |
| 5 | Arginasa | Citosol | Urea + ornitina. |

Con el escenario **«deficit_otc»** (OTC al 1 %, carga proteica) se ve la **hiperamonemia**: el
NH₄⁺ mitocondrial se multiplica por ~8.

## 14. Etanol (caps. 14.3 y 21)

- **Ruta principal:** alcohol deshidrogenasa (citosol) → acetaldehído → aldehído
  deshidrogenasa 2 (mitocondria) → acetato, que se exporta. Ambas reacciones producen NADH.
- **Ruta inducible:** CYP2E1 (sistema MEOS del retículo liso), que consume NADPH y O₂.
  Parámetro *inducción de CYP2E1*.

El exceso de NADH desplaza los equilibrios redox:

- sube el **cociente lactato/piruvato**, lo que inhibe la gluconeogénesis desde lactato;
- sube el cociente **β-hidroxibutirato/acetoacetato**;
- se inhibe la β-oxidación;
- se favorece el G3P, sustrato de la esteatosis.

El escenario **«etanol»** muestra estos efectos.

## 15. Señalización hormonal y energética (caps. 12, 15 y 23)

| Señal | Modelo | Efectos principales |
|---|---|---|
| Insulina | Ocupación del receptor (K ≈ 200 pM) | Activa PDE3B (baja el AMPc), PP1 y PDP; induce el programa lipogénico (SREBP-1c) |
| Glucagón | Ocupación del receptor (K ≈ 30 pM) → adenilato ciclasa: dAMPc/dt = k_AC·(0,05 + glucagón) − k_PDE·(1 + 2·insulina)·AMPc | Sube el AMPc |
| PKA | ∝ AMPc² (cooperatividad de las subunidades reguladoras) | Fosforila: PFK-2/FBPasa-2, PK-L, GS, fosforilasa quinasa, ACC, HMGCR |
| Fosforilación φ | dφ/dt = k_quin·(0,05 + 3·PKA)·(1−φ) − k_fosf·(0,2 + 3·insulina + glc/(glc+15))·φ | Estado de fosforilación de las dianas de PKA; la PP1 la activan la insulina y la glucosa |
| AMPK | ∝ (AMP/ATP)² | Inactiva ACC (activa la β-oxidación) y HMGCR |
| Programa de ayuno | τ = 2 h hacia glucagón/(glucagón + insulina); CREB/CRTC2, FOXO1 y PGC-1α | Induce PEPCK, G6Pasa y HMGCS2; acelera la PDK |
| Programa lipogénico | τ = 6 h hacia una función de la insulina y la glucosa; SREBP-1c/ChREBP | Induce GK, ACC, FAS y ACLY |

El **páncreas automático** (parámetro) hace que la insulina y el glucagón sigan a la glucemia
portal, lo que cierra el lazo de la homeostasis de la glucosa (cap. 23.3).

## 16. Termodinámica y regulación: cómo leer los diagramas

Lehninger (cap. 15.1) distingue dos tipos de reacciones:

- **Cercanas al equilibrio** (|ΔG| pequeño). Su flujo neto lo deciden los cambios de
  concentración y pueden ir en ambos sentidos.
- **Lejos del equilibrio** (ΔG ≪ 0). Su velocidad depende de la actividad de la enzima, por lo
  que son los **puntos de control**.

El simulador calcula el ΔG real de cada reacción en cada instante y colorea las flechas en
consecuencia. El **análisis de control metabólico** (botón «Control de flujo»; cap. 15.1,
recuadro 15-1) cuantifica cuánto controla cada enzima un flujo: C^J_E = ∂ln J/∂ln E, y la suma
de todos los coeficientes es 1.
