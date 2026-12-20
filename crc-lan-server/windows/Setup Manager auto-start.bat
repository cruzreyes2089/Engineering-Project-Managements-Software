@echo off
rem Double-click me. Sets up Manager.io to start automatically and be reachable on the network.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup-manager-autostart.ps1"
