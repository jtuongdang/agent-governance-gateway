import asyncio
import json
import os
import sys

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


async def run():
    params = StdioServerParameters(
        command=sys.executable,
        args=["-m", "agent_runtime.mcp_server"],
        env={k: os.environ[k] for k in ("AGENT_KEY", "USER_JWT", "PYTHONPATH")},
    )
    async with stdio_client(params) as (read, write), ClientSession(read, write) as s:
        await s.initialize()
        assert {t.name for t in (await s.list_tools()).tools} == {
            "order_read",
            "order_note",
            "order_refund",
            "operation_status",
        }
        result = await s.call_tool("order_read", {"order_id": "ORD-1001"})
        assert not result.isError, result
        row = json.loads(result.content[0].text)
        assert row["status"] in ("EXECUTING", "EXECUTED")
        check = await s.call_tool(
            "operation_status", {k: row[k] for k in ("operation_id", "trace_id")}
        )
        assert not check.isError
        assert (await s.call_tool("order_read", {"order_id": "bad"})).isError
        print("PASS MCP: initialize, discover, read, status and invalid arguments")


asyncio.run(run())
