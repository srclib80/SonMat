"""세그멘테이션 테스트용 샘플 이미지를 Wikimedia Commons에서 받는다 (자유 라이선스).

    uv run python scripts/fetch_samples.py            # -> data/samples/ + CREDITS.json
"""

import json
import re
import sys
import time
import urllib.parse
import urllib.request
from pathlib import Path

UA = {"User-Agent": "sonmat-poc-sample-fetch/0.1 (research)"}
API = "https://commons.wikimedia.org/w/api.php"

SAMPLES = [
    ("gamseongdom_1", "File:Acanthopagrus schlegelii.JPG"),
    ("gamseongdom_2", "File:Black Porgy.JPG"),
    ("ureok_1", "File:Black Rockfish Sea Bass closeup.JPG"),
    ("ureok_2", "File:Sebastes schlegelii Muroran.jpg"),
    ("gwangeo_1", "File:Paralichthys olivaceus Umigatari.jpg"),
    ("gwangeo_2", "File:Paralichthys-olivaceus-Federal-Way-3583.jpg"),
    ("godeungeo_1", "File:Atlantic mackerel (Scomber scombrus).jpg"),
    ("godeungeo_2", "File:Mackerel (Scomber scombrus).jpg"),
    ("nongeo_1", "File:Japanese seabass - Lateolabrax japonicus for sale Tokyo area Nov 8 2019.jpeg"),
    ("nongeo_2", "File:Lateolabrax japonicus Iwaki.jpg"),
    ("hand_1", "File:Fisherman rainbow trout Nolichucky River.png"),
    ("hand_2", "File:Fisher Holding Bocaccio Rockfish (Sebastes paucispinis).jpg"),
]


def get(url: str) -> bytes:
    return urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=60).read()


def main(out: Path) -> None:
    out.mkdir(parents=True, exist_ok=True)
    params = {
        "action": "query", "format": "json", "prop": "imageinfo",
        "titles": "|".join(t for _, t in SAMPLES),
        "iiprop": "url|extmetadata", "iiurlwidth": 1600,
    }
    r = json.loads(get(f"{API}?{urllib.parse.urlencode(params)}"))
    pages = {pg["title"]: pg for pg in r["query"]["pages"].values()}
    norm = {n["from"]: n["to"] for n in r["query"].get("normalized", [])}

    credits = []
    for name, title in SAMPLES:
        ii = pages[norm.get(title, title)]["imageinfo"][0]
        meta = ii["extmetadata"]
        url = ii.get("thumburl") or ii["url"]
        dst = out / f"{name}{Path(urllib.parse.urlparse(url).path).suffix.lower() or '.jpg'}"
        dst.write_bytes(get(url))
        credits.append({
            "file": dst.name,
            "title": title,
            "license": meta.get("LicenseShortName", {}).get("value"),
            "artist": re.sub("<[^>]+>", "", meta.get("Artist", {}).get("value", "")).strip(),
            "source": ii["descriptionurl"],
        })
        print(dst.name)
        time.sleep(1)
    (out / "CREDITS.json").write_text(json.dumps(credits, ensure_ascii=False, indent=1))


if __name__ == "__main__":
    main(Path(sys.argv[1]) if len(sys.argv) > 1 else Path("data/samples"))
