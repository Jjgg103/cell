#!/usr/bin/env python3
"""Inspecciona un CSV de cell_cli: muestra la evolución de especies y los flujos que más
producen/consumen una especie.  Uso: inspect.py archivo.csv [especie ...]"""
import csv, json, sys, os
rows = list(csv.DictReader(open(sys.argv[1])))
model = json.load(open(os.path.join(os.path.dirname(__file__), '..', 'data', 'hepatocyte.json')))
import re
def stoich(eq, sp):
    arrow = '<=>' if '<=>' in eq else '->'
    l, r = eq.split(arrow)
    def side(t):
        out = {}
        for part in t.split('+'):
            p = part.strip().split()
            if not p: continue
            if len(p) == 2: out[p[1]] = float(p[0])
            else: out[p[0]] = 1.0
        return out
    return side(r).get(sp, 0) - side(l).get(sp, 0)
for sp in sys.argv[2:]:
    print(f"== {sp}")
    for r in rows[:: max(1, len(rows)//8)] + [rows[-1]]:
        print(f"  t={float(r['t']):8.0f}  {sp}={float(r[sp]):.5g}")
    last = rows[-1]
    contrib = []
    for rx in model['reactions']:
        if not rx['eq']: continue
        n = stoich(rx['eq'], sp)
        if n: contrib.append((n * float(last['v_' + rx['id']]), rx['id']))
    contrib.sort()
    print("  consumo/producción al final (mM/s):", ", ".join(f"{i}:{v:.2e}" for v, i in contrib if abs(v) > 1e-6))
