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
if ! grep -q '^AUTH_SECRET=' infra/.env; then
  echo "AUTH_SECRET=$(openssl rand -hex 32)" >> infra/.env
fi
if ! grep -q '^METRICS_KEY=' infra/.env; then
  echo "METRICS_KEY=$(openssl rand -hex 32)" >> infra/.env
fi
python3 infra/enroll.py
for k in issuer service; do
  if [ ! -s ".local/$k.pem" ]; then
    openssl genrsa -out ".local/$k.pem" 2048
  fi
  openssl rsa -in ".local/$k.pem" -pubout -out ".local/$k.pub"
done
chmod 644 .local/*.pub
