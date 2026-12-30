#!/bin/bash
set -eu
cd "$(dirname "$0")/.."
source infra/.env
export METRICS_KEY AUTH_SECRET ENROLL_FILE="${ENROLL_FILE:-$PWD/.local/enrollment.json}"
export USERS_FILE="$PWD/infra/users.json" ISSUER_PUBLIC="$PWD/.local/issuer.pub"
export Logging__LogLevel__Default=Warning
export ASPNETCORE_ENVIRONMENT=Development
if [[ "$1" = mock ]]; then
  export SERVICE_PUBLIC="$PWD/.local/service.pub" DB="Host=127.0.0.1;Port=55432;Database=business${DB_SUFFIX:-};Username=orders;Password=$MOCK_SECRET"
  exec dotnet mock-downstream-api/bin/Debug/net10.0/MockOrders.dll --urls http://127.0.0.1:57444
fi
REDIS_DB=0
if [[ "${AGG_TEST:-}" = 1 ]]; then REDIS_DB=13; fi
export REDIS="127.0.0.1:56379,password=$REDIS_SECRET,defaultDatabase=$REDIS_DB" MAC_SECRET PEPPER
export SERVICE_PRIVATE="${SERVICE_PRIVATE:-$PWD/.local/service.pem}" ORDERS_URL=http://127.0.0.1:57444
export LAB_DIR="${LAB_DIR:-$PWD/.local/witness}"
export DB="Host=127.0.0.1;Port=55432;Database=governance${DB_SUFFIX:-};Username=gateway;Password=$APP_SECRET"
if [[ "$1" = init ]]; then
  export DB="Host=127.0.0.1;Port=55432;Database=governance${DB_SUFFIX:-};Username=postgres;Password=$PG_SECRET" AGENT_KEY READ_KEY INIT_DB=yes
fi
exec dotnet gateway-api/src/Gateway.Api/bin/Debug/net10.0/Gateway.Api.dll --urls http://127.0.0.1:57443
