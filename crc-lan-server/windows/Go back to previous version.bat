@echo off
rem Double-click me. Puts back the version that ran before the last update. Your data is not changed.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-or-update-crc.ps1" -Rollback
