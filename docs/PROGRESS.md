# 손맛(SonMat) PoC 진행 기록

> 마지막 갱신: 2026-11-25 (보조 PC) · 작업 단위가 끝날 때마다 이 문서를 갱신한다.

잡은 물고기를 찍으면 가상 수조에서 헤엄치게 하는 낚시 앱의 PoC.
범위: 어종 5종(감성돔·우럭·광어·고등어·농어), 2.5D 수조, 분류 + 세그멘테이션.
PoC는 AWS 대신 **무료 로컬 환경**(PC GPU + Docker + 무료 터널)에서 진행하고, 인터페이스는 나중에 AWS로 옮기기 쉽게 유지한다.

---

## 1. 현재 상태 한눈에

| 영역 | 상태 | 비고 |
|---|---|---|
| 로컬 인프라 (Docker) | ✅ 완료 | MariaDB · Redis · SeaweedFS(S3 호환) |
| 모노레포 · Git LFS | ✅ 완료 | `client/ backend/ ml/ infra/` |
| 데이터 수집 (iNaturalist) | ✅ 완료 | 5종 2,500여 장, 라이선스별 분리 |
| 세그멘테이션 | ✅ 동작 | Grounding DINO + SAM 2.1, 품질·잘림 검사 |
| 방향 정렬 · 꼬리 검사 | ✅ 동작 | PCA 수평 정렬, 꼬리지느러미 패턴으로 머리 방향 판별 |
| 어종 분류 | ⚠️ 임시 | SigLIP2 제로샷, 전체 top-1 86% (감성돔 64%) |
| 추론 서버 | ✅ 동작 | FastAPI, 사진 1장 약 0.7초 |
| Unity 2.5D 수조 | ✅ 동작 | 아키타입 4종 행동, 고등어 군영 |
| 앱 화면 (시안 5종) | ✅ 동작 | 촬영→서버→결과→수조 추가, 기기 저장 |
| Android APK | ✅ 설치 확인 | Galaxy S25 Ultra에서 화면 정상 표시 확인 |
| 고정 서버 주소 | ✅ 동작 | Tailscale Funnel (보조 PC, CPU 추론) |
| AR 길이 측정 | ❌ 미구현 | 지금은 어종 평균 길이 + 수동 수정 |
| Go API · 큐 | ❌ 미착수 | PoC는 앱 ↔ 추론 서버 직접 연결 |

---

## 2. 개발 환경

- **WSL2 Rocky Linux 9** (`~/SonMat`): ML·인프라·git 작업. GPU RTX 3080 Ti 12GB.
- **보조 PC** (2026-11-25 구축): 같은 구성이지만 NVIDIA GPU 없음 → CPU 추론(사진 1장 23~38초). MariaDB 포트 3307(3306 충돌). 추론 서버를 Tailscale Funnel 고정 주소 `https://sonmat.taile8e981.ts.net` 로 공개.
- **Windows** (`C:\dev\SonMat` = `/mnt/c/dev/SonMat`): Unity 프로젝트 `client/`. 같은 GitHub 저장소의 별도 클론.
- **Unity 6.3 LTS (6000.3.28f1)**, Personal 라이선스. 명령줄 빌드 가능.
- **Python**: uv + Python 3.12, PyTorch 2.15 (CUDA), transformers 5.
- 저장소: `github.com/srclib80/SonMat` (Private)
- 새 PC/서버 구축 순서: [SETUP.md](SETUP.md)

---

## 3. 인프라 (`infra/local/`)

AWS 서비스를 로컬 Docker로 대체:

| AWS (본 개발) | PoC 로컬 대체 |
|---|---|
| RDS MariaDB | MariaDB 11.4 |
| SQS | Redis 7.4 |
| S3 | SeaweedFS 4.53 (S3 API) — MinIO 이미지 사용 불가로 교체 |

`infra/local/setup.sh`로 기동. 비밀값(`.env`, `s3.json`)은 git 제외.

---

## 4. ML (`ml/`)

### 처리 흐름
```
사진 → 어종 추정(SigLIP2) → 물고기 검출(Grounding DINO "a fish.") → 마스크(SAM 2.1)
     → 품질 검사(IoU ≥ 0.5, 가장자리 접촉 ≤ 1%) → PCA 수평 정렬
     → 꼬리 패턴 검사(머리 방향 자동 판별) → 수조용 컷아웃 PNG
```

### 주요 파일
- `src/sonmat_ml/segment.py` — 세그멘테이션, 실패 코드 `not_found / low_quality / edge_cut`
- `src/sonmat_ml/orient.py` — 수평 정렬, 꼬리 점수(`MIN_TAIL_SCORE = 0.04`)
- `src/sonmat_ml/classify.py` — SigLIP2 so400m 제로샷 분류 (Apache-2.0)
- `src/sonmat_ml/server.py` — 추론 서버
- `scripts/fetch_inat.py`, `curate_inat.py`, `prepare_tank_assets.py`, `eval_classify.py`

### 추론 서버
```bash
cd ~/SonMat/ml
set -a && . ./.env && set +a          # SONMAT_TOKEN
uv run uvicorn sonmat_ml.server:app --host 127.0.0.1 --port 8700
cloudflared tunnel --no-autoupdate --url http://127.0.0.1:8700   # 폰 접속용 임시 주소
```
- `POST /v1/catches` (multipart `image`, 헤더 `X-SonMat-Token`) → `ok` 또는 `retake`
- 다시 찍기 사유: `not_found`, `low_quality`, `edge_cut`, `too_small`, `tail_missing`
- **주의:** cloudflared 터널 주소는 재시작마다 바뀐다 → 앱 목록 → 서버 설정에서 새 주소 입력, 또는 `server_config.json` 갱신 후 재빌드.
- **고정 주소:** Tailscale Funnel(무료, 비상업) → `https://<PC이름>.<tailnet>.ts.net`. 설정법은 SETUP 2-6.

### 데이터 (iNaturalist, 2026-11-13 수집 완료)

| 어종 | 상업 가능 (CC0·CC BY) | 비상업 (CC BY-NC) |
|---|---|---|
| 감성돔 | 71 | 691 |
| 고등어 | 70 | 754 |
| 농어 | 16 | 410 |
| 우럭 | 1 | 242 |
| 광어 | 0 | 124 |

**라이선스 정책:** CC BY-NC 사진은 PoC 검증용으로만 쓴다. 출시 모델·출시 빌드 텍스처는 상업 가능 데이터로만 다시 만든다. 우럭·광어는 상업 가능 사진이 거의 없어 자체 촬영·사용자 동의 사진 수집이 필요하다.

### 분류 정확도 (SigLIP2 제로샷, research 등급, 어종별 최대 100장)

| 어종 | top-1 | top-3 | 주 오분류 |
|---|---|---|---|
| 감성돔 | 64% | 92% | 농어 34% |
| 고등어 | 95% | 100% | |
| 광어 | 98.6% | 100% | |
| 농어 | 94% | 100% | |
| 우럭 | 83% | 99% | 농어 15% |
| **전체** | **86.3%** | **98.1%** | |

---

## 5. Unity 클라이언트 (`client/`)

### 수조 (`Assets/SonMat/Scripts/`)
- `FishTank.cs` — 환경(빛줄기·커스틱·바위·기포), 카메라, 물고기 배치, 앱용 API(`AddCaughtFish`, `PickAt`)
- `FishBody.cs` — 컷아웃을 격자 메시에 올려 척추 사인파로 휘게 함 (양면 렌더링)
- `FishBrain.cs` — 아키타입별 행동: 고등어 Boids 군영, 우럭 바위 근처 맴돌기, 광어 바닥 휴식·활주, 충돌 회피, 멈춤 감시
- `FishInfo.cs` — 탭 정보 카드용 이름·길이·날짜

### 앱 화면 (`Assets/SonMat/Scripts/App/`, UI Toolkit 코드 구성, 기준 844×390 가로)
1. **내 수조** — 로고·마리 수, 목록 버튼, 물고기 탭 시 정보 카드, 주황 카메라 버튼
2. **촬영** — 카메라 미리보기, 가이드 틀, 촬영 팁, 셔터·앨범(NativeGallery)
3. **처리 중** — 실제 진행 단계 표시(사진 보내기 → 어종 확인·영역 분리 → 헤엄칠 준비)
4. **결과 확인** — 어종·확신도, 상위 3종 칩 + 직접 고르기, 길이 −/+ 수정, 수조에 넣기
5. **다시 찍기** — 잘린 변·물고기 영역 강조, 서버 안내 문구, 앨범/다시 찍기
- 목록 패널(내가 잡은 물고기), 서버 설정(주소·토큰·연결 확인)
- 잡은 물고기는 `persistentDataPath/catches/`에 저장 → 다시 켜도 수조에 복원

### 빌드·자동 확인
```bash
UNITY="/mnt/c/Program Files/Unity/Hub/Editor/6000.3.28f1/Editor/Unity.exe"
"$UNITY" -batchmode -quit -projectPath 'C:\dev\SonMat\client' -buildTarget Android \
  -executeMethod SonMat.Tank.EditorTools.BuildTools.BuildAndroid      # → Builds/Android/SonMat.apk
"$UNITY" -batchmode -quit -projectPath 'C:\dev\SonMat\client' \
  -executeMethod SonMat.Tank.EditorTools.BuildTools.BuildWindows      # → Builds/Windows/SonMat.exe
```
Windows 빌드 테스트 인자: `-serverUrl -serverToken -testImage -testFlow -testAutoAdd -testScreen camera|list|settings|info -testReset -testDump -forceSafeArea -screenshot -shotTimes`

---

## 6. 해결한 주요 문제

| 문제 | 원인 | 해결 |
|---|---|---|
| 물고기가 거꾸로 뒤집힘 | PCA 회전각 ±180° | 각도를 (-90°, 90°]로 접음 |
| 꼬리 없는 물고기가 많음 | 원본 사진에서 꼬리가 잘리거나 가려짐 | 가장자리 잘림 검사 + 꼬리 패턴 검사, 고등어 사진 교체 |
| 물고기가 한자리에 멈춤 | 목표점이 벽에 붙어 벽 회피와 상쇄 | 목표점 내부 제한 + 멈춤 감시(3초) |
| 광어가 얇은 선으로 변함 | 좌우 스케일이 0으로 감쇠 | 기준 스케일 유지 |
| PC에서 UI가 찌그러짐 | 데스크톱 safeArea 값 이상 | 데스크톱은 안전 영역 계산 생략 |
| 폰에서 카메라 버튼이 안 보임 | 첫 프레임 레이아웃 크기가 NaN → 여백 NaN | 패널 기준 높이(390)로 환산 |
| Android 시스템 바 노출 | 빌드 스크립트가 Android에도 창 모드 적용 | Android는 전체 화면 |

---

## 7. 다음 할 일

- [ ] 폰 실사용 테스트: 실제 카메라 촬영 품질, 미리보기 방향, 앨범 선택
- [ ] 감성돔 ↔ 농어 오분류 개선 (프롬프트 보강 또는 소량 파인튜닝 검토)
- [ ] 전체 큐레이션 실행 후 수조 기본 물고기에 농어·우럭 추가
- [ ] AR 길이 측정 (AR Foundation) 또는 기준 물체 방식
- [x] 고정 서버 주소 → Tailscale Funnel (보조 PC). GPU PC에도 적용할지 결정 필요
- [ ] 추론 서버 자동 시작 (재부팅 시 uvicorn 수동 실행 필요)
- [ ] 상업 가능 학습 데이터 확보 계획 (특히 우럭·광어)
- [ ] Go API · 작업 큐 (MVP 단계)

---

## 8. 변경 이력

| 날짜 | 커밋 | 내용 |
|---|---|---|
| 2026-11-12 | `bbc3b43` | 로컬 인프라와 모노레포 구조 |
| 2026-11-12 | `65eede2` | 세그멘테이션 프로토타입, 데이터셋 조사 |
| 2026-11-12 | `4c33faf` | iNaturalist 수집·선별, 수조 텍스처 정규화 |
| 2026-11-12 | `5ac449c` | 꼬리 온전성 검사, 머리 방향 자동 판별 |
| 2026-11-12 | `a682532` | Unity 2.5D 가상 수조 프로토타입 |
| 2026-11-12 | `d62b6ee` | 물고기 멈춤 수정, Android 빌드 설정 |
| 2026-11-13 | `381f590` | 추론 서버, SigLIP2 제로샷 분류 |
| 2026-11-13 | `e1da03f` | 시안 5종 앱 화면, 촬영→서버→수조 흐름 |
| 2026-11-13 | `733abda` | 데이터 수집 현황, 5종 분류 정확도 |
| 2026-11-13 | `b7193a9` | 폰 UI 찌그러짐 수정 (S25 Ultra 확인) |
| 2026-11-25 | `6905de5` | 새 서버 구축 가이드 (docs/SETUP.md) |
| 2026-11-25 | — | 보조 PC 구축(CPU), Unity CLI 설치법, Tailscale Funnel 고정 주소 |
