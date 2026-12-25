@echo off
rem Double-click me once on each PC. Makes the Open in Windows button work for the person signed in.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-folder-links.ps1"
pause
