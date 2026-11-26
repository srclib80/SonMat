"""고른 장식 컷아웃을 Unity 수조용으로 정리해 내보낸다.

입력
  decor_selection.json      상점에 올릴 장식 목록 (사람이 cut_decor.py 의 한눈에 보기를 보고 고른 것)
  data/decor/cut/...        cut_decor.py 결과
  data/decor/manifest.jsonl 출처·라이선스

처리
  - 물속 사진의 푸른/초록 색조를 회색 가정(gray world) 화이트밸런스로 일부 보정 (항목별 wb 0~1)
  - 대비·채도 살짝 보강, 긴 변 --max-side 이하
  - flipSrc 이면 좌우 반전, rotate 이면 시계 반대 방향 회전(도)

출력 (Unity Resources/Decor)
  {id}.png, decor_catalog.json, CREDITS.txt

    uv run python scripts/prepare_decor_assets.py --dst /mnt/c/dev/SonMat/client/Assets/SonMat/Resources/Decor
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageEnhance

COMMERCIAL = {"cc0", "cc-by"}


def white_balance(img: Image.Image, strength: float) -> Image.Image:
    if strength <= 0:
        return img
    a = np.asarray(img).astype(np.float32)
    rgb, alpha = a[..., :3], a[..., 3]
    m = alpha > 128
    if m.sum() < 100:
        return img
    means = rgb[m].mean(0)
    gains = np.clip(means.mean() / np.maximum(means, 1.0), 0.6, 1.8) ** strength
    rgb = np.clip(rgb * gains, 0, 255)
    # 밝기 범위 늘리기 (불투명 영역 1~99 백분위 → 일부만)
    lo, hi = np.percentile(rgb[m], 1), np.percentile(rgb[m], 99)
    if hi - lo > 20:
        stretched = (rgb - lo) * (255.0 / (hi - lo))
        rgb = np.clip(rgb + (stretched - rgb) * 0.5 * strength, 0, 255)
    return Image.fromarray(np.dstack([rgb, alpha]).astype(np.uint8), "RGBA")


def license_of(rec: dict) -> str:
    lic = (rec.get("license") or "").lower()
    if lic in COMMERCIAL:
        return lic
    if lic.startswith("cc0") or "public domain" in lic or lic.startswith("pd"):
        return "cc0"
    if lic.startswith("cc by") or lic.startswith("cc-by"):
        return "cc-by"
    return lic or "unknown"


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--dst", type=Path, required=True, help="Unity Resources/Decor 폴더")
    ap.add_argument("--selection", type=Path, default=Path("decor_selection.json"))
    ap.add_argument("--root", type=Path, default=Path("data/decor"))
    ap.add_argument("--max-side", type=int, default=1024)
    args = ap.parse_args()

    selection = json.loads(args.selection.read_text())["items"]
    manifest = {}
    for line in (args.root / "manifest.jsonl").read_text().splitlines():
        if line:
            r = json.loads(line)
            manifest[r["id"]] = r

    args.dst.mkdir(parents=True, exist_ok=True)
    for old in list(args.dst.glob("*.png")) + list(args.dst.glob("*.png.meta")):
        old.unlink()

    catalog, credits = [], []
    for it in selection:
        src = args.root / "cut" / it["category"] / f"{it['photo']}.png"
        rec = manifest.get(it["photo"], {})
        lic = license_of(rec)
        if lic not in COMMERCIAL:
            raise SystemExit(f"{it['id']}: 상업 이용 불가 라이선스 ({rec.get('license')})")
        img = Image.open(src).convert("RGBA")
        if it.get("rotate"):
            img = img.rotate(it["rotate"], expand=True, resample=Image.BICUBIC)
            bbox = img.getchannel("A").point(lambda v: 255 if v > 8 else 0).getbbox()
            if bbox:
                img = img.crop(bbox)
        if it.get("flipSrc"):
            img = img.transpose(Image.FLIP_LEFT_RIGHT)
        img = white_balance(img, float(it.get("wb", 0.5)))
        rgb = img.convert("RGB")
        rgb = ImageEnhance.Color(rgb).enhance(float(it.get("saturation", 1.12)))
        img = Image.merge("RGBA", (*rgb.split(), img.getchannel("A")))
        scale = args.max_side / max(img.size)
        if scale < 1:
            img = img.resize((round(img.width * scale), round(img.height * scale)), Image.LANCZOS)
        img.save(args.dst / f"{it['id']}.png", optimize=True)

        credit = f"{rec.get('attribution', '')} / {rec.get('page_url', '')}"
        catalog.append({
            "id": it["id"], "nameKo": it["nameKo"], "category": it["category"], "texture": it["id"],
            "heightCm": it["heightCm"], "aspect": round(img.width / img.height, 4),
            "sway": it.get("sway", 0.0), "shelter": it.get("shelter", False), "bubbles": it.get("bubbles", False),
            "tilt": it.get("tilt", 0.0), "license": lic, "credit": credit,
        })
        credits.append(f"{it['id']}.png — {it['nameKo']} — {credit} ({lic})")
        print(f"[내보냄] {it['id']:20s} {it['nameKo']:10s} {img.width}x{img.height} {lic}")

    (args.dst / "decor_catalog.json").write_text(json.dumps({"decor": catalog}, ensure_ascii=False, indent=2))
    (args.dst / "CREDITS.txt").write_text(
        "수조 장식 컷아웃 출처 (원본 사진을 잘라내고 색을 보정함)\n\n" + "\n".join(credits) + "\n")
    print(f"→ {args.dst} ({len(catalog)}개)")


if __name__ == "__main__":
    main()
