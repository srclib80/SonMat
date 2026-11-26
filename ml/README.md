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

## 수조 장식 (상점 아이템)

산호·말미잘·해초·불가사리·조개·바위 사진을 물고기와 같은 방식(Grounding DINO + SAM 2.1)으로 잘라 2.5D 장식으로 쓴다.
상업 이용 가능한 사진(CC0 · CC BY · 퍼블릭 도메인)만 받는다.

```bash
uv run python scripts/fetch_decor.py                  # iNaturalist·Wikimedia → data/decor/raw/{분류}/
uv run python scripts/cut_decor.py                    # 컷아웃 → data/decor/cut/, 한눈에 보기 → data/decor/sheets/{분류}.jpg
# sheets 를 보고 마음에 드는 것을 decor_selection.json 에 적는다 (photo = sheets/{분류}.json 의 id)
uv run python scripts/prepare_decor_assets.py --dst /mnt/c/dev/SonMat/client/Assets/SonMat/Resources/Decor
```

- 장식은 구멍을 메우지 않고(산호 가지 사이), 아래 변이 잘린 것은 허용한다(모래에 묻힘)
- `decor_selection.json` 항목: `id, category, photo, nameKo, heightCm, sway(0~1 흔들림), shelter(우럭 은신처), tilt(뒤로 눕힘 각도), wb(색 보정 0~1), flipSrc, rotate`
- 출처는 Unity `Resources/Decor/CREDITS.txt` 에 기록된다. 바닥 모래는 Poly Haven `coast_sand_02` (CC0)
- CPU에서는 사진 1장에 10~20초 걸리므로 `--per-category`(기본 24)로 장수를 제한한다
