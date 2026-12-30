#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
umask 077
export WITNESS_DIR="$PWD/.local/https-witness"
# The gateway drops all capabilities, so it must own the 0600 key and the witness folder it mounts.
export GATEWAY_USER="${GATEWAY_USER:-$(id -u):$(id -g)}"
compose=(docker compose -p agg-https -f infra/compose.yaml -f infra/https.yaml --profile app)
if [[ "${1:-up}" != up ]]; then exec "${compose[@]}" "$@"; fi
bash infra/bootstrap.sh
mkdir -p .local/{tls,monitor} "$WITNESS_DIR"
if [[ "${HTTPS_BIND:-127.0.0.1}" != 127.0.0.1 && ( "${SSO_ONLY:-}" != yes || -z "${PUBLIC_ORIGIN:-}" ) ]]; then
  echo "Set PUBLIC_ORIGIN and SSO_ONLY=yes before binding a non-loopback interface" >&2
  exit 1
fi
if [[ -z "${TLS_DIR:-}" ]]; then
  if [[ "${HTTPS_BIND:-127.0.0.1}" != 127.0.0.1 ]]; then echo "Set TLS_DIR for a public listener" >&2; exit 1; fi
  if [[ ! -s .local/tls/fullchain.pem ]] || ! openssl x509 -checkend 3600 -noout -in .local/tls/fullchain.pem >/dev/null; then
    openssl req -x509 -newkey rsa:2048 -nodes -days 14 -subj "/CN=localhost" \
      -addext 'subjectAltName=DNS:localhost,IP:127.0.0.1' \
      -keyout .local/tls/privkey.pem -out .local/tls/fullchain.pem 2>.local/tls/generation.log
  fi
  ca=(--cacert .local/tls/fullchain.pem)
else
  ca=()
fi
source infra/.env
printf '%s' "$METRICS_KEY" > .local/monitor/token.tmp
chmod 444 .local/monitor/token.tmp
mv .local/monitor/token.tmp .local/monitor/token
"${compose[@]}" up -d --wait postgres redis
"${compose[@]}" exec -T postgres sh < infra/init.sh
"${compose[@]}" up -d --build
for i in {1..60}; do
  if curl -fsS "${ca[@]}" "${PUBLIC_ORIGIN:-https://localhost:8443}/health" 2>/dev/null | grep -q '"ok":true'; then
    echo "HTTPS ready at ${PUBLIC_ORIGIN:-https://localhost:8443}"
    exit 0
  fi
  sleep 1
done
"${compose[@]}" ps
exit 1
