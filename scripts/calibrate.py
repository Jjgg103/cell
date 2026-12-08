#!/usr/bin/env python3
"""Calibración de las Vmax del modelo del hepatocito.

Método (documentado en docs/calibracion.md):
 1. Las concentraciones iniciales del modelo definen un estado de referencia postabsortivo.
 2. cell_cli --unit-rates da, para cada reacción, u_j = v_j/Vmax_j y ΔG_j en ese estado
    (incluye saturación, regulación alostérica, señales hormonales y fuerza protón-motriz).
 3. Se busca un vector de flujos v que cumpla el balance de masa S·v = 0 de las especies internas
    y el balance de carga de la membrana interna (Σ z·v = 0), que respete los flujos de intercambio
    objetivo y cuyos signos sean los que permite la termodinámica (v_j = Vmax_j·u_j con Vmax_j ≥ 0),
    alejándose lo mínimo (en escala relativa) de los flujos que daban las Vmax previas.
 4. Vmax_j = v_j/u_j. El estado de referencia pasa a ser un estado estacionario exacto del modelo.
"""
import json, os, re, subprocess, sys
import numpy as np
from scipy.optimize import lsq_linear

root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
model_path = os.path.join(root, 'data', 'hepatocyte.json')
cal = json.load(open(os.path.join(root, 'data', 'calibration.json')))
model = json.load(open(model_path))
cli = os.path.join(root, 'engine', 'build', 'cell_cli')

out = subprocess.run([cli, '--model', model_path, '--scenario', cal['scenario'], '--unit-rates'],
                     capture_output=True, text=True, check=True).stdout
ur = {r['id']: r for r in json.loads(out)['reactions']}

species = {s['id']: s for s in model['species']}
comps = {c['id']: c for c in model['compartments']}
def internal(sid):
    s = species[sid]
    return not comps[s['comp']].get('boundary') and not s.get('fixed') and s.get('kind', 'metabolite') == 'metabolite' \
        and sid not in cal['excluded_species']

def parse(eq):
    if not eq: return {}
    arrow = '<=>' if '<=>' in eq else '->'
    l, r = eq.split(arrow)
    st = {}
    for side, sign in ((l, -1), (r, 1)):
        for part in side.split('+'):
            p = part.split()
            if not p: continue
            n, sp = (float(p[0]), p[1]) if len(p) == 2 else (1.0, p[0])
            st[sp] = st.get(sp, 0) + sign * n
    return st

rx = model['reactions']
R = len(rx)
ids = [r['id'] for r in rx]
S = [parse(r['eq']) for r in rx]
rows_species = sorted({sp for st in S for sp in st if internal(sp)})
u = np.array([ur[i]['unit'] for i in ids])
prior = np.array([r['vmax'] for r in rx]) * u
cap = cal['vmax_cap']

lb = np.zeros(R); ub = np.zeros(R)
for j in range(R):
    if u[j] > 0: lb[j], ub[j] = 0.0, cap * u[j]
    elif u[j] < 0: lb[j], ub[j] = cap * u[j], 0.0
    else: lb[j], ub[j] = -1e-15, 1e-15
    # Toda reacción con velocidad no nula en la referencia debe llevar algo de flujo, para que su
    # Vmax calculada no sea cero (una enzima "muerta") ni conserve un valor que rompa el estacionario.
    floor = 0.0 if ids[j] in cal.get('no_floor', []) else min(1e-5, 0.01 * abs(rx[j]['vmax'] * u[j]))
    if u[j] > 0: lb[j] = max(lb[j], floor)
    elif u[j] < 0: ub[j] = min(ub[j], -floor)
# Reacciones con Vmax fijada a mano (transportes casi en equilibrio en la referencia o rutas
# que no funcionan en ella, como la fructólisis): su flujo es el que da esa Vmax.
for k, vm in cal.get('fixed_vmax', {}).items():
    j = ids.index(k)
    rx[j]['vmax'] = vm
    prior[j] = vm * u[j]
    lb[j] = ub[j] = prior[j]
if '--hard' in sys.argv:   # diagnóstico: los objetivos pasan a ser restricciones exactas
    for k, t in cal['targets'].items():
        j = ids.index(k)
        if (u[j] > 0 and t >= 0) or (u[j] < 0 and t <= 0):
            lb[j] = ub[j] = t
        else:
            print(f"objetivo {k}={t} imposible: u={u[j]:.2e}")
for k, vmin in cal.get('minimum', {}).items():
    j = ids.index(k)
    if u[j] > 0: lb[j] = max(lb[j], min(vmin, ub[j]))

# Programa lineal (HiGHS): variables v, desviaciones de los objetivos (±), desviaciones de los
# flujos previos (±) y holguras de balance (±, muy penalizadas: indican estados de referencia
# termodinámicamente incompatibles con los flujos pedidos).
from scipy.optimize import linprog
tg = list(cal['targets'].items())
T, B = len(tg), len(rows_species) + 1
nv = R + 2 * T + 2 * R + 2 * B
iv = lambda j: j
itp = lambda k: R + 2 * k
ipp = lambda j: R + 2 * T + 2 * j
ibs = lambda i: R + 2 * T + 2 * R + 2 * i
c = np.zeros(nv)
for k, (rid, t) in enumerate(tg):
    c[itp(k)] = c[itp(k) + 1] = 100.0 / max(abs(t), 1e-4)
for j in range(R):
    c[ipp(j)] = c[ipp(j) + 1] = 1.0 / (abs(prior[j]) + 1e-4)
for i in range(B):
    c[ibs(i)] = c[ibs(i) + 1] = 1e5
Aeq, beq = [], []
balrows = []
for sp in rows_species:
    row = np.zeros(R)
    for j, st in enumerate(S):
        if sp in st: row[j] = st[sp]
    balrows.append((sp, row))
balrows.append(('ΔΨ (carga)', np.array([r.get('z', 0.0) for r in rx])))
for i, (sp, row) in enumerate(balrows):
    full = np.zeros(nv); full[:R] = row; full[ibs(i)] = 1; full[ibs(i) + 1] = -1
    Aeq.append(full); beq.append(0.0)
for k, (rid, t) in enumerate(tg):
    full = np.zeros(nv); full[ids.index(rid)] = 1; full[itp(k)] = -1; full[itp(k) + 1] = 1
    Aeq.append(full); beq.append(t)
for j in range(R):
    full = np.zeros(nv); full[j] = 1; full[ipp(j)] = -1; full[ipp(j) + 1] = 1
    Aeq.append(full); beq.append(prior[j])
bounds = [(lb[j], ub[j]) for j in range(R)] + [(0, None)] * (nv - R)
# Primero sin holguras (balances exactos); si no hay solución, con holguras para diagnosticar.
strict = list(bounds)
for i in range(B): strict[ibs(i)] = strict[ibs(i) + 1] = (0, 0)
res = linprog(c, A_eq=np.array(Aeq), b_eq=np.array(beq), bounds=strict, method='highs')
if res.status != 0:
    print('sin solución con balances exactos; se usan holguras para el diagnóstico')
    # ¿Qué mínimos de flujo (floors) impiden la solución exacta?
    for j in range(R):
        if lb[j] > 0 or ub[j] < 0:
            trial = list(strict)
            trial[j] = (min(lb[j], 0.0), max(ub[j], 0.0))
            r2 = linprog(c, A_eq=np.array(Aeq), b_eq=np.array(beq), bounds=trial, method='highs')
            if r2.status == 0:
                print(f"   liberar el flujo mínimo de {ids[j]} hace factible el problema (u={u[j]:.2e})")
    res = linprog(c, A_eq=np.array(Aeq), b_eq=np.array(beq), bounds=bounds, method='highs')
if res.status != 0:
    sys.exit("programa lineal sin solución: " + res.message)
v = res.x[:R]
slack = {balrows[i][0]: res.x[ibs(i)] - res.x[ibs(i) + 1] for i in range(B)}
bad = {k: x for k, x in slack.items() if abs(x) > 1e-9}
if bad:
    print("¡BALANCES IMPOSIBLES con los signos termodinámicos del estado de referencia!:")
    for k, x in sorted(bad.items(), key=lambda kv: -abs(kv[1])):
        print(f"   {k}: holgura {x:.2e} mM/s  (reacciones: " + ", ".join(
            f"{ids[j]}[u={u[j]:.1e},ΔG={ur[ids[j]]['dG'] if ur[ids[j]]['dG'] is not None else float('nan'):.1f}]"
            for j in range(R) if S[j].get(k, 0) != 0 or (k.startswith('ΔΨ') and rx[j].get('z'))) + ")")

# Informe
bal = {sp: sum(S[j].get(sp, 0) * v[j] for j in range(R)) for sp in rows_species}
worst = sorted(bal.items(), key=lambda kv: -abs(kv[1]))[:6]
print("mayores residuos de balance (mM/s):", ", ".join(f"{k}:{x:.1e}" for k, x in worst))
print("objetivos:")
for k, t in cal['targets'].items():
    print(f"  {k:10s} objetivo {t: .5f}  obtenido {v[ids.index(k)]: .5f}")
print(f"\n{'reacción':12s} {'v (mM/s)':>11s} {'ΔG':>7s} {'Vmax previa':>12s} {'Vmax nueva':>11s} {'reserva':>8s}")
newv = {}
for j, r in enumerate(rx):
    if u[j] != 0 and abs(v[j]) > 1e-12:
        vm = v[j] / u[j]
    else:
        vm = r['vmax']          # sin flujo en la referencia: se conserva la Vmax previa
    newv[r['id']] = float(f"{vm:.4g}")
    flag = '  <<' if r['vmax'] > 0 and (vm / r['vmax'] > 5 or vm / r['vmax'] < 0.2) else ''
    reserve = 1.0 / abs(u[j]) if u[j] != 0 else float('inf')   # Vmax / v en la referencia
    print(f"{r['id']:12s} {v[j]: 11.3e} {(ur[r['id']]['dG'] if ur[r['id']]['dG'] is not None else float('nan')): 7.2f} {r['vmax']:12.4g} {newv[r['id']]:11.4g} {reserve:8.1f}{flag}")

if '--flux-out' in sys.argv:
    json.dump({ids[j]: float(v[j]) for j in range(R)}, open(sys.argv[sys.argv.index('--flux-out') + 1], 'w'))
if '--write' in sys.argv and bad:
    sys.exit("\nNo se escriben las Vmax: el estado de referencia no es factible.")
if '--write' in sys.argv:
    text = open(model_path).read()
    for rid, vm in newv.items():
        pat = re.compile(r'(\{ "id": "%s",(?:(?!\{ "id": ")[\s\S])*?"vmax": )([-0-9.e]+)' % re.escape(rid))
        text, n = pat.subn(lambda m: m.group(1) + repr(vm), text, count=1)
        assert n == 1, rid
    open(model_path, 'w').write(text)
    print("\nVmax escritas en", model_path)
