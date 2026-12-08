#!/usr/bin/env python3
"""Simula todos los escenarios con el motor (cell_cli) y escribe la tabla de resultados del
informe (docs/informe/generado/escenarios.tex). 2 h de simulación (4 h en ayuno y diabetes)."""
import csv, json, os, subprocess, tempfile

RAIZ = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")
CLI = os.path.join(RAIZ, "engine", "build", "cell_cli")
modelo = json.load(open(os.path.join(RAIZ, "data", "hepatocyte.json")))

COLS = [  # (columna del CSV, encabezado, decimales)
    ("glucose_output", "Glucosa", 2), ("glycogen", "Glucógeno", 0), ("lactate_uptake", "Lactato", 2),
    ("ketone_output", "Cetonas", 2), ("urea_output", "Urea", 3), ("aa_catabolism", "Cat. aa", 3),
    ("atp_adp_c", "ATP/ADP", 1), ("dpsi", "ΔΨ", 0), ("nh4_m", "NH₄⁺ₘ", 2), ("phe_c", "Phe", 2), ("leu_c", "Leu", 2),
]

def num(x, d):
    s = f"{x:.{d}f}".replace(".", ",")
    return s.replace("-", "−")

filas = []
for sc in modelo["scenarios"]:
    t = 14400 if sc["id"] in ("ayuno", "diabetes_t1") else 7200
    with tempfile.NamedTemporaryFile(suffix=".csv", delete=False) as f:
        ruta = f.name
    subprocess.run([CLI, "--model", os.path.join(RAIZ, "data", "hepatocyte.json"), "--scenario", sc["id"],
                    "--time", str(t), "--report", str(t), "--csv", ruta], cwd=RAIZ, capture_output=True, check=True)
    rows = list(csv.DictReader(open(ruta)))
    os.unlink(ruta)
    last = rows[-1]
    celdas = [num(float(last[c]), d) for c, _, d in COLS]
    filas.append(f"{sc['name']} ({t // 3600} h) & " + " & ".join(celdas) + r" \\")
    print(sc["id"], " ".join(celdas))

out = os.path.join(RAIZ, "docs", "informe", "generado", "escenarios.tex")
with open(out, "w") as f:
    f.write("% Generado por scripts/informe/resultados.py: no editar a mano.\n")
    f.write("{\\scriptsize\\setlength{\\tabcolsep}{3pt}\n\\begin{longtable}{@{}p{0.2\\linewidth}" + "r" * len(COLS) + "@{}}\n")
    f.write("\\caption{Estado del hepatocito simulado en cada escenario. Flujos en µmol/g/min (glucosa positiva: el hígado la libera; lactato positivo: lo capta); glucógeno en mM de glucosa; ΔΨ en mV; NH₄⁺ mitocondrial, fenilalanina y leucina citosólicas en mM.}\\label{tab:escenarios}\\\\\n")
    head = "\\toprule Escenario & " + " & ".join(h for _, h, _ in COLS) + " \\\\ \\midrule"
    f.write(head + " \\endfirsthead\n" + head + " \\endhead\n\\bottomrule \\endlastfoot\n")
    f.write("\n".join(filas) + "\n\\end{longtable}}\n")
print("→", os.path.relpath(out, RAIZ))
