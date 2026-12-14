@echo off
setlocal
set "PYTHONPATH=%~dp0agent-harness;%PYTHONPATH%"
python -m cli_anything.revit.revit_cli %*
