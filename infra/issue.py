"""Offline test issuer. Never ship the private key to a service."""

import base64
import json
import pathlib
import subprocess
import sys
import time
import uuid

root = pathlib.Path(__file__).resolve().parents[1]


def encode(obj):
    return base64.urlsafe_b64encode(
        obj if isinstance(obj, bytes) else json.dumps(obj).encode()
    ).rstrip(b"=")


def issue(role, agent="", **overrides):
    user = next(
        u
        for u in json.loads((root / "infra/users.json").read_text())
        if u["role"] == role
    )
    now = int(time.time())
    claims = dict(
        user,
        sub=user["user_id"],
        iss="agg-lab",
        aud="gateway-agent" if agent else "gateway-ops",
        agent_id=agent,
        authz_version=1,
        iat=now,
        nbf=now - 1,
        exp=now + 1800,
        jti=str(uuid.uuid4()),
        amr=["mfa"],
    )
    claims.update(overrides)
    msg = (
        encode({"kid": "lab", "typ": "at+jwt", "alg": "RS256"}) + b"." + encode(claims)
    )
    sig = subprocess.check_output(
        ["openssl", "dgst", "-sha256", "-sign", str(root / ".local/issuer.pem")],
        input=msg,
    )
    return (msg + b"." + encode(sig)).decode()


if __name__ == "__main__":
    print(issue(*sys.argv[1:]))
