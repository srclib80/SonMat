# client

Unity 앱 (iOS / Android). **Unity 6.3 LTS (6000.3.28f1)**

## 작업 위치

Unity는 Windows에서 실행되므로 이 저장소를 Windows 드라이브(`C:\dev\SonMat`)에 따로 받아 그곳의 `client/`를 연다.
WSL 경로(`\\wsl.localhost\...`)에서 열면 파일 감시·임포트가 느리고 불안정하다.

## 2.5D 수조 프로토타입

- 열기: Unity Hub → Add → `C:\dev\SonMat\client`
- 메뉴 **SonMat > Create Tank Scene** → Play
- 빌드: **SonMat > Build > Windows / Android APK**

| 파일 | 역할 |
|---|---|
| `Scripts/FishBody.cs` | 컷아웃을 격자 메시에 입히고 척추 사인파로 굽힘 (양면 렌더링 = 반대면 미러링) |
| `Scripts/FishBrain.cs` | 아키타입별 행동: 순항, 볼락형 정지 유영, 넙치형 바닥 휴식, 고등어 Boids 군영 |
| `Scripts/FishTank.cs` | 수조 환경(빛줄기·커스틱·바위·기포), 카메라, 물고기 생성 |
| `Resources/Fish/` | 물고기 텍스처 + `fish_catalog.json` (ML에서 생성) |
| `Resources/Shaders/` | 물고기·배경·바닥·기포 셰이더 (Built-in / URP 공용 unlit) |

### 물고기 텍스처 갱신 (WSL)

```bash
cd ~/SonMat/ml
uv run python scripts/prepare_tank_assets.py --dst /mnt/c/dev/SonMat/client/Assets/SonMat/Resources/Fish
```

꼬리가 온전하고 머리 방향이 자동 판별된 컷아웃만 고르며, 머리가 +x(오른쪽)를 향하도록 정규화한다.
비상업(CC BY-NC) 사진은 PoC 확인용이며 출시 빌드에 넣지 않는다.

### 명령줄 빌드·자동 캡처

```bash
"/mnt/c/Program Files/Unity/Hub/Editor/6000.3.28f1/Editor/Unity.exe" -batchmode -quit \
  -projectPath 'C:\dev\SonMat\client' -executeMethod SonMat.Tank.EditorTools.BuildTools.BuildWindows
./Builds/Windows/SonMat.exe -screen-fullscreen 0 -screenshot 'C:\dev\shots\tank' -shotTimes 3,6,9
```
