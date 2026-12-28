import argparse
import json
import os
import sys
import time
import urllib.error

from .gateway import Gateway
from .guardrails import screen, validate


def run(gateway, prompt, tier="cheap_fast", wait=0):
    clean = screen(prompt)
    trace = gateway.start()
    chat = gateway.request(
        "/v1/gateway/llm/chat",
        {
            "task_tier": tier,
            "messages": [{"role": "user", "content": clean}],
            "max_output_tokens": 512,
        },
    )
    if chat["status"] != "SETTLED":
        return chat
    calls = chat["message"].get("tool_calls", [])
    if not calls:
        return chat
    if len(calls) != 1:
        raise ValueError("one business operation per run")
    call = calls[0]
    validate(call)
    result = gateway.request(
        "/v1/gateway/tools/execute",
        dict(
            **call,
            ai_rationale="Đề nghị từ người dùng cho đơn " + call["args"]["order_id"],
        ),
    )
    if result["trace_id"] != trace:
        raise ValueError("trace mismatch")
    end = time.monotonic() + wait
    delay = 2
    while (
        result["status"] in ("PENDING_APPROVAL", "APPROVED", "EXECUTING")
        and time.monotonic() + delay <= end
    ):
        print(json.dumps(result, ensure_ascii=False), file=sys.stderr, flush=True)
        time.sleep(delay)
        result = gateway.request(result["poll_url"])
        delay = min(15, delay * 2)
    return result


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("prompt")
    parser.add_argument(
        "--tier", choices=["cheap_fast", "reasoning"], default="cheap_fast"
    )
    parser.add_argument("--wait", type=int, default=0)
    args = parser.parse_args()
    try:
        client = Gateway(
            os.getenv("GATEWAY_URL", "http://127.0.0.1:57443"),
            os.getenv("AGENT_ID", "billing-agent"),
            os.environ["AGENT_KEY"],
            os.environ["USER_JWT"],
        )
        print(
            json.dumps(
                run(client, args.prompt, args.tier, args.wait), ensure_ascii=False
            )
        )
    except urllib.error.HTTPError as exc:
        sys.exit(exc.read().decode())
    except ValueError as exc:
        sys.exit(str(exc))


if __name__ == "__main__":
    main()
