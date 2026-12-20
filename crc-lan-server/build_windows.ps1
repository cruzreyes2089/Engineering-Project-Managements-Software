# Builds the Windows program (no Python needed on the computers that run it). Run on any Windows PC with Python 3.12+:
#   powershell -ExecutionPolicy Bypass -File build_windows.ps1
$ErrorActionPreference = 'Stop'
python -m pip install -r requirements.txt pytest pyinstaller
python -m pytest -q tests
if ($LASTEXITCODE -ne 0) { throw 'Tests failed; not building.' }
python -m PyInstaller --noconfirm --clean --onedir --name crc-server `
  --add-data "crc/static;crc/static" --add-data "crc/seed;crc/seed" `
  --collect-submodules cheroot --collect-data tzdata --hidden-import cheroot.ssl.builtin --exclude-module pkg_resources `
  crc_server.py
Copy-Item -Recurse -Force windows dist\crc-server\windows
# Plain .txt copies so Windows opens them in Notepad (a .md file asks which app to use)
foreach ($d in 'README','GAP_MAP','QA_CHECKLIST') {
  (Get-Content "$d.md") -replace '\*\*','' -replace '`','' | Set-Content "dist\crc-server\$d.txt" -Encoding UTF8
}
Compress-Archive -Force -Path dist\crc-server\* -DestinationPath dist\CRC-Practice-Manager-Windows.zip
Write-Host 'Built dist\CRC-Practice-Manager-Windows.zip. Unzip on the server PC and double-click crc-server.exe.'
