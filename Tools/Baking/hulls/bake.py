"""Bake the Skybreak V2 hard-surface UV atlas. Python 3, numpy and Pillow only.
All coordinates refer to the PNG (top left). No input art or online resources.
"""
from pathlib import Path
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parent
PAINT = (0x263542, 0x354b5d, 0x52697a, 0x738896, 0x8b9ba3, 0x92a1a7,
         0xb8c5c7, 0xe6deca, 0xb45435, 0xe7793b, 0xedaf57, 0x247c90,
         0x28546a, 0x305478, 0x648fa0, 0x86d6d0, 0xf2d7a1, 0xf17956)
RGB = np.array([[c >> 16, c >> 8 & 255, c & 255] for c in PAINT], np.float32)
# (x0,y0,x1,y1) inclusive. Gutter allocation uses half-open rectangles.
# The virtual dimensions tune the apparent machining radius for the aspect range.
SLOTS = {
    'side':  ((32, 32, 303, 175),   (0, 0, 320, 192),     (272, 144), .55),
    'base':  ((32, 208, 303, 367),  (0, 192, 320, 384),   (272, 160), .12),
    'beam':  ((32, 400, 479, 479),  (0, 384, 512, 512),   (384, 96),  .55),
    'pier':  ((336, 32, 479, 207),  (320, 0, 512, 224),   (116, 224), .55),
    'plate': ((336, 240, 479, 367), (320, 224, 512, 384), (164, 128), 1.)
}
AA = 3


def linear(s):
    u = np.asarray(s, np.float32) / 255
    return np.where(u < .04045, u / 12.92, ((u + .055) / 1.055) ** 2.4)


def srgb(f):
    f = np.maximum(f, 0)
    return 255 * np.where(f < .0031308, f * 12.92, 1.055 * f ** (1 / 2.4) - .055)


def tint(p, t):
    # Match the two Color32 endpoints and bilinear sampling in linear space.
    lo = linear(np.floor(RGB[p] * .74))
    hi = linear(RGB[p])
    return srgb(lo + np.asarray(t, np.float32)[..., None] * (hi - lo))


def sat(t):
    return np.clip(t, 0, 1)


def smooth(a, b, x):
    t = sat((x - a) / (b - a))
    return t * t * (3 - 2 * t)


def bell(x, radius=1.0):
    return np.exp(-((x / radius) ** 2))


def inside(dx, dy, radius):
    # Positive distance inside the rounded rectangle.
    a, b = radius - dx, radius - dy
    return radius - (np.hypot(np.maximum(a, 0), np.maximum(b, 0))
                     + np.minimum(np.maximum(a, b), 0))


class Skin:
    def __init__(self, paint, name):
        (l, t, r, b), _, (self.w, self.h), foot = SLOTS[name]
        self.p = paint
        self.name = name
        self.rng = np.random.default_rng(21047 + 179 * paint + list(SLOTS).index(name))
        self.nx, self.ny = (r-l+1)*AA, (b-t+1)*AA
        u = (np.arange(self.nx, dtype=np.float32)[None, :] + .5) / self.nx
        v = (np.arange(self.ny, dtype=np.float32)[:, None] + .5) / self.ny
        self.x, self.y = self.w*u, self.h*v
        self.dx = np.minimum(self.x, self.w - self.x)
        self.dy = np.minimum(self.y, self.h - self.y)
        # A soft directional wash remains below the main value of the enamel.
        self.base = tint(paint, 1 - v * (1-foot))
        self.metal = paint in (0, 1, 2, 3, 4, 5, 14)
        self.smooth = paint in (12, 13)
        self.z = (1.1 - 2.2 * v + 1.8 * bell(u-.27, .31) - 1.1 * u)
        self.z += self.field(7, 5) * 1.12 + self.field(18, 13) * .50
        if not self.smooth:
            # Brushed grain along the rolling direction. No per-pixel white noise.
            brush = self.field(5, self.h) * .72 + self.field(3, self.h//3) * .45
            self.z += brush * (1.36 if self.metal else .56)
            self.z += self.field(72, 39) * .34
            self.z += (1.8 if self.metal else .66) * bell(v + .065*u - .26, .14)
        self.wear = np.zeros_like(self.z)
        self.rim = inside(self.dx, self.dy, 4.2)

    def field(self, a, b):
        small = self.rng.normal(size=(b, a)).astype(np.float32)
        return np.asarray(Image.fromarray(small).resize((self.nx, self.ny), Image.Resampling.BICUBIC))

    def key(self, d):
        # Direction of analytic height-field lighting, from top-left.
        y = np.gradient(d, self.h/self.ny, axis=0) if d.shape[0] > 1 else 0.
        x = np.gradient(d, self.w/self.nx, axis=1) if d.shape[1] > 1 else 0.
        return np.clip(.46*x + .85*y, -1, 1)

    def roll(self):
        d = self.rim
        n = self.key(d)
        # Outer skirt, a rounded return facing the softbox, and the inner heel.
        self.z += (-28 - 8*n) * (1 - smooth(-.45, 2, d))
        self.z += (14 + 28*n) * bell(d - 1.9, 1.58)
        self.z += (14 + 6*n) * bell(d - 1.36, .56)
        self.z += (4 + 7*n) * bell(d - 3.5, 2.9)
        self.z -= 3.1 * bell(d - 6, 5.4)
        if self.name != 'plate':
            self.z -= 8.5 * np.exp(-np.maximum(self.h - self.y - 2, 0) / 7)
        if self.smooth:
            return
        # Correlated worn edge flecks and the adjacent thin film of primer.
        grain = self.field(self.w//3, self.h//3) + .63*self.field(self.w, self.h)
        fracture = self.field(28, 18)*.52 + grain
        self.wear += bell(d - 2.6, 1.7)*smooth(.90, 2.25, fracture)*.40
        self.z -= bell(d - 3.6, 1.5)*smooth(1.22, 2.7, grain) * 18
        # Polishing streaks and small edge scuffs, drawn on local patches only.
        for i in range(25):
            horizontal = i % 3 != 0
            x = self.rng.uniform(4, self.w-4)
            y = self.rng.uniform(3, 15)
            if not horizontal:
                x, y = y, self.rng.uniform(5, self.h-5)
            if self.rng.integers(2):
                x, y = self.w-x, self.h-y
            length = self.rng.uniform(1.2, 8)
            sy, sx = self.region(x, y, length+2)
            a, b = self.x[:, sx]-x, self.y[sy]-y
            if not horizontal:
                a, b = b, a
            b = b + self.rng.uniform(-.65, .65)*a
            stroke = sat(1-(a/length)**2) * (bell(b, .32) - .55*bell(b-.5, .35))
            self.z[sy, sx] += self.rng.uniform(5, 24)*stroke

    def region(self, x, y, r):
        i = max(0, int((x-r)*self.nx/self.w))
        j = max(0, int((y-r)*self.ny/self.h))
        return (slice(j, int((y+r)*self.ny/self.h)+1),
                slice(i, int((x+r)*self.nx/self.w)+1))

    def join(self, d, weight=1, width=1, step=0):
        # Milled two-sided gasket. The recessed field casts a wide local shadow.
        g = d / width
        n = self.key(d)
        self.z += weight * (-40*bell(g, .71) - 10*bell(g, 1.75)
                            + (8+15*n)*bell(g-1.30, .81)
                            + (6-13*n)*bell(g+1.29, .76) - 3.5*bell(g, 4))
        self.z += step*sat(1.5*weight)*smooth(-1, 1, g)
        if not self.smooth:
            self.wear += .20*weight*bell(g-1.24, .8)*smooth(1, 2, self.field(self.w//3, self.h//3))

    def slot(self, x, y, w, h, gain=1):
        sy, sx = self.region(x, y, max(w, h)*.5 + 6)
        a, b = self.x[:, sx]-x, self.y[sy]-y
        d = inside(w*.5-np.abs(a), h*.5-np.abs(b), min(w, h)*.4)
        n = self.key(d)
        self.z[sy, sx] += gain * (-19*smooth(-.45, .75, d) - 11*bell(d-.28, .74)
                                  + (4-14*n)*bell(d+1, .86) - 4*bell(d, 2.85))

    def stud(self, x, y, r=3.6):
        # Flush slotted quarter turn fastener, cut well and chamfered head.
        sy, sx = self.region(x, y, r*2.5)
        a, b = (self.x[:, sx]-x)/r, (self.y[sy]-y)/r
        d = np.hypot(a, b)
        n = -(.4*a + .92*b) / (d + .01)
        self.z[sy, sx] += (-12*bell(d-.84, .54) - 46*bell(d-.80, .19)
                            + (9-27*n)*bell(d-1.15, .165)
                            + (8+33*n)*bell(d-.54, .16) - 8*smooth(.68, .38, d))
        self.wear[sy, sx] += .16 * smooth(.67, .44, d)
        theta = self.rng.uniform(-.88, .88)
        bar = np.sin(theta)*a + np.cos(theta)*b
        self.z[sy, sx] += smooth(.50, .30, d) * (10*bell(bar-.17, .07) - 38*bell(bar, .115))

    def pins(self, x, y, r=3.6):
        for cx in (x, self.w-x):
            for cy in (y, self.h-y):
                self.stud(cx, cy, r)

    def surface(self):
        x, y, w, h = self.x, self.y, self.w, self.h
        dx, dy = self.dx, self.dy
        if self.smooth:
            self.join(inside(dx-5, dy-5, 3), .87, 1.04, -3)
            # Coated glazing and the buried collector bus lines.
            t = (x/w) + .53*(y/h)
            self.z += 8.4*bell(t-.65, .37) + 4.7*smooth(.73, .69, t)
            self.z += 2.9*smooth(.82, .80, t) - 7.2*bell(y, h*.16)
            self.z -= 5.5*bell(self.rim-7.5, 4.2)
            if self.p == 13:
                lines = np.cos(2*np.pi*y/8)
                self.z += (lines**8*3 - 2) * smooth(6, 10, self.rim)
                self.z += smooth(6, 10, self.rim) * (6*bell(dx-w*.32, .63)-6*bell(dx-w*.32+1, .83))
        elif self.name == 'side':
            # Folded cabinet end caps. Reveals terminate in small oblique shoulders.
            cut = 13 + np.clip(28-dy, 0, 12)
            self.join(dx-cut, .83, 1., 3)
            self.join(y-h+9.7, .64*smooth(24, 28, dx), .88, -3.3)
            self.pins(11, 11, 3.4)
            for px in (40, w-40):
                self.slot(px, h-16, 15, 3.3, .86)
            self.z -= 3.0 * bell(dx-14, 9)
        elif self.name == 'base':
            # Wide load-bearing skirt, pressed apron and staggered lap joints.
            base = h*.81 + np.clip(40-dx, 0, 11)
            self.join(y-base, 1.08, 1.16, -8)
            self.join(dx-16-np.clip(25-y, 0, 10), .73*smooth(base+1, base-1, y), .9, 2)
            self.z -= 7*bell(y-base-4, 4)
            self.z += 4.2*bell(y-base+4.5, 3)
            self.z -= 5*bell(dy, 14)
            for px in (11, w-11):
                self.stud(px, 11)
                self.stud(px, h-11)
            for px in (52, w-52):
                self.slot(px, h-18, 20, 4, .89)
        elif self.name == 'beam':
            # Continuous rolled flange, twin compression pockets and end shoes.
            shoulder = 20 + np.clip(y-h+41, 0, 13)
            self.join(dx-shoulder, .91, 1.13, 3.3)
            self.join(y-h+9, .6*smooth(34, 38, dx), 1.04, -5)
            self.pins(11.7, 12, 3.36)
            for px in (w*.15, w*.85):
                self.slot(px, h-15, 24, 3.7, .84)
            self.z += 2.7*bell(y-7, 5.5)
        elif self.name == 'pier':
            # Upright jacketing with two reinforcing returns.
            shoulder = 9.2 + np.clip(33-dy, 0, 12)
            self.join(dx-shoulder, .77, .95, 2.8)
            self.pins(11, 13, 3.2)
            for px in (17.5, w-17.5):
                self.slot(px, h-56, 3.5, 23, .82)
            self.z += 3.6 * bell(dx-16, 6) * smooth(29, 45, dy)
            self.z -= 4.1 * bell(dx-7, 4.2)
        else:
            # A quieter pressed cap. Only the corner wells interrupt its top skin.
            inset = np.minimum(np.minimum(dx-7.4, dy-7.4), (dx+dy-32)*.7071)
            self.join(inset, .66, .90, 1.6)
            self.pins(10.2, 10.2, 3.2)
            self.z += 1.6*bell(x/w + y/h-.6, .27)

    def draw(self):
        self.roll()
        self.surface()
        # Clearcoat is slightly cool. Exposed metal stays desaturated.
        k = .65 + self.base/640
        rgb = self.base + self.z[..., None] * k
        rgb += np.maximum(0, self.z[..., None]) * np.array([-.018, .012, .062], np.float32)
        rgb += self.wear[..., None] * (np.array([190, 201, 204], np.float32) - rgb)
        sample = np.clip(rgb, 0, 255).reshape(self.ny//AA, AA, self.nx//AA, AA, 3)
        return np.rint(srgb(linear(sample).mean(axis=(1, 3)))).astype(np.uint8)


def clean(p):
    # The central gradient also serves as the neutral interior of a perfectly
    # smooth rolled profile. No procedural wear, grain or fasteners on small trim.
    axis = np.arange(128, dtype=np.float32)
    base = tint(p, sat((95-axis)/63))[:, None, :]
    dist = np.minimum(axis-32, 95-axis)
    d = np.maximum(dist, 0)
    n = np.sign(63.5-axis)
    profile = ((12+14*n)*bell(d-3.1, 2.1) + n*8*bell(d-6, 3.8)
               - (19-4*n)*bell(d+.2, 1.62))
    profile *= smooth(-9, -2, dist)*smooth(16, 11, dist)
    return np.rint(np.clip(base + profile[None, :, None]*(.63 + base/640), 0, 255))


def bake(progress=False):
    atlas = np.empty((2048, 2048, 3), np.uint8)
    for p in range(15):
        x, y = (p%4)*512, (p//4)*512
        for name, (box, alloc, _, foot) in SLOTS.items():
            l, t, r, b = box
            i, j, k, m = alloc
            art = Skin(p, name).draw()
            # Duplicate the edge through the first filter taps, then blend to
            # the same paint and foot gradient. Coarse mips retain their value,
            # without magnifying edge scratches across a 32px gutter.
            pad = ((t-j, m-b-1), (l-i, k-r-1), (0, 0))
            extruded = np.pad(art, pad, mode='edge')
            u = np.arange(i, k, dtype=np.float32)[None, :]
            v = np.arange(j, m, dtype=np.float32)[:, None]
            dist = np.maximum(np.maximum(l-u, u-r), np.maximum(t-v, v-b))
            mix = smooth(2, 9, dist)[..., None]
            backing = tint(p, 1 - (1-foot)*sat((v-t)/(b-t)))
            atlas[y+j:y+m, x+i:x+k] = np.rint(extruded*(1-mix) + backing*mix)
        x, y = 1536 + p%4*128, 1536 + p//4*128
        atlas[y:y+128, x:x+128] = clean(p)
        if progress:
            print(f'  {p:02d}  #{PAINT[p]:06x}', flush=True)
    atlas[1920:, 1920:] = RGB[15]
    atlas[1920:1984, 1984:] = RGB[16]
    atlas[1984:, 1920:1984] = RGB[17]
    return atlas


if __name__ == '__main__':
    dst = ROOT / 'HullFinish.png'
    Image.fromarray(bake(True)).save(dst, compress_level=7)
    print(dst.name, dst.stat().st_size, 'bytes')
