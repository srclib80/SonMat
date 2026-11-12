"""수집한 iNaturalist 사진을 세그멘테이션으로 자동 선별한다.

각 사진에 sonmat_ml.segment 를 적용해
  - 물고기 컷아웃(투명 PNG)을 data/inat/cutouts/{group}/{species}/{photo_id}.png 로 저장
  - 결과를 data/inat/curation.jsonl 에 기록 (manifest.jsonl 과 photo_id 로 연결)

판정(usable)
  - SAM 품질 ≥ 0.5, 사진 테두리에서 잘리지 않음 (segment)
  - 마스크가 사진의 2% 이상 (너무 작게 찍힌 물고기 제외)
  - 꼬리지느러미 패턴이 보임 (orient.MIN_TAIL_SCORE) → 꼬리 잘림·가림 제외
컷아웃은 수평 정렬 + 머리 +x 로 정규화해서 저장한다 (head_known=false면 방향 미확정).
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

from sonmat_ml.orient import orient_cutout
from sonmat_ml.segment import FishSegmenter

MIN_COVERAGE = 0.02


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", type=Path, default=Path("data/inat"))
    ap.add_argument("--species", nargs="*", help="이 어종만 처리 (기본: 전체)")
    args = ap.parse_args()

    manifest = []
    for line in (args.root / "manifest.jsonl").read_text().splitlines():
        try:
            manifest.append(json.loads(line))
        except json.JSONDecodeError:
            pass  # 수집 중이라 아직 덜 쓰인 마지막 줄
    out_path = args.root / "curation.jsonl"
    done = set()
    if out_path.exists():
        done = {json.loads(line)["photo_id"] for line in out_path.read_text().splitlines() if line}
    todo = [m for m in manifest if m["photo_id"] not in done and (not args.species or m["species"] in args.species)]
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
                orient = orient_cutout(res.cutout) if res.ok else None
                reason = res.reason
                if reason is None and coverage < MIN_COVERAGE:
                    reason = f"물고기가 너무 작음 ({coverage:.1%})"
                if reason is None and not orient.tail_ok:
                    reason = f"꼬리가 잘렸거나 가려짐 (꼬리 점수 {orient.tail_score:.3f})"
                usable = reason is None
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
                if orient is not None:
                    rec.update(tail_score=round(orient.tail_score, 3), head_known=orient.head_known,
                               aspect=round(orient.image.width / orient.image.height, 3))
                if usable:
                    dst = args.root / "cutouts" / m["license_group"] / m["species"] / f"{m['photo_id']}.png"
                    dst.parent.mkdir(parents=True, exist_ok=True)
                    orient.image.save(dst)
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
