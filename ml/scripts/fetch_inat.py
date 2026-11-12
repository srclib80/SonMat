"""iNaturalist에서 PoC 어종 사진을 수집한다.

라이선스 정책 (docs/datasets.md 참고)
  - commercial/    : CC0, CC BY        → 출시 모델 학습에도 사용 가능 (출처 표기)
  - noncommercial/ : CC BY-NC          → PoC 기술 검증용만. 출시 모델 학습 금지
  그 외 라이선스(SA, ND, 저작권 보유)는 받지 않는다.

출력
  data/inat/{commercial|noncommercial}/{species}/{photo_id}.jpg
  data/inat/manifest.jsonl   사진 1장당 1줄 (라이선스·저작자·관찰 정보)

다시 실행하면 이미 받은 사진은 건너뛴다.

    uv run python scripts/fetch_inat.py                 # 5종 전체
    uv run python scripts/fetch_inat.py --species gwangeo --size medium
"""

from __future__ import annotations

import argparse
import json
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

UA = {"User-Agent": "sonmat-poc-dataset/0.1 (research)"}
API = "https://api.inaturalist.org/v1"

# 폴더명: (한글명, 학명, iNaturalist taxon id)
SPECIES = {
    "gamseongdom": ("감성돔", "Acanthopagrus schlegelii", 354333),
    "ureok": ("우럭(조피볼락)", "Sebastes schlegelii", 620538),
    "gwangeo": ("광어(넙치)", "Paralichthys olivaceus", 361763),
    "godeungeo": ("고등어", "Scomber japonicus", 69840),
    "nongeo": ("농어", "Lateolabrax japonicus", 194678),
}

LICENSE_GROUP = {"cc0": "commercial", "cc-by": "commercial", "cc-by-nc": "noncommercial"}

API_INTERVAL = 1.0  # iNaturalist 권장: API 초당 1회 이하
PHOTO_INTERVAL = 0.3


def http_get(url: str, retries: int = 4) -> bytes:
    for attempt in range(retries):
        try:
            return urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=60).read()
        except (urllib.error.URLError, TimeoutError) as e:
            if attempt == retries - 1:
                raise
            wait = 5 * (attempt + 1)
            print(f"  ! {e} → {wait}s 후 재시도")
            time.sleep(wait)
    raise RuntimeError("unreachable")


def iter_observations(taxon_id: int, grades: str):
    """id 오름차순으로 끝까지 순회 (id_above 페이지네이션)."""
    last_id = 0
    while True:
        params = {
            "taxon_id": taxon_id,
            "photo_license": ",".join(LICENSE_GROUP),
            "quality_grade": grades,
            "photos": "true",
            "order_by": "id",
            "order": "asc",
            "id_above": last_id,
            "per_page": 200,
        }
        data = json.loads(http_get(f"{API}/observations?{urllib.parse.urlencode(params)}"))
        time.sleep(API_INTERVAL)
        results = data["results"]
        if not results:
            return
        yield from results
        last_id = results[-1]["id"]


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", type=Path, default=Path("data/inat"))
    ap.add_argument("--species", nargs="*", choices=list(SPECIES), default=list(SPECIES))
    ap.add_argument("--size", choices=["medium", "large", "original"], default="large",
                    help="medium=긴 변 500px, large=1024px (기본), original=원본")
    ap.add_argument("--grades", default="research,needs_id",
                    help="관찰 품질 등급 (research=동정 합의, needs_id=동정 대기, casual)")
    args = ap.parse_args()

    args.out.mkdir(parents=True, exist_ok=True)
    manifest_path = args.out / "manifest.jsonl"
    seen: set[int] = set()
    if manifest_path.exists():
        seen = {json.loads(line)["photo_id"] for line in manifest_path.read_text().splitlines() if line}

    with manifest_path.open("a") as manifest:
        for key in args.species:
            ko, sci, taxon_id = SPECIES[key]
            counts = {"commercial": 0, "noncommercial": 0}
            skipped_license = 0
            print(f"== {ko} ({sci})")
            for obs in iter_observations(taxon_id, args.grades):
                for photo in obs.get("photos", []):
                    group = LICENSE_GROUP.get(photo.get("license_code") or "")
                    if group is None:
                        skipped_license += 1
                        continue
                    pid = photo["id"]
                    dst = args.out / group / key / f"{pid}.jpg"
                    if pid in seen and dst.exists():
                        counts[group] += 1
                        continue
                    url = photo["url"].replace("/square.", f"/{args.size}.")
                    try:
                        content = http_get(url)
                    except urllib.error.HTTPError as e:
                        print(f"  ! photo {pid}: HTTP {e.code}, 건너뜀")
                        continue
                    dst.parent.mkdir(parents=True, exist_ok=True)
                    dst.write_bytes(content)
                    time.sleep(PHOTO_INTERVAL)
                    record = {
                        "photo_id": pid,
                        "file": str(dst.relative_to(args.out)),
                        "species": key,
                        "species_ko": ko,
                        "scientific_name": sci,
                        "observed_taxon": (obs.get("taxon") or {}).get("name"),
                        "license": photo["license_code"],
                        "license_group": group,
                        "attribution": photo.get("attribution"),
                        "observation_id": obs["id"],
                        "observation_url": obs.get("uri"),
                        "quality_grade": obs.get("quality_grade"),
                        "observed_on": obs.get("observed_on"),
                        "place_guess": obs.get("place_guess"),
                        "source_url": url,
                    }
                    if pid not in seen:
                        manifest.write(json.dumps(record, ensure_ascii=False) + "\n")
                        manifest.flush()
                        seen.add(pid)
                    counts[group] += 1
                    total = counts["commercial"] + counts["noncommercial"]
                    if total % 100 == 0:
                        print(f"  {total}장...")
            print(f"  완료: 상업 {counts['commercial']} / 비상업 {counts['noncommercial']} "
                  f"(라이선스 제외 {skipped_license})")


if __name__ == "__main__":
    main()
