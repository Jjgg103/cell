#!/usr/bin/env python3
"""Dibuja las estructuras químicas de los metabolitos (data/structures.json) como PNG para Unity.

Salida:
  unity/Assets/Resources/Structures/<clave>.png    estructura 2D (trazos claros, fondo transparente)
  unity/Assets/Resources/Structures/index.json     especie del modelo → clave, y fórmula de cada clave

Requiere RDKit y Pillow (pip install rdkit pillow). Cada imagen se recorta a su contenido para que
la estructura llene la tarjeta del diagrama. Las coordenadas 2D se generan con CoordGen; los grupos
abreviados (*) se rotulan con la etiqueta de 'labels' (CoA, ADP-ribosa, R₁…).
Uso: python3 scripts/structures.py [--size 420x300]
"""
import io, json, os, sys

from PIL import Image

from rdkit import Chem
from rdkit.Chem import rdDepictor
from rdkit.Chem.Draw import rdMolDraw2D

root = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')
data = json.load(open(os.path.join(root, 'data', 'structures.json')))
model = json.load(open(os.path.join(root, 'data', 'hepatocyte.json')))
out_dir = os.path.join(root, 'unity', 'Assets', 'Resources', 'Structures')
os.makedirs(out_dir, exist_ok=True)

W, H = 640, 460
if '--size' in sys.argv:
    W, H = map(int, sys.argv[sys.argv.index('--size') + 1].split('x'))

rdDepictor.SetPreferCoordGen(True)

# Paleta clara para fondo oscuro (colores CPK suavizados)
PALETTE = {
    -1: (0.92, 0.93, 0.97),   # por defecto
    0: (1.0, 0.78, 0.45),     # grupos abreviados (*)
    1: (0.92, 0.93, 0.97),
    6: (0.92, 0.93, 0.97),
    7: (0.55, 0.72, 1.0),
    8: (1.0, 0.45, 0.42),
    15: (1.0, 0.65, 0.25),
    16: (1.0, 0.9, 0.35),
}


SUB = str.maketrans('₀₁₂₃₄₅₆₇₈₉ₙₘ', '0123456789nm')


def rich(label):
    """Convierte subíndices Unicode (R₁, (Glc)ₙ) al marcado <sub> que entiende RDKit."""
    out, run = '', ''
    for ch in label + ' ':
        if ch in '₀₁₂₃₄₅₆₇₈₉ₙₘ':
            run += ch.translate(SUB)
            continue
        if run:
            out += f'<sub>{run}</sub>'
            run = ''
        out += ch
    return out[:-1]


def draw(key, spec):
    mol = Chem.MolFromSmiles(spec['smiles'])
    if mol is None:
        raise ValueError(f"SMILES no válido para {key}: {spec['smiles']}")
    labels = list(spec.get('labels', []))
    for atom in mol.GetAtoms():
        if atom.GetAtomicNum() == 0 and labels:
            atom.SetProp('atomLabel', rich(labels.pop(0)))
    rdDepictor.Compute2DCoords(mol)
    d = rdMolDraw2D.MolDraw2DCairo(W, H)
    o = d.drawOptions()
    o.setBackgroundColour((0, 0, 0, 0))
    o.clearBackground = True
    o.updateAtomPalette(PALETTE)
    o.setSymbolColour((0.92, 0.93, 0.97))
    o.bondLineWidth = 4
    o.scaleBondWidth = False
    o.minFontSize = 24
    o.maxFontSize = 40
    o.padding = 0.04
    o.addStereoAnnotation = False
    o.fixedBondLength = 52
    rdMolDraw2D.PrepareAndDrawMolecule(d, mol)
    d.FinishDrawing()
    img = Image.open(io.BytesIO(d.GetDrawingText())).convert('RGBA')
    box = img.getchannel('A').getbbox()
    if box:
        m = 10
        img = img.crop((max(0, box[0] - m), max(0, box[1] - m), min(img.width, box[2] + m), min(img.height, box[3] + m)))
    img.save(os.path.join(out_dir, key + '.png'), optimize=True)


def main():
    mols = data['molecules']
    for key, spec in mols.items():
        draw(key, spec)
    species_ids = {s['id'] for s in model['species']}
    unknown = [s for s in data['species'] if s not in species_ids]
    missing = [s['id'] for s in model['species'] if s['id'] not in data['species'] and s.get('kind', 'metabolite') == 'metabolite']
    bad_keys = [k for k in data['species'].values() if k not in mols]
    if unknown or bad_keys:
        sys.exit(f"Errores: especies inexistentes {unknown}, claves sin molécula {bad_keys}")
    index = {'species': data['species'], 'formula': {k: v.get('formula', '') for k, v in mols.items()}}
    json.dump(index, open(os.path.join(out_dir, 'index.json'), 'w'), ensure_ascii=False, indent=1)
    print(f"{len(mols)} estructuras dibujadas en {out_dir}")
    if missing:
        print("Especies del modelo sin estructura (no son moléculas o faltan):", ", ".join(missing))


if __name__ == '__main__':
    main()
