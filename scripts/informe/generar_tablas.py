#!/usr/bin/env python3
"""Genera las tablas del informe (docs/informe/generado/*.tex) a partir del modelo
(data/hepatocyte.json) y de la capa didáctica (data/biochem.json), para que el informe
y el simulador describan exactamente las mismas reacciones, enzimas y cofactores.

  · <ruta>.tex           reacciones y pasos enzimáticos con enzima, EC, gen, ecuación
                         balanceada, cofactores, vitaminas y ΔG°'
  · <ruta>_reg.tex       regulación alostérica, covalente/hormonal y transcripcional
  · vitaminas.tex        vitamina → coenzima → enzimas del modelo que la necesitan
  · conexiones.tex       metabolitos compartidos entre rutas (los nudos del mapa)
  · resumen_rutas.tex    ecuación global de cada ruta
"""
import json
import os
import re
from collections import OrderedDict, defaultdict

RAIZ = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
OUT = os.path.join(RAIZ, "docs", "informe", "generado")

modelo = json.load(open(os.path.join(RAIZ, "data", "hepatocyte.json")))
didac = json.load(open(os.path.join(RAIZ, "data", "biochem.json")))
especies = {s["id"]: s for s in modelo["species"]}
rutas = OrderedDict((p["id"], p) for p in modelo["pathways"])
DR = didac["reactions"]
DP = didac["pathways"]
DS = didac.get("species", {})


def tex(s):
    """Escapa texto para LaTeX (lualatex + fontspec: el Unicode pasa tal cual)."""
    if s is None:
        return ""
    s = str(s)
    rep = {"\\": r"\textbackslash{}", "&": r"\&", "%": r"\%", "$": r"\$", "#": r"\#",
           "_": r"\_", "{": r"\{", "}": r"\}", "~": r"\textasciitilde{}", "^": r"\^{}"}
    return "".join(rep.get(c, c) for c in s)


def flecha(eq):
    return eq.replace("<=>", "⇌").replace("->", "→")


def nombre_especie(sid):
    if "/" in sid:  # cociente (NADH/NAD⁺)
        a, b = sid.split("/")
        return f"{nombre_especie(a)}/{nombre_especie(b)}"
    if sid in especies:
        return especies[sid]["name"]
    if sid in DS:
        return DS[sid]["name"]
    return sid


SENAL = {
    "phospho": ("activa al fosforilarla la PKA (glucagón, AMPc)", "inactivada al fosforilarla la PKA (glucagón, AMPc); la insulina la desfosforila"),
    "insulin": ("estimulada por la insulina (PP1)", "inhibida por la insulina"),
    "lipo_gene": ("inducida por el programa lipogénico (insulina, SREBP-1c, ChREBP)", "reprimida por el programa lipogénico"),
    "gng_gene": ("inducida por el programa gluconeogénico (glucagón/CREB, glucocorticoides)", "reprimida por la insulina (FOXO1)"),
    "ampk": ("activada por la AMPK", "inhibida al fosforilarla la AMPK (AMP alto)"),
    "pdh_a": ("fracción activa según PDK (inhibe) y PDP (activa)", "inactivada por la PDK"),
}


def senales(r):
    out = []
    for s in r.get("sig", []):
        on, off = SENAL.get(s["s"], (s["s"], s["s"]))
        out.append(on if s.get("mode", "on") == "on" else off)
    return out


def lista(xs):
    return ", ".join(tex(x) for x in xs) if xs else "—"


def reacciones_de(pid):
    return [r for r in modelo["reactions"] if pid in r.get("pathways", [])]


def fila_reaccion(i, r):
    d = DR.get(r["id"], {})
    nombre = d.get("label", r.get("enzyme", r["name"]))
    ec = r.get("ec", "")
    gen = r.get("gene", "")
    meta = " · ".join(x for x in [("EC " + ec) if ec else "", gen] if x)
    eq = d.get("eq", flecha(r["eq"]))
    cof = d.get("cof", [])
    vit = d.get("vit", [])
    extra = []
    if d.get("H"):
        h = d["H"]
        extra.append(f"{abs(h)} H⁺ " + ("matriz → espacio intermembrana" if h > 0 else "espacio intermembrana → matriz"))
    if d.get("co"):
        extra.append("Cotransporte: " + ", ".join(d["co"]))
    dg = r.get("dG0")
    dgs = "—" if dg is None else f"{dg:+.1f}".replace(".", ",").replace("-", "−")
    if r.get("estimated") and dg is not None:
        dgs += "*"
    celda_cof = []
    if cof:
        celda_cof.append(r"\textbf{Cof.:} " + lista(cof))
    if vit:
        celda_cof.append(r"\textbf{Vit.:} " + lista(vit))
    for x in extra:
        celda_cof.append(tex(x))
    filas = [f"{i} & \\textbf{{{tex(nombre)}}}" + (f"\\newline{{\\footnotesize {tex(meta)}}}" if meta else "") +
             f" & {tex(eq)} & {r' \newline '.join(celda_cof) if celda_cof else '—'} & {dgs} \\\\"]
    for k, st in enumerate(d.get("steps", [])):
        if len(d["steps"]) == 1 and st.get("label") == nombre:
            continue
        sm = ("EC " + st["ec"]) if st.get("ec") else ""
        sv = st.get("vit", [])
        filas.append(f"& \\quad {chr(97 + k)}) {tex(st.get('label', ''))}" + (f"\\newline\\quad{{\\footnotesize {tex(sm)}}}" if sm else "") +
                     f" & {{\\small {tex(st.get('eq', ''))}}} & {('{\\small Vit.: ' + lista(sv) + '}') if sv else ''} & \\\\")
    if d.get("note"):
        filas.append(f"& \\multicolumn{{4}}{{p{{0.86\\linewidth}}}}{{\\footnotesize\\itshape {tex(d['note'])}}} \\\\")
    return "\n".join(filas) + "\n\\midrule"


def tabla_ruta(pid):
    rs = reacciones_de(pid)
    p = rutas[pid]
    out = [
        "% Generado por scripts/informe/generar_tablas.py: no editar a mano.",
        r"{\small",
        r"\begin{longtable}{@{}L{0.025\linewidth}L{0.24\linewidth}L{0.34\linewidth}L{0.22\linewidth}L{0.05\linewidth}@{}}",
        rf"\caption{{Reacciones de «{tex(p['name'])}» en el modelo ({len(rs)} reacciones). Las letras son los pasos enzimáticos que el motor agrupa en una sola reacción cinética. ΔG°' en kJ/mol (* estimado).}}\label{{tab:{pid}}}\\",
        r"\toprule \# & Enzima o transportador & Reacción & Cofactores, vitaminas, H⁺ & ΔG°' \\ \midrule \endfirsthead",
        r"\toprule \# & Enzima o transportador & Reacción & Cofactores, vitaminas, H⁺ & ΔG°' \\ \midrule \endhead",
        r"\bottomrule \endlastfoot",
    ]
    for i, r in enumerate(rs, 1):
        out.append(fila_reaccion(i, r))
    out.append(r"\end{longtable}}")
    return "\n".join(out) + "\n"


def tabla_regulacion(pid):
    filas = []
    for r in reacciones_de(pid):
        act = [nombre_especie(a["s"]) for a in r.get("act", [])]
        inh = [nombre_especie(a["s"]) for a in r.get("inh", [])]
        sig = senales(r)
        if not (act or inh or sig):
            continue
        nombre = DR.get(r["id"], {}).get("label", r.get("enzyme", r["name"]))
        filas.append(f"{tex(nombre)} & {lista(act)} & {lista(inh)} & {lista(sig)} \\\\")
    if not filas:
        return "% Generado: la ruta no tiene enzimas reguladas en el modelo.\n"
    return "\n".join([
        "% Generado por scripts/informe/generar_tablas.py: no editar a mano.",
        r"{\small",
        r"\begin{longtable}{@{}L{0.23\linewidth}L{0.19\linewidth}L{0.2\linewidth}L{0.29\linewidth}@{}}",
        rf"\caption{{Regulación de «{tex(rutas[pid]['name'])}» tal como la implementa el modelo.}}\label{{tab:{pid}-reg}}\\",
        r"\toprule Enzima & Activadores alostéricos & Inhibidores & Control covalente, hormonal o génico \\ \midrule \endfirsthead",
        r"\toprule Enzima & Activadores alostéricos & Inhibidores & Control covalente, hormonal o génico \\ \midrule \endhead",
        r"\bottomrule \endlastfoot",
        *filas,
        r"\end{longtable}}", ""])


def tabla_vitaminas():
    uso = defaultdict(set)

    def add(vs, quien):
        for v in vs:
            clave = re.split(r"\s*[→(]", v)[0].strip()
            uso[(clave, v)].add(quien)

    for rid, d in DR.items():
        nombre = d.get("label", rid)
        add(d.get("vit", []), nombre)
        for st in d.get("steps", []):
            add(st.get("vit", []), st.get("label", nombre))
    # agrupar por vitamina (B1, B2…) uniendo las variantes de texto
    por = OrderedDict()
    for (clave, v), quien in sorted(uso.items(), key=lambda kv: kv[0][0]):
        e = por.setdefault(clave, {"desc": set(), "enz": set()})
        e["desc"].add(v)
        e["enz"] |= quien
    filas = []
    for clave, e in por.items():
        desc = max(e["desc"], key=len)
        filas.append(f"{tex(desc)} & {tex(', '.join(sorted(e['enz'])))} \\\\ \\midrule")
    return "\n".join([
        "% Generado por scripts/informe/generar_tablas.py: no editar a mano.",
        r"{\small",
        r"\begin{longtable}{@{}L{0.27\linewidth}L{0.66\linewidth}@{}}",
        r"\caption{Vitaminas y coenzimas que derivan de ellas, con las enzimas del modelo que las necesitan.}\label{tab:vitaminas}\\",
        r"\toprule Vitamina → coenzima & Enzimas (y pasos enzimáticos) \\ \midrule \endfirsthead",
        r"\toprule Vitamina → coenzima & Enzimas (y pasos enzimáticos) \\ \midrule \endhead",
        r"\bottomrule \endlastfoot",
        *filas,
        r"\end{longtable}}", ""])


def base(n):
    return n.split("@")[0]


def tabla_conexiones():
    en = defaultdict(list)
    for pid, p in rutas.items():
        if pid in ("intercambio", "senalizacion"):
            continue
        lay = DP.get(pid, {}).get("layout") or p.get("layout", {})
        for k in lay:
            b = base(k)
            if pid not in en[b]:
                en[b].append(pid)
    monedas = {s["id"] for s in modelo["species"] if s.get("currency")}
    filas = []
    for sid, ps in sorted(en.items(), key=lambda kv: (-len(kv[1]), nombre_especie(kv[0]))):
        if len(ps) < 2 or sid in monedas:
            continue
        filas.append(f"{tex(nombre_especie(sid))} & {len(ps)} & {tex(', '.join(rutas[p]['name'] for p in ps))} \\\\")
    return "\n".join([
        "% Generado por scripts/informe/generar_tablas.py: no editar a mano.",
        r"{\small",
        r"\begin{longtable}{@{}L{0.26\linewidth}L{0.03\linewidth}L{0.62\linewidth}@{}}",
        r"\caption{Metabolitos que conectan rutas (aparecen en dos o más diagramas). Se omiten las «monedas» (ATP, NAD(P)H, CoA…), comunes a casi todas.}\label{tab:conexiones}\\",
        r"\toprule Metabolito & n & Rutas que lo comparten \\ \midrule \endfirsthead",
        r"\toprule Metabolito & n & Rutas que lo comparten \\ \midrule \endhead",
        r"\bottomrule \endlastfoot",
        *filas,
        r"\end{longtable}}", ""])


def tabla_resumen():
    filas = []
    for pid, p in rutas.items():
        s = DP.get(pid, {}).get("summary")
        if s:
            filas.append(f"\\textbf{{{tex(p['name'])}}} & {tex(s)} \\\\ \\midrule")
    return "\n".join([
        "% Generado por scripts/informe/generar_tablas.py: no editar a mano.",
        r"{\small",
        r"\begin{longtable}{@{}L{0.21\linewidth}L{0.72\linewidth}@{}}",
        r"\caption{Ecuación global de cada ruta (Nelson y Cox, \emph{Lehninger}).}\label{tab:resumen}\\",
        r"\toprule Ruta & Ecuación global \\ \midrule \endfirsthead",
        r"\toprule Ruta & Ecuación global \\ \midrule \endhead",
        r"\bottomrule \endlastfoot",
        *filas,
        r"\end{longtable}}", ""])


def main():
    os.makedirs(OUT, exist_ok=True)
    for pid in rutas:
        open(os.path.join(OUT, f"{pid}.tex"), "w").write(tabla_ruta(pid))
        open(os.path.join(OUT, f"{pid}_reg.tex"), "w").write(tabla_regulacion(pid))
    open(os.path.join(OUT, "vitaminas.tex"), "w").write(tabla_vitaminas())
    open(os.path.join(OUT, "conexiones.tex"), "w").write(tabla_conexiones())
    open(os.path.join(OUT, "resumen_rutas.tex"), "w").write(tabla_resumen())
    n = sum(len(reacciones_de(p)) for p in rutas)
    print(f"tablas: {len(rutas)} rutas, {n} filas de reacción → {os.path.relpath(OUT, RAIZ)}")


if __name__ == "__main__":
    main()
