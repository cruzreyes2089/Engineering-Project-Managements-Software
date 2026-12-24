@echo off
rem Double-click me. Installs or updates the app in C:\CRC-App and makes it start automatically.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-or-update-crc.ps1"
