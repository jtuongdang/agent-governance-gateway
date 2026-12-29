#!/bin/bash
set -eu
cd "$(dirname "$0")/.."
bash infra/bootstrap.sh
docker compose -f infra/compose.yaml up -d --wait postgres redis
docker compose -f infra/compose.yaml exec -T postgres sh < infra/init.sh
