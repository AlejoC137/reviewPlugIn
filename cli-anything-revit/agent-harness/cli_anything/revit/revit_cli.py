"""cli-anything-revit — Agent-native CLI & REPL for Autodesk Revit via reviewPlugIn."""

from __future__ import annotations

import json
import shlex
import sys
from pathlib import Path
from typing import Any

import click

from cli_anything.revit.utils import revit_backend
from cli_anything.revit.utils.repl_skin import ReplSkin

VERSION = "1.0.0"


def _emit(data: Any, use_json: bool) -> None:
    if use_json:
        click.echo(json.dumps(data, indent=2, ensure_ascii=False))
        return
    if isinstance(data, dict):
        status = data.get("status", "ok")
        if status == "error" or data.get("error"):
            click.secho(f"✗ Error: {data.get('error', data)}", fg="red", err=True)
            return
        click.echo(json.dumps(data, indent=2, ensure_ascii=False))
    else:
        click.echo(str(data))


def _run_tool(ctx: click.Context, tool_name: str, args: dict[str, Any] | None = None) -> None:
    obj = ctx.obj or {}
    use_json = obj.get("use_json", False)
    port = obj.get("port")
    dry_run = obj.get("dry_run", False)
    try:
        res = revit_backend.call_tool(tool_name, args or {}, port=port, dry_run=dry_run)
        _emit(res, use_json)
        if res.get("status") == "error":
            sys.exit(1)
    except revit_backend.RevitBackendError as exc:
        if use_json:
            click.echo(json.dumps({"status": "error", "error": str(exc)}, ensure_ascii=False))
        else:
            click.secho(f"✗ {exc}", fg="red", err=True)
        sys.exit(1)


@click.group(invoke_without_command=True)
@click.option("--json", "use_json", is_flag=True, help="Output machine-readable JSON.")
@click.option("--dry-run", "dry_run", is_flag=True, help="Simulate mutations via Revit TransactionGroup RollBack.")
@click.option("--port", type=int, default=None, help="Explicit RevitMcpServer port (default: auto 8080/8081/8082/8085).")
@click.pass_context
def cli(ctx: click.Context, use_json: bool, dry_run: bool, port: int | None) -> None:
    """CLI-Anything harness for Autodesk Revit (reviewPlugIn MCP)."""
    ctx.ensure_object(dict)
    ctx.obj["use_json"] = use_json
    ctx.obj["dry_run"] = dry_run
    ctx.obj["port"] = port
    if ctx.invoked_subcommand is None:
        ctx.invoke(repl)


@cli.command()
@click.pass_context
def repl(ctx: click.Context) -> None:
    """Start interactive ReplSkin session."""
    skin = ReplSkin("revit", version=VERSION)
    skin.print_banner()
    commands = {
        "session status": "Show active Revit project & view",
        "session history": "Show MCP mutation audit history",
        "describe [--domain D]": "List self-describing MCP tools",
        "cad list": "List imported/linked DWG instances",
        "preview capture": "Capture preview-bundle/v1 PNG + fingerprint",
        "preview diff": "Compare last two preview bundles",
        "tool call <name> <json>": "Call any MCP tool directly",
        "quit / exit": "Exit REPL",
    }
    port = (ctx.obj or {}).get("port")
    dry_run = (ctx.obj or {}).get("dry_run", False)

    project_name = ""
    try:
        sess = revit_backend.call_tool("revit_get_active_session", {}, port=port)
        project_name = sess.get("project_name", "")
        skin.success(f"Connected to Revit: {project_name}")
    except revit_backend.RevitBackendError as exc:
        skin.warning(str(exc))

    while True:
        try:
            line = input(skin.prompt(project_name=project_name, dry_run=dry_run)).strip()
        except (EOFError, KeyboardInterrupt):
            print()
            skin.print_goodbye()
            break
        if not line:
            continue
        if line in ("quit", "exit", "q"):
            skin.print_goodbye()
            break
        if line == "help":
            skin.help(commands)
            continue
        try:
            argv = shlex.split(line)
            cli.main(args=argv, prog_name="revit", standalone_mode=False, obj=dict(ctx.obj or {}))
        except SystemExit:
            pass
        except Exception as exc:
            skin.error(str(exc))


@cli.command("describe")
@click.option("--domain", default="all", help="Filter by domain.")
@click.option("--search", default="", help="Substring filter.")
@click.option("--schemas", is_flag=True, help="Include full inputSchema.")
@click.pass_context
def describe_cmd(ctx: click.Context, domain: str, search: str, schemas: bool) -> None:
    """List self-describing MCP tools from Revit."""
    _run_tool(ctx, "revit_cli_describe_tools", {
        "domain": domain,
        "search": search,
        "include_schemas": schemas,
    })


@cli.group()
def session() -> None:
    """Active Revit session and audit history."""


@session.command("status")
@click.pass_context
def session_status(ctx: click.Context) -> None:
    """Get active Revit project, view, and session info."""
    _run_tool(ctx, "revit_get_active_session", {})


@session.command("history")
@click.option("--limit", default=50, type=int, help="Max entries.")
@click.option("--clear", is_flag=True, help="Clear session history.")
@click.pass_context
def session_history(ctx: click.Context, limit: int, clear: bool) -> None:
    """List or clear MCP mutation history."""
    _run_tool(ctx, "revit_session_history", {
        "action": "clear" if clear else "list",
        "limit": limit,
    })


@cli.group()
def cad() -> None:
    """CAD/DWG import inspection and CAD-to-BIM conversion."""


@cad.command("list")
@click.pass_context
def cad_list(ctx: click.Context) -> None:
    """List imported or linked DWG ImportInstances."""
    _run_tool(ctx, "revit_list_cad_imports", {})


@cad.command("to-bim")
@click.argument("import_instance_id", type=int)
@click.option("--level-id", type=int, default=None, help="Target Level ElementId.")
@click.option("--level-name", type=str, default=None, help="Target Level name.")
@click.pass_context
def cad_to_bim(ctx: click.Context, import_instance_id: int, level_id: int | None, level_name: str | None) -> None:
    """Convert a DWG ImportInstance into native 3D Revit walls."""
    args: dict[str, Any] = {"import_instance_id": import_instance_id}
    if level_id is not None:
        args["level_id"] = level_id
    if level_name:
        args["level_name"] = level_name
    _run_tool(ctx, "revit_cad_to_bim", args)


@cli.group()
def export() -> None:
    """Export PDF, DWG, IFC-JSON, and Metadata JSON."""


@export.command("pdf")
@click.option("--output-folder", default=None, help="Destination folder.")
@click.option("--file-name", default=None, help="Base PDF filename.")
@click.option("--combine/--separate", default=True, help="Combine views into one PDF.")
@click.option("--hide-non-printable/--keep-non-printable", default=True, help="Hide ARCA auxiliary line styles.")
@click.pass_context
def export_pdf(ctx: click.Context, output_folder: str | None, file_name: str | None, combine: bool, hide_non_printable: bool) -> None:
    """Export active view or sheets to PDF."""
    args: dict[str, Any] = {"combine": combine, "hide_non_printable_lines": hide_non_printable}
    if output_folder:
        args["output_folder"] = output_folder
    if file_name:
        args["file_name"] = file_name
    _run_tool(ctx, "revit_export_pdf", args)


@export.command("dwg")
@click.option("--output-folder", default=None, help="Destination folder.")
@click.option("--prefix", default=None, help="Optional filename prefix.")
@click.pass_context
def export_dwg(ctx: click.Context, output_folder: str | None, prefix: str | None) -> None:
    """Export active view or sheets to DWG."""
    args: dict[str, Any] = {}
    if output_folder:
        args["output_folder"] = output_folder
    if prefix:
        args["file_prefix"] = prefix
    _run_tool(ctx, "revit_export_dwg", args)


@export.command("ifc-json")
@click.option("--output", default=None, help="Output .json path.")
@click.pass_context
def export_ifc_json(ctx: click.Context, output: str | None) -> None:
    """Export active Revit model to ifcJSON 4.0.0."""
    args: dict[str, Any] = {}
    if output:
        args["output_path"] = output
    _run_tool(ctx, "revit_export_ifc_json", args)


@export.command("metadata")
@click.option("--output", default=None, help="Output .json path.")
@click.option("--web3d", is_flag=True, help="Include 3D scene geometry.")
@click.pass_context
def export_metadata(ctx: click.Context, output: str | None, web3d: bool) -> None:
    """Export full project metadata JSON locally."""
    args: dict[str, Any] = {"include_web3d_model": web3d}
    if output:
        args["output_path"] = output
    _run_tool(ctx, "revit_export_metadata_json", args)


@cli.group()
def preview() -> None:
    """CLI-Anything preview-bundle/v1 capture and diff."""


@preview.command("capture")
@click.option("--output-root", default=None, help="Preview session root folder.")
@click.option("--pixel-size", default=1280, type=int, help="Max PNG dimension in pixels.")
@click.option("--stage", default="snapshot", help="Trajectory stage label.")
@click.option("--note", default="", help="Optional trajectory note.")
@click.pass_context
def preview_capture(ctx: click.Context, output_root: str | None, pixel_size: int, stage: str, note: str) -> None:
    """Capture a preview-bundle/v1 snapshot of the active Revit view."""
    args: dict[str, Any] = {"pixel_size": pixel_size, "stage_label": stage, "note": note}
    if output_root:
        args["output_root"] = output_root
    _run_tool(ctx, "revit_preview_capture", args)


@preview.command("diff")
@click.option("--bundle-a", default=None, help="First bundle directory.")
@click.option("--bundle-b", default=None, help="Second bundle directory.")
@click.option("--output-root", default=None, help="Preview session root folder.")
@click.pass_context
def preview_diff(ctx: click.Context, bundle_a: str | None, bundle_b: str | None, output_root: str | None) -> None:
    """Compare two preview bundles (or the latest two in trajectory.json)."""
    args: dict[str, Any] = {}
    if bundle_a:
        args["bundle_a"] = bundle_a
    if bundle_b:
        args["bundle_b"] = bundle_b
    if output_root:
        args["output_root"] = output_root
    _run_tool(ctx, "revit_preview_diff", args)


@cli.group()
def batch() -> None:
    """Run composable multi-step MCP pipelines."""


@batch.command("run")
@click.argument("script_path", type=click.Path(exists=True, dir_okay=False))
@click.option("--stop-on-error/--continue-on-error", default=True)
@click.option("--rollback-on-error/--no-rollback", default=True)
@click.pass_context
def batch_run(ctx: click.Context, script_path: str, stop_on_error: bool, rollback_on_error: bool) -> None:
    """Execute a JSON pipeline file containing a 'steps' array."""
    data = json.loads(Path(script_path).read_text(encoding="utf-8"))
    steps = data.get("steps", data) if isinstance(data, dict) else data
    dry_run = (ctx.obj or {}).get("dry_run", False)
    _run_tool(ctx, "revit_batch_execute", {
        "steps": steps,
        "dry_run": dry_run,
        "stop_on_error": stop_on_error,
        "rollback_on_error": rollback_on_error,
    })


@cli.group()
def tool() -> None:
    """Direct passthrough to any reviewPlugIn MCP tool."""


@tool.command("call")
@click.argument("tool_name")
@click.argument("json_args", default="{}")
@click.pass_context
def tool_call(ctx: click.Context, tool_name: str, json_args: str) -> None:
    """Call any MCP tool by name with a JSON argument string."""
    parsed = json.loads(json_args)
    _run_tool(ctx, tool_name, parsed)


def main() -> None:
    cli(obj={})


if __name__ == "__main__":
    main()
