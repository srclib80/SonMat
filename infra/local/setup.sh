#!/usr/bin/env bash
# SonMat PoC 로컬 인프라 초기화 (여러 번 실행해도 안전)
#  1) .env 없으면 랜덤 비밀번호로 생성
#  2) .env 기준으로 SeaweedFS S3 인증 파일(s3.json) 생성
#  3) 컨테이너 기동 후 healthy 대기
#  4) S3 버킷 생성
set -euo pipefail
cd "$(dirname "$0")"

rand() { openssl rand -hex "${1:-16}"; }

if [[ ! -f .env ]]; then
  echo "[setup] .env 생성"
  sed \
    -e "s/^MARIADB_ROOT_PASSWORD=$/MARIADB_ROOT_PASSWORD=$(rand)/" \
    -e "s/^MARIADB_PASSWORD=$/MARIADB_PASSWORD=$(rand)/" \
    -e "s/^REDIS_PASSWORD=$/REDIS_PASSWORD=$(rand)/" \
    -e "s/^S3_ACCESS_KEY=$/S3_ACCESS_KEY=sonmat$(rand 6)/" \
    -e "s/^S3_SECRET_KEY=$/S3_SECRET_KEY=$(rand 20)/" \
    .env.example > .env
  chmod 600 .env
fi

set -a; source .env; set +a

echo "[setup] s3.json 생성"
umask 077
cat > s3.json <<EOF
{
  "identities": [
    {
      "name": "sonmat",
      "credentials": [{ "accessKey": "${S3_ACCESS_KEY}", "secretKey": "${S3_SECRET_KEY}" }],
      "actions": ["Admin", "Read", "Write", "List", "Tagging"]
    }
  ]
}
EOF
chmod 644 s3.json  # 컨테이너 내부 사용자가 읽을 수 있도록

echo "[setup] 컨테이너 기동"
docker compose up -d --wait

echo "[setup] 버킷 생성"
existing=$(echo "s3.bucket.list" | docker compose exec -T seaweedfs weed shell -master=localhost:9333 2>/dev/null || true)
for b in "$S3_BUCKET_RAW" "$S3_BUCKET_ASSETS" "$S3_BUCKET_DATASET"; do
  if grep -qw "$b" <<<"$existing"; then
    echo "  - $b (이미 있음)"
  else
    echo "s3.bucket.create -name $b" | docker compose exec -T seaweedfs weed shell -master=localhost:9333 >/dev/null
    echo "  - $b 생성"
  fi
done

docker compose ps
echo "[setup] 완료. 접속 정보는 infra/local/.env 참고"
