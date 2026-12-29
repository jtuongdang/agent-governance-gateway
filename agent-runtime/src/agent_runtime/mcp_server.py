"""MCP stdio bridge. Credentials belong to the host process, never to tool arguments."""

import os
from typing import Literal
from uuid import UUID

from mcp.server.fastmcp import FastMCP

from .gateway import Gateway
from .guardrails import screen, validate

app = FastMCP("Sentinel Orders")


def client():
    return Gateway(
        os.environ.get("GATEWAY_URL", "http://127.0.0.1:57443"),
        os.environ.get("AGENT_ID", "billing-agent"),
        os.environ["AGENT_KEY"],
        os.environ["USER_JWT"],
    )


def execute(action, args, request_id):
    call = {"tool_name": "orders." + action, "args": args}
    validate(call)
    gateway = client()
    gateway.start()
    return gateway.request(
        "/v1/gateway/tools/execute",
        dict(**call, ai_rationale="MCP request"),
        str(request_id) if request_id else None,
    )


@app.tool()
def order_read(order_id: str) -> dict:
    """Read one order within the caller's branch."""
    return execute("read", {"order_id": order_id}, None)


@app.tool()
def order_note(order_id: str, text: str, request_id: UUID) -> dict:
    """Add an operator-approved note with a unique request ID."""
    return execute("note", {"order_id": order_id, "text": screen(text)}, request_id)


@app.tool()
def order_refund(
    order_id: str,
    case_id: UUID,
    amount: int,
    reason_code: Literal["RETURN", "DUPLICATE", "SERVICE_FAILURE"],
    request_id: UUID,
) -> dict:
    """Submit a VND refund for policy evaluation. A pending ticket is not a payment."""
    return execute(
        "refund",
        {
            "order_id": order_id,
            "case_id": str(case_id),
            "amount": amount,
            "currency": "VND",
            "reason_code": reason_code,
        },
        request_id,
    )


@app.tool()
def operation_status(trace_id: UUID, operation_id: UUID) -> dict:
    """Read status for this user and agent."""
    g = client()
    g.headers["X-Trace-Id"] = str(trace_id)
    return g.request("/v1/operations/" + str(operation_id))


def main():
    app.run(transport="stdio")


if __name__ == "__main__":
    main()
