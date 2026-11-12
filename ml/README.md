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

## 추론 서버 (PoC: 앱 ↔ PC GPU 직접 연결)

사진 한 장 → 어종 추정(SigLIP2 제로샷) + 영역 분리 + 꼬리·잘림 검사 → 수조용 컷아웃 PNG.

```bash
# ml/.env 에 SONMAT_TOKEN=<임의의 긴 문자열> (git 제외)
set -a && . ./.env && set +a
uv run uvicorn sonmat_ml.server:app --host 127.0.0.1 --port 8700
# 폰에서 접속하려면 임시 공개 주소 (재시작할 때마다 주소가 바뀜)
cloudflared tunnel --no-autoupdate --url http://127.0.0.1:8700
```

- `POST /v1/catches` (multipart `image`, 헤더 `X-SonMat-Token`) → `status: ok | retake`
- 다시 찍기 사유: `not_found`, `low_quality`, `edge_cut`(사진 밖으로 잘림), `too_small`, `tail_missing`
- 분류 정확도 측정: `uv run python scripts/eval_classify.py --per-species 100`
