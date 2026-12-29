"""Generate first-boot lab enrollment material. Never print secrets in setup logs."""

import base64
import json
import os
import secrets
from pathlib import Path

path = Path(os.getenv("ENROLL_FILE", ".local/enrollment.json"))
if not path.exists():
    path.parent.mkdir(parents=True, exist_ok=True)
    rows = [
        {
            "login": u["role"].lower(),
            "id": u["user_id"],
            "password": secrets.token_urlsafe(20),
            "seed": base64.b32encode(secrets.token_bytes(20)).decode(),
        }
        for u in json.loads(Path("infra/users.json").read_text())
    ]
    with os.fdopen(
        os.open(path, os.O_CREAT | os.O_EXCL | os.O_WRONLY, 0o600), "w"
    ) as f:
        json.dump(rows, f, indent=2)
