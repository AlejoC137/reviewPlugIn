# cli-anything-revit

Agent-native CLI and interactive REPL for **Autodesk Revit** powered by `reviewPlugIn`'s local MCP server (`http://127.0.0.1:8080/mcp/`).

## Prerequisites

1. Autodesk Revit 2025/2026/2027 open with `reviewPlugIn` loaded and the MCP Server running.
2. Install this harness:
   ```bash
   pip install -e "g:\Mi unidad\git\reviewPlugIn\cli-anything-revit\agent-harness"
   ```

## Core Commands

- `cli-anything-revit` — Enter interactive `ReplSkin` session
- `cli-anything-revit --json describe` — Self-describing catalog of all 60+ MCP tools
- `cli-anything-revit --json session status` — Active Revit project & view
- `cli-anything-revit --json session history` — Audit log of MCP mutations
- `cli-anything-revit --json --dry-run tool call revit_cad_to_bim '{"import_instance_id": 12345}'` — Safe TransactionGroup RollBack simulation
- `cli-anything-revit --json batch run pipeline.json` — Composable multi-step pipeline
- `cli-anything-revit --json preview capture --stage after-edit` — Export `preview-bundle/v1` PNG + fingerprint + `trajectory.json`
- `cli-anything-revit --json preview diff` — Compare latest two preview bundles
