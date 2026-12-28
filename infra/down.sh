#!/bin/bash
set -eu
cd "$(dirname "$0")/.."
docker compose -f infra/compose.yaml --profile app --profile client down
