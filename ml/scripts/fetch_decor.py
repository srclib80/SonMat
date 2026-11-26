"""수조 장식(산호·말미잘·해초·불가사리·조개·바위) 원본 사진을 모은다.

라이선스: 상업적으로 쓸 수 있는 CC0 / CC BY(/ 퍼블릭 도메인)만 받는다. SA·NC·ND 는 받지 않는다.
  - iNaturalist: 분류군별 관찰 사진 (추천 수 많은 순 → 사진 품질이 대체로 좋음)
  - Wikimedia Commons: 바위처럼 생물 분류군이 없는 것 (검색어 기반, 파일별 라이선스 확인)

출력
  data/decor/raw/{category}/{source}_{id}.jpg
  data/decor/manifest.jsonl   사진 1장당 1줄 (라이선스·저작자·출처)

다시 실행하면 이미 받은 사진은 건너뛴다.

    uv run python scripts/fetch_decor.py                    # 전체 (분류별 기본 40장)
    uv run python scripts/fetch_decor.py --only starfish --per-category 60
"""

from __future__ import annotations

import argparse
import json
import re
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

UA = {"User-Agent": "sonmat-poc-dataset/0.1 (research)"}
INAT = "https://api.inaturalist.org/v1"
COMMONS = "https://commons.wikimedia.org/w/api.php"

# 분류: (iNaturalist taxon id 목록, Commons 검색어 목록)
CATEGORIES: dict[str, tuple[list[int], list[str]]] = {
    "branch_coral": ([48745, 60547], []),          # 가지산호 (Acropora, Pocillopora)
    "brain_coral": ([85893, 503799], []),          # 뇌산호 (Merulinidae, Faviidae)
    "soft_coral": ([141944], []),                  # 연산호 (Dendronephthya)
    "sea_fan": ([120131, 179902, 359365], []),     # 부채산호
    "anemone": ([47797], []),                      # 말미잘
    "kelp": ([68789], []),                         # 다시마류
    "sargassum": ([130178], []),                   # 모자반
    "starfish": ([47668], []),                     # 불가사리
    "urchin": ([47548], []),                       # 성게
    "scallop": ([54525], []),                      # 가리비
    "giant_clam": ([50592], []),                   # 대왕조개
    "rock": ([], ["boulder isolated", "rock isolated on white", "granite boulder", "large stone isolated",
                  "basalt rock", "limestone rock isolated"]),
}

INAT_LICENSES = ("cc0", "cc-by")
COMMONS_OK = re.compile(r"^(CC0|Public domain|PD|CC BY \d(\.\d)?|CC-BY-\d(\.\d)?)", re.I)
API_INTERVAL = 1.0
PHOTO_INTERVAL = 0.3


def http_get(url: str, retries: int = 4) -> bytes:
    for attempt in range(retries):
        try:
            return urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=60).read()
        except (urllib.error.URLError, TimeoutError) as e:
            if isinstance(e, urllib.error.HTTPError) and e.code in (403, 404):
                raise
            if attempt == retries - 1:
                raise
            time.sleep(5 * (attempt + 1))
    raise RuntimeError("unreachable")


def inat_photos(taxon_id: int, limit: int):
    """추천 수 많은 관찰부터, 관찰당 첫 사진 1장."""
    page = 1
    got = 0
    while got < limit and page <= 5:
        params = {
            "taxon_id": taxon_id, "photo_license": ",".join(INAT_LICENSES), "quality_grade": "research",
            "photos": "true", "order_by": "votes", "order": "desc", "per_page": 100, "page": page,
        }
        data = json.loads(http_get(f"{INAT}/observations?{urllib.parse.urlencode(params)}"))
        time.sleep(API_INTERVAL)
        if not data["results"]:
            return
        for obs in data["results"]:
            photos = [p for p in obs.get("photos", []) if (p.get("license_code") or "") in INAT_LICENSES]
            if not photos:
                continue
            p = photos[0]
            yield {
                "id": f"inat_{p['id']}", "url": p["url"].replace("/square.", "/large."),
                "license": p["license_code"], "attribution": p.get("attribution"),
                "page_url": obs.get("uri"), "title": (obs.get("taxon") or {}).get("name"),
            }
            got += 1
            if got >= limit:
                return
        page += 1


def commons_photos(query: str, limit: int):
    params = {
        "action": "query", "format": "json", "generator": "search", "gsrsearch": f"filetype:bitmap {query}",
        "gsrnamespace": 6, "gsrlimit": min(limit * 3, 50), "prop": "imageinfo",
        "iiprop": "url|extmetadata", "iiurlwidth": 1280,
    }
    data = json.loads(http_get(f"{COMMONS}?{urllib.parse.urlencode(params)}"))
    time.sleep(API_INTERVAL)
    got = 0
    for page in (data.get("query") or {}).get("pages", {}).values():
        info = (page.get("imageinfo") or [{}])[0]
        meta = info.get("extmetadata") or {}
        lic = (meta.get("LicenseShortName") or {}).get("value", "")
        if not COMMONS_OK.match(lic) or "SA" in lic.upper().split():
            continue
        if "-SA" in lic.upper() or " SA " in f" {lic.upper()} ":
            continue
        artist = re.sub(r"<[^>]+>", "", (meta.get("Artist") or {}).get("value", "")).strip()
        yield {
            "id": f"commons_{page['pageid']}", "url": info.get("thumburl") or info.get("url"),
            "license": lic, "attribution": f"{artist} ({lic})", "page_url": info.get("descriptionurl"),
            "title": page.get("title"),
        }
        got += 1
        if got >= limit:
            return


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--out", type=Path, default=Path("data/decor"))
    ap.add_argument("--only", nargs="*", choices=list(CATEGORIES))
    ap.add_argument("--per-category", type=int, default=40)
    args = ap.parse_args()

    manifest_path = args.out / "manifest.jsonl"
    args.out.mkdir(parents=True, exist_ok=True)
    seen = set()
    if manifest_path.exists():
        seen = {json.loads(l)["id"] for l in manifest_path.read_text().splitlines() if l}

    with manifest_path.open("a") as manifest:
        for cat in args.only or CATEGORIES:
            taxa, queries = CATEGORIES[cat]
            n_src = max(len(taxa) + len(queries), 1)
            per_src = -(-args.per_category // n_src)
            sources = [inat_photos(t, per_src) for t in taxa] + [commons_photos(q, per_src) for q in queries]
            count = 0
            for src in sources:
                for p in src:
                    dst = args.out / "raw" / cat / f"{p['id']}.jpg"
                    if p["id"] in seen and dst.exists():
                        count += 1
                        continue
                    try:
                        content = http_get(p["url"])
                    except urllib.error.HTTPError as e:
                        print(f"  ! {p['id']}: HTTP {e.code}")
                        continue
                    dst.parent.mkdir(parents=True, exist_ok=True)
                    dst.write_bytes(content)
                    time.sleep(PHOTO_INTERVAL)
                    if p["id"] not in seen:
                        rec = {**p, "category": cat, "file": str(dst.relative_to(args.out))}
                        manifest.write(json.dumps(rec, ensure_ascii=False) + "\n")
                        manifest.flush()
                        seen.add(p["id"])
                    count += 1
            print(f"{cat:13s} {count}장")


if __name__ == "__main__":
    main()
