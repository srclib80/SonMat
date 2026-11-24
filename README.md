# 손맛 (SonMat)

> 실제로 잡은 물고기를 촬영하면, 가상 수조 안에서 실제와 비슷한 모습으로 살아 움직이게 만드는 낚시 앱

## 저장소 구조

```
SonMat/
├── client/    # Unity 앱 (iOS / Android)
├── backend/   # Go API 서버
├── ml/        # 학습 · 추론 워커 (Python)
└── infra/     # 인프라 (local: PoC용 Docker, 이후 AWS Terraform)
```

## PoC 로컬 환경

PoC는 AWS 대신 로컬 PC(WSL2 + Docker)에서 무료로 진행한다.

| 서비스 | AWS 대응 | 주소 |
|---|---|---|
| MariaDB 11.4 | RDS MariaDB | `127.0.0.1:3306` |
| Redis 7.4 | SQS | `127.0.0.1:6379` |
| SeaweedFS (S3 API) | S3 | `127.0.0.1:8333` (Filer UI `:8888`) |

```bash
./infra/local/setup.sh          # 최초 실행: .env 생성, 컨테이너 기동, 버킷 생성
docker compose -f infra/local/docker-compose.yml ps     # 상태 확인
docker compose -f infra/local/docker-compose.yml down   # 중지 (데이터 유지)
```

접속 정보는 `infra/local/.env` (커밋되지 않음).

## 개발 환경 요구사항

- Git LFS: 클론 후 `git lfs install` (3D 모델·텍스처·ONNX 모델은 LFS로 관리)
- Docker Engine + Compose
- 데이터셋·학습 체크포인트는 git에 올리지 않고 S3 버킷(`sonmat-dataset`)에 둔다

진행 기록: [docs/PROGRESS.md](docs/PROGRESS.md) · 새 서버 구축: [docs/SETUP.md](docs/SETUP.md)
