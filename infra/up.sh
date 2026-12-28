#!/bin/bash
set -eu
cd "$(dirname "$0")/.."
bash infra/setup.sh
docker compose -f infra/compose.yaml --profile app up -d --build
for i in {1..60}; do
  if curl -fsS http://127.0.0.1:57443/health 2>/dev/null | grep -q '"ok":true'; then
    echo "Sentinel · http://127.0.0.1:5178"
    exit 0
  fi
  sleep 1
done
echo 'Startup failed. Check docker compose -f infra/compose.yaml logs gateway-api' >&2
exit 1
