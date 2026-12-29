"""Local Compose smoke test. Trust only the per-installation loopback certificate."""

import base64
import hmac
import http.cookiejar
import json
import ssl
import struct
import time
import urllib.request
from pathlib import Path

cert = Path(".local/tls/fullchain.pem")
origin = "https://localhost:8443"
jar = http.cookiejar.CookieJar()
http = urllib.request.build_opener(
    urllib.request.ProxyHandler({}),
    urllib.request.HTTPSHandler(context=ssl.create_default_context(cafile=cert)),
    urllib.request.HTTPCookieProcessor(jar),
)


def call(path, body=None):
    req = urllib.request.Request(
        origin + path,
        None if body is None else json.dumps(body).encode(),
        {"X-Sentinel": "console", "Content-Type": "application/json"},
    )
    with http.open(req, timeout=10) as r:
        assert "nosniff" in r.headers.get("X-Content-Type-Options", "")
        return json.loads(r.read() or "{}")


assert call("/health")["ok"]
assert call("/v1/auth/session")["session"] is None
user = next(
    x
    for x in json.loads(Path(".local/enrollment.json").read_text())
    if x["login"] == "auditor"
)
mac = hmac.digest(
    base64.b32decode(user["seed"]), struct.pack(">Q", int(time.time() // 30)), "sha1"
)
i = mac[-1] & 15
otp = (int.from_bytes(mac[i : i + 4], "big") & 0x7FFFFFFF) % 1000000
call(
    "/v1/auth/login",
    {"login": user["login"], "password": user["password"], "otp": f"{otp:06}"},
)
assert any(c.secure and c.has_nonstandard_attr("httponly") for c in jar)
assert call("/v1/auth/session")["session"]["role"] == "Auditor"
assert call("/v1/overview")["days"] == 7
call("/v1/auth/logout", {})
assert call("/v1/auth/session")["session"] is None
for i in range(30):
    with urllib.request.urlopen(
        "http://127.0.0.1:59090/api/v1/query?query=up", timeout=4
    ) as r:
        metrics = json.load(r)["data"]["result"]
    if any(x["metric"]["job"] == "sentinel" and x["value"][1] == "1" for x in metrics):
        break
    time.sleep(1)
else:
    raise RuntimeError("scrape unavailable")
print(
    "PASS HTTPS, Secure and HttpOnly cookie, MFA, dashboard, logout, Prometheus scrape"
)
