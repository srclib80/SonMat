"""물고기 영역 분리 (PoC).

사진 → Grounding DINO("fish" 텍스트로 박스 검출) → SAM 2.1(박스 프롬프트로 마스크)
→ 후처리(최대 연결 영역, 구멍 메우기, 경계 부드럽게) → 배경이 투명한 RGBA 컷아웃.

사용:
    uv run python -m sonmat_ml.segment 이미지.jpg [이미지2 ...] -o outputs/seg
"""

from __future__ import annotations

import argparse
import time
from dataclasses import dataclass
from pathlib import Path

import cv2
import numpy as np
import torch
from PIL import Image, ImageOps
from transformers import (
    AutoModelForZeroShotObjectDetection,
    AutoProcessor,
    Sam2Model,
    Sam2Processor,
)

DETECTOR_ID = "IDEA-Research/grounding-dino-base"
SEGMENTER_ID = "facebook/sam2.1-hiera-large"
DEFAULT_PROMPT = "a fish."
# SAM이 예측한 마스크 품질(IoU) 하한. 실측: 성공 0.9+, 실패(물고기가 화면을 꽉 채움/더미) 0.2 미만.
MIN_MASK_QUALITY = 0.5
# 마스크가 사진 테두리에 이만큼(가로+세로 대비 비율) 닿으면 물고기 일부가 프레임 밖으로 잘린 것으로 본다.
MAX_EDGE_CONTACT = 0.01


@dataclass
class SegResult:
    box: tuple[float, float, float, float] | None  # x0, y0, x1, y1
    score: float
    mask: np.ndarray | None  # HxW bool
    cutout: Image.Image | None  # 물고기 영역으로 잘라낸 RGBA
    quality: float = 0.0  # SAM 예측 IoU
    reason: str | None = None  # 실패 사유 (None이면 성공)
    code: str | None = None  # 실패 코드: not_found / low_quality / edge_cut
    edges: tuple[str, ...] = ()  # edge_cut 일 때 마스크가 닿은 변 (left/right/top/bottom)

    @property
    def ok(self) -> bool:
        return self.reason is None


class FishSegmenter:
    def __init__(self, device: str | None = None, detector_id: str = DETECTOR_ID, segmenter_id: str = SEGMENTER_ID):
        self.device = device or ("cuda" if torch.cuda.is_available() else "cpu")
        dtype = torch.float32
        self.det_proc = AutoProcessor.from_pretrained(detector_id)
        self.det = AutoModelForZeroShotObjectDetection.from_pretrained(detector_id, dtype=dtype).to(self.device).eval()
        self.sam_proc = Sam2Processor.from_pretrained(segmenter_id)
        self.sam = Sam2Model.from_pretrained(segmenter_id, dtype=dtype).to(self.device).eval()

    @torch.inference_mode()
    def detect(self, image: Image.Image, prompt: str = DEFAULT_PROMPT, threshold: float = 0.3):
        inputs = self.det_proc(images=image, text=prompt, return_tensors="pt").to(self.device)
        outputs = self.det(**inputs)
        res = self.det_proc.post_process_grounded_object_detection(
            outputs,
            inputs.input_ids,
            threshold=threshold,
            text_threshold=threshold,
            target_sizes=[image.size[::-1]],
        )[0]
        if len(res["scores"]) == 0:
            return None, 0.0
        # 점수 × 면적 비중으로 "주인공 물고기" 하나 선택 (작은 오검출 억제)
        boxes = res["boxes"].cpu().numpy()
        scores = res["scores"].cpu().numpy()
        areas = (boxes[:, 2] - boxes[:, 0]) * (boxes[:, 3] - boxes[:, 1])
        rank = scores * np.sqrt(areas / areas.max())
        i = int(rank.argmax())
        return tuple(float(v) for v in boxes[i]), float(scores[i])

    @torch.inference_mode()
    def mask_from_box(self, image: Image.Image, box) -> tuple[np.ndarray, float]:
        """후보 마스크 3개 중 SAM이 가장 확신하는 것을 고른다."""
        inputs = self.sam_proc(images=image, input_boxes=[[list(box)]], return_tensors="pt").to(self.device)
        outputs = self.sam(**inputs, multimask_output=True)
        ious = outputs.iou_scores[0, 0].float().cpu().numpy()
        masks = self.sam_proc.post_process_masks(outputs.pred_masks.cpu(), inputs["original_sizes"])[0]
        best = int(ious.argmax())
        return masks[0, best].numpy() > 0.5, float(ious[best])

    def __call__(self, image: Image.Image, prompt: str = DEFAULT_PROMPT) -> SegResult:
        image = ImageOps.exif_transpose(image).convert("RGB")
        box, score = self.detect(image, prompt)
        if box is None:
            return SegResult(None, 0.0, None, None, reason="물고기를 찾지 못함", code="not_found")
        raw, quality = self.mask_from_box(image, box)
        if quality < MIN_MASK_QUALITY or not raw.any():
            # 앱에서는 "물고기 전체가 보이도록 옆에서 다시 찍어주세요" 안내로 이어진다
            return SegResult(box, score, None, None, quality, reason=f"마스크 품질 낮음 ({quality:.2f})", code="low_quality")
        mask = clean_mask(raw)
        contact = edge_contact(mask)
        if contact > MAX_EDGE_CONTACT:
            # 꼬리·머리가 프레임 밖으로 나가 있으면 수조에서 잘린 물고기가 된다
            return SegResult(box, score, mask, None, quality, reason=f"사진 테두리에서 잘림 ({contact:.1%})",
                             code="edge_cut", edges=touched_edges(mask))
        return SegResult(box, score, mask, make_cutout(image, mask), quality)


def edge_contact(mask: np.ndarray, band: int = 2) -> float:
    """마스크가 사진 테두리(band px)에 닿은 길이 / (가로+세로)."""
    h, w = mask.shape
    top = mask[:band].any(0).sum()
    bottom = mask[-band:].any(0).sum()
    left = mask[:, :band].any(1).sum()
    right = mask[:, -band:].any(1).sum()
    return float(top + bottom + left + right) / float(h + w)


def touched_edges(mask: np.ndarray, band: int = 2, min_px: int = 8) -> tuple[str, ...]:
    """마스크가 닿은 사진 변 이름."""
    out = []
    if mask[:, :band].any(1).sum() >= min_px: out.append("left")
    if mask[:, -band:].any(1).sum() >= min_px: out.append("right")
    if mask[:band].any(0).sum() >= min_px: out.append("top")
    if mask[-band:].any(0).sum() >= min_px: out.append("bottom")
    return tuple(out)


def clean_mask(mask: np.ndarray) -> np.ndarray:
    """가장 큰 연결 영역만 남기고 내부 구멍을 메운다."""
    m = mask.astype(np.uint8)
    n, labels, stats, _ = cv2.connectedComponentsWithStats(m, connectivity=8)
    if n > 1:
        largest = 1 + int(stats[1:, cv2.CC_STAT_AREA].argmax())
        m = (labels == largest).astype(np.uint8)
    contours, _ = cv2.findContours(m, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
    filled = np.zeros_like(m)
    cv2.drawContours(filled, contours, -1, 1, thickness=cv2.FILLED)
    return filled.astype(bool)


def make_cutout(image: Image.Image, mask: np.ndarray, feather: int = 2, pad: int = 8) -> Image.Image:
    """마스크 영역을 투명 배경 RGBA로 잘라낸다 (경계 약간 부드럽게)."""
    alpha = (mask.astype(np.uint8) * 255)
    if feather > 0:
        alpha = cv2.GaussianBlur(alpha, (0, 0), feather)
    rgba = np.dstack([np.asarray(image), alpha])
    ys, xs = np.where(mask)
    y0, y1 = max(ys.min() - pad, 0), min(ys.max() + pad + 1, mask.shape[0])
    x0, x1 = max(xs.min() - pad, 0), min(xs.max() + pad + 1, mask.shape[1])
    return Image.fromarray(rgba[y0:y1, x0:x1], "RGBA")


def make_overlay(image: Image.Image, res: SegResult) -> Image.Image:
    """확인용: 원본 위에 마스크(초록)와 박스(빨강)를 그린다."""
    img = np.asarray(ImageOps.exif_transpose(image).convert("RGB")).copy()
    if res.mask is not None:
        green = np.zeros_like(img)
        green[..., 1] = 255
        img[res.mask] = (0.55 * img[res.mask] + 0.45 * green[res.mask]).astype(np.uint8)
        contours, _ = cv2.findContours(res.mask.astype(np.uint8), cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_NONE)
        cv2.drawContours(img, contours, -1, (0, 255, 0), max(2, img.shape[1] // 400))
    if res.box is not None:
        x0, y0, x1, y1 = map(int, res.box)
        cv2.rectangle(img, (x0, y0), (x1, y1), (255, 0, 0), max(2, img.shape[1] // 400))
    return Image.fromarray(img)


def main() -> None:
    ap = argparse.ArgumentParser(description="물고기 영역 분리 (Grounding DINO + SAM 2.1)")
    ap.add_argument("images", nargs="+", type=Path)
    ap.add_argument("-o", "--out", type=Path, default=Path("outputs/seg"))
    ap.add_argument("--prompt", default=DEFAULT_PROMPT)
    args = ap.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)

    t = time.time()
    seg = FishSegmenter()
    print(f"모델 로드 {time.time() - t:.1f}s ({seg.device})")

    for path in args.images:
        image = Image.open(path)
        t = time.time()
        res = seg(image, args.prompt)
        dt = time.time() - t
        make_overlay(image, res).save(args.out / f"{path.stem}_overlay.jpg", quality=90)
        if not res.ok:
            print(f"[재촬영] {path.name}: {res.reason} ({dt:.2f}s)")
            continue
        coverage = res.mask.mean() * 100
        res.cutout.save(args.out / f"{path.stem}_cutout.png")
        print(f"[완료] {path.name}: 검출={res.score:.2f} 품질={res.quality:.2f} 마스크={coverage:.1f}% ({dt:.2f}s)")


if __name__ == "__main__":
    main()
