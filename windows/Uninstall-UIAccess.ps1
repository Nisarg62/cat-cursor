# Removes the UIAccess installation from C:\Program Files\Cat Cursor and deletes the local self-signed certificate.
# Must be run from an elevated (Administrator) PowerShell window.

$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host "Please run this script in PowerShell as Administrator." -ForegroundColor Red
    exit 1
}

Get-Process "Cat Cursor" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

$installDir = Join-Path $env:ProgramFiles "Cat Cursor"
if (Test-Path $installDir) {
    Remove-Item $installDir -Recurse -Force
    Write-Host "Removed $installDir"
}

$startMenu = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\Cat Cursor.lnk"
if (Test-Path $startMenu) { Remove-Item $startMenu -Force }

$subject = "CN=Cat Cursor Local UIAccess"
foreach ($store in @("Cert:\LocalMachine\My", "Cert:\LocalMachine\Root", "Cert:\LocalMachine\TrustedPublisher")) {
    Get-ChildItem $store | Where-Object { $_.Subject -eq $subject } | ForEach-Object {
        Remove-Item $_.PSPath -Force
        Write-Host "Removed cert from $store"
    }
}

Write-Host "UIAccess uninstall complete." -ForegroundColor Green
