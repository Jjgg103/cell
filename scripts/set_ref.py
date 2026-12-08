#!/usr/bin/env python3
"""Cambia concentraciones iniciales (estado de referencia) en data/hepatocyte.json: set_ref.py id=valor ..."""
import re, sys, os
p = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'data', 'hepatocyte.json')
s = open(p).read()
for arg in sys.argv[1:]:
    k, v = arg.split('=')
    pat = re.compile(r'(\{ "id": "%s",[^\n]*?"init": )([-0-9.e]+)' % re.escape(k))
    s, n = pat.subn(lambda m: m.group(1) + v, s)
    assert n == 1, k
open(p, 'w').write(s)
