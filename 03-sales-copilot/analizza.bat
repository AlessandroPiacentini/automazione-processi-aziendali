@echo off
REM Analisi post-call: analizza.bat sessions\2026-..._nome-lead
cd /d "%~dp0"
python -m copilot.analyze %*
pause
