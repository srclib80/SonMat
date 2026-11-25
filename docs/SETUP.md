# 손맛(SonMat) 새 서버 구축 가이드

> 마지막 갱신: 2026-11-25 (보조 PC 구축 반영) · 다른 PC/서버에 지금과 같은 PoC 개발 환경을 처음부터 만드는 순서.
> 진행 상황·결정 사항은 [PROGRESS.md](PROGRESS.md) 참고.

전체 구성은 세 부분이다. 필요한 것만 골라 구축해도 된다.

| 구성 | 위치 | 하는 일 |
|---|---|---|
| A. ML·추론 서버 | Linux(또는 WSL2) + NVIDIA GPU | 사진 → 어종 분류 + 세그멘테이션 → 컷아웃 PNG |
| B. 로컬 인프라 | 같은 Linux + Docker | MariaDB · Redis · SeaweedFS(S3) — AWS 대체 |
| C. Unity 클라이언트 | Windows | 수조 앱, Windows/Android 빌드 |

---

## 0. 기준 환경 (현재 동작 확인된 버전)

| 항목 | 버전 |
|---|---|
| OS | Rocky Linux 9.7 (WSL2) — 다른 Linux도 무방 |
| GPU | RTX 3080 Ti 12GB, NVIDIA 드라이버 617.42 (Windows 측) |
| Docker | 29.x + Compose 플러그인 |
| uv | 0.13.7 (Python 3.12 자동 설치) |
| PyTorch | 2.15 (CUDA, PyPI 기본 휠) · transformers 5.x |
| git-lfs | 3.7.x |
| cloudflared | 2026.10.x |
| Unity | 6.3 LTS **6000.3.28f1** (+ Android Build Support) |

**GPU 메모리:** 세 모델(SigLIP2 so400m, Grounding DINO base, SAM 2.1 large)을 fp16으로 동시에 올리므로 VRAM 8GB 이상 권장. GPU가 없으면 코드가 자동으로 CPU(fp32)로 돌고, RAM 약 7GB를 쓰며 사진 1장에 23~38초 걸린다(14코어 CPU 실측, Unity와 동시 실행 시 더 느림). 앱 요청 타임아웃(60초) 안에는 들어온다.

---

## 1. 공통: 기본 패키지와 저장소 받기

### 1-1. 패키지 (Rocky/RHEL 계열 예시)

```bash
sudo dnf install -y git git-lfs openssl curl wget
git lfs install
```

Ubuntu라면 `sudo apt install -y git git-lfs openssl curl wget`.

### 1-2. GitHub SSH 키 등록

저장소 `github.com/srclib80/SonMat`은 Private 이다.

```bash
ssh-keygen -t ed25519 -C "sonmat-<서버이름>"
cat ~/.ssh/id_ed25519.pub      # GitHub → Settings → SSH and GPG keys 에 등록
ssh -T git@github.com          # "Hi ...!" 나오면 성공
```

### 1-3. 클론

```bash
cd ~
git clone git@github.com:srclib80/SonMat.git
cd SonMat
git lfs pull                   # 물고기 텍스처·폰트 등 LFS 파일
```

> PNG/JPG/폰트/ONNX/PT 등은 Git LFS로 관리된다(`.gitattributes`). `git lfs install` 없이 클론하면 이미지가 포인터 텍스트 파일로 남는다.

---

## 2. A. ML·추론 서버

### 2-1. NVIDIA 드라이버 확인

- **WSL2:** Windows에 최신 NVIDIA 드라이버만 설치하면 된다. WSL 안에 드라이버를 따로 깔지 않는다.
- **일반 Linux:** 배포판용 NVIDIA 드라이버 설치. CUDA Toolkit은 필요 없다(PyTorch 휠에 CUDA 런타임 포함).

```bash
nvidia-smi                     # GPU 이름과 드라이버 버전이 보이면 OK
```

### 2-2. uv 설치와 의존성

```bash
curl -LsSf https://astral.sh/uv/install.sh | sh
source ~/.bashrc               # 또는 새 셸 (uv 가 ~/.local/bin 에 설치됨)

cd ~/SonMat/ml
uv sync                        # .python-version(3.12) 받고 uv.lock 그대로 설치
uv run python -c "import torch; print(torch.__version__, torch.cuda.is_available())"
# → 2.15.x True
```

### 2-3. 모델 가중치

처음 실행할 때 Hugging Face에서 자동으로 받는다(합계 약 3GB, `~/.cache/huggingface/`).

| 용도 | 모델 ID | 라이선스 |
|---|---|---|
| 어종 분류 (제로샷) | `google/siglip2-so400m-patch14-384` | Apache-2.0 |
| 물고기 검출 | `IDEA-Research/grounding-dino-base` | Apache-2.0 |
| 영역 분리 | `facebook/sam2.1-hiera-large` | Apache-2.0 |

미리 받아두려면:

```bash
uv run python -c "
from transformers import AutoModel, AutoProcessor, AutoModelForZeroShotObjectDetection, Sam2Model, Sam2Processor
for m in ['google/siglip2-so400m-patch14-384']: AutoProcessor.from_pretrained(m); AutoModel.from_pretrained(m)
AutoProcessor.from_pretrained('IDEA-Research/grounding-dino-base'); AutoModelForZeroShotObjectDetection.from_pretrained('IDEA-Research/grounding-dino-base')
Sam2Processor.from_pretrained('facebook/sam2.1-hiera-large'); Sam2Model.from_pretrained('facebook/sam2.1-hiera-large')
"
```

### 2-4. 비밀값 `ml/.env` (git 제외)

```bash
cd ~/SonMat/ml
echo "SONMAT_TOKEN=$(openssl rand -hex 24)" > .env
chmod 600 .env
```

앱이 모든 요청에 이 토큰을 `X-SonMat-Token` 헤더로 보낸다. 서버를 새로 만들면 토큰도 새로 생기므로 앱 설정도 바꿔야 한다(4-4 참고).

선택 환경변수: `SONMAT_DATA` — 업로드 사진·컷아웃 저장 위치 (기본 `ml/data/catches`).

### 2-5. 추론 서버 실행

```bash
cd ~/SonMat/ml
set -a && . ./.env && set +a
uv run uvicorn sonmat_ml.server:app --host 127.0.0.1 --port 8700
```

동작 확인 (다른 터미널):

```bash
curl -s http://127.0.0.1:8700/health
curl -s -H "X-SonMat-Token: $(grep SONMAT_TOKEN ml/.env | cut -d= -f2)" \
     -F image=@/path/to/fish.jpg http://127.0.0.1:8700/v1/catches | python3 -m json.tool
```

- `POST /v1/catches` → `status: ok`(어종·확신도·컷아웃 URL) 또는 `retake`(사유 코드 `not_found / low_quality / edge_cut / too_small / tail_missing`)
- `GET /v1/catches/{id}/cutout.png` → 수조용 투명 PNG
- 첫 요청은 모델 로딩으로 느리고, 이후 사진 1장 약 0.7초 (RTX 3080 Ti 기준)

### 2-6. 폰에서 접속: Tailscale Funnel (고정 주소, 권장)

무료 Personal 플랜(비상업 용도)으로 `https://<PC이름>.<tailnet>.ts.net` 고정 HTTPS 주소를 얻는다. 재시작해도 주소가 바뀌지 않는다.

```bash
# 설치 (Rocky/RHEL 9). WSL2는 systemd 가 켜져 있어야 한다(3-1 참고).
sudo dnf config-manager --add-repo https://pkgs.tailscale.com/stable/rhel/9/tailscale.repo
sudo dnf install -y tailscale
sudo systemctl enable --now tailscaled

sudo tailscale up --hostname=sonmat         # 출력된 login.tailscale.com 주소를 브라우저에서 열어 로그인
sudo tailscale funnel --bg 8700             # 처음엔 Funnel 활성화 주소가 나온다 → 브라우저에서 Enable
sudo tailscale funnel status                # https://sonmat.<tailnet>.ts.net → http://127.0.0.1:8700
```

- Funnel 설정은 tailscaled 에 저장되어 재부팅 후에도 유지된다. 추론 서버(uvicorn)는 따로 다시 띄워야 한다.
- 끄기: `sudo tailscale funnel --https=443 off`
- `tailscale up` 후 "System DNS config not ideal" 경고가 나와도 인터넷은 정상 동작했다(WSL2).

### 2-6b. (대안) Cloudflare 임시 터널

```bash
# cloudflared 설치 (단일 바이너리)
mkdir -p ~/.local/bin
curl -L -o ~/.local/bin/cloudflared \
  https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-linux-amd64
chmod +x ~/.local/bin/cloudflared

cloudflared tunnel --no-autoupdate --url http://127.0.0.1:8700
# 출력의 https://xxxx.trycloudflare.com 이 폰에서 쓸 주소
```

> **주의:** quick tunnel 주소는 실행할 때마다 바뀐다. 고정 주소는 2-6의 Tailscale Funnel을 쓴다.
> 같은 Wi-Fi 안에서만 쓸 거면 터널 대신 `--host 0.0.0.0` 으로 띄우고 `http://<서버IP>:8700` 을 써도 된다(이때도 토큰 필수).

### 2-7. (선택) 학습·평가용 데이터 다시 만들기

데이터·산출물(`ml/data/`, `ml/outputs/`)은 git에 없다. 새 서버에서 다시 받거나, 기존 서버의 S3 버킷 `sonmat-dataset`에서 복사한다.

```bash
cd ~/SonMat/ml
uv run python scripts/fetch_samples.py                  # Wikimedia 테스트 샘플 → data/samples/
uv run python -m sonmat_ml.segment data/samples/*.jpg -o outputs/seg
uv run python scripts/fetch_inat.py                     # iNaturalist 5종 약 2,500장 → data/inat/
uv run python scripts/curate_inat.py                    # 세그멘테이션 자동 선별 → data/inat/cutouts/, curation.jsonl
uv run python scripts/eval_classify.py --per-species 100   # 분류 정확도 (기준: 전체 top-1 86.3%)
```

> **라이선스:** `data/inat/noncommercial/`(CC BY-NC) 사진은 PoC 검증용으로만 쓴다. 출시 모델 학습·출시 빌드 텍스처에는 넣지 않는다(`prepare_tank_assets.py --no-noncommercial`).

---

## 3. B. 로컬 인프라 (Docker)

AWS 대체용. 현재 추론 서버는 이 인프라 없이도 동작하지만, 이후 Go API·큐 단계에서 사용한다.

| 서비스 | AWS 대응 | 주소 (127.0.0.1에만 바인딩) |
|---|---|---|
| MariaDB 11.4 | RDS | `:3306` |
| Redis 7.4 | SQS | `:6379` |
| SeaweedFS 4.53 (S3 API) | S3 | `:8333`, Filer UI `:8888` |

### 3-1. Docker 설치 (Rocky/RHEL 계열)

```bash
sudo dnf config-manager --add-repo https://download.docker.com/linux/rhel/docker-ce.repo
sudo dnf install -y docker-ce docker-ce-cli containerd.io docker-compose-plugin
sudo systemctl enable --now docker
sudo usermod -aG docker $USER      # 재로그인 후 sudo 없이 docker 사용
docker compose version
```

WSL2에서 systemd가 꺼져 있으면 `/etc/wsl.conf` 에 `[boot]\nsystemd=true` 를 넣고 `wsl --shutdown` 후 다시 연다.

### 3-2. 기동

```bash
cd ~/SonMat
./infra/local/setup.sh
```

> **포트가 이미 쓰이고 있으면** (예: 다른 MySQL이 3306 사용) `setup.sh` 가 컨테이너 기동에서 실패한다. 이미 만들어진 `infra/local/.env` 의 `MARIADB_PORT`(또는 `REDIS_PORT`, `S3_PORT`, `FILER_PORT`)를 빈 포트로 바꾸고 `setup.sh` 를 다시 실행한다. 확인: `ss -ltn | grep -E ':(3306|6379|8333|8888)\b'`

`setup.sh` 가 하는 일 (여러 번 실행해도 안전):
1. `infra/local/.env` 가 없으면 `.env.example` 로 만들고 비밀번호·S3 키를 랜덤 생성
2. `.env` 기준으로 SeaweedFS 인증 파일 `s3.json` 생성
3. 컨테이너 기동 후 healthy 대기
4. 버킷 `sonmat-raw`, `sonmat-assets`, `sonmat-dataset` 생성

```bash
docker compose -f infra/local/docker-compose.yml ps      # 상태
docker compose -f infra/local/docker-compose.yml down    # 중지 (데이터는 볼륨에 유지)
```

> 기존 서버의 데이터를 옮기려면 `.env` 를 그대로 복사한 뒤 `setup.sh` 를 실행하고, DB는 `mariadb-dump`, S3는 `aws s3 sync --endpoint-url http://127.0.0.1:8333` 으로 옮긴다.

---

## 4. C. Unity 클라이언트 (Windows)

### 4-1. 설치

1. **Unity Hub** 설치 → Installs → **6000.3.28f1** 설치, 모듈에서 **Android Build Support**(OpenJDK, Android SDK & NDK 포함) 체크. iOS는 macOS에서만.
   - Hub의 기본 목록에는 최신 버전만 보이므로 **다른 버전(예: 6000.6.x)을 깔지 않도록 주의**한다. 다른 버전으로 프로젝트를 열면 업그레이드되어 다른 PC 클론과 어긋난다.
2. Unity 계정으로 Personal 라이선스 활성화 (명령줄 빌드도 이 라이선스를 쓴다).
3. Git for Windows + Git LFS (또는 WSL의 git 사용).

**명령줄로 설치하기 (Unity CLI):** Hub 4.x는 `-- --headless` 설치 명령이 없어졌고 별도 Unity CLI로 바뀌었다. WSL에서 그대로 실행할 수 있다.

```bash
# Unity CLI 설치 (%LOCALAPPDATA%\Unity\bin\unity.exe). UNITY_CLI_SKIP_SETUP=1 은
# 설치 끝에 AI 에이전트 클라이언트에 Unity 스킬을 자동 설치하는 단계를 건너뛴다.
curl -fsSL -o /mnt/c/Users/$WINUSER/AppData/Local/Temp/unity-cli-install.ps1 https://unity.com/install.ps1
cd /mnt/c && powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \
  '$env:UNITY_CLI_SKIP_SETUP="1"; & "$env:LOCALAPPDATA\Temp\unity-cli-install.ps1"'

UCLI=/mnt/c/Users/$WINUSER/AppData/Local/Unity/bin/unity.exe
"$UCLI" license                       # Unity Personal 이 보이면 라이선스 OK
"$UCLI" install 6000.3.28f1 -c 8f082d2fe476 -m android --cm --accept-eula -y   # 약 7GB, UAC 확인 창이 뜰 수 있음
"$UCLI" editors                       # 설치된 에디터 목록
```

`$WINUSER` 는 Windows 사용자 이름. 6000.3.28f1은 아카이브 버전이라 changeset(`8f082d2fe476`, `ProjectVersion.txt` 참고)을 함께 줘야 한다.

### 4-2. Windows 드라이브에 별도 클론

Unity는 WSL 경로(`\\wsl.localhost\...`)에서 열면 느리고 불안정하므로 **Windows 드라이브에 따로 클론**한다.

```bash
# WSL에서
mkdir -p /mnt/c/dev && cd /mnt/c/dev
git clone git@github.com:srclib80/SonMat.git && cd SonMat && git lfs pull
```

- ML/인프라 작업: `~/SonMat` · Unity 작업: `C:\dev\SonMat` (= `/mnt/c/dev/SonMat`)
- 같은 저장소의 두 클론이므로 커밋 전에 `git pull --rebase` 로 서로의 변경을 맞춘다.

### 4-3. 프로젝트 열기

Unity Hub → Add → `C:\dev\SonMat\client` → 열기.
첫 실행 시 `Library/` 를 새로 만들므로 몇 분 걸린다. 외부 패키지 NativeGallery(`Packages/manifest.json` 의 git URL)는 자동으로 받는다 — Windows에 git이 PATH에 있어야 한다.

씬이 없으면 메뉴 **SonMat > Create Tank Scene** → Play.

### 4-4. 서버 주소·토큰 설정

빌드 기본값 파일 `client/Assets/SonMat/Resources/server_config.json` (git 제외) 을 만든다.

```json
{"serverUrl": "https://xxxx.trycloudflare.com", "token": "<ml/.env 의 SONMAT_TOKEN>"}
```

이미 설치된 앱은 재빌드 없이 **목록 → 서버 설정**에서 주소·토큰을 바꾸고 "연결 확인"을 누르면 된다.

### 4-5. 빌드 (에디터 메뉴 또는 명령줄)

에디터: **SonMat > Build > Windows / Android APK**

WSL 명령줄:

```bash
UNITY="/mnt/c/Program Files/Unity/Hub/Editor/6000.3.28f1/Editor/Unity.exe"
cd /mnt/c/dev/SonMat/client
"$UNITY" -batchmode -quit -projectPath 'C:\dev\SonMat\client' -buildTarget Android \
  -executeMethod SonMat.Tank.EditorTools.BuildTools.BuildAndroid      # → Builds/Android/SonMat.apk
"$UNITY" -batchmode -quit -projectPath 'C:\dev\SonMat\client' \
  -executeMethod SonMat.Tank.EditorTools.BuildTools.BuildWindows      # → Builds/Windows/SonMat.exe
```

Android 빌드 설정(스크립트가 자동 적용): 패키지 `com.sonmat.poc`, IL2CPP, ARM64, 인터넷 권한, 전체 화면, 앱 이름 "손맛".

APK 설치: USB 디버깅을 켜고 `adb install -r Builds/Android/SonMat.apk` (또는 파일을 폰에 복사해 설치).

### 4-6. 자동 확인 (Windows 빌드)

```
SonMat.exe -serverUrl http://127.0.0.1:8700 -serverToken <토큰> -testImage C:\path\fish.jpg -testFlow -testAutoAdd ^
           -screenshot C:\dev\shots\flow -shotTimes 2.5,4.4,5.4,8.5
SonMat.exe -testScreen camera|list|settings|info     # 개별 화면 확인
-testReset (저장된 물고기 삭제) · -testDump (UI 레이아웃 로그) · -forceSafeArea
```

> WSL에서 띄운 uvicorn(127.0.0.1:8700)은 Windows의 `127.0.0.1:8700` 으로 접근된다(WSL2 localhost 포워딩).

**WSL에서 실행할 때 주의:**
- `SonMat.exe` 를 WSL에서 바로 실행하면 첫 스크린샷 전에 종료될 수 있다. PowerShell `Start-Process` 로 띄운다.
- 프로젝트 설정이 `runInBackground: 0` 이라 **창이 포커스를 잃으면 앱이 멈춘다**. 실행 중에는 다른 창을 클릭하지 않는다.
- GPU 없는 PC(CPU 추론 23~38초)에서는 `-shotTimes 2.5,4.6,48,56` 처럼 시점을 늘린다.

```bash
cd /mnt/c && powershell.exe -NoProfile -Command "\$p = Start-Process -FilePath 'C:\dev\SonMat\client\Builds\Windows\SonMat.exe' \
  -ArgumentList '-serverUrl','http://127.0.0.1:8700','-serverToken','<토큰>','-testImage','C:\dev\shots\fish.jpg', \
  '-testReset','-testFlow','-testAutoAdd','-screenshot','C:\dev\shots\flow','-shotTimes','2.5,4.6,48,56' -PassThru; \
  \$p.WaitForExit(180000) | Out-Null"
```

### 4-7. 수조 기본 물고기 텍스처 갱신 (선택)

```bash
cd ~/SonMat/ml
uv run python scripts/prepare_tank_assets.py --dst /mnt/c/dev/SonMat/client/Assets/SonMat/Resources/Fish
```

---

## 5. git에 없는 것 (새 서버에서 따로 준비)

| 항목 | 위치 | 준비 방법 |
|---|---|---|
| 추론 서버 토큰 | `ml/.env` | 2-4에서 새로 생성 |
| 인프라 비밀번호 | `infra/local/.env`, `s3.json` | `setup.sh` 가 생성 (데이터 이전 시 기존 파일 복사) |
| 앱 서버 설정 | `client/Assets/SonMat/Resources/server_config.json` | 4-4에서 작성 |
| 모델 가중치 | `~/.cache/huggingface/` | 첫 실행 때 자동 다운로드 |
| 데이터셋·산출물 | `ml/data/`, `ml/outputs/` | 2-7 스크립트로 재수집 또는 S3 `sonmat-dataset` 복사 |
| Unity 캐시·빌드 | `client/Library/`, `client/Builds/` | 프로젝트 열기·빌드 시 자동 생성 |

---

## 6. 구축 후 점검 체크리스트

- [ ] `nvidia-smi` 에 GPU가 보이고 `torch.cuda.is_available()` 이 `True`
- [ ] `curl http://127.0.0.1:8700/health` 응답
- [ ] 물고기 사진으로 `POST /v1/catches` → `status: ok`, 컷아웃 PNG 다운로드 가능
- [ ] Funnel(또는 `cloudflared`) 주소로 폰 브라우저에서 `/health` 접속
- [ ] (인프라) `docker compose ps` 세 컨테이너 모두 `healthy`
- [ ] (Unity) Windows 빌드로 `-testFlow` 실행 → 결과 화면·수조 추가 스크린샷 확인
- [ ] (Android) APK 설치 → 서버 설정 "연결 확인" 성공 → 촬영 → 수조에 물고기 추가

## 7. 자주 막히는 곳

| 증상 | 원인 / 해결 |
|---|---|
| 이미지가 깨지거나 텍스트 파일로 보임 | Git LFS 미설치 → `git lfs install && git lfs pull` |
| `torch.cuda.is_available()` False | 드라이버 미설치, 또는 WSL에서 Windows 드라이버가 오래됨 |
| 첫 요청이 매우 느림 / 타임아웃 | 모델 다운로드·로딩 중. 2-3처럼 미리 받아두기 |
| CUDA out of memory | VRAM 부족. 다른 GPU 프로세스 종료, 또는 8GB 이상 GPU 사용 |
| 앱에서 401 | 앱 토큰 ≠ `ml/.env` 토큰 |
| 앱이 어느 날 서버에 연결 안 됨 | quick tunnel 주소가 바뀜 → 서버 설정에 새 주소 입력 |
| `setup.sh` 컨테이너 기동 실패 (port is already allocated) | 다른 프로그램이 포트 사용 중 → `infra/local/.env` 의 포트 변경 후 재실행 (3-2) |
| Hub에 6000.3.28f1이 안 보임 / 다른 버전이 깔림 | 아카이브 버전. Unity CLI로 changeset 지정 설치 (4-1) |
| `Unity Hub.exe -- --headless` 가 "no longer runs" | Hub 4.x에서 제거됨 → Unity CLI(`unity install`) 사용 |
| Windows 빌드 `-testFlow` 가 중간에 멈춤 | 창 포커스를 잃어 일시정지 (`runInBackground: 0`) → 실행 중 다른 창 클릭 금지 |
| SeaweedFS 대신 MinIO를 쓰려 함 | MinIO 공식 이미지 배포 중단으로 SeaweedFS로 교체함. 그대로 SeaweedFS 사용 |
| Unity가 WSL 경로에서 임포트 반복 | Windows 드라이브(`C:\dev\SonMat`) 클론 사용 |
| NativeGallery 패키지 해석 실패 | Windows에 git 미설치 / PATH 누락 |
