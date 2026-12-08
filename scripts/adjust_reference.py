#!/usr/bin/env python3
"""Ajuste termodinámico del estado de referencia.

Las reacciones de equilibrio rápido (lista "fast_reactions" de data/calibration.json) deben estar
cerca del equilibrio en el estado de referencia: si no, la calibración les asigna una Vmax diminuta y
pierden su capacidad de reserva. Como ΔG_j = ΔG°'_j + RT Σ_i n_ij ln c_i + término de membrana es
lineal en x = ln c, se resuelve por mínimos cuadrados ponderados:

    min  Σ_i w_i (x_i − x0_i)²  +  W Σ_{j rápidas} (ΔG_j(x) − δ_j)²  +  W' Σ_{j lentas} max(0, s_j ΔG_j)²

con δ_j = −signo(v_j)·fast_dG (v_j del último cálculo de flujos) y s_j el signo de los flujos de las
reacciones reversibles lentas (para no invertirlas). Las especies de frontera no cambian.
Uso: adjust_reference.py flujos.json   (lo llama calibrate.py --adjust)
"""
import json, os, re, sys
import numpy as np

root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
model_path = os.path.join(root, 'data', 'hepatocyte.json')
cal = json.load(open(os.path.join(root, 'data', 'calibration.json')))
model = json.load(open(model_path))
fluxes = json.load(open(sys.argv[1]))
RT = 8.314462618 * model['constants'].get('temperature', 310.15) / 1000.0
F = 96.48533212  # kJ/(mol·V)
dpH = model['constants'].get('delta_pH', 0.5)

species = {s['id']: s for s in model['species']}
comps = {c['id']: c for c in model['compartments']}
dpsi = next(s['init'] for s in model['species'] if s['id'] == 'dpsi') / 1000.0

def parse(eq):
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

free = [s['id'] for s in model['species'] if not comps[s['comp']].get('boundary') and s.get('kind', 'metabolite') == 'metabolite'
        and s['init'] > 0 and not s.get('polymer')]
idx = {sp: k for k, sp in enumerate(free)}
x0 = np.log(np.array([species[sp]['init'] for sp in free]))
w = np.array([cal['anchored_species'].get(sp, 1.0) for sp in free])

rows, rhs, weights = [], [], []
def dg_row(r):
    """ΔG = a·x + b (kJ/mol)."""
    st = parse(r['eq'])
    a = np.zeros(len(free)); b = r['dG0'] if 'dG0' in r else None
    if b is None:
        if 'keq' not in r: return None, None
        dn = sum(n for sp, n in st.items() if not species[sp].get('polymer'))
        b = -RT * np.log(r['keq'] / 1000.0 ** dn)
    for sp, n in st.items():
        s = species[sp]
        if s.get('polymer'): continue
        c = s['init']
        if sp in idx: a[idx[sp]] += RT * n
        elif c > 0: b += RT * n * np.log(c)
        else: return None, None
        b -= RT * n * np.log(1000.0)                       # concentraciones en M
    b += r.get('z', 0) * F * dpsi + r.get('nH', 0) * np.log(10) * RT * dpH
    return a, b

fast = set(cal['fast_reactions'])
target = cal.get('fast_dG', 0.5)
report = []
for r in model['reactions']:
    if not r.get('eq') or '<=>' not in r['eq']: continue
    v = fluxes.get(r['id'], 0.0)
    if r['id'] in cal.get('directions', {}):
        v = cal['directions'][r['id']] * max(abs(v), 1e-9)   # sentido fisiológico fijado a mano
    elif r['id'] in cal['targets'] and cal['targets'][r['id']] != 0:
        v = cal['targets'][r['id']]          # el sentido de los intercambios lo fijan los objetivos
    a, b = dg_row(r)
    if a is None or abs(v) < 1e-12: continue
    dg = a @ x0 + b
    if r['id'] in fast:
        rows.append(a); rhs.append(-np.sign(v) * target - b); weights.append(30.0)
        report.append((r['id'], dg, -np.sign(v) * target))
    elif np.sign(v) * dg > -0.3:   # reacción lenta casi invertida: se aleja del equilibrio en el sentido del flujo
        rows.append(a); rhs.append(-np.sign(v) * 0.5 - b); weights.append(300.0)
        report.append((r['id'], dg, -np.sign(v) * 0.5))

A = np.vstack([np.diag(np.sqrt(w))] + [np.sqrt(wt) * row[None, :] for row, wt in zip(rows, weights)])
y = np.concatenate([np.sqrt(w) * x0, [np.sqrt(wt) * t for t, wt in zip(rhs, weights)]])
x = np.linalg.lstsq(A, y, rcond=None)[0]
c = np.exp(x)

text = open(model_path).read()
changes = []
for sp, k in idx.items():
    old = species[sp]['init']
    new = float(f"{c[k]:.4g}")
    if abs(np.log(new / old)) > 0.01:
        changes.append((sp, old, new))
        pat = re.compile(r'(\{ "id": "%s",[^\n]*?"init": )([-0-9.e]+)' % re.escape(sp))
        text, n = pat.subn(lambda m: m.group(1) + repr(new), text)
        assert n == 1, sp
open(model_path, 'w').write(text)
for rid, dg, t in report:
    print(f"  {rid:8s} ΔG {dg:7.2f} → objetivo {t:5.2f}")
print("concentraciones cambiadas:", ", ".join(f"{sp} {o:.3g}→{n:.3g}" for sp, o, n in changes))
