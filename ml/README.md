# ml

어종 분류 학습, 세그멘테이션·텍스처 생성 추론 워커 (Python 3.12, uv).

## 설치

```bash
curl -LsSf https://astral.sh/uv/install.sh | sh   # uv가 없을 때
cd ml && uv sync                                  # PyTorch(CUDA) 등 설치
```

## 물고기 영역 분리 (세그멘테이션)

Grounding DINO로 "fish" 위치를 찾고, SAM 2.1로 물고기 윤곽만 잘라 배경이 투명한 PNG를 만든다.

```bash
uv run python -m sonmat_ml.segment data/samples/*.jpg -o outputs/seg
```

- `*_cutout.png`: 물고기만 잘라낸 RGBA 이미지 (수조 텍스처 입력)
- `*_overlay.jpg`: 확인용 (초록: 마스크, 빨강: 검출 박스)
- SAM 품질이 0.5 미만이면 `[재촬영]`으로 판정한다 (클로즈업, 여러 마리가 쌓인 사진 등)
- 처음 실행할 때 모델(약 1.5GB)을 Hugging Face에서 받는다

## 데이터

- 데이터셋 조사: [docs/datasets.md](docs/datasets.md)
- `ml/data`, `ml/checkpoints`, `ml/outputs`는 git에 올리지 않는다 (S3 `sonmat-dataset` 버킷 사용)
- 테스트 샘플 받기: `uv run python scripts/fetch_samples.py` (Wikimedia Commons, 출처는 `data/samples/CREDITS.json`에 기록)
