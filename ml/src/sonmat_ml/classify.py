"""어종 분류 (PoC 임시): SigLIP2 제로샷.

학습 데이터가 모이기 전까지 쓰는 임시 분류기. 각 어종을 여러 영어 이름/학명 문장으로
표현하고, 이미지와 가장 잘 맞는 어종을 고른다. 정확도는 scripts/eval_classify.py 로 측정.
학습 기반 분류기(EfficientNet/ViT 파인튜닝)가 준비되면 교체한다.
"""

from __future__ import annotations

from dataclasses import dataclass

import torch
from PIL import Image, ImageOps
from transformers import AutoModel, AutoProcessor

MODEL_ID = "google/siglip2-so400m-patch14-384"

# 어종: (한글명, 영어 이름·학명 목록)
SPECIES = {
    "gamseongdom": ("감성돔", ["black sea bream", "black porgy", "Acanthopagrus schlegelii"]),
    "ureok": ("우럭", ["Korean rockfish", "black rockfish", "Sebastes schlegelii"]),
    "gwangeo": ("광어", ["olive flounder", "bastard halibut", "Paralichthys olivaceus"]),
    "godeungeo": ("고등어", ["chub mackerel", "Pacific mackerel", "Scomber japonicus"]),
    "nongeo": ("농어", ["Japanese sea bass", "Japanese seaperch", "Lateolabrax japonicus"]),
}
TEMPLATES = ["a photo of a {}, a type of fish.", "a photo of a {} caught by an angler."]


def _tensor(out) -> torch.Tensor:
    """transformers 5는 get_*_features 가 출력 객체를 돌려줄 수 있다 → 임베딩 텐서만 꺼낸다."""
    return out if isinstance(out, torch.Tensor) else out.pooler_output


@dataclass
class SpeciesGuess:
    species: str
    name_ko: str
    prob: float


class SpeciesClassifier:
    def __init__(self, device: str | None = None):
        self.device = device or ("cuda" if torch.cuda.is_available() else "cpu")
        self.proc = AutoProcessor.from_pretrained(MODEL_ID)
        self.model = AutoModel.from_pretrained(MODEL_ID, dtype=torch.float16 if self.device == "cuda" else torch.float32)
        self.model.to(self.device).eval()
        self.keys = list(SPECIES)
        self._text = self._encode_text()

    @torch.inference_mode()
    def _encode_text(self) -> torch.Tensor:
        embs = []
        for key in self.keys:
            texts = [t.format(n) for n in SPECIES[key][1] for t in TEMPLATES]
            inp = self.proc(text=texts, padding="max_length", max_length=64, return_tensors="pt").to(self.device)
            e = _tensor(self.model.get_text_features(**inp))
            e = e / e.norm(dim=-1, keepdim=True)
            e = e.mean(0)
            embs.append(e / e.norm())
        return torch.stack(embs)

    @torch.inference_mode()
    def __call__(self, image: Image.Image, top_k: int = 3) -> list[SpeciesGuess]:
        image = ImageOps.exif_transpose(image).convert("RGB")
        inp = self.proc(images=image, return_tensors="pt").to(self.device)
        inp["pixel_values"] = inp["pixel_values"].to(self.model.dtype)
        img = _tensor(self.model.get_image_features(**inp))
        img = img / img.norm(dim=-1, keepdim=True)
        logits = (img @ self._text.T).float()[0]
        # SigLIP 로짓 스케일을 적용한 뒤 5종 안에서 softmax → 상대 확률
        scale = self.model.logit_scale.exp().float()
        probs = torch.softmax(logits * scale, dim=0).cpu().tolist()
        order = sorted(range(len(self.keys)), key=lambda i: -probs[i])[:top_k]
        return [SpeciesGuess(self.keys[i], SPECIES[self.keys[i]][0], probs[i]) for i in order]
