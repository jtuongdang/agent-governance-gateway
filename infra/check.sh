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
npm --prefix ops-console audit --audit-level=high
python3 -m venv .local/mcp
.local/mcp/bin/python -m pip install "mcp>=1.12,<2" "PyJWT[crypto]>=2.10,<3" httpx
python3 tests/check.py 10
