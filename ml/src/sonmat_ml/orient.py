"""컷아웃 방향 정규화와 꼬리 온전성 검사.

1. 알파 마스크 주성분(PCA)으로 몸통 축을 수평으로 맞춘다 (등이 위로 유지되도록 ±90° 이내 회전).
2. 몸통 축을 따라 '높이 프로파일'을 구하고, 양 끝에서 꼬리 패턴을 찾는다.
   온전한 꼬리: 끝에서 안쪽으로 가며 넓음(꼬리지느러미) → 잘록함(꼬리자루) → 다시 넓음(몸통)
   - 패턴이 있는 쪽이 꼬리 → 반대쪽이 머리 → 머리가 +x(오른쪽)를 향하도록 좌우 반전
   - 양쪽 모두 없으면 꼬리가 잘렸거나 가려진 사진으로 판단

실측(샘플 10장): 온전한 꼬리 0.05~0.53, 잘림·가림 0.00~0.013.
볼락형(우럭)은 꼬리지느러미가 둥글어 점수가 낮게(≈0.05) 나오므로 기준을 낮게 둔다.
"""

from __future__ import annotations

import math
from dataclasses import dataclass

import numpy as np
from PIL import Image

MIN_TAIL_SCORE = 0.04
PROFILE_BINS = 40


@dataclass
class OrientResult:
    image: Image.Image       # 수평 정렬 + 머리 +x + 여백 제거된 RGBA
    angle: float             # 적용한 회전각(도)
    flipped: bool            # 좌우 반전 여부
    tail_score: float        # 꼬리 쪽 점수 (클수록 꼬리지느러미가 뚜렷)
    head_score: float        # 머리 쪽(반대편) 점수
    head_known: bool         # 꼬리 판정으로 머리 방향을 정했는지 (False면 수동 지정/추정 필요)

    @property
    def tail_ok(self) -> bool:
        return self.tail_score >= MIN_TAIL_SCORE


def principal_angle(alpha: np.ndarray) -> float:
    """마스크 픽셀 분포의 주축 각도(도), (-90, 90]로 접음. 이미지 좌표계(y 아래 +)."""
    ys, xs = np.nonzero(alpha > 127)
    pts = np.stack([xs, ys], 1).astype(np.float64)
    pts -= pts.mean(0)
    _, vecs = np.linalg.eigh(np.cov(pts.T))
    vx, vy = vecs[:, -1]
    angle = math.degrees(math.atan2(vy, vx))
    if angle > 90:
        angle -= 180
    elif angle <= -90:
        angle += 180
    return angle


def height_profile(img: Image.Image, bins: int = PROFILE_BINS) -> np.ndarray:
    """수평 정렬된 RGBA에서 x 위치별 물고기 높이(0~1 정규화)."""
    m = np.asarray(img.getchannel("A")) > 127
    cols = np.where(m.any(0))[0]
    if len(cols) < 2:
        return np.zeros(bins)
    h = m[:, cols[0]:cols[-1] + 1].sum(0).astype(float)
    x = np.linspace(0, len(h) - 1, bins)
    hp = np.interp(x, np.arange(len(h)), h)
    return hp / max(hp.max(), 1e-6)


def tail_scores(hp: np.ndarray) -> tuple[float, float]:
    """(왼쪽 끝, 오른쪽 끝) 꼬리 패턴 점수."""
    n = len(hp)
    lo, hi, body_end = round(n * 0.05), round(n * 0.32), round(n * 0.55)
    out = []
    for side in (hp, hp[::-1]):
        best = 0.0
        for i in range(max(lo, 1), hi + 1):
            fin = side[:i].max()          # 끝 쪽(꼬리지느러미) 최대 폭
            body = side[i:body_end].max() # 안쪽(몸통) 최대 폭
            best = max(best, min(fin - side[i], body - side[i]))
        out.append(float(best))
    return out[0], out[1]


def orient_cutout(img: Image.Image, head_hint: tuple[float, float] | None = None) -> OrientResult:
    """
    head_hint: 원본 이미지 기준 머리 방향 (dx, dy). 꼬리 판정이 애매할 때만 사용.
    """
    img = img.convert("RGBA")
    angle = principal_angle(np.asarray(img.getchannel("A")))
    rotated = img.rotate(angle, resample=Image.BICUBIC, expand=True)
    bbox = rotated.getchannel("A").point(lambda a: 255 if a > 8 else 0).getbbox()
    rotated = rotated.crop(bbox)

    left, right = tail_scores(height_profile(rotated))
    tail_score, head_score = max(left, right), min(left, right)
    # 한쪽이 확실히 더 꼬리다우면 그쪽을 꼬리로 확정
    head_known = tail_score >= MIN_TAIL_SCORE and tail_score > head_score * 2 + 0.02
    if head_known:
        flip = right > left  # 꼬리가 오른쪽이면 머리가 왼쪽 → 좌우 반전해 머리를 +x로
    elif head_hint is not None:
        t = math.radians(-angle)
        hx = head_hint[0] * math.cos(t) - head_hint[1] * math.sin(t)
        flip = hx < 0
    else:
        flip = False

    if flip:
        rotated = rotated.transpose(Image.FLIP_LEFT_RIGHT)
    return OrientResult(rotated, angle, flip, tail_score, head_score, head_known)
