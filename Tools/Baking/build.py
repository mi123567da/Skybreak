"""Bake the procedural UV reference set without replacing the painted atlases."""
import argparse
import re
from pathlib import Path
from PIL import Image
from guns import bake as guns
from hulls import bake as hulls
from suits.tools import bake as suits

root = Path(__file__).resolve().parents[2]
base = root / "Game/Assets/Skybreak"
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--hulls-only", action="store_true")
parser.add_argument("--mip5", action="store_true", help="Also export five-level RGB24 suit references")
args = parser.parse_args()
out = root / "Local/ProceduralAtlases"
out.mkdir(parents=True, exist_ok=True)
palettes = ("Paint", "Graphite", "Marine", "Conservatory", "Warehouse")
source = (base / 'Arena.cs').read_text(encoding='utf-8-sig')
for i, key in enumerate(palettes):
    colors = source.split("int[] " + key + " = {", 1)[1].split("};", 1)[0]
    rgb = tuple(int(token, 16) for token in re.findall("0x[0-9a-fA-F]{6}", colors))
    assert len(rgb) == 18
    hulls.PAINT = rgb
    hulls.RGB[:] = [[c >> 16, (c >> 8) & 255, c & 255] for c in rgb]
    filename = out / ("HullFinish" + (str(i) if i else "") + ".png")
    Image.fromarray(hulls.bake()).save(filename, compress_level=7)
    print(filename.name, key, flush=True)
if not args.hulls_only:
    guns.save_png(guns.build(), out / 'GunFinish.png')
    suits.ROOT = out
    suits.verify_source(base / "OperatorRig.cs")
    suits.bake(args.mip5)
