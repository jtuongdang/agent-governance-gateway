#!/bin/bash
set -eu
cd "$(dirname "$0")/.."
if docker compose -f infra/compose.yaml --profile app ps --status running --services | grep -qx gateway-api; then
  echo 'The lab is in use. Run bash infra/down.sh before isolated tests.' >&2
  exit 1
fi
trap 'bash infra/down.sh' EXIT
bash infra/setup.sh
dotnet build Gateway.sln --disable-build-servers
dotnet test Gateway.sln --no-build --disable-build-servers
npm --prefix ops-console ci --no-fund
npm --prefix ops-console run build
python3 tests/check.py 5
