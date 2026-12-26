$ErrorActionPreference = "Stop"

Write-Host "============================================================" -ForegroundColor Cyan
Write-Host "   SPT 4.1.7 Desktop + VR (2.0.1) + Fika — Easy Installer" -ForegroundColor Yellow
Write-Host "============================================================" -ForegroundColor Cyan
Write-Host ""

$7z = "C:\Program Files\7-Zip\7z.exe"
if (-not (Test-Path $7z)) {
    Write-Host "[!] 7-Zip not found at $7z." -ForegroundColor Yellow
    $ans = Read-Host "Install 7-Zip automatically via winget? (Y/n)"
    if ($ans -eq "" -or $ans -match '^[Yy]') {
        winget install --id 7zip.7zip -e --accept-source-agreements --accept-package-agreements
    } else {
        Write-Host "Please install 7-Zip from https://www.7-zip.org/ and re-run." -ForegroundColor Red
        exit 1
    }
}

Write-Host "Choose installation type:" -ForegroundColor Green
Write-Host "  [1] Desktop Client (SPT-PC 4.1.7)"
Write-Host "  [2] VR Client (SPT-VR 2.0.1 on 4.1.7)"
Write-Host "  [3] Both Desktop + VR Clients"
Write-Host "  [4] Dedicated Fika-Headless Server Host (PC + VR)"
Write-Host "  [5] Re-Apply Curated Configs to Existing Install(s)"
Write-Host ""
$choice = Read-Host "Enter choice [1-5] (default: 3)"
if ([string]::IsNullOrWhiteSpace($choice)) { $choice = "3" }

if ($choice -in @("1","2","3")) {
    $archives = (Read-Host "Path to folder containing your downloaded 4.1.7 mod archives (e.g. C:\SPT-Archives)").Trim('"').TrimEnd('\')
    if (-not (Test-Path $archives)) { Write-Host "[ERROR] Archives folder not found: $archives" -ForegroundColor Red; exit 1 }
    $targetMap = @{ "1"="Desktop"; "2"="VR"; "3"="Both" }
    $params = @{ ArchivesPath = $archives; Target = $targetMap[$choice] }
    if ($choice -in @("1","3")) {
        $dp = Read-Host "Desktop SPT 4.1.7 folder (default: C:\SPT-PC)"
        if ([string]::IsNullOrWhiteSpace($dp)) { $dp = "C:\SPT-PC" }
        $params.DesktopPath = $dp.Trim('"').TrimEnd('\')
    }
    if ($choice -in @("2","3")) {
        $vp = Read-Host "VR SPT 4.1.7 folder (default: C:\SPT-VR)"
        if ([string]::IsNullOrWhiteSpace($vp)) { $vp = "C:\SPT-VR" }
        $params.VRPath = $vp.Trim('"').TrimEnd('\')
    }
    & (Join-Path $PSScriptRoot "Install-SPT-Pack.ps1") @params
} elseif ($choice -eq "4") {
    $srcPc = (Read-Host "Source Desktop SPT-PC path (local or SMB, e.g. \\CLIENT-PC\SPT-PC)").Trim('"').TrimEnd('\')
    $srcVr = (Read-Host "Source VR SPT-VR path (optional, press Enter to skip)").Trim('"').TrimEnd('\')
    $drive = Read-Host "Install drive root on this server (default: C:)"
    if ([string]::IsNullOrWhiteSpace($drive)) { $drive = "C:" }
    $ip = Read-Host "This server's LAN IP (e.g. 192.168.1.100)"
    $params = @{ SourceDesktopPath = $srcPc; InstallDriveRoot = $drive.Trim(); ServerIP = $ip.Trim() }
    if (-not [string]::IsNullOrWhiteSpace($srcVr)) { $params.SourceVRPath = $srcVr }
    & (Join-Path $PSScriptRoot "Setup-Fika-Headless-Server.ps1") @params
} elseif ($choice -eq "5") {
    $tList = (Read-Host "Comma-separated SPT 4.1.7 folder path(s) (e.g. C:\SPT-PC,C:\SPT-VR)").Split(",") | ForEach-Object { $_.Trim().Trim('"').TrimEnd('\') } | Where-Object { $_ }
    & (Join-Path $PSScriptRoot "Apply-Pack-Configs.ps1") -Targets $tList
} else {
    Write-Host "Invalid choice '$choice'." -ForegroundColor Red
    exit 1
}
Write-Host "`nAll done!" -ForegroundColor Green
