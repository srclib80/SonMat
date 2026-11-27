"""SonMat PoC 추론 서버 (PC GPU).

앱이 사진을 올리면 한 번에 처리해서 돌려준다.
  사진 → 어종 추정(SigLIP2 제로샷) → 물고기 영역 분리(Grounding DINO + SAM 2.1)
       → 수평 정렬·머리 방향·꼬리 검사(orient) → 수조용 컷아웃 PNG

PoC 단계에서는 앱 ↔ 이 서버를 직접 연결한다 (Go API·큐는 이후 단계).
외부 공개는 Cloudflare 임시 터널로 하므로 모든 요청에 토큰이 필요하다.

    SONMAT_TOKEN=... uv run uvicorn sonmat_ml.server:app --host 127.0.0.1 --port 8700

API
  GET  /health
  POST /v1/catches                 multipart "image"  (헤더 X-SonMat-Token)
  GET  /v1/catches/{id}/cutout.png                    (헤더 X-SonMat-Token)
  GET  /v1/conditions?lat=&lon=                       날씨·조위·물때 (헤더 X-SonMat-Token)
"""

from __future__ import annotations

import io
import json
import os
import secrets
import threading
import time
import uuid
from pathlib import Path

from fastapi import Depends, FastAPI, File, Header, HTTPException, UploadFile
from fastapi.responses import FileResponse
from PIL import Image, ImageOps

from sonmat_ml import conditions as cond
from sonmat_ml.classify import SPECIES, SpeciesClassifier
from sonmat_ml.orient import orient_cutout
from sonmat_ml.segment import FishSegmenter

DATA_DIR = Path(os.environ.get("SONMAT_DATA", "data/catches"))
TOKEN = os.environ.get("SONMAT_TOKEN", "")
MAX_SIDE = 2048         # 처리 전 긴 변 축소
CUTOUT_MAX_SIDE = 1024  # 앱으로 보내는 컷아웃 크기
MIN_COVERAGE = 0.02

ARCHETYPE = {"gamseongdom": "compressed", "ureok": "rockfish", "gwangeo": "flatfish",
             "godeungeo": "fusiform", "nongeo": "fusiform"}
DEFAULT_LENGTH_CM = {"gamseongdom": 35, "ureok": 32, "gwangeo": 45, "godeungeo": 32, "nongeo": 55}

RETAKE_MESSAGES = {
    "not_found": ("물고기를 찾지 못했어요", "물고기가 화면 가운데에 크게 나오도록 다시 찍어주세요."),
    "low_quality": ("물고기 모양이 잘 안 보여요", "너무 가깝거나 여러 마리가 겹쳐 있어요. 한 마리만, 조금 떨어져서 옆모습을 찍어주세요."),
    "edge_cut": ("물고기 전체가 안 보여요", "물고기 일부가 사진 밖으로 나갔어요. 조금 뒤로 물러나 머리부터 꼬리까지 틀 안에 들어오게 찍어주세요."),
    "too_small": ("물고기가 너무 작게 찍혔어요", "조금 더 가까이에서, 물고기가 틀을 채우도록 찍어주세요."),
    "tail_missing": ("꼬리가 잘 안 보여요", "꼬리가 가려지거나 잘린 것 같아요. 꼬리지느러미까지 보이게 다시 찍어주세요."),
}

app = FastAPI(title="SonMat PoC inference")
_models: dict = {}
_lock = threading.Lock()  # GPU 하나: 요청을 순서대로 처리


def models():
    if not _models:
        t = time.time()
        _models["seg"] = FishSegmenter()
        _models["clf"] = SpeciesClassifier()
        print(f"[server] 모델 로드 {time.time() - t:.1f}s")
    return _models


@app.on_event("startup")
def _startup() -> None:
    if not TOKEN:
        raise RuntimeError("SONMAT_TOKEN 환경 변수가 필요합니다 (외부 공개용 접근 토큰)")
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    models()


def auth(x_sonmat_token: str = Header(default="")) -> None:
    if not TOKEN or not secrets.compare_digest(x_sonmat_token, TOKEN):
        raise HTTPException(status_code=401, detail="invalid token")


@app.get("/v1/conditions", dependencies=[Depends(auth)])
def get_conditions(lat: float, lon: float) -> dict:
    if not (32.0 <= lat <= 39.5 and 123.0 <= lon <= 132.5):
        raise HTTPException(status_code=400, detail="우리나라 바다 근처 좌표만 지원해요")
    try:
        return cond.conditions(lat, lon)
    except Exception as e:
        raise HTTPException(status_code=502, detail=f"날씨·물때 자료를 받지 못했어요: {e}")


@app.get("/health")
def health() -> dict:
    return {"ok": True, "models_loaded": bool(_models)}


@app.post("/v1/catches", dependencies=[Depends(auth)])
async def create_catch(image: UploadFile = File(...)) -> dict:
    raw = await image.read()
    if len(raw) > 20 * 1024 * 1024:
        raise HTTPException(413, "image too large")
    try:
        img = ImageOps.exif_transpose(Image.open(io.BytesIO(raw))).convert("RGB")
    except Exception:
        raise HTTPException(400, "not an image")
    img.thumbnail((MAX_SIDE, MAX_SIDE))

    catch_id = time.strftime("%Y%m%d-%H%M%S-") + uuid.uuid4().hex[:6]
    out_dir = DATA_DIR / catch_id
    out_dir.mkdir(parents=True)
    img.save(out_dir / "raw.jpg", quality=90)

    t0 = time.time()
    with _lock:
        m = models()
        guesses = m["clf"](img)
        seg = m["seg"](img)
        orient = orient_cutout(seg.cutout) if seg.ok else None
    elapsed = time.time() - t0

    code = seg.code
    coverage = float(seg.mask.mean()) if seg.mask is not None else 0.0
    if code is None and coverage < MIN_COVERAGE:
        code = "too_small"
    if code is None and not orient.tail_ok:
        code = "tail_missing"

    top = guesses[0].species
    result = {
        "id": catch_id,
        "status": "ok" if code is None else "retake",
        "species": [{"key": g.species, "name_ko": g.name_ko, "prob": round(g.prob, 3)} for g in guesses],
        "all_species": [{"key": k, "name_ko": v[0]} for k, v in SPECIES.items()],
        "archetype": ARCHETYPE[top],
        "default_length_cm": DEFAULT_LENGTH_CM[top],
        "elapsed_sec": round(elapsed, 2),
        "image_size": list(img.size),
    }
    if seg.box is not None:
        w, h = img.size
        x0, y0, x1, y1 = seg.box
        result["box"] = [round(x0 / w, 4), round(y0 / h, 4), round(x1 / w, 4), round(y1 / h, 4)]

    if code is None:
        cut = orient.image
        cut.thumbnail((CUTOUT_MAX_SIDE, CUTOUT_MAX_SIDE))
        cut.save(out_dir / "cutout.png", optimize=True)
        result.update(cutout_url=f"/v1/catches/{catch_id}/cutout.png",
                      aspect=round(cut.width / cut.height, 4), tail_score=round(orient.tail_score, 3))
    else:
        title, message = RETAKE_MESSAGES[code]
        result.update(reason_code=code, title=title, message=message, edges=list(seg.edges))

    (out_dir / "result.json").write_text(json.dumps(result, ensure_ascii=False, indent=1))
    print(f"[server] {catch_id} {result['status']} {code or ''} {top} {elapsed:.2f}s")
    return result


@app.get("/v1/catches/{catch_id}/cutout.png", dependencies=[Depends(auth)])
def get_cutout(catch_id: str):
    if not catch_id.replace("-", "").isalnum():
        raise HTTPException(400, "bad id")
    path = DATA_DIR / catch_id / "cutout.png"
    if not path.exists():
        raise HTTPException(404, "not found")
    return FileResponse(path, media_type="image/png")
