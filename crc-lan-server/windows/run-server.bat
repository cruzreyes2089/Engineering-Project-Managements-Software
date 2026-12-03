@echo off
cd /d "%~dp0.."
set CRC_DATA=D:\CRC-Data
python -m crc.cli serve --data %CRC_DATA% --certs %CRC_DATA%\certs --port 8750
