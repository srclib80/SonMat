"""세그멘테이션 컷아웃을 Unity 수조용 텍스처로 정규화한다.

1. 알파 마스크의 주성분(PCA)으로 몸통 축을 찾아 수평으로 회전
2. 머리가 +x(오른쪽)를 향하도록 좌우 반전
3. 여백을 잘라내고 긴 변을 지정 크기로 맞춤
4. Unity Resources 폴더에 PNG + fish_catalog.json 출력

머리 방향은 아직 자동 검출(키포인트)이 없으므로 FISH 목록에 원본 기준으로 적는다.
  head = (dx, dy) : 원본 이미지에서 몸통 중심 → 머리 방향 (y는 아래가 +)

    uv run python scripts/prepare_tank_assets.py
"""

from __future__ import annotations

import argparse
import json
import math
from pathlib import Path

import numpy as np
from PIL import Image

# PoC 체형 아키타입 (프로젝트 개요 3장)
ARCHETYPE = {
    "gamseongdom": "compressed",  # 측편 타원형
    "ureok": "rockfish",          # 볼락형: 정지 유영
    "gwangeo": "flatfish",        # 넙치형: 바닥 정지
    "godeungeo": "fusiform",      # 방추형: 군영
    "nongeo": "fusiform",
}

# (컷아웃 파일 stem, 어종, 원본 기준 머리 방향, 표시 길이 cm)
FISH = [
    ("gamseongdom_1", "gamseongdom", (-1, 0), 38),
    ("gamseongdom_2", "gamseongdom", (1, 0), 32),
    ("ureok_2", "ureok", (-1, 0), 35),
    ("hand_2", "ureok", (-1, 0), 45),  # 북미산 볼락류(bocaccio). 볼락형 테스트용
    ("gwangeo_1", "gwangeo", (-1, 0), 50),
    ("gwangeo_2", "gwangeo", (-1, 0), 45),
    ("godeungeo_1", "godeungeo", (1, 1), 33),
    ("nongeo_1", "nongeo", (-1, 0), 55),
    ("nongeo_2", "nongeo", (1, 0), 60),
]


def principal_angle(alpha: np.ndarray) -> float:
    """마스크 픽셀 분포의 주축 각도(도). 이미지 좌표계(y 아래 +)."""
    ys, xs = np.nonzero(alpha > 127)
    pts = np.stack([xs, ys], 1).astype(np.float64)
    pts -= pts.mean(0)
    _, vecs = np.linalg.eigh(np.cov(pts.T))
    vx, vy = vecs[:, -1]  # 가장 큰 고유값의 고유벡터
    angle = math.degrees(math.atan2(vy, vx))
    # 고유벡터는 부호가 임의라 ±180° 근처가 나올 수 있다 → 등이 위로 유지되도록 (-90, 90]로 접는다
    if angle > 90:
        angle -= 180
    elif angle <= -90:
        angle += 180
    return angle


def normalize(img: Image.Image, head: tuple[float, float], max_side: int) -> tuple[Image.Image, float]:
    alpha = np.asarray(img.getchannel("A"))
    angle = principal_angle(alpha)
    # 주축을 수평으로: PIL rotate는 반시계(+) 방향, 이미지 y축이 아래라 부호 그대로 사용
    rotated = img.rotate(angle, resample=Image.BICUBIC, expand=True)

    # 회전 후 머리 방향 (화면 좌표에서 시계방향으로 -angle만큼 돈 것과 같음)
    t = math.radians(-angle)
    hx = head[0] * math.cos(t) - head[1] * math.sin(t)
    if hx < 0:
        rotated = rotated.transpose(Image.FLIP_LEFT_RIGHT)

    bbox = rotated.getchannel("A").point(lambda a: 255 if a > 8 else 0).getbbox()
    rotated = rotated.crop(bbox)
    scale = max_side / max(rotated.size)
    if scale < 1:
        rotated = rotated.resize((round(rotated.width * scale), round(rotated.height * scale)), Image.LANCZOS)
    return rotated, angle


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", type=Path, default=Path("outputs/seg"))
    ap.add_argument("--dst", type=Path, default=Path("../client/Assets/SonMat/Resources/Fish"))
    ap.add_argument("--max-side", type=int, default=1024)
    ap.add_argument("--credits", type=Path, default=Path("data/samples/CREDITS.json"))
    args = ap.parse_args()
    args.dst.mkdir(parents=True, exist_ok=True)

    credits = {}
    if args.credits.exists():
        credits = {Path(c["file"]).stem: c for c in json.loads(args.credits.read_text())}

    catalog = []
    for stem, species, head, length_cm in FISH:
        src = args.src / f"{stem}_cutout.png"
        if not src.exists():
            print(f"[없음] {src}")
            continue
        out, angle = normalize(Image.open(src).convert("RGBA"), head, args.max_side)
        out.save(args.dst / f"{stem}.png", optimize=True)
        c = credits.get(stem, {})
        catalog.append({
            "id": stem,
            "species": species,
            "archetype": ARCHETYPE[species],
            "texture": stem,  # Resources/Fish/<texture>
            "lengthCm": length_cm,
            "aspect": round(out.width / out.height, 4),
            "credit": f"{c.get('artist', '')} / {c.get('license', '')} / {c.get('source', '')}".strip(" /"),
        })
        print(f"[완료] {stem}: 회전 {angle:+.1f}°, {out.width}x{out.height}")

    (args.dst / "fish_catalog.json").write_text(
        json.dumps({"fish": catalog}, ensure_ascii=False, indent=2)
    )
    print(f"→ {args.dst} ({len(catalog)}마리)")


if __name__ == "__main__":
    main()
