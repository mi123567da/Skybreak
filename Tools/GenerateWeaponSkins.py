#!/usr/bin/env python3
"""Generate 4 high-contrast multi-zone weapon skin atlases from GunFinish.png.

Preserves 100% of micro-texture, bevel shading, carbon weave, and wear inside
every 256x256 tile and 64x64 solid chip mapped by GunFinish.cs, while remapping
each Ink zone (0..31) independently for unmistakable visual distinction.
"""
import hashlib
import pathlib
import numpy as np
from PIL import Image

RES_DIR = pathlib.Path(__file__).resolve().parent.parent / "Game" / "Assets" / "Skybreak" / "Resources"
SRC_PNG = RES_DIR / "GunFinish.png"
SRC_META = RES_DIR / "GunFinish_Nightfall.png.meta"

# Ink enum indices from ViewGun.cs (0..31)
# 0:Void 1:Gasket 2:Navy 3:Blue 4:Steel 5:Nickel 6:Cream 7:White
# 8:Rust 9:Orange 10:Sun 11:Gold 12:Weave 13:Glove 14:Pad 15:Seam
# 16:Cyan 17:Red 18:Hot 19:Lemon 20:Fire 21:Lens 22:Glint
# 23:Tide 24:Jade 25:Mint 26:Sand 27:Brass 28:Walnut 29:Flax 30:Basalt 31:Olive

KEEP_NATURAL = {13, 14, 15, 20, 21, 22}

# Exact 8x8 tile -> Ink index table matching GunFinish.cs lines 146-162
TILE_TO_INK = {}
for ink in range(16):
    TILE_TO_INK[ink] = ink          # Main faces 0..15
    TILE_TO_INK[ink + 16] = ink     # Strips 16..31

V3_INKS = [23, 24, 25, 26, 27, 28, 30, 31]
for idx, ink in enumerate(V3_INKS):
    TILE_TO_INK[32 + idx] = ink     # Main faces 32..39
    TILE_TO_INK[40 + idx] = ink     # Strips 40..47

# Turned discs 48..53
for tile, ink in [(48, 1), (49, 2), (50, 3), (51, 4), (52, 9), (53, 30)]:
    TILE_TO_INK[tile] = ink

# Stock tiles 54..57
for tile, ink in [(54, 0), (55, 1), (56, 2), (57, 3)]:
    TILE_TO_INK[tile] = ink

# Plates 58..61
for tile, ink in [(58, 2), (59, 3), (60, 23), (61, 28)]:
    TILE_TO_INK[tile] = ink

SKINS = {
    # 1) 断空酸橙 — Matte Stealth Charcoal + Ceramic Off-White + Electric Acid-Lime
    "GunFinish_Skybreak": {
        0:  (14, 18, 22),     # Void
        1:  (26, 32, 38),     # Gasket
        2:  (30, 38, 46),     # Navy -> stealth charcoal
        3:  (46, 58, 68),     # Blue -> gunmetal slate
        4:  (56, 66, 74),     # Steel -> titanium dark
        5:  (168, 182, 190),  # Nickel -> bright satin silver
        6:  (234, 242, 226),  # Cream -> ceramic off-white
        7:  (246, 250, 242),  # White -> crisp white
        8:  (36, 46, 54),     # Rust (SG-7 body) -> stealth slate
        9:  (198, 255, 42),   # Orange -> electric acid-lime
        10: (216, 255, 76),   # Sun -> bright lime highlight
        11: (172, 236, 30),   # Gold -> anodized lime
        12: (24, 30, 36),     # Weave -> dark carbon
        16: (198, 255, 46),   # Cyan LED -> neon lime
        17: (255, 86, 72),    # Red LED -> sharp coral
        18: (218, 255, 64),   # Hot -> neon lime
        19: (204, 255, 46),   # Lemon -> signature acid
        23: (32, 42, 50),     # Tide (VX-45) -> stealth slate
        24: (182, 244, 42),   # Jade (VX-45) -> acid-lime shroud
        25: (224, 255, 118),  # Mint -> bright lime
        26: (228, 238, 220),  # Sand (MR-12) -> ceramic white
        27: (184, 244, 38),   # Brass -> anodized acid-lime
        28: (34, 42, 48),     # Walnut -> matte charcoal
        29: (232, 244, 222),  # Flax
        30: (28, 34, 42),     # Basalt -> deep tactical slate
        31: (44, 56, 48),     # Olive -> dark tactical green-charcoal
    },
    # 2) 黑金曜石 — Pitch Piano Obsidian + Brushed Champagne Gold + 24K Imperial Gold
    "GunFinish_ObsidianGold": {
        0:  (10, 11, 14),     # Void
        1:  (20, 22, 26),     # Gasket
        2:  (20, 22, 28),     # Navy -> deep obsidian
        3:  (32, 35, 42),     # Blue -> smoked obsidian
        4:  (42, 44, 50),     # Steel -> gunmetal black
        5:  (228, 192, 104),  # Nickel -> brushed champagne gold
        6:  (30, 32, 38),     # Cream -> matte obsidian shroud
        7:  (248, 224, 152),  # White -> pale gold inlay
        8:  (26, 26, 30),     # Rust -> smoked black
        9:  (246, 198, 64),   # Orange -> 24K imperial gold
        10: (255, 220, 108),  # Sun -> sunlit gold
        11: (236, 184, 54),   # Gold -> rich gold
        12: (18, 19, 23),     # Weave -> pitch carbon
        16: (255, 212, 86),   # Cyan LED -> warm amber gold
        17: (255, 168, 48),   # Red LED -> deep amber
        18: (255, 218, 96),   # Hot -> gold glow
        19: (255, 226, 116),  # Lemon -> gold glow
        23: (22, 24, 30),     # Tide -> obsidian
        24: (214, 168, 62),   # Jade -> brushed bronze-gold
        25: (248, 212, 102),  # Mint -> bright gold
        26: (34, 36, 42),     # Sand -> obsidian matte
        27: (242, 194, 68),   # Brass -> 24K gold
        28: (24, 24, 28),     # Walnut -> smoked obsidian
        29: (236, 204, 120),  # Flax -> gold print
        30: (18, 20, 24),     # Basalt -> piano black
        31: (30, 30, 32),     # Olive -> obsidian matte
    },
    # 3) 极光冰蓝 — Glacier Frost White + Arctic Slate Navy + Electric Aurora Cyan
    "GunFinish_ArcticCyan": {
        0:  (18, 28, 38),     # Void
        1:  (38, 52, 66),     # Gasket
        2:  (42, 68, 92),     # Navy -> arctic slate blue
        3:  (68, 112, 146),   # Blue -> glacier steel blue
        4:  (96, 124, 144),   # Steel -> frosted alloy
        5:  (214, 232, 244),  # Nickel -> ice silver
        6:  (236, 246, 252),  # Cream -> glacier frost white
        7:  (248, 252, 255),  # White -> pure snow
        8:  (52, 84, 112),    # Rust -> arctic navy
        9:  (38, 224, 255),   # Orange -> aurora cyan
        10: (116, 240, 255),  # Sun -> bright ice cyan
        11: (48, 208, 246),   # Gold -> anodized cyan
        12: (36, 50, 64),     # Weave -> cold slate carbon
        16: (56, 236, 255),   # Cyan LED -> neon ice
        17: (94, 214, 255),   # Red LED -> glacier pulse
        18: (128, 244, 255),  # Hot -> ice glow
        19: (82, 238, 255),   # Lemon -> aurora glow
        23: (44, 76, 104),    # Tide -> arctic navy
        24: (218, 238, 248),  # Jade -> frost silver
        25: (62, 232, 255),   # Mint -> neon cyan
        26: (232, 244, 252),  # Sand -> snow white
        27: (52, 214, 248),   # Brass -> anodized cyan
        28: (46, 72, 96),     # Walnut -> arctic slate
        29: (224, 242, 252),  # Flax
        30: (48, 66, 84),     # Basalt -> cold slate
        31: (72, 108, 132),   # Olive -> glacier slate
    },
    # 4) 绯红碳纤 — Stealth Carbon Black + Anodized Racing Crimson + Titanium Trim
    "GunFinish_CrimsonCarbon": {
        0:  (12, 13, 16),     # Void
        1:  (24, 26, 30),     # Gasket
        2:  (26, 28, 34),     # Navy -> stealth carbon
        3:  (176, 28, 42),    # Blue -> anodized racing crimson
        4:  (48, 52, 58),     # Steel -> dark titanium
        5:  (198, 206, 214),  # Nickel -> brushed silver-titanium
        6:  (196, 30, 44),    # Cream -> racing crimson shroud
        7:  (242, 244, 248),  # White -> crisp racing stripe
        8:  (192, 26, 40),    # Rust -> deep crimson
        9:  (255, 56, 52),    # Orange -> blazing scarlet accent
        10: (255, 96, 76),    # Sun -> bright vermilion
        11: (216, 44, 52),    # Gold -> crimson metallic
        12: (20, 22, 26),     # Weave -> stealth carbon weave
        16: (255, 58, 58),    # Cyan LED -> laser crimson
        17: (255, 42, 42),    # Red LED -> laser red
        18: (255, 86, 68),    # Hot -> crimson glow
        19: (255, 72, 64),    # Lemon -> crimson glow
        23: (28, 30, 36),     # Tide -> stealth carbon
        24: (188, 28, 44),    # Jade -> anodized crimson
        25: (255, 74, 68),    # Mint -> scarlet trim
        26: (182, 28, 42),    # Sand -> racing crimson
        27: (212, 218, 226),  # Brass -> machined titanium
        28: (26, 28, 32),     # Walnut -> dark carbon
        29: (238, 240, 244),  # Flax
        30: (22, 24, 28),     # Basalt -> carbon black
        31: (152, 26, 38),    # Olive -> dark crimson
    },
}


def recolor_block(block: np.ndarray, target_rgb: tuple[int, int, int], solid: bool = False) -> np.ndarray:
    """Recolor an RGB/RGBA block while preserving micro-texture and bevel shading."""
    out = block.copy()
    t = np.array(target_rgb, dtype=np.float32)
    if solid:
        out[..., 0] = t[0]
        out[..., 1] = t[1]
        out[..., 2] = t[2]
        return out

    rgb = block[..., :3].astype(np.float32)
    lum = 0.299 * rgb[..., 0] + 0.587 * rgb[..., 1] + 0.114 * rgb[..., 2]
    mean_lum = float(np.mean(lum))
    # Preserve relative surface grain/bevels using both multiplicative & additive detail
    ratio = np.clip(lum / max(mean_lum, 18.0), 0.45, 1.48)
    delta = (lum - mean_lum) * 0.55
    recolored = t[None, None, :] * (0.65 + 0.35 * ratio[..., None]) + delta[..., None]
    out[..., :3] = np.clip(recolored, 0, 255).astype(np.uint8)
    return out


def write_meta(skin_name: str, meta_template: str) -> None:
    meta_path = RES_DIR / f"{skin_name}.png.meta"
    if meta_path.exists():
        return
    guid = hashlib.md5(f"skybreak-v060-skin-{skin_name}".encode("utf-8")).hexdigest()
    lines = meta_template.splitlines()
    for i, line in enumerate(lines):
        if line.startswith("guid: "):
            lines[i] = f"guid: {guid}"
            break
    meta_path.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")


def main() -> None:
    src_img = Image.open(SRC_PNG).convert("RGBA")
    src_arr = np.array(src_img)
    assert src_arr.shape[:2] == (2048, 2048), f"Unexpected atlas size: {src_arr.shape}"
    meta_template = SRC_META.read_text(encoding="utf-8")

    for skin_name, palette in SKINS.items():
        dst = src_arr.copy()
        # 1) Remap all 256x256 tiles mapped by GunFinish.cs
        for tile, ink in TILE_TO_INK.items():
            if ink in KEEP_NATURAL or ink not in palette:
                continue
            x0 = (tile & 7) * 256
            y0 = (tile >> 3) * 256
            dst[y0:y0 + 256, x0:x0 + 256] = recolor_block(
                src_arr[y0:y0 + 256, x0:x0 + 256], palette[ink], solid=False
            )
        # 2) Remap all 32 bottom-right 64x64 solid chips (x: 1536..2048, y: 1792..2048)
        for ink in range(32):
            if ink in KEEP_NATURAL or ink not in palette:
                continue
            cx0 = 1536 + (ink & 7) * 64
            cy0 = 1792 + (ink >> 3) * 64
            dst[cy0:cy0 + 64, cx0:cx0 + 64] = recolor_block(
                src_arr[cy0:cy0 + 64, cx0:cx0 + 64], palette[ink], solid=True
            )

        out_path = RES_DIR / f"{skin_name}.png"
        Image.fromarray(dst, mode="RGBA").save(out_path, format="PNG", optimize=True)
        write_meta(skin_name, meta_template)
        print(f"[OK] Generated {out_path.name} ({out_path.stat().st_size:,} B)")


if __name__ == "__main__":
    main()
