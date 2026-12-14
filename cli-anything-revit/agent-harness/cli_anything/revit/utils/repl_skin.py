"""CLI-Anything REPL Skin adapted for Autodesk Revit (reviewPlugIn)."""

from __future__ import annotations

import os
import sys

_RESET = "\033[0m"
_BOLD = "\033[1m"
_DIM = "\033[2m"
_CYAN = "\033[38;5;80m"
_ACCENT = "\033[38;5;39m"  # Revit BIM blue
_GREEN = "\033[38;5;78m"
_YELLOW = "\033[38;5;220m"
_RED = "\033[38;5;196m"
_BLUE = "\033[38;5;75m"
_GRAY = "\033[38;5;245m"


class ReplSkin:
    """Unified REPL presentation for cli-anything-revit."""

    def __init__(self, software: str = "revit", version: str = "1.0.0"):
        self.software = software
        self.version = version

    def print_banner(self) -> None:
        title = f"CLI-Anything :: {self.software.upper()} v{self.version} (reviewPlugIn MCP)"
        bar = "─" * (len(title) + 4)
        print(f"{_CYAN}╭{bar}╮{_RESET}")
        print(f"{_CYAN}│{_RESET}  {_ACCENT}{_BOLD}{title}{_RESET}  {_CYAN}│{_RESET}")
        print(f"{_CYAN}╰{bar}╯{_RESET}")
        print(f"{_GRAY}Type 'help' for commands, 'quit' or 'exit' to leave.{_RESET}\n")

    def prompt(self, project_name: str = "", dry_run: bool = False) -> str:
        proj = f" [{project_name}]" if project_name else ""
        dr = " (dry-run)" if dry_run else ""
        return f"{_ACCENT}{self.software}{_RESET}{_GRAY}{proj}{dr}{_CYAN} ❯ {_RESET}"

    def success(self, msg: str) -> None:
        print(f"{_GREEN}✓{_RESET} {msg}")

    def error(self, msg: str) -> None:
        print(f"{_RED}✗{_RESET} {msg}", file=sys.stderr)

    def warning(self, msg: str) -> None:
        print(f"{_YELLOW}⚠{_RESET} {msg}")

    def info(self, msg: str) -> None:
        print(f"{_BLUE}●{_RESET} {msg}")

    def print_goodbye(self) -> None:
        print(f"{_GRAY}Closing {self.software} CLI session.{_RESET}")

    def help(self, commands: dict[str, str]) -> None:
        print(f"\n{_BOLD}Available Commands:{_RESET}")
        width = max((len(k) for k in commands), default=12) + 2
        for cmd, desc in commands.items():
            print(f"  {_ACCENT}{cmd:<{width}}{_RESET} {_GRAY}{desc}{_RESET}")
        print()
