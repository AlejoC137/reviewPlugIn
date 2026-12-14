"""Unit tests for cli-anything-revit (mocked MCP HTTP backend)."""

from __future__ import annotations

import json
import unittest
from unittest.mock import patch

from click.testing import CliRunner

from cli_anything.revit import revit_cli
from cli_anything.revit.utils import revit_backend


class TestCliAnythingRevit(unittest.TestCase):
    def test_call_tool_dry_run_wraps_payload(self):
        captured = {}

        def fake_rpc(method, params=None, port=None, timeout=60.0):
            captured["method"] = method
            captured["params"] = params
            return {
                "content": [
                    {
                        "type": "text",
                        "text": json.dumps({"status": "success", "dry_run": True, "rolled_back": True}),
                    }
                ],
                "isError": False,
            }

        with patch.object(revit_backend, "rpc_request", side_effect=fake_rpc):
            res = revit_backend.call_tool("revit_cad_to_bim", {"import_instance_id": 42}, dry_run=True)

        self.assertEqual(captured["method"], "tools/call")
        self.assertEqual(captured["params"]["name"], "revit_dry_run")
        self.assertEqual(captured["params"]["arguments"]["tool_name"], "revit_cad_to_bim")
        self.assertTrue(res["rolled_back"])

    def test_call_tool_direct_parses_json_content(self):
        def fake_rpc(method, params=None, port=None, timeout=60.0):
            return {
                "content": [{"type": "text", "text": json.dumps({"status": "success", "project_name": "Torre A"})}],
                "isError": False,
            }

        with patch.object(revit_backend, "rpc_request", side_effect=fake_rpc):
            res = revit_backend.call_tool("revit_get_active_session", {})

        self.assertEqual(res["status"], "success")
        self.assertEqual(res["project_name"], "Torre A")

    def test_rpc_request_unreachable_raises(self):
        with self.assertRaises(revit_backend.RevitBackendError):
            revit_backend.rpc_request("tools/list", port=59999, timeout=0.2)

    def test_cli_help_lists_groups(self):
        runner = CliRunner()
        result = runner.invoke(revit_cli.cli, ["--help"])
        self.assertEqual(result.exit_code, 0)
        for cmd in ("describe", "session", "cad", "export", "preview", "batch", "tool", "repl"):
            self.assertIn(cmd, result.output)

    def test_cli_describe_json(self):
        runner = CliRunner()
        payload = {"status": "success", "total_registered_tools": 60}
        with patch.object(revit_backend, "call_tool", return_value=payload) as mock_call:
            result = runner.invoke(revit_cli.cli, ["--json", "describe", "--domain", "cli_harness"])
        self.assertEqual(result.exit_code, 0)
        mock_call.assert_called_once_with(
            "revit_cli_describe_tools",
            {"domain": "cli_harness", "search": "", "include_schemas": False},
            port=None,
            dry_run=False,
        )
        self.assertEqual(json.loads(result.output)["total_registered_tools"], 60)

    def test_cli_preview_capture_json(self):
        runner = CliRunner()
        payload = {"status": "success", "protocol": "preview-bundle/v1", "bundle_id": "revit_1"}
        with patch.object(revit_backend, "call_tool", return_value=payload):
            result = runner.invoke(revit_cli.cli, ["--json", "preview", "capture", "--stage", "s1"])
        self.assertEqual(result.exit_code, 0)
        self.assertEqual(json.loads(result.output)["protocol"], "preview-bundle/v1")

    def test_cli_dry_run_flag_propagates(self):
        runner = CliRunner()
        payload = {"status": "success", "dry_run": True, "rolled_back": True}
        with patch.object(revit_backend, "call_tool", return_value=payload) as mock_call:
            result = runner.invoke(
                revit_cli.cli,
                ["--json", "--dry-run", "tool", "call", "revit_modify_parameters", '{"updates": []}'],
            )
        self.assertEqual(result.exit_code, 0)
        mock_call.assert_called_once_with("revit_modify_parameters", {"updates": []}, port=None, dry_run=True)


if __name__ == "__main__":
    unittest.main()
