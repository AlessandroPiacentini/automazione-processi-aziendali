@echo off
REM Sales Copilot - avvio live. F8 avvia/ferma, F9 segna momento, F10 nasconde/mostra.
cd /d "%~dp0"
python -m copilot %*
pause
