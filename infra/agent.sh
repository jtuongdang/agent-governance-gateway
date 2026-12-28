#!/bin/bash
set -eu
cd "$(dirname "$0")/.."
source infra/.env
export AGENT_KEY PYTHONPATH=agent-runtime/src
USER_JWT="$(python3 infra/issue.py Manager billing-agent)"
export USER_JWT
exec python3 -m agent_runtime.cli "$@"
