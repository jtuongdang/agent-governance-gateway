#!/bin/bash
set -eu
cd "$(dirname "$0")/.."
umask 077
mkdir -p .local/witness
if [ ! -s infra/.env ]; then
  for k in PG_SECRET APP_SECRET MOCK_SECRET REDIS_SECRET MAC_SECRET PEPPER AGENT_KEY READ_KEY; do
    echo "$k=$(openssl rand -hex 32)"
  done > infra/.env
fi
for k in issuer service; do
  if [ ! -s ".local/$k.pem" ]; then
    openssl genrsa -out ".local/$k.pem" 2048
  fi
  openssl rsa -in ".local/$k.pem" -pubout -out ".local/$k.pub"
done
chmod 644 .local/*.pub
docker compose -f infra/compose.yaml up -d --wait postgres redis
docker compose -f infra/compose.yaml exec -T postgres sh < infra/init.sh
