"""HTTP JSON-RPC backend client for reviewPlugIn's live Revit MCP server."""

from __future__ import annotations

import json
import os
import urllib.error
import urllib.request
from typing import Any

DEFAULT_PORTS = (8080, 8081, 8082, 8085)


class RevitBackendError(RuntimeError):
    """Raised when the Revit MCP server is unreachable or returns an error."""


def _endpoint_for_port(port: int) -> str:
    host = os.environ.get("REVIT_MCP_HOST", "127.0.0.1")
    return f"http://{host}:{port}/mcp/"


def rpc_request(
    method: str,
    params: dict[str, Any] | None = None,
    port: int | None = None,
    timeout: float = 45.0,
) -> dict[str, Any]:
    """Send a JSON-RPC 2.0 request to RevitMcpServer."""
    ports = [port] if port is not None else list(DEFAULT_PORTS)
    env_port = os.environ.get("REVIT_MCP_PORT")
    if port is None and env_port and env_port.isdigit():
        p_int = int(env_port)
        ports = [p_int] + [p for p in ports if p != p_int]

    payload = json.dumps(
        {
            "jsonrpc": "2.0",
            "id": 1,
            "method": method,
            "params": params or {},
        }
    ).encode("utf-8")

    last_err: Exception | None = None
    for candidate_port in ports:
        url = _endpoint_for_port(candidate_port)
        req = urllib.request.Request(
            url,
            data=payload,
            headers={"Content-Type": "application/json"},
            method="POST",
        )
        try:
            with urllib.request.urlopen(req, timeout=timeout) as resp:
                raw = resp.read().decode("utf-8")
                data = json.loads(raw)
                if "error" in data and data["error"] is not None:
                    err = data["error"]
                    msg = err.get("message", str(err)) if isinstance(err, dict) else str(err)
                    raise RevitBackendError(f"MCP RPC error ({candidate_port}): {msg}")
                result = data.get("result", {})
                result["_port"] = candidate_port
                return result
        except (urllib.error.URLError, TimeoutError, ConnectionError, OSError) as exc:
            last_err = exc
            continue

    raise RevitBackendError(
        "No se pudo conectar con RevitMcpServer en los puertos "
        f"{ports}. Abre Autodesk Revit y activa el servidor MCP en reviewPlugIn. ({last_err})"
    )


def list_tools(port: int | None = None) -> list[dict[str, Any]]:
    """Return the MCP tools manifest from RevitMcpServer."""
    res = rpc_request("tools/list", {}, port=port, timeout=10.0)
    return list(res.get("tools", []))


def call_tool(
    tool_name: str,
    arguments: dict[str, Any] | None = None,
    port: int | None = None,
    dry_run: bool = False,
    timeout: float = 60.0,
) -> dict[str, Any]:
    """Invoke any reviewPlugIn MCP tool, optionally wrapped in revit_dry_run."""
    actual_tool = tool_name
    actual_args = arguments or {}
    if dry_run and tool_name not in ("revit_dry_run", "revit_batch_execute"):
        actual_tool = "revit_dry_run"
        actual_args = {"tool_name": tool_name, "arguments": actual_args}

    res = rpc_request(
        "tools/call",
        {"name": actual_tool, "arguments": actual_args},
        port=port,
        timeout=timeout,
    )
    content = res.get("content", [])
    parsed: dict[str, Any] = {}
    if content and isinstance(content, list):
        text = content[0].get("text", "")
        if text:
            try:
                parsed = json.loads(text)
            except json.JSONDecodeError:
                parsed = {"raw_text": text}
    if not parsed:
        parsed = dict(res)
    if res.get("isError") and parsed.get("status") != "error":
        parsed["status"] = "error"
    return parsed


def is_available(port: int | None = None) -> bool:
    """Return True if RevitMcpServer responds to tools/list."""
    try:
        list_tools(port=port)
        return True
    except RevitBackendError:
        return False
