# TEST.md — cli-anything-revit Test Plan

## 1. Test Inventory Plan
- `test_core.py`: 7 unit tests (no live Revit required; mocks HTTP MCP server).

## 2. Unit Test Plan
- `revit_backend.py`:
  - `call_tool` wraps mutations in `revit_dry_run` when `dry_run=True`.
  - `call_tool` parses JSON-RPC `content[0].text` payload cleanly.
  - `rpc_request` raises `RevitBackendError` when all ports fail.
- `revit_cli.py`:
  - `--help` and subcommands (`describe`, `session`, `cad`, `export`, `preview`, `batch`, `tool`) register cleanly.
  - `--json describe` and `--json --dry-run tool call ...` invoke backend with expected arguments.
