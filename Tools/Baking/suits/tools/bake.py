"""Bake the three Skybreak suit albedos. Python 3.10+, NumPy and Pillow only."""
from pathlib import Path
import re
import argparse

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
NAMES = "Black Rubber Blue Slate Edge Silver Ivory Oxblood Red Orange Brass Signal Fire Amber White Teal Mint Ice Sand".split()
STATES = ("SuitFinish", "SuitHit", "SuitGuard")
BASE = (0x131920, 0x212932, 0x2e3e4b, 0x485967, 0x62737b, 0x9aa6a5, 0xd7cfb8, 0x602d2d,
        0xae3732, 0xcc642d, 0xad8554, 0xe34736, 0xd45a23, 0xee9742, 0xf1c98a, 0x42877e,
        0x74bcac, 0x95c6bd, 0xc7a16b)
CHANGES = ((), (0xca5336, 0xf2995e, 0xc18853, 0xe2b983), (0x376d71, 0x85c6bd, 0x548f93, 0xa1cbc1))
MAIN = {0: 0, 2: 1, 4: 2, 6: 3, 16: 4, 18: 6, 20: 8, 22: 9}
SMALL = {32: 5, 33: 7, 34: 10, 35: 11, 36: 15, 38: 18,
         40: 0, 41: 1, 42: 2, 43: 3, 44: 4, 45: 6, 46: 8, 47: 9}
ROUND = {48: 15, 50: 16, 58: 0, 59: 4}
SLOTS = {**MAIN, **SMALL, **ROUND, 51: None, 52: None}
SS = 3
PI = np.pi


def palettes():
    out = []
    for changes in CHANGES:
        colors = list(BASE)
        for index, color in zip((8, 11, 15, 16), changes):
            colors[index] = color
        out.append(np.array([[(c >> s) & 255 for s in (16, 8, 0)] for c in colors], np.float64))
    return out


def verify_source(path):
    """Fail loudly if Ink order, colors or state deltas in the supplied rig have drifted."""
    source = path.read_text(encoding="utf-8-sig")
    names = re.findall(r"\w+", re.search(r"enum Ink\s*\{([^}]+)\}", source)[1])
    assert names in (NAMES, NAMES[:-1]), f"Unexpected Ink order: {names}"
    rgb_match = re.search(r"int\[\]\s+rgb\s*=\s*\{([^}]+)\}", source)
    if rgb_match is None:
        # The integrated rig no longer contains Swatches. The pre-integration
        # C# palette is kept above to allow identical standalone re-bakes.
        for var, state in zip(("palette", "contact", "protection"), STATES):
            assert re.search(rf'{var}\s*=\s*Resources\.Load<Texture2D>\("{state}"\)', source)
        print(f"Verified integrated {len(names)}-Ink rig and 3 texture bindings. Using V3 baked palette.")
        return
    rgb = rgb_match[1]
    assert tuple(int(c, 16) for c in re.findall(r"0x\w+", rgb)) == BASE[:len(names)]
    edits = re.findall(r"rgb\[\(int\)Ink\.(\w+)\]\s*=\s*(0x\w+)", source)
    assert [(n, int(c, 16)) for n, c in edits] == [(NAMES[i], c) for group in CHANGES[1:]
                                                  for i, c in zip((8, 11, 15, 16), group)]
    print(f"Verified {len(names)} base colors + {len(edits)} overrides from {path.name}")


def rect(cell):
    size = 128 if cell in MAIN or cell in (48, 52) else 64
    return (cell % 8) * 64, (cell // 8) * 64, 256 if cell == 52 else 128 if cell in (36, 38) else size, size, size // 8


def lin(color):
    c = np.clip(color / 255., 0, 1)
    return np.where(c <= .04045, c / 12.92, ((c + .055) / 1.055) ** 2.4)


def srgb(c):
    return 255 * np.where(c <= .0031308, 12.92 * c, 1.055 * np.maximum(c, 0) ** (1 / 2.4) - .055)


def match(image, target, mask=None):
    # Balance *linear-light* averages, so the normal mips retain the Ink value.
    src = np.clip(image, 0, 255)
    for _ in range(4):
        avg = lin(src if mask is None else src[mask]).mean(axis=0 if mask is not None else (0, 1))
        src = np.clip(src + target - srgb(avg), 0, 255)
    return src


def sat(a):
    return np.clip(a, 0, 1)


def g(d, width=1):
    return np.exp(-np.square(d / width))


def band(d, width):
    return sat(.5 + SS * (width / 2 - np.abs(d)))


def segment(x, y, a, b):
    u, v = b[0] - a[0], b[1] - a[1]
    t = sat(((x - a[0]) * u + (y - a[1]) * v) / (u*u + v*v))
    return np.hypot(x - a[0] - t * u, y - a[1] - t * v)


class Patch:
    """Layered sRGB albedo at 3x. Distances and stroke widths are output texels."""
    def __init__(self, cell, base):
        _, _, w, h, border = rect(cell)
        self.w, self.h = w - 2 * border, h - 2 * border
        y, x = np.mgrid[:self.h * SS, :self.w * SS]
        self.x, self.y = (x + .5) / SS, (y + .5) / SS
        self.edge = np.minimum.reduce([self.x, self.w-self.x, self.y, self.h-self.y])
        self.rng = np.random.default_rng(906031 + cell * 59)
        self.base = base
        self.rgb = np.broadcast_to(base, (*x.shape, 3)).copy()

    def shade(self, amount, color=(1, 1, 1)):
        self.rgb += np.asarray(amount)[..., None] * color

    def paint(self, mask, color, opacity=1):
        self.rgb += (color - self.rgb) * (opacity * sat(mask))[..., None]

    def path(self, points, width, value, color=(1, 1, 1)):
        d = np.minimum.reduce([segment(self.x, self.y, a, b) for a, b in zip(points, points[1:])])
        self.shade(value * band(d, width), color)

    def seam(self, points, deep=1):
        d = np.minimum.reduce([segment(self.x, self.y, a, b) for a, b in zip(points, points[1:])])
        self.shade(deep * (-11*g(d, 3) - 33*g(d, .73) + 16*g(d-1.4, .4)))
        self.path([(u+.38, v+1.18) for u, v in points], .64, deep*19)

    def screw(self, cx, cy, r=2.5):
        x = (self.x-cx)/r
        y = (self.y-cy)/r
        d = np.hypot(x, y)
        a = np.arctan2(y, x)
        self.shade(-14*g(d, 1.45) - 43*g(d-.91, .23) + (21 + y*20)*g(d-1.13, .1))
        self.paint(sat((.79 - d)*9), np.array([73., 80., 83.]), .82)
        self.shade(30 * g(d-.55, .14) * (-y+.5) - 45*sat((.3 + .06*np.cos(a*6)-d)*10))

    def grain(self, power, brushed=False):
        x, y = self.x, self.y
        noise = self.rng.standard_normal((self.h*SS, self.w*SS))
        texture = self.rng.standard_normal((self.h, self.w)).repeat(SS, 0).repeat(SS, 1)
        self.shade(power*(noise*1.1 + texture*.84))
        if brushed:
            self.shade(power * (np.sin(3.6*y + np.sin(x*.05)) + self.rng.normal(size=(len(y), 1))*1.6))

    def wear(self, strength=1):
        # Localised paint loss along the face edge. Interior scuffs are sparse.
        x, y = self.x, self.y
        coarse = self.rng.random(((self.h+2)//3, (self.w+2)//3)).repeat(3*SS, 0).repeat(3*SS, 1)[:len(x), :x.shape[1]]
        speck = self.rng.random(x.shape)
        self.shade(50*strength*sat((coarse + speck*.28 - .87)*6)*g(self.edge-1.3, 1.8),
                   (1, 1.06, 1.09))
        for _ in range(9 if self.w == 96 else 4):
            u, v = self.rng.uniform(0, (self.w, self.h))
            p = [(u, v), (u+self.rng.uniform(2, 14), v+self.rng.uniform(-7, .5))]
            self.path(p, self.rng.uniform(.28, .65), strength*self.rng.uniform(14, 46), (.92, 1, 1.1))

    def bevel(self, power=1):
        x, y, d = self.x, self.y, self.edge
        key = np.where((x == d) | (y == d), 1., -.55)
        self.shade(power * (-14*g(d, 3.8) - 21*g(d, .7) + (24+key*23)*g(d-1.36, .66)
                            + (8+5*key)*g(d-2.58, .82)))
        self.shade(power * (-10*g(self.h-y, 9) + 9*g(y-3, 7)), (.8, .95, 1.13))

    def cloth(self, k, large):
        x, y = self.x, self.y
        # Interlocked bias plies. Mips turn these back into the original neutral.
        a, b = (x*.82 + y*.57), (x*.57 - y*.82)
        warp = np.sin(a*PI/1.69)
        weft = np.sin(b*PI/1.69)
        top = np.sin((a+b)*PI/3.38) > 0
        self.shade(5.3*np.where(top, warp, weft) + 2.6*np.sin((a-b)*PI/5.07))
        self.shade(5.3*np.sin(x*.124 + y*.061) - 9*g(x-self.w*.88, 4))
        if large:
            # Double needle binding, with a recessed welt and ends on the thread.
            for p in (12, 84):
                dx = x - p + .4*np.sin(y*.16)
                self.shade(-15*g(dx, 3.4) + 10*g(dx+2.5, 1) - 12*g(dx, 1.1))
                for s in (-1, 1):
                    z = dx - s*3.22
                    t = (y+s*.42) % 5 - 2.5
                    self.shade(22*band(z+t*.16, 1.14)*band(t, 3.55) - 9*g(z, 1.15)*g(t+1.9, .8))
            if k == 0:
                self.shade(-6*g((y-5*np.cos(x*.063)) % 16 - 4, 1.9) +
                           5*g((y-5*np.cos(x*.063)) % 16 - 2, 1.3))
        else:
            self.shade(-8*g((x + .2*y) % 6 - 3, 1.1) + 5*g((x + .2*y) % 6 - 1.6, .7))
        self.grain(1.48)
        self.bevel(.57)

    def plate(self, k):
        x, y = self.x, self.y
        spec = .8 if k in (6, 8, 9) else 1.
        self.shade(spec*(13*g(y-.24*x-8, 26) - 10*g(y-.13*x-71, 17) + 6*g(x+1.5*y-131, 19)),
                   (.83, 1, 1.21))
        self.shade(4.1*np.sin(.042*x - .014*y) + 3.9*np.cos(.07*x+.079*y))
        self.grain(2.55 if k != 4 else 3.2, k == 4)
        self.bevel(1.04)
        if k == 2:  # Blue ceramic. An overlapping return with two flush anchors.
            seam = [(-4, 70), (38, 70), (49, 81), (73, 81), (89, 65), (89, 34), (98, 25)]
            self.seam(seam, .8)
            self.path([(1, 75), (35, 75), (46, 86), (61, 86)], .74, 15)
            self.path([(7, 42), (7, 16), (16, 7), (54, 7)], .9, -15)
            self.path([(8, 41), (8, 17), (17, 8), (52, 8)], .6, 16)
            self.screw(14, 15, 2.85)
            self.screw(82, 61, 2.75)
            for i in range(3):
                self.path([(66+i*4, 10), (69+i*4, 6)], 1.5, 46 if i==0 else 25)
        elif k == 3:  # Slate breast and limb plates. Recessed stepped contour.
            self.shade(-13*sat((y-76+(x-59)*.29)*.42))
            self.seam([(-1, 61), (17, 61), (31, 75), (69, 75), (87, 57), (97, 57)], .94)
            self.path([(28, 78), (72, 78), (89, 61)], .8, 20)
            self.path([(8, 46), (8, 19), (20, 7), (53, 7)], 1, -23)
            self.path([(9, 45), (9, 20), (21, 8), (51, 8)], .68, 25)
            for i in range(3):
                self.path([(16+i*5, 54), (21+i*5, 49)], 2.36, -36)
                self.path([(17+i*5, 55), (22+i*5, 50)], .78, 29)
            self.screw(82, 13, 3.08)
            self.screw(13, 82, 2.93)
            self.path([(58, 84), (69, 84)], 2.25, 37)
            self.path([(72, 84), (74, 84)], 2.25, 34)
        elif k == 4:  # Milled rail, slot vents with a down-facing lip.
            for p in (8, 87):
                self.shade(-26*g(x-p, 1.06) + 22*g(x-p-1.54, .77))
            self.seam([(-1, 24), (20, 24), (26, 18), (68, 18), (74, 24), (98, 24)], .64)
            for p in (70, 76, 82):
                self.path([(23, p), (71, p)], 3.5, -27)
                self.path([(23, p), (71, p)], 2, -31)
                self.path([(23, p+2), (71, p+2)], 1, 35)
            self.screw(17, 12)
            self.screw(78, 12)
        elif k == 6:  # Warm ivory, fine gauge line and small enamel chips.
            self.seam([(16, 99), (16, 67), (7, 58), (7, 20)], .67)
            self.seam([(61, 0), (61, 10), (71, 20), (95, 20)], .6)
            self.screw(82, 10, 2.5)
            for p in range(5):
                self.path([(69+4*p, 86), (69+4*p, 81 if p%2 else 78)], 1.3, -60)
            self.path([(65, 89), (89, 89)], .72, -35)
        elif k == 8:  # Rescue-red shoulder. Keep the central signal stripe clear.
            self.shade(-18*sat((y-71+.6*np.maximum(x-69, 0))*.4))
            self.seam([(-2, 72), (68, 72), (89, 51), (89, 20), (98, 11)], .92)
            self.path([(11, 14), (11, 8), (61, 8)], .96, 44, (1, .86, .65))
            self.path([(9, 78), (42, 78)], .82, 42)
            self.screw(9, 62, 2.93)
            self.screw(81, 11, 2.86)
            for p in range(3):
                self.path([(51+p*6, 85), (56+p*6, 78)], 2.2, 89 if p == 0 else 55, (.95, 1, .87))
        elif k == 9:
            self.seam([(-1, 17), (44, 17), (54, 7), (99, 7)], .8)
            self.seam([(66, 99), (66, 81), (88, 59), (88, 35)], .72)
            for p in range(4):
                self.path([(11+7*p, 87), (18+7*p, 77)], 3.6, -41)
            self.screw(12, 27, 2.8)
            self.screw(81, 83, 2.8)
        self.wear(1.03 if k != 6 else .68)

    def receiver(self, k):
        x, y = self.x, self.y
        self.shade(15*g(y+x*.11-11, 13)-12*g(y-x*.04-39, 9))
        self.grain(2.15, True)
        self.bevel(.9)
        self.seam([(-2, 38), (21, 38), (28, 31), (79, 31), (86, 38), (114, 38)], .7)
        self.path([(31, 34), (76, 34)], .7, 28)
        self.screw(7, 9, 2.54)
        self.screw(104, 9, 2.54)
        self.screw(102, 32, 2.34)
        if k == 18:
            for i in range(6):
                self.path([(22+i*6, 7), (22+i*6, 10 if i%2 else 12)], 1.35, -48)
            self.path([(61, 7), (91, 7)], 1.3, -43)
            self.path([(63, 9), (89, 9)], .66, 23)
        else:
            for i in range(3):
                self.path([(78+i*5, 16), (83+i*5, 7)], 2.6, -58)
                self.path([(80+i*5, 16), (85+i*5, 7)], 1.1, 41)
            self.path([(18, 8), (30, 8)], 2.0, 73)
        self.wear(.94)

    def trim(self, k):
        x, y = self.x, self.y
        gain = 1.3 if k in (5, 10) else .72
        self.shade(gain*(13*g(.37*x+y-14, 8) - 9*g(y-.16*x-28, 8) + 7*g(y-20, 9)), (.95, 1, 1.09))
        self.grain(1.8, k in (5, 10, 4))
        if k in (11, 12, 13, 14, 17):
            self.shade(17*g(y-13, 4)-13*g(y-38, 5)+13*g(x-7, 3))
            self.shade(5*np.sin(PI*x/1.7) + 3*np.sin(PI*y/1.55))
            self.shade(-16*g(self.edge-4, .62)+14*g(self.edge-5, .6))
        else:
            self.shade(-8*g(y-37, 2) - 12*g(y-39, .6) + 12*g(y-40, .54))
            self.wear(.56)
        self.bevel(.77 if k not in (5, 10) else 1.)

    def turbine(self, k):
        # Different scales of stepped annular shoulders and radial milling.
        x, y = (self.x-self.w*.5)/(self.w*.5), (self.y-self.h*.5)/(self.h*.5)
        r = np.hypot(x, y)
        a = np.arctan2(y, x)
        key = -.4*x - .7*y
        self.shade(16*key + 10*np.cos(2*a+2.2)*sat(r*3))
        self.shade(4*np.sin(r*self.w*1.51))
        if k in (15, 16):
            self.shade(25*g(r, .46) - 19*g(r-.75, .09) + 22*g(r-.87, .037))
            self.shade(19*g(r-.85, .14)*np.cos(a*36))
            self.shade(8*np.sin(PI*(self.x+self.y)*.76))
            if k == 15:
                self.shade(-21*g(r-.928, .014)+28*g(r-.906, .012))
            else:
                self.shade(-33*g(r-.64, .047)+28*g(r-.55, .032))
        else:
            self.shade(-14*g(r, .43) + 5*g(r-.67, .15))
            for radius in (.43, .77, .94):
                self.shade(-27*g(r-radius, .043) + (22-17*key)*g(r-radius+.058, .025))
            self.shade(-26*g(np.sin(a*4), .17)*g(r-.59, .095))
            self.shade((14+27*key)*g(r-.29, .062))
        self.grain(1.95)


def visor(pal):
    # Coordinates in the continuous six-facet visor, horizon locked to Forge's
    # .115 / .47 / .72 / .827 cuts. No texture repetitions at facet joins.
    q = Patch(52, pal[0])
    x, y = q.x, q.y
    u, h = (x-.5)/223., 1-(y-.5)/95.
    a = np.abs(u-.5)*2
    index = np.clip(np.floor(6*u), 0, 5).astype(int)
    outer = (index == 0) | (index == 5)
    material = np.select([(h >= .827), (h >= .72), (h >= .47), (h >= .115)],
                         [0, np.where(index == 2, 14, 13), np.where(outer, 8, 12),
                          np.where(outer, 0, 7)], 0)
    q.rgb = pal[material].copy()
    glass = (h >= .115) & (h < .827)
    # Smoked copper gradient, reflected silhouettes and a pair of clear lacquer glints.
    q.shade(glass * (19*g(h-.723, .105) - 25*g(h-.47, .063) - 11*g(h-.14, .09)
                     + 12*np.sin(PI*u)**2 - 20*a**4), (1., 1.01, .81))
    q.shade(glass*(26*g(h-.754, .026) + 34*g(h-.819, .013)), (.87, 1.07, 1.23))
    q.shade(glass*(20*g(h-.38+a*.11, .038) - 13*g(h-.34+a*.11, .033)), (1, .36, .21))
    horizon = .534 + .063*np.cos(7.4*u+.51)
    towers = np.maximum.reduce([((x>j) & (x<j+w))*z for j,w,z in
                               [(23,6,.06), (30,5,.095), (42,6,.04), (64,11,.07), (78,5,.05),
                                (110,7,.103), (118,5,.09), (139,9,.046), (180,4,.09), (184,5,.07)]])
    q.shade(-21.*glass*sat((horizon+towers-h)*170)*sat((h-.47)*80), (.78, 1., .88))
    q.shade(23*g(h-horizon-towers, .009)*glass, (1, .72, .36))
    for pos, width, intensity in [(68, 9, 34), (77, 2, 46), (130, 26, 12), (179, 8, 25), (186, 2, 24)]:
        q.shade(glass*band(x+.37*y-pos, width)*intensity*sat(h*1.25), (.92, 1, 1.04))
    q.shade(23*g(h-.125, .009) + 8*g(h-.87, .023) - 13*g(h-.848, .017))
    for i in (0, 1):
        z = np.minimum(x, q.w-x)
        q.shade(24*band(z-17-i*3, 1.25)*band(y-51, 11-3*i))
    q.shade(20*g(np.minimum(x, q.w-x)-2, 1) - 20*g(np.minimum(x, q.w-x), .99))
    q.grain(.8)
    for ink in np.unique(material):
        # Keep the visor's dark trim, lower tint and bright horizon individually calibrated.
        mask = material == ink
        q.rgb[mask] = match(q.rgb[mask].reshape(-1, 1, 3), pal[ink]).reshape(-1, 3)
    return q.rgb


def bake_patch(cell, ink, pal):
    _, _, w, h, pad = rect(cell)
    if cell == 51:
        # Plume / glass / ice swatches keep the original unlit VFX colours.
        return pal[[12, 13, 14, 17]].reshape(2, 2, 3).repeat(32, 0).repeat(32, 1).astype(np.uint8)
    if cell == 52:
        raw = visor(pal)
    else:
        q = Patch(cell, pal[ink])
        if cell in ROUND:
            q.turbine(ink)
        elif ink in (0, 1):
            q.cloth(ink, cell in MAIN)
        elif cell in (36, 38):
            q.receiver(ink)
        elif cell in MAIN:
            q.plate(ink)
        else:
            q.trim(ink)
        raw = q.rgb
    inner = srgb(lin(raw).reshape(h-2*pad, SS, w-2*pad, SS, 3).mean(axis=(1, 3)))
    if cell != 52:
        inner = match(inner, pal[ink])
    # Extend the edge at full resolution. Fade to the corresponding Ink well
    # inside the gutter so minification cannot create a dark halo.
    tile = np.pad(inner, ((pad, pad), (pad, pad), (0, 0)), mode="edge")
    if cell != 52:
        y, x = np.mgrid[:h, :w]
        edge = np.minimum.reduce([x, y, w-x-1, h-y-1])
        tile = pal[ink] + (tile-pal[ink])*sat((edge - .25*pad)/(.64*pad))[..., None]
        tile[:8, :8] = pal[ink]
    return np.rint(tile.clip(0, 255)).astype(np.uint8)


def mip5(atlas):
    """Five RGB24 levels, bottom-up as expected by Texture2D.LoadRawTextureData.
    The 8/16-pixel gutters isolate bilinear footprints through mip 4, even
    for nearly edge-on faces that would otherwise reach the atlas tail.
    """
    pixels = lin(atlas)
    raw = bytearray()
    for level in range(5):
        raw.extend(np.rint(srgb(pixels[::-1]).clip(0,255)).astype(np.uint8).tobytes())
        size = 256 >> level
        pixels = pixels.reshape(size,2,size,2,3).mean(axis=(1,3))
    return bytes(raw)


def bake(export_raw=False):
    cache = {}
    for name, pal in zip(STATES, palettes()):
        atlas = np.zeros((512, 512, 3), np.uint8)
        cover = np.zeros((512, 512), np.uint8)
        for cell, ink in SLOTS.items():
            x, y, w, h, _ = rect(cell)
            if cell not in cache or ink in (8, 11, 15, 16) or cell == 52:
                cache[cell] = bake_patch(cell, ink, pal)
            atlas[y:y+h, x:x+w] = cache[cell]
            cover[y:y+h, x:x+w] += 1
        assert np.all(cover == 1)
        path = ROOT / (name + ".png")
        Image.fromarray(atlas).save(path, compress_level=9)
        assert np.array_equal(np.asarray(Image.open(path)), atlas)
        print(f"{path.name}   {path.stat().st_size} bytes")
        if export_raw:
            folder = ROOT / "mip5"
            folder.mkdir(exist_ok=True)
            raw = mip5(atlas)
            assert len(raw) == 1047552 and np.array_equal(
                np.frombuffer(raw, "uint8", 512*512*3).reshape(512,512,3)[::-1],atlas)
            (folder / (name + ".bytes")).write_bytes(raw)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--rig", type=Path, help="Verify Ink and Parts.rgb against a read-only OperatorRig.cs")
    parser.add_argument("--mip5", action="store_true", help="Also export a five-level RGB24 raw chain")
    args = parser.parse_args()
    if args.rig:
        verify_source(args.rig)
    bake(args.mip5)
