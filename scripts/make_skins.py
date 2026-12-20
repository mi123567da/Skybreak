from __future__ import annotations

import hashlib
import importlib.util
import json
import shutil
import sys
import zipfile
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / 'Game'
SOURCE = PROJECT / 'Assets' / 'Skybreak' / 'Resources' / 'GunFinish.png'
META = SOURCE.with_name('GunFinish.png.meta')
OUT = ROOT / 'candidates'
PACKAGES = ROOT / 'packages'
BAKE = PROJECT.parent / 'Tools' / 'Baking' / 'guns' / 'bake.py'
TILE = 256
GUARD = 34
SIZE = 2048

INK_NAMES = [
    'Void', 'Gasket', 'Navy', 'Blue', 'Steel', 'Nickel', 'Cream', 'White',
    'Rust', 'Orange', 'Sun', 'Gold', 'Weave', 'Glove', 'Pad', 'Seam',
    'Cyan', 'Red', 'Hot', 'Lemon', 'Fire', 'Lens', 'Glint',
    'Tide', 'Jade', 'Mint', 'Sand', 'Brass', 'Walnut', 'Flax', 'Basalt', 'Olive',
]

# These are material colors only. The existing URP shaders and material references remain unchanged.
PROFILES = {
    '01-forge-signal': {
        'title': '工务警戒 / Forge Signal',
        'short': '深石墨、暖钢、警戒橙。强调枪机、弹匣和护木的轮廓。',
        'palette': '0b111a 596573 1a2e43 35566b 9baeb4 c6d0d0 e5d9bd f5e9c8 6f271c d75b22 f4b943 c8913f 344650 17222b 3c5560 83949a 17a39a e02f45 f35138 e8cf57 f49a31 2b5565 8ac6bd 195d65 188d83 69bfa9 c09b67 ae7a40 5b3e30 d3ba83 222b33 60684b'.split(),
        'decal': 'warning',
        'decal_ink': 9,
        'decal_color': (246, 218, 150),
        'decal_alt': (22, 34, 43),
    },
    '02-saltline-ceramic': {
        'title': '盐线陶白 / Saltline Ceramic',
        'short': '冷白陶瓷、深蓝骨架、朱红服务标。高亮主体和暗色边缘分层。',
        'palette': '11151c 69727a 213848 536873 b5c1c2 e0e2de f0ead8 fff8e8 74332d cf3b2d f07a3d d3994a 44505a 202832 59646b a2a8a4 1e9f9f d92e4b ff4e43 f0d95d e47d33 3f6877 abd4cf 1e5965 2d9e96 94d2bf d8b77c be884b 6c4535 e4c58c 272d33 6e705f'.split(),
        'decal': 'service',
        'decal_ink': 6,
        'decal_color': (173, 39, 42),
        'decal_alt': (255, 248, 232),
    },
    '03-nightfall-guard': {
        'title': '夜幕哨戒 / Nightfall Guard',
        'short': '低光深蓝、冷石墨、琥珀识别点。保留红色火控和青色 VX 识别。',
        'palette': '070b10 4e5964 0c1d2d 1c3b52 6d818c afbfc2 d2d6cb f0eee4 4a1c22 a82b32 e8a82f b77b2b 23333c 0d151d 233f4b 71828a 0f8b8f d12d45 ef443d e8ce55 eb8f2d 244c5d 75b5b3 0d3f52 0f6c71 4aab9f 98734f 7e4f32 3d2a25 b79c6f 131a22 4b5444'.split(),
        'decal': 'serial',
        'decal_ink': 24,
        'decal_color': (232, 168, 47),
        'decal_alt': (7, 11, 16),
    },
}


def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open('rb') as f:
        for block in iter(lambda: f.read(1024 * 1024), b''):
            h.update(block)
    return h.hexdigest()


def import_bake_cells() -> list[int]:
    spec = importlib.util.spec_from_file_location('skybreak_gun_bake', BAKE)
    if spec is None or spec.loader is None:
        raise RuntimeError(f'Cannot load bake script: {BAKE}')
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return list(module.CELLS)


def rgb_to_luma(rgb: np.ndarray) -> np.ndarray:
    return rgb[..., 0] * 0.2126 + rgb[..., 1] * 0.7152 + rgb[..., 2] * 0.0722


def recolor_tile(tile: np.ndarray, target: tuple[int, int, int]) -> np.ndarray:
    """Preserve the source tile's value pattern while replacing its material color."""
    src = tile.astype(np.float32) / 255.0
    target_rgb = np.asarray(target, dtype=np.float32) / 255.0
    src_luma = rgb_to_luma(src)
    inner = src_luma[GUARD:-GUARD, GUARD:-GUARD]
    mean_luma = float(np.mean(inner))
    if mean_luma < 0.02:
        mean_luma = 0.02
    relative = np.clip(src_luma / mean_luma, 0.35, 2.15)
    # The range keeps seams, bevels and scratches legible after BC7 plus mip reduction.
    factor = np.clip(0.72 + 0.34 * (relative - 1.0), 0.48, 1.30)
    out = target_rgb[None, None, :] * factor[..., None]
    # Keep bright screws and printed marks readable without reintroducing the old hue.
    highlight = np.clip((relative - 1.48) / 0.55, 0.0, 1.0)[..., None]
    neutral = np.full_like(out, min(1.0, max(0.72, float(np.max(target_rgb)) * 1.22)))
    out = out * (1.0 - 0.20 * highlight) + neutral * (0.20 * highlight)
    return np.uint8(np.clip(np.rint(out * 255.0), 0, 255))


def tile_rect(tile_index: int) -> tuple[int, int, int, int]:
    x = (tile_index % 8) * TILE
    y = (tile_index // 8) * TILE
    return x, y, x + TILE, y + TILE


def add_decal(atlas: Image.Image, profile: dict) -> list[dict]:
    """Draw small shared-material decals inside the same UV cells, with a 34px guard."""
    draw = ImageDraw.Draw(atlas)
    tile = profile['decal_ink']
    x0, y0, _, _ = tile_rect(tile)
    lo, hi = 58, 198
    color = tuple(profile['decal_color'])
    alt = tuple(profile['decal_alt'])
    records: list[dict] = []
    if profile['decal'] == 'warning':
        for i in range(3):
            x = x0 + 106 + i * 24
            draw.polygon([(x, y0 + lo), (x + 10, y0 + lo), (x - 8, y0 + hi), (x - 18, y0 + hi)], fill=color)
        records.append({'cell': tile, 'ink': INK_NAMES[tile], 'pattern': 'three diagonal warning bars', 'safe_margin_px': 58})
    elif profile['decal'] == 'service':
        draw.rounded_rectangle((x0 + 72, y0 + 112, x0 + 184, y0 + 143), radius=7, fill=color)
        draw.rectangle((x0 + 92, y0 + 119, x0 + 164, y0 + 126), fill=alt)
        records.append({'cell': tile, 'ink': INK_NAMES[tile], 'pattern': 'service stripe with light inset', 'safe_margin_px': 72})
    elif profile['decal'] == 'serial':
        draw.rectangle((x0 + 70, y0 + 84, x0 + 188, y0 + 95), fill=color)
        for i, width in enumerate((20, 10, 28, 14)):
            draw.rectangle((x0 + 76 + i * 25, y0 + 112, x0 + 76 + i * 25 + width, y0 + 124), fill=alt)
        draw.rectangle((x0 + 72, y0 + 148, x0 + 185, y0 + 158), fill=color)
        records.append({'cell': tile, 'ink': INK_NAMES[tile], 'pattern': 'serial bars and amber ID line', 'safe_margin_px': 70})
    return records


def set_palette_chips(atlas: Image.Image, palette: list[tuple[int, int, int]]) -> None:
    px = atlas.load()
    for ink, color in enumerate(palette):
        x0 = 1536 + (ink % 8) * 64
        y0 = 1792 + (ink // 8) * 64
        for y in range(y0, y0 + 64):
            for x in range(x0, x0 + 64):
                px[x, y] = color


def build_candidate(profile_id: str, profile: dict, cells: list[int], source_image: Image.Image) -> dict:
    palette = [tuple(bytes.fromhex(value)) for value in profile['palette']]
    if len(palette) != 32:
        raise ValueError(f'{profile_id}: palette has {len(palette)} entries')
    source = np.asarray(source_image.convert('RGB'), dtype=np.uint8)
    atlas = np.array(source, copy=True)
    for tile_index, ink in enumerate(cells):
        if tile_index >= 64:
            break
        x0, y0, x1, y1 = tile_rect(tile_index)
        atlas[y0:y1, x0:x1] = recolor_tile(source[y0:y1, x0:x1], palette[ink])
    image = Image.fromarray(atlas, mode='RGB')
    decals = add_decal(image, profile)
    set_palette_chips(image, palette)
    target_dir = OUT / profile_id
    target_dir.mkdir(parents=True, exist_ok=True)
    asset_dir = target_dir / 'Game' / 'Assets' / 'Skybreak' / 'Resources'
    asset_dir.mkdir(parents=True, exist_ok=True)
    png = asset_dir / 'GunFinish.png'
    meta = asset_dir / 'GunFinish.png.meta'
    tmp = png.with_suffix('.tmp')
    image.save(tmp, format='PNG', compress_level=6, optimize=True)
    tmp.replace(png)
    shutil.copy2(META, meta)
    manifest = {
        'id': profile_id,
        'title': profile['title'],
        'summary': profile['short'],
        'source': 'Game/Assets/Skybreak/Resources/GunFinish.png',
        'target': 'Game/Assets/Skybreak/Resources/GunFinish.png',
        'uv_contract': {
            'atlas_size': [2048, 2048],
            'cell_size': 256,
            'safe_guard_px': 34,
            'uv_remap': 'unchanged, GunFinish.Remap',
            'solid_palette_chips': 'unchanged 32 x 64px chips at x=1536, y=1792',
        },
        'material_contract': {
            'shader_refs': ['Universal Render Pipeline/Lit', 'Universal Render Pipeline/Unlit'],
            'metal_material': 'Relay / satin alloy, Metallic 0.07, Smoothness 0.24',
            'fabric_material': 'Relay / ripstop, Metallic 0.07, Smoothness 0.10',
            'logic_changed': False,
        },
        'decals': decals,
        'palette': {INK_NAMES[i]: '#%02x%02x%02x' % palette[i] for i in range(32)},
        'files': {
            'texture': str(png.relative_to(ROOT)).replace('\\', '/'),
            'meta': str(meta.relative_to(ROOT)).replace('\\', '/'),
            'texture_sha256': sha256(png),
            'texture_bytes': png.stat().st_size,
        },
    }
    (target_dir / 'skin.json').write_text(json.dumps(manifest, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    (target_dir / 'README.md').write_text(
        f'# {profile["title"]}\n\n{profile["short"]}\n\n'
        '将 `Game/Assets/Skybreak/Resources/GunFinish.png` 替换到隔离工作副本，保留原项目的 `.meta` 文件。\n'
        '该候选只改变图集像素和贴花，未改射击逻辑、枪械几何、UV 计算或材质引用。\n', encoding='utf-8')
    return manifest


def make_package(profile_id: str) -> Path:
    source_dir = OUT / profile_id
    PACKAGES.mkdir(parents=True, exist_ok=True)
    archive = PACKAGES / f'{profile_id}.zip'
    if archive.exists():
        archive.unlink()
    with zipfile.ZipFile(archive, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for item in sorted(source_dir.rglob('*')):
            if item.is_file():
                zf.write(item, item.relative_to(source_dir).as_posix())
    return archive


def main() -> int:
    if not SOURCE.is_file() or not META.is_file():
        raise FileNotFoundError(f'Missing source texture or meta: {SOURCE}')
    source_image = Image.open(SOURCE)
    if source_image.size != (SIZE, SIZE) or source_image.mode not in ('RGB', 'RGBA'):
        raise ValueError(f'Unexpected source image: {source_image.size} {source_image.mode}')
    cells = import_bake_cells()
    manifests = []
    for profile_id, profile in PROFILES.items():
        manifests.append(build_candidate(profile_id, profile, cells, source_image))
        make_package(profile_id)
    summary = {'source_sha256': sha256(SOURCE), 'candidates': manifests}
    (ROOT / 'validation' / 'generation-summary.json').write_text(json.dumps(summary, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({'source': summary['source_sha256'], 'candidates': [(m['id'], m['files']['texture_bytes'], m['files']['texture_sha256']) for m in manifests]}, ensure_ascii=False))
    return 0


if __name__ == '__main__':
    raise SystemExit(main())
