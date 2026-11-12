"""Unity 수조용 물고기 텍스처를 고른 뒤 정규화해서 내보낸다.

후보
  1. 테스트 샘플 컷아웃 (outputs/seg/*_cutout.png, 출처 data/samples/CREDITS.json)
  2. iNaturalist 선별 컷아웃 (data/inat/curation.jsonl 에서 usable 인 것)

선택 규칙 (어종별 --per-species 마리)
  - 꼬리가 온전하고(orient.tail_ok) 머리 방향이 자동 확정된(head_known) 것만
  - iNaturalist는 검출 점수 ≥ 0.5, 마스크 품질 ≥ 0.9 (물고기 더미·새·비닐 등 오검출 제외. 실측 기준)
  - 동정 합의(research) 기록 우선 (needs_id 는 다른 어종인 경우가 있음. 예: 고등어로 올라온 전갱이류)
  - 그다음 상업 가능(CC0/CC BY) > 샘플 > 비상업(CC BY-NC), 같은 순위면 꼬리 점수 × 마스크 품질이 높은 순
  - 비상업 사진은 PoC 확인용이며 출시 빌드에 넣지 않는다 (docs/datasets.md)

정규화: 몸통 축 수평 + 머리 +x (sonmat_ml.orient), 긴 변 --max-side 이하.

    uv run python scripts/prepare_tank_assets.py --dst /mnt/c/dev/SonMat/client/Assets/SonMat/Resources/Fish
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path

from PIL import Image

from sonmat_ml.orient import orient_cutout

SPECIES = {
    # 어종: (아키타입, 표시 길이 cm 범위)
    "gamseongdom": ("compressed", (30, 42)),
    "ureok": ("rockfish", (28, 40)),
    "gwangeo": ("flatfish", (40, 55)),
    "godeungeo": ("fusiform", (28, 36)),
    "nongeo": ("fusiform", (50, 65)),
}
SAMPLE_SPECIES = {  # 샘플 파일 stem 접두어 → 어종
    "gamseongdom": "gamseongdom", "ureok": "ureok", "gwangeo": "gwangeo",
    "godeungeo": "godeungeo", "nongeo": "nongeo",
}
PRIORITY = {"commercial": 0, "sample": 1, "noncommercial": 2}
TANK_MIN_DETECT = 0.5
TANK_MIN_QUALITY = 0.9


def sample_candidates(seg_dir: Path, credits_path: Path) -> list[dict]:
    credits = {}
    if credits_path.exists():
        credits = {Path(c["file"]).stem: c for c in json.loads(credits_path.read_text())}
    out = []
    for f in sorted(seg_dir.glob("*_cutout.png")):
        stem = f.name.removesuffix("_cutout.png")
        species = SAMPLE_SPECIES.get(stem.rsplit("_", 1)[0])
        if species is None:
            continue
        c = credits.get(stem, {})
        out.append({
            "id": stem, "species": species, "path": f, "source": "sample", "quality": 1.0, "verified": True,
            "credit": " / ".join(x for x in (c.get("artist"), c.get("license"), c.get("source")) if x),
        })
    return out


def inat_candidates(root: Path) -> list[dict]:
    cur = root / "curation.jsonl"
    if not cur.exists():
        return []
    manifest = {}
    for line in (root / "manifest.jsonl").read_text().splitlines():
        try:
            m = json.loads(line)
            manifest[m["photo_id"]] = m
        except json.JSONDecodeError:
            pass
    out = []
    for line in cur.read_text().splitlines():
        r = json.loads(line)
        if not r.get("usable") or not r.get("head_known"):
            continue
        if r.get("detect_score", 0) < TANK_MIN_DETECT or r.get("mask_quality", 0) < TANK_MIN_QUALITY:
            continue
        m = manifest.get(r["photo_id"], {})
        out.append({
            "id": f"inat_{r['photo_id']}", "species": r["species"], "path": root / r["cutout"],
            "source": r["license_group"], "quality": r.get("mask_quality", 0.0),
            "verified": m.get("quality_grade") == "research",
            "credit": f"{m.get('attribution', '')} / {m.get('observation_url', '')}",
        })
    return out


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--dst", type=Path, required=True, help="Unity Resources/Fish 폴더")
    ap.add_argument("--seg", type=Path, default=Path("outputs/seg"))
    ap.add_argument("--credits", type=Path, default=Path("data/samples/CREDITS.json"))
    ap.add_argument("--inat", type=Path, default=Path("data/inat"))
    ap.add_argument("--per-species", type=int, default=2)
    ap.add_argument("--max-side", type=int, default=1024)
    ap.add_argument("--no-noncommercial", action="store_true", help="CC BY-NC 사진 제외")
    args = ap.parse_args()

    cands = sample_candidates(args.seg, args.credits) + inat_candidates(args.inat)
    if args.no_noncommercial:
        cands = [c for c in cands if c["source"] != "noncommercial"]

    # 방향·꼬리 판정
    scored = []
    for c in cands:
        r = orient_cutout(Image.open(c["path"]))
        if not (r.tail_ok and r.head_known):
            print(f"[제외] {c['id']}: 꼬리 점수 {r.tail_score:.3f}, 방향 확정={r.head_known}")
            continue
        c["oriented"] = r
        c["rank"] = (not c["verified"], PRIORITY[c["source"]], -r.tail_score * c["quality"])
        scored.append(c)

    args.dst.mkdir(parents=True, exist_ok=True)
    for old in args.dst.glob("*.png"):
        old.unlink()
    for old in args.dst.glob("*.png.meta"):
        old.unlink()

    catalog = []
    for species, (archetype, (lo, hi)) in SPECIES.items():
        chosen = sorted((c for c in scored if c["species"] == species), key=lambda c: c["rank"])[: args.per_species]
        for k, c in enumerate(chosen):
            img = c["oriented"].image
            scale = args.max_side / max(img.size)
            if scale < 1:
                img = img.resize((round(img.width * scale), round(img.height * scale)), Image.LANCZOS)
            img.save(args.dst / f"{c['id']}.png", optimize=True)
            catalog.append({
                "id": c["id"], "species": species, "archetype": archetype, "texture": c["id"],
                "lengthCm": round(lo + (hi - lo) * (k + 0.5) / max(len(chosen), 1)),
                "aspect": round(img.width / img.height, 4),
                "license": c["source"], "credit": c["credit"],
            })
            print(f"[선택] {species:12s} {c['id']:16s} {c['source']:13s} 꼬리 {c['oriented'].tail_score:.2f}")
        if not chosen:
            print(f"[없음] {species}: 조건을 만족하는 컷아웃이 없음")

    (args.dst / "fish_catalog.json").write_text(json.dumps({"fish": catalog}, ensure_ascii=False, indent=2))
    print(f"→ {args.dst} ({len(catalog)}마리)")


if __name__ == "__main__":
    main()
