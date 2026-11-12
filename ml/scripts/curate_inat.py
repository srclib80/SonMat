"""수집한 iNaturalist 사진을 세그멘테이션으로 자동 선별한다.

각 사진에 sonmat_ml.segment 를 적용해
  - 물고기 컷아웃(투명 PNG)을 data/inat/cutouts/{group}/{species}/{photo_id}.png 로 저장
  - 결과를 data/inat/curation.jsonl 에 기록 (manifest.jsonl 과 photo_id 로 연결)

판정(usable)
  - SAM 품질 ≥ 0.5 (segment.MIN_MASK_QUALITY)
  - 마스크가 사진의 2% 이상 (너무 작게 찍힌 물고기 제외)
이미 처리한 사진은 건너뛴다.

    uv run python scripts/curate_inat.py
"""

from __future__ import annotations

import argparse
import json
import time
from collections import Counter
from pathlib import Path

from PIL import Image

from sonmat_ml.segment import FishSegmenter

MIN_COVERAGE = 0.02


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", type=Path, default=Path("data/inat"))
    args = ap.parse_args()

    manifest = [json.loads(line) for line in (args.root / "manifest.jsonl").read_text().splitlines() if line]
    out_path = args.root / "curation.jsonl"
    done = set()
    if out_path.exists():
        done = {json.loads(line)["photo_id"] for line in out_path.read_text().splitlines() if line}
    todo = [m for m in manifest if m["photo_id"] not in done]
    print(f"전체 {len(manifest)}장, 처리할 사진 {len(todo)}장")
    if not todo:
        return

    seg = FishSegmenter()
    t0 = time.time()
    with out_path.open("a") as out:
        for i, m in enumerate(todo, 1):
            src = args.root / m["file"]
            try:
                res = seg(Image.open(src))
            except Exception as e:  # 손상된 이미지 등
                rec = {"photo_id": m["photo_id"], "usable": False, "reason": f"오류: {e}"}
            else:
                coverage = float(res.mask.mean()) if res.mask is not None else 0.0
                usable = res.ok and coverage >= MIN_COVERAGE
                reason = res.reason or (None if usable else f"물고기가 너무 작음 ({coverage:.1%})")
                rec = {
                    "photo_id": m["photo_id"],
                    "species": m["species"],
                    "license_group": m["license_group"],
                    "usable": usable,
                    "reason": reason,
                    "detect_score": round(res.score, 3),
                    "mask_quality": round(res.quality, 3),
                    "coverage": round(coverage, 4),
                }
                if usable:
                    dst = args.root / "cutouts" / m["license_group"] / m["species"] / f"{m['photo_id']}.png"
                    dst.parent.mkdir(parents=True, exist_ok=True)
                    res.cutout.save(dst)
                    rec["cutout"] = str(dst.relative_to(args.root))
            out.write(json.dumps(rec, ensure_ascii=False) + "\n")
            out.flush()
            if i % 100 == 0:
                print(f"  {i}/{len(todo)} ({(time.time() - t0) / i:.2f}s/장)")

    # 요약
    rows = [json.loads(line) for line in out_path.read_text().splitlines() if line]
    total, ok = Counter(), Counter()
    for r in rows:
        key = r.get("species", "?")
        total[key] += 1
        ok[key] += r["usable"]
    print("\n어종별 사용 가능 / 전체")
    for k in sorted(total):
        print(f"  {k:12s} {ok[k]:4d} / {total[k]:4d} ({ok[k] / total[k]:.0%})")


if __name__ == "__main__":
    main()
