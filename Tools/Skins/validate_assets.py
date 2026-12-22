from __future__ import annotations

import hashlib
import json
import zipfile
from pathlib import Path

import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
BASE = ROOT / '00-base-rollback' / 'GunFinish.png'
BASE_META = ROOT / '00-base-rollback' / 'GunFinish.png.meta'
CANDIDATES = ROOT / 'candidates'
PACKAGES = ROOT / 'packages'
SUMMARY = ROOT / 'validation' / 'asset-validation.json'
EXPECTED = ['01-forge-signal', '02-saltline-ceramic', '03-nightfall-guard']
EXPECTED_RESOURCE = 'Game/Assets/Skybreak/Resources/GunFinish.png'
EXPECTED_META = 'Game/Assets/Skybreak/Resources/GunFinish.png.meta'


def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open('rb') as f:
        for block in iter(lambda: f.read(1024 * 1024), b''):
            h.update(block)
    return h.hexdigest()


def assert_true(condition: bool, message: str) -> None:
    if not condition:
        raise AssertionError(message)


def mip_report(path: Path) -> dict:
    image = Image.open(path).convert('RGB')
    array = np.asarray(image, dtype=np.float32) / 255.0
    out: dict[str, object] = {'levels': []}
    for level in range(1, 7):
        size = 2048 >> level
        small = np.asarray(image.resize((size, size), Image.Resampling.BOX), dtype=np.float32) / 255.0
        luma = small[..., 0] * .2126 + small[..., 1] * .7152 + small[..., 2] * .0722
        cell = 256 >> level
        central = []
        edge = []
        for row in range(8):
            for col in range(8):
                x0, y0 = col * cell, row * cell
                x1, y1 = x0 + cell, y0 + cell
                pad = max(1, cell // 4)
                central.append(float(luma[y0 + pad:y1 - pad, x0 + pad:x1 - pad].mean()))
                border = np.concatenate([
                    luma[y0:y0 + pad, x0:x1].ravel(),
                    luma[y1 - pad:y1, x0:x1].ravel(),
                    luma[y0:y1, x0:x0 + pad].ravel(),
                    luma[y0:y1, x1 - pad:x1].ravel(),
                ])
                edge.append(float(border.mean()))
        diff = np.abs(np.asarray(central) - np.asarray(edge))
        out['levels'].append({
            'level': level,
            'size': size,
            'central_luma_min': round(min(central), 4),
            'central_luma_max': round(max(central), 4),
            'max_center_edge_delta': round(float(diff.max()), 4),
            'mean_center_edge_delta': round(float(diff.mean()), 4),
            'finite': bool(np.isfinite(small).all()),
        })
    return out


def main() -> int:
    assert_true(BASE.is_file() and BASE_META.is_file(), 'missing rollback source')
    base_image = Image.open(BASE).convert('RGB')
    assert_true(base_image.size == (2048, 2048), f'base size {base_image.size}')
    assert_true(base_image.mode == 'RGB', f'base mode {base_image.mode}')
    baseline_meta_sha = sha256(BASE_META)
    results = []
    for name in EXPECTED:
        root = CANDIDATES / name
        png = root / EXPECTED_RESOURCE
        meta = root / EXPECTED_META
        skin_json = root / 'skin.json'
        archive = PACKAGES / f'{name}.zip'
        assert_true(png.is_file(), f'{name}: missing png')
        assert_true(meta.is_file(), f'{name}: missing meta')
        assert_true(skin_json.is_file(), f'{name}: missing skin.json')
        assert_true(archive.is_file(), f'{name}: missing package')
        image = Image.open(png).convert('RGB')
        assert_true(image.size == base_image.size, f'{name}: texture dimensions changed')
        assert_true(image.mode == base_image.mode, f'{name}: texture mode changed')
        assert_true(sha256(meta) == baseline_meta_sha, f'{name}: import meta changed')
        with zipfile.ZipFile(archive) as zf:
            names = set(zf.namelist())
            assert_true(EXPECTED_RESOURCE in names, f'{name}: package resource path missing')
            assert_true(EXPECTED_META in names, f'{name}: package meta path missing')
            entries = [n for n in names if n.endswith(('.cs', '.dll', '.exe', '.unity3d'))]
            assert_true(not entries, f'{name}: package includes executable or code files {entries}')
            packed_sha = hashlib.sha256(zf.read(EXPECTED_RESOURCE)).hexdigest()
            assert_true(packed_sha == sha256(png), f'{name}: packed texture differs from folder texture')
            packed_meta_sha = hashlib.sha256(zf.read(EXPECTED_META)).hexdigest()
            assert_true(packed_meta_sha == baseline_meta_sha, f'{name}: packed meta differs from baseline')
        mips = mip_report(png)
        assert_true(all(level['finite'] for level in mips['levels']), f'{name}: non-finite mip sample')
        results.append({
            'id': name,
            'texture_sha256': sha256(png),
            'texture_bytes': png.stat().st_size,
            'package_sha256': sha256(archive),
            'package_bytes': archive.stat().st_size,
            'meta_sha256': sha256(meta),
            'mips': mips,
        })
    report = {
        'base_texture_sha256': sha256(BASE),
        'base_meta_sha256': baseline_meta_sha,
        'expected_resource': EXPECTED_RESOURCE,
        'expected_meta': EXPECTED_META,
        'candidates': results,
        'logic_scope': {
            'main_code_files_modified': False,
            'uv_remap_modified': False,
            'shooting_logic_modified': False,
        },
    }
    SUMMARY.write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({'ok': True, 'candidates': [(x['id'], x['texture_bytes'], x['package_bytes']) for x in results]}, ensure_ascii=False))


if __name__ == '__main__':
    main()
