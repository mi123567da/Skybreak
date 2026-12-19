"""Skybreak / GunFinish. Deterministic, offline sRGB authoring.
Run: python -B bake.py     Requires NumPy and Pillow, no project or input files.
Coordinates here are PNG pixels from the upper left. GunFinish.cs flips V once.
"""
from pathlib import Path
from math import pi
import numpy as np
from PIL import Image

HOME = Path(__file__).resolve().parent
SEED = 0x534B5933
# The first 23 entries are the V2 ViewGun.Ink palette in declaration order.
# V3 IDs 23..31 are Tide, Jade, Mint, Sand, Brass, Walnut, Flax, Basalt and Olive.
INK = """111927 1A2432 27394C 435B71 6E8395 A1B1B6 C5C6BC E0DAC9
          964222 DF6028 E19245 C99C61 293F50 1D2C39 3B5264 708892
          41CCBD F42739 F6B973 E9883B C96128 315868 659997
          13595C 218E85 89CBB4 C4A476 9B7646 614D39 E5CCA0 272D33 605F50""".split()
RGB = np.array([list(bytes.fromhex(c)) for c in INK], dtype=np.uint8)
V3 = [23, 24, 25, 26, 27, 28, 30, 31]
TURNED = [1, 2, 3, 4, 9, 30]
PLATES = [2, 3, 23, 28]
CELLS = (list(range(16))*2 + V3*2 + TURNED + list(range(4)) + PLATES)
STRIPS = [(74, 40), (156, 20), (210, 10)]
SS = 3
SPAN = 188
TILE = 256


def smooth(t):
    t = np.clip(t, 0, 1)
    return t*t*(3-2*t)


def bell(x, radius):
    return np.exp(-np.square(x/radius))


def repeat(x, pitch):
    return (x + .5*pitch) % pitch - .5*pitch


def surface(ink, family, height, key):
    """Bake in local texels. +Y is up. Edge normals light from the upper left."""
    w, h = SPAN*SS, height*SS
    rng = np.random.default_rng(SEED + key)
    X = (np.arange(w, dtype='f') + .5) / SS - SPAN/2
    Y = height/2 - (np.arange(h, dtype='f') + .5) / SS
    x, y = np.broadcast_arrays(X[None, :], Y[:, None])
    u, v = x / (SPAN/2), y / (height/2)

    def noise(px, py=None):
        sy = max(2, round(height / (py or px)))
        sx = max(2, round(SPAN / px))
        z = rng.standard_normal((sy, sx), dtype=np.float32)
        return np.asarray(Image.fromarray(z).resize((w, h), Image.Resampling.BICUBIC))

    # Macro variations represent the base coat, the rolled substrate and satin sheen.
    cloud = noise(35) * .72 + noise(14) * .36 + noise(5) * .18
    grain = noise(.73)
    fleck = noise(1.6)
    streak = noise(48, .92) * .78 + noise(14, .51) * .46 + noise(62, 3.4) * .35
    metal = ink in (4, 5, 11, 27)
    ceramic = ink in (6, 7, 9, 10, 24, 25, 26)
    textile = 12 <= ink <= 15
    turned = family == 'turned'
    stock = family == 'stock'
    rubber = ink in (0, 1) or stock
    # Restrained value range: leave headroom for the existing lit shader.
    shade = .028*cloud + .015*grain + .010*fleck + .026*v - .014*u
    sheen = bell(u*.6 + v*.21 - .19, .32) - .6*bell(u*.62 + v*.31 + .49, .24)
    d = np.minimum(SPAN/2 - np.abs(x), height/2 - np.abs(y))
    if family == 'plate' or stock:
        # Match the bevelled Section end cap. Its chamfer is cut into the silhouette.
        d = np.minimum(d, (SPAN - np.abs(x) - np.abs(y) - 26) * .707107)
    if turned:
        r = np.hypot(x, y)
        angle = np.arctan2(y, x)
        d = 94 - r
    # Scale the fillet and the recess as a pair for the three rail widths.
    scale = min(1., .35 + height / 125)
    q = d / scale
    dy, dx = np.gradient(d, 1/SS)
    light = (.44*dx + .9*dy)            # dy increases downwards in a PNG
    top = np.maximum(0, light)
    # Environment occlusion just behind the rim, a bright cut face, contact at the edge.
    amp = 1. if metal else .79 if ceramic else .67 if textile else .87
    shade += amp * (.065*sheen - .135*bell(q-3.7, 5.5) - .07*bell(q, 14))
    shade += amp * (.125 + .16*light)*bell(q-1.85, 1.48)
    shade -= (.21 - .08*light)*bell(q-.05, .77)

    def groove(where, width=1., strength=.11):
        # Concave detail with a narrow reflected lip.
        return strength * (-bell(where, width) + .58*bell(where-1.55*width, .78*width))

    def emboss(field, strength=.09):
        # Convert shallow relief to a directional diffuse response, then prefilter it.
        gy, gx = np.gradient(field, 1/SS)
        return strength*(.68*gy + .45*gx + .2*field)

    if turned:
        # Faceted collars, fasteners, drum plates. No fake screw slots on actual bolts.
        shade += (.08 + .035*metal)*np.cos(angle*2 + 1.25)*smooth(r/47)
        shade += smooth(r/14) * (.025*np.sin(2*pi*r/.98) + .029*np.sin(2*pi*r/2.9))
        shade += groove(r-75, 1.25, .16) + groove(r-69, .75, .08)
        shade += .03*streak - .14*bell(r-23, 25)
        shade += .063*bell(r-82, 4.4)*np.maximum(0, np.sin(angle*3+.7))
        shade -= .06*smooth((r - 85)/6)
    elif textile:
        # A pair of interleaved warp/weft yarns with alternating raised crossings.
        a, b = .8*x + .6*y + .40*cloud, .8*y - .6*x - .26*cloud
        pitch = {12: 3.15, 13: 2.5, 14: 3.5, 15: 2.2}[ink]
        a, b = a*pi/pitch, b*pi/pitch
        warp = np.cos(a)*np.cos(b)
        cloth = .5*(1+warp)*np.cos(2*a) + .5*(1-warp)*np.cos(2*b)
        shade += .073*cloth + emboss(cloth, .057) + .038*grain
        if ink == 12:
            # Double ripstop yarn, with slight puckering along the warp.
            tx = repeat(x + .5*cloud, 25)
            ty = repeat(y - .35*cloud, 25)
            shade += groove(tx, .74, .1) + groove(ty, .74, .09)
            shade += .055*(bell(tx-2, .9) + bell(ty-2, .9))
        elif ink == 13:
            shade += .047*fleck + .046*grain + .033*cloud
            shade += .034*np.cos((x + y*.5)*.87 + .6*cloud)
        elif ink == 14:
            # Raised anti-slip pads in a staggered hexagonal mould.
            row = np.floor((y + 4.5)/9)
            k = np.abs(repeat(x + row*5, 10))
            f = np.abs(repeat(y, 9))
            pad = smooth((4.35 - np.maximum(k, f*.86 + k*.50)) / 1.6)
            shade += emboss(pad, .22) + .13*(pad - .7)
        if (ink == 12 and height >= 38) or ink == 15:
            # Two rolled seams. The short-strip variant is a single thread.
            yp = y if height <= 22 else np.abs(y)-height/2+min(8, height*.22)
            step = repeat(x + .15*cloud, 11.75)
            thread = smooth((4.6 - np.abs(step))/1.45)*bell(yp-.08*step, 1.33)
            shade -= .21*bell(yp, 2.8) + .17*bell(np.abs(step)-4.25, 1.1)*bell(yp, 1.3)
            shade += (.54 if ink == 12 else .4)*thread + emboss(thread, .34)
            shade += .07*thread*np.cos(3.8*x+yp*3)
    elif rubber:
        shade += .046*grain + .034*fleck - .027*sheen
        if stock or ink == 1 and height >= 40:
            # Die-cut diamond knurling sits below a smooth perimeter.
            field = smooth((q-9)/5)
            pitch = 13 if stock else 8
            cross = np.minimum(np.abs(repeat(.84*x+.54*y, pitch)),
                               np.abs(repeat(.84*x-.54*y, pitch)))
            knurl = smooth(cross / (2.75 if stock else 1.8))
            shade += (1 if stock else .6) * field * (emboss(knurl, .29) + .13*(knurl-.64))
            shade += groove(q-8, 1.08, .18 if stock else .085)
        else:
            shade -= .06 * bell(v, .7)
    elif ink == 28:
        # Oiled walnut. Long pores follow bowed growth rings along the stock.
        run = y + 2.3*noise(58, 17) + 1.24*noise(30, 9) + .12*cloud
        arc = np.hypot((x+29)*.16, run - height*.69)
        rings = np.sin(2.3*arc + .38*cloud + .52*noise(28, 5))
        pores = smooth((noise(12, .79) - .48)/1.15)
        shade += .047*rings + .039*np.cos(arc*.53) - .09*pores
        shade += .058*noise(55, 4.3) + .025*streak
        if family == 'plate':
            shade += groove(q-8.4, 1.1, .135)
    else:
        shade += (.052 if metal else .017 if ceramic else .031)*streak
        shade += (.047 if metal else .016)*noise(55, 5)
        if metal:
            shade += .077*bell(v+.12 - .17*u, .19) - .065*bell(v+.54 - .16*u, .25)
        if family == 'plate':
            # Restrained mould line around the end plate leaves the digit field clean.
            shade += groove(q-8.4, .94, .13) - .065*bell(q-13, 5)
            shade += groove(q-13, .6, .045) + .085*bell(q-5.8, 1.65)*top
        if height >= 70 and not ceramic:
            shade += groove(q-5.8, .66, .054)

    # Salt-and-pepper wear is concentrated on convex edges. Brushing is along +U.
    # Interior marks are shallow, irregular, sometimes interrupted, never a repeated decal.
    glint = (.18 + .82*top) * bell(q-1.12, .68) * (.95 + .16*cloud)
    if textile or rubber:
        wear = .065*glint
    else:
        mask = noise(4.5) + .65*noise(1.2) + .35*grain
        chip = smooth((mask - .78)/1.55)*smooth((5 + 1.4*fleck - q)/3)*smooth((q+.65)/1.2)
        # Fine drag marks with one bright bank and one dark bank.
        scratches = np.zeros_like(x)
        for _ in range(round(4 + 10*height/SPAN)):
            px, py = rng.uniform(-92, 92), rng.uniform(-height/2, height/2)
            angle = rng.uniform(-.38, .38) if rng.random() < .76 else rng.uniform(-1.5, 1.5)
            t = (x-px)*np.cos(angle)+(y-py)*np.sin(angle)
            k = (y-py)*np.cos(angle)-(x-px)*np.sin(angle)
            length = rng.uniform(4, 21)
            a = bell(t, length)*(.4 + .6*smooth(fleck+.3))
            scratches += a*(bell(k, .48) - .74*bell(k+.71, .6))
        wear = (.11 if ceramic else .18)*glint + (.25 if ceramic else .29)*chip
        wear += (.12 if ceramic else .18)*scratches

    base = RGB[ink].astype('f')
    # Retain the hue and average painted value of the old strip as lighting changes.
    body = shade - np.mean(shade[d >= 0], dtype=np.float64)
    tint = (np.array([205, 219, 225], 'f') - .50*base) if not textile else np.array([148, 160, 165], 'f')
    color = base + body[..., None] * (base*.77 + 21) + wear[..., None] * tint
    color += (cloud*.98 + sheen*1.45)[..., None] * np.array([-1., .12, .87], 'f')
    image = Image.fromarray(np.uint8(np.clip(np.rint(color), 0, 255)))
    return np.asarray(image.resize((SPAN, height), Image.Resampling.LANCZOS))


def guard(data, ink, above, below):
    """Extrude the nearest edge, blending back to the nominal Ink for distant mips."""
    pads = ((above, below), (34, 34))
    pixels = np.pad(data, pads + ((0, 0),), mode='edge')
    yy, xx = np.indices(pixels.shape[:2], dtype='f')
    dx = np.maximum(34 - xx, xx - 221)
    dy = np.maximum(above - yy, yy - (above + len(data) - 1))
    weight = smooth((np.maximum(dx, dy) - 1)/8)[..., None]
    return np.rint(pixels*(1-weight) + RGB[ink]*weight).astype('uint8')


def build():
    atlas = np.empty((2048, 2048, 3), dtype=np.uint8)
    for tile, ink in enumerate(CELLS):
        x, y = (tile % 8) * TILE, (tile // 8) * TILE
        if 16 <= tile < 32 or 40 <= tile < 48:
            # Split at the middle of the gaps. Each strip extrudes only its own edge.
            for j, (cy, ry) in enumerate(STRIPS):
                lo, hi = [0, 126, 188, 256][j:j+2]
                data = surface(ink, 'strip', 2*ry, tile*4 + j)
                atlas[y+lo:y+hi, x:x+256] = guard(data, ink, cy-ry-lo, hi-cy-ry)
        else:
            family = 'face' if tile < 48 else 'turned' if tile < 54 else 'stock' if tile < 58 else 'plate'
            data = surface(ink, family, SPAN, tile*4)
            atlas[y:y+256, x:x+256] = guard(data, ink, 34, 34)
    for k, color in enumerate(RGB):
        x, y = 1536 + (k % 8)*64, 1792 + (k // 8)*64
        atlas[y:y+64, x:x+64] = color
    return Image.fromarray(atlas)


def save_png(image, path):
    tmp = path.with_suffix('.tmp')
    image.save(tmp, format='PNG', compress_level=6)
    tmp.replace(path)


if __name__ == '__main__':
    atlas = build()
    save_png(atlas, HOME/'GunFinish.png')
    print('GunFinish.png', atlas.size, atlas.mode, 'seed', SEED)
