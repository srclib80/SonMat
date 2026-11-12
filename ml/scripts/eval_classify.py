"""어종 분류기 정확도 측정 (iNaturalist research 등급 사진 기준).

    uv run python scripts/eval_classify.py --per-species 100
"""

from __future__ import annotations

import argparse
import json
import random
from collections import Counter, defaultdict
from pathlib import Path

from PIL import Image

from sonmat_ml.classify import SpeciesClassifier


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", type=Path, default=Path("data/inat"))
    ap.add_argument("--per-species", type=int, default=100)
    ap.add_argument("--seed", type=int, default=0)
    args = ap.parse_args()

    by_species = defaultdict(list)
    for line in (args.root / "manifest.jsonl").read_text().splitlines():
        try:
            m = json.loads(line)
        except json.JSONDecodeError:
            continue
        if m.get("quality_grade") == "research":
            by_species[m["species"]].append(m)

    rng = random.Random(args.seed)
    clf = SpeciesClassifier()
    total = correct = top3 = 0
    confusion = defaultdict(Counter)
    for species, items in sorted(by_species.items()):
        rng.shuffle(items)
        n = c = c3 = 0
        for m in items[: args.per_species]:
            guesses = clf(Image.open(args.root / m["file"]))
            n += 1
            c += guesses[0].species == species
            c3 += species in [g.species for g in guesses]
            confusion[species][guesses[0].species] += 1
        total += n; correct += c; top3 += c3
        print(f"{species:12s} top1 {c / n:6.1%}  top3 {c3 / n:6.1%}  (n={n})  → {dict(confusion[species])}")
    print(f"{'전체':12s} top1 {correct / total:6.1%}  top3 {top3 / total:6.1%}  (n={total})")


if __name__ == "__main__":
    main()
