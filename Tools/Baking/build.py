"""Rebuild the atlases in the Unity project using Python, Pillow and NumPy."""
import re
import sys
from pathlib import Path
from PIL import Image
from guns import bake as guns
from hulls import bake as hulls
from suits.tools import bake as suits

base = Path(__file__).resolve().parents[2] / "Game/Assets/Skybreak"
out = base / "Resources"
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
if "--hulls-only" in sys.argv:
    sys.exit(0)
guns.save_png(guns.build(), out / 'GunFinish.png')
suits.ROOT = out
suits.bake()
