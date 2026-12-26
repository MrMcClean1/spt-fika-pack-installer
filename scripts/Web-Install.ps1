# One-line web bootstrapper:
#   irm https://raw.githubusercontent.com/MrMcClean1/spt-fika-pack-installer/main/scripts/Web-Install.ps1 | iex
$ErrorActionPreference = "Stop"
$tmpDir = Join-Path $env:TEMP "spt-fika-pack-installer"
$zipPath = Join-Path $env:TEMP "spt-fika-pack-installer.zip"
Write-Host "Downloading latest SPT 4.1.7 Desktop + VR Pack Installer from GitHub..." -ForegroundColor Cyan
if (Test-Path $tmpDir) { Remove-Item -Recurse -Force $tmpDir }
Invoke-WebRequest -Uri "https://github.com/MrMcClean1/spt-fika-pack-installer/archive/refs/heads/main.zip" -OutFile $zipPath -UseBasicParsing
Expand-Archive -Path $zipPath -DestinationPath $tmpDir -Force
Remove-Item -Force $zipPath -ErrorAction SilentlyContinue
$repoRoot = Get-ChildItem $tmpDir -Directory | Select-Object -First 1
& (Join-Path $repoRoot.FullName "scripts\Easy-Install.ps1")
