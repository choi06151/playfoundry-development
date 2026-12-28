"""MCP server (stdio). Read-only tools say so in their annotations; long operations return a job id at once."""
from __future__ import annotations

import asyncio
import json
from typing import Any

import mcp.types as t
from mcp.server.lowlevel import Server
from mcp.server.stdio import stdio_server

from .. import jobs
from ..ops import OPS
from ..util import StudioError, redact


def tools() -> list[t.Tool]:
    out = []
    for o in OPS.values():
        note = " Returns a job id at once; ask get_development_job_status for the result." if o.long else ""
        cost = " Uses the signed-in Claude account." if o.effect == "agents" else ""
        out.append(t.Tool(name=o.name, title=o.title, description=o.description + note + cost, inputSchema=o.model.model_json_schema(), annotations=t.ToolAnnotations(readOnlyHint=o.effect == "read", destructiveHint=o.name in ("clean_project", "stop_game"), openWorldHint=o.effect == "agents")))
    return out


def call(name: str, data: dict[str, Any]) -> Any:
    if name not in OPS:
        raise StudioError("UNKNOWN_OPERATION", f"'{name}' 도구가 없다", "not_found")
    o = OPS[name]
    if o.long:
        try:
            return jobs.background(jobs.start(name, data))
        except ValueError as e:
            raise StudioError("BAD_INPUT", str(e)[:600]) from None
    return o.call(data)


def server() -> Server:
    s: Server = Server("ai-game-development-studio")

    @s.list_tools()
    async def _list() -> list[t.Tool]:
        return tools()

    @s.call_tool(validate_input=False)
    async def _call(name: str, arguments: dict[str, Any]) -> t.CallToolResult:
        try:
            out, bad = await asyncio.to_thread(call, name, arguments or {}), False
        except StudioError as e:
            out, bad = {"error": e.as_dict()}, True
        return t.CallToolResult(content=[t.TextContent(type="text", text=redact(json.dumps(out, ensure_ascii=False, default=str)))], isError=bad)
    return s


def main() -> None:
    async def go() -> None:
        async with stdio_server() as (r, w):
            s = server()
            await s.run(r, w, s.create_initialization_options())
    asyncio.run(go())
