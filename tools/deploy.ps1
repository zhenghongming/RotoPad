# Deploy RotoPad single-file publish output to a target directory.
# Usage:
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\deploy.ps1 -TargetDir <dir>
# Optional parameters:
#   -SourceDir <dir>  (default: <repo>\publish)
#   -TargetDir <dir>  (default: <repo>\dist)
param(
    [string]$SourceDir = "",
    [string]$TargetDir = ""
)

$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $scriptDir
if ([string]::IsNullOrWhiteSpace($SourceDir)) {
    $SourceDir = Join-Path $root 'publish'
}
if ([string]::IsNullOrWhiteSpace($TargetDir)) {
    $TargetDir = Join-Path $root 'dist'
}

$files = @('RotoPad.exe', 'RotoPad.dll', 'RotoPad.Core.dll')
$exePath = Join-Path $TargetDir 'RotoPad.exe'

Write-Host "[1/4] Check files in: $SourceDir"
foreach ($f in $files) {
    $src = Join-Path $SourceDir $f
    if (-not (Test-Path -LiteralPath $src -PathType Leaf)) {
        Write-Host "[ERROR] Missing publish file: $src" -ForegroundColor Red
        Write-Host "        Please run dotnet publish first." -ForegroundColor Yellow
        exit 1
    }
}

Write-Host "[2/4] Stop running RotoPad if any..."
$procs = @(Get-Process -Name 'RotoPad' -ErrorAction SilentlyContinue)
if ($procs.Count -gt 0) {
    foreach ($p in $procs) {
        try { Stop-Process -Id $p.Id -Force -ErrorAction Stop } catch { }
    }

    $deadline = (Get-Date).AddSeconds(8)
    while ((Get-Date) -lt $deadline) {
        $left = @(Get-Process -Name 'RotoPad' -ErrorAction SilentlyContinue)
        if ($left.Count -eq 0) { break }
        Start-Sleep -Milliseconds 200
    }

    if (@(Get-Process -Name 'RotoPad' -ErrorAction SilentlyContinue).Count -gt 0) {
        Write-Host "[ERROR] RotoPad is still running and cannot be stopped." -ForegroundColor Red
        Write-Host "        Please close it manually (or run as Administrator) and retry." -ForegroundColor Yellow
        exit 1
    }
    Write-Host "        Stopped $($procs.Count) process(es)."
} else {
    Write-Host "        Not running."
}

Write-Host "[3/4] Copy files to: $TargetDir"
if (-not (Test-Path -LiteralPath $TargetDir -PathType Container)) {
    try {
        New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
    } catch {
        Write-Host "[ERROR] Cannot create target directory: $($_.Exception.Message)" -ForegroundColor Red
        Write-Host "        Try running as Administrator." -ForegroundColor Yellow
        exit 1
    }
}

foreach ($f in $files) {
    $src = Join-Path $SourceDir $f
    $dst = Join-Path $TargetDir $f
    try {
        Copy-Item -LiteralPath $src -Destination $dst -Force -ErrorAction Stop
        Write-Host "        Copied $f"
    } catch {
        Write-Host "[ERROR] Failed to copy ${f}: $($_.Exception.Message)" -ForegroundColor Red
        Write-Host "        Make sure RotoPad is closed and target directory is writable." -ForegroundColor Yellow
        exit 1
    }
}

Write-Host "[4/4] Launch $exePath"
Start-Process -FilePath $exePath -WorkingDirectory $TargetDir
Write-Host "[OK] Deployed and started RotoPad." -ForegroundColor Green
