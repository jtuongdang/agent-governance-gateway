import json
import urllib.parse
import urllib.request
import uuid


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


class Gateway:
    def __init__(self, url, agent, secret, token):
        dest = urllib.parse.urlparse(url)
        if dest.scheme != "https" and url not in (
            "http://127.0.0.1:57443",
            "http://gateway-api:8080",
        ):
            raise ValueError("HTTPS required")
        self.url = url.rstrip("/")
        self.headers = {
            "X-Agent-Id": agent,
            "X-Agent-Key": secret,
            "Authorization": "Bearer " + token,
            "Content-Type": "application/json",
        }
        self.http = urllib.request.build_opener(
            urllib.request.ProxyHandler({}), NoRedirect()
        )

    def request(self, path, body=None, key=None):
        if not path.startswith("/v1/"):
            raise ValueError("invalid polling path")
        headers = self.headers.copy()
        if body is not None:
            headers["Idempotency-Key"] = key or str(uuid.uuid4())
        request = urllib.request.Request(
            self.url + path,
            None if body is None else json.dumps(body).encode(),
            headers,
        )
        with self.http.open(request, timeout=20) as response:
            return json.load(response)

    def start(self):
        trace = self.request("/v1/traces", {})["trace_id"]
        self.headers["X-Trace-Id"] = trace
        return trace
