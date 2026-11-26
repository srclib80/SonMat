"""장식 원본 사진(fetch_decor.py)을 투명 배경 컷아웃으로 잘라내고, 고르기 쉽게 분류별 한눈에 보기를 만든다.

물고기와 다른 점
  - 구멍을 메우지 않는다 (산호 가지 사이·부채산호 그물 사이가 비어 보여야 한다)
  - 큰 조각 여러 개를 함께 남긴다 (가장 큰 영역의 5% 이상)
  - 아래 변에 닿는 것은 허용한다 (바닥 모래에 묻히므로). 왼쪽·오른쪽·위가 잘린 것은 제외

출력
  data/decor/cut/{category}/{id}.png   컷아웃
  data/decor/cuts.jsonl                판정 결과 (점수·품질·잘림)
  data/decor/sheets/{category}.jpg     번호가 붙은 한눈에 보기 (사람이 고르는 용도)

    uv run python scripts/cut_decor.py                  # 전체
    uv run python scripts/cut_decor.py --only rock --sheets-only
"""

from __future__ import annotations

import argparse
import json
import time
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont, ImageOps

PROMPTS = {
    "branch_coral": "a coral.", "brain_coral": "a coral.", "soft_coral": "a soft coral.",
    "sea_fan": "a sea fan.", "anemone": "a sea anemone.", "kelp": "seaweed.", "sargassum": "seaweed.",
    "starfish": "a starfish.", "urchin": "a sea urchin.", "scallop": "a shell.", "giant_clam": "a clam.",
    "rock": "a rock.",
}
MIN_QUALITY = 0.8
MIN_SIDE_PX = 240
KEEP_FRACTION = 0.05


def clean_decor_mask(mask: np.ndarray) -> np.ndarray:
    m = mask.astype(np.uint8)
    n, labels, stats, _ = cv2.connectedComponentsWithStats(m, connectivity=8)
    if n <= 1:
        return mask
    areas = stats[1:, cv2.CC_STAT_AREA]
    keep = np.zeros(n, bool)
    keep[1:] = areas >= areas.max() * KEEP_FRACTION
    m = keep[labels].astype(np.uint8)
    # 아주 작은 구멍(잡티)만 메운다
    inv = (1 - m).astype(np.uint8)
    n2, lab2, st2, _ = cv2.connectedComponentsWithStats(inv, connectivity=4)
    tiny = np.zeros(n2, bool)
    tiny[1:] = st2[1:, cv2.CC_STAT_AREA] < m.sum() * 0.002
    m[tiny[lab2]] = 1
    # 가장자리 들쭉날쭉 정리
    m = cv2.morphologyEx(m, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
    return m.astype(bool)


def edges_touched(mask: np.ndarray, band: int = 3, min_px: int = 10) -> list[str]:
    out = []
    if mask[:, :band].any(1).sum() >= min_px: out.append("left")
    if mask[:, -band:].any(1).sum() >= min_px: out.append("right")
    if mask[:band].any(0).sum() >= min_px: out.append("top")
    if mask[-band:].any(0).sum() >= min_px: out.append("bottom")
    return out


def cutout(image: Image.Image, mask: np.ndarray, feather: float = 1.2, pad: int = 6) -> Image.Image:
    alpha = (mask.astype(np.uint8) * 255)
    alpha = cv2.GaussianBlur(alpha, (0, 0), feather)
    rgb = np.asarray(image).copy()
    # 경계 바깥 배경색이 번지지 않도록, 투명 영역 RGB를 가장 가까운 물체 색으로 채운다
    if (~mask).any():
        _, idx = cv2.distanceTransformWithLabels((~mask).astype(np.uint8), cv2.DIST_L2, 5,
                                                 labelType=cv2.DIST_LABEL_PIXEL)
        ys, xs = np.where(mask)
        lut = np.zeros((idx.max() + 1, 3), np.uint8)
        lab_at = idx[ys, xs]
        lut[lab_at] = rgb[ys, xs]
        rgb = lut[idx]
    rgba = np.dstack([rgb, alpha])
    ys, xs = np.where(alpha > 8)
    y0, y1 = max(ys.min() - pad, 0), min(ys.max() + pad + 1, mask.shape[0])
    x0, x1 = max(xs.min() - pad, 0), min(xs.max() + pad + 1, mask.shape[1])
    return Image.fromarray(rgba[y0:y1, x0:x1], "RGBA")


def make_sheet(items: list[tuple[str, Path]], dst: Path, cell: int = 260, cols: int = 6) -> None:
    rows = max(1, -(-len(items) // cols))
    sheet = Image.new("RGB", (cols * cell, rows * cell), (10, 48, 72))
    draw = ImageDraw.Draw(sheet)
    try:
        font = ImageFont.truetype("/usr/share/fonts/dejavu/DejaVuSans-Bold.ttf", 18)
    except OSError:
        font = ImageFont.load_default()
    for k, (label, path) in enumerate(items):
        im = Image.open(path)
        im.thumbnail((cell - 16, cell - 34))
        x = (k % cols) * cell + (cell - im.width) // 2
        y = (k // cols) * cell + 26 + (cell - 34 - im.height) // 2
        sheet.paste(im, (x, y), im)
        draw.text(((k % cols) * cell + 6, (k // cols) * cell + 4), label, fill=(255, 220, 120), font=font)
    dst.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(dst, quality=88)


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--root", type=Path, default=Path("data/decor"))
    ap.add_argument("--only", nargs="*", choices=list(PROMPTS))
    ap.add_argument("--sheets-only", action="store_true")
    ap.add_argument("--per-category", type=int, default=24, help="분류별 처리 장수 (추천 수 많은 순)")
    ap.add_argument("--max-side", type=int, default=900, help="처리 전 긴 변 축소 (CPU 속도)")
    ap.add_argument("--detector", default="IDEA-Research/grounding-dino-tiny")
    ap.add_argument("--segmenter", default="facebook/sam2.1-hiera-base-plus")
    args = ap.parse_args()

    cats = args.only or list(PROMPTS)
    results_path = args.root / "cuts.jsonl"
    done = {}
    if results_path.exists():
        for line in results_path.read_text().splitlines():
            r = json.loads(line)
            done[(r["category"], r["id"])] = r

    if not args.sheets_only:
        from sonmat_ml.segment import FishSegmenter  # 모델 로딩이 무거우므로 필요할 때만
        # 장식은 미리 한 번 만드는 것이라 가벼운 모델로 충분하다 (CPU에서 몇 배 빠름)
        seg = FishSegmenter(detector_id=args.detector, segmenter_id=args.segmenter)
        order = {}
        for line in (args.root / "manifest.jsonl").read_text().splitlines():
            if line:
                r = json.loads(line)
                order.setdefault(r["category"], []).append(r["id"])
        with results_path.open("a") as out:
            for cat in cats:
                ids = order.get(cat, [])[: args.per_category]
                files = [args.root / "raw" / cat / f"{i}.jpg" for i in ids]
                files = [f for f in files if f.exists()]
                for f in files:
                    if (cat, f.stem) in done:
                        continue
                    t = time.time()
                    rec = {"category": cat, "id": f.stem, "ok": False}
                    try:
                        image = ImageOps.exif_transpose(Image.open(f)).convert("RGB")
                        image.thumbnail((args.max_side, args.max_side), Image.LANCZOS)
                    except Exception as e:  # 깨진 파일
                        rec["reason"] = f"open: {e}"
                        out.write(json.dumps(rec) + "\n")
                        continue
                    box, score = seg.detect(image, PROMPTS[cat], threshold=0.25)
                    rec["score"] = round(score, 3)
                    W, H = image.size
                    if box is None:
                        rec["reason"] = "not_found"
                    elif box[0] < 3 or box[1] < 3 or box[2] > W - 3:
                        # 검출 박스가 이미 왼쪽·위·오른쪽 변에 닿음 → 마스크도 잘린다. SAM 생략
                        rec["reason"] = "edge_cut"
                    else:
                        raw, q = seg.mask_from_box(image, box)
                        rec["quality"] = round(q, 3)
                        mask = clean_decor_mask(raw) if raw.any() else raw
                        edges = edges_touched(mask) if mask.any() else []
                        rec["edges"] = edges
                        ys, xs = np.where(mask) if mask.any() else (np.array([0]), np.array([0]))
                        side = max(ys.max() - ys.min(), xs.max() - xs.min())
                        if q < MIN_QUALITY:
                            rec["reason"] = "low_quality"
                        elif set(edges) - {"bottom"}:
                            rec["reason"] = "edge_cut"
                        elif side < MIN_SIDE_PX:
                            rec["reason"] = "too_small"
                        else:
                            dst = args.root / "cut" / cat / f"{f.stem}.png"
                            dst.parent.mkdir(parents=True, exist_ok=True)
                            cutout(image, mask).save(dst)
                            rec.update(ok=True, cutout=str(dst.relative_to(args.root)),
                                       bottom_cut="bottom" in edges, coverage=round(float(mask.mean()), 3))
                    rec["sec"] = round(time.time() - t, 1)
                    out.write(json.dumps(rec) + "\n")
                    out.flush()
                    done[(cat, f.stem)] = rec
                ok = sum(1 for (c, _), r in done.items() if c == cat and r["ok"])
                print(f"{cat:13s} 성공 {ok} / {len(files)}", flush=True)

    for cat in cats:
        oks = [r for (c, _), r in sorted(done.items()) if c == cat and r["ok"]]
        if oks:
            make_sheet([(str(k), args.root / r["cutout"]) for k, r in enumerate(oks)],
                       args.root / "sheets" / f"{cat}.jpg")
            # 한눈에 보기 번호 → 사진 id
            (args.root / "sheets" / f"{cat}.json").write_text(json.dumps([r["id"] for r in oks]))
    print("한눈에 보기:", args.root / "sheets")


if __name__ == "__main__":
    main()
