"""Disposable TLS identity provider fixture for the Gateway's OIDC client."""

import base64
import hashlib
import json
import os
import ssl
import subprocess
import tempfile
import threading
import time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

import check
import httpx
import jwt
from cryptography.hazmat.primitives.asymmetric import rsa

issuer = "https://127.0.0.1:58443"
origin = "https://127.0.0.1:58444"
signer = rsa.generate_private_key(public_exponent=65537, key_size=2048)
key = jwt.algorithms.RSAAlgorithm.to_jwk(signer.public_key(), as_dict=True)
key.update(kid="test", use="sig", alg="RS256")


class MockIdp(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def send(self, v):
        data = json.dumps(v).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        if self.path == "/.well-known/openid-configuration":
            return self.send(
                {
                    "issuer": issuer,
                    "authorization_endpoint": issuer + "/authorize",
                    "token_endpoint": issuer + "/token",
                    "jwks_uri": issuer + "/keys",
                    "id_token_signing_alg_values_supported": ["RS256"],
                    "response_types_supported": ["code"],
                    "subject_types_supported": ["public"],
                }
            )
        if self.path == "/keys":
            return self.send({"keys": [key]})
        self.send_error(404)

    def do_POST(self):
        if self.path == "/chat":
            assert self.headers[
                "Authorization"
            ] == "Bearer test-model" and self.headers.get("Idempotency-Key")
            payload = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
            assert payload["model"] == "fixture"
            assert "user@example.com" not in str(payload)
            proposal = {"action": "read", "order_id": "ORD-1001"}
            reply = {"message": {"content": json.dumps(proposal)}}
            return self.send(
                {
                    "id": "req-" + self.headers["Idempotency-Key"],
                    "usage": {"prompt_tokens": 100, "completion_tokens": 20},
                    "choices": [reply],
                }
            )
        assert self.path == "/token"
        form = parse_qs(self.rfile.read(int(self.headers["Content-Length"])).decode())
        assert form["redirect_uri"] == [origin + "/v1/auth/callback"]
        digest = hashlib.sha256(form["code_verifier"][0].encode()).digest()
        assert (
            base64.urlsafe_b64encode(digest).decode().rstrip("=")
            == self.server.challenge
        )
        now = int(time.time())
        claims = {
            "iss": issuer,
            "sub": "local-operator",
            "aud": "console",
            "iat": now,
            "exp": now + 180,
            "auth_time": now,
            "nonce": self.server.nonce,
            "amr": self.server.methods,
        }
        return self.send(
            {
                "token_type": "Bearer",
                "access_token": "fixture",
                "expires_in": 180,
                "id_token": jwt.encode(
                    claims, signer, algorithm="RS256", headers={"kid": "test"}
                ),
            }
        )


def main():
    with tempfile.TemporaryDirectory() as td:
        cert, keypath = Path(td) / "cert.pem", Path(td) / "key.pem"
        subprocess.run(
            [
                "openssl",
                "req",
                "-x509",
                "-newkey",
                "rsa:2048",
                "-nodes",
                "-days",
                "1",
                "-subj",
                "/CN=localhost",
                "-addext",
                "subjectAltName=IP:127.0.0.1",
                "-keyout",
                keypath,
                "-out",
                cert,
            ],
            check=True,
            stderr=subprocess.DEVNULL,
        )
        tls = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
        tls.load_cert_chain(cert, keypath)
        os.environ.update(
            OIDC_AUTHORITY=issuer,
            OIDC_CLIENT_ID="console",
            OIDC_CLIENT_SECRET="fixture-only",
            PUBLIC_ORIGIN=origin,
            FAST_BACKEND="compatible",
            FAST_MODEL="fixture",
            FAST_INPUT_RATE="100",
            FAST_OUTPUT_RATE="400",
            CHAT_URL=issuer + "/chat",
            CHAT_SECRET="test-model",
            CHAT_CA_FILE=str(cert),
            OIDC_CA_FILE=str(cert),
            Kestrel__Endpoints__Http__Url="http://127.0.0.1:57443",
            Kestrel__Endpoints__Https__Url=origin,
            Kestrel__Endpoints__Https__Certificate__Path=str(cert),
            Kestrel__Endpoints__Https__Certificate__KeyPath=str(keypath),
        )
        with ThreadingHTTPServer(("127.0.0.1", 58443), MockIdp) as server:
            server.socket = tls.wrap_socket(server.socket, server_side=True)
            threading.Thread(target=server.serve_forever, daemon=True).start()
            with check.serve("api"):
                mgr = check.headers("Manager", "")
                for order in ("ORD-1001", "ORD-1002"):
                    result = check.req(
                        "/v1/play/chat",
                        mgr,
                        {
                            "content": "Read " + order + " user@example.com",
                            "tier": "cheap_fast",
                        },
                    )
                    assert result["usage"]["cost_micros"] == 18
                    assert bool(result["message"]["tool_calls"]) == (
                        order == "ORD-1001"
                    )
                print(
                    "PASS compatible provider over TLS: metering, PII filtering, reject mismatched order"
                )
                check.req(
                    "/v1/directory/users",
                    check.headers("SecurityAdmin", ""),
                    {
                        "id": "federated",
                        "role": "Auditor",
                        "branch": "HCM",
                        "active": True,
                        "subject": "local-operator",
                    },
                    201,
                )
            os.environ["SSO_ONLY"] = "yes"
            with check.serve("api"):
                check.req("/v1/directory", check.headers("SecurityAdmin", ""), want=401)
                for allow in (False, True):
                    with httpx.Client(
                        verify=ssl.create_default_context(cafile=str(cert)),
                        trust_env=False,
                        timeout=15,
                    ) as client:
                        r = client.get(origin + "/v1/auth/sso")
                        params = parse_qs(urlsplit(r.headers["location"]).query)
                        assert params["redirect_uri"] == [origin + "/v1/auth/callback"]
                        server.challenge = params["code_challenge"][0]
                        server.nonce = params["nonce"][0]
                        server.methods = ["mfa"] if allow else ["pwd"]
                        callback = client.post(
                            params["redirect_uri"][0],
                            data={"code": "signed-test", "state": params["state"][0]},
                        )
                        session = client.get(
                            origin + "/v1/auth/session",
                            headers={"X-Sentinel": "console"},
                        ).json()["session"]
                        assert (
                            (session and session["role"] == "Auditor")
                            if allow
                            else session is None
                        ), (callback.status_code, callback.headers.get("location"))
            server.shutdown()
    print(
        "PASS 10: TLS OIDC discovery, PKCE, verified session, MFA requirement and lab bearer isolation"
    )


if __name__ == "__main__":
    main()
