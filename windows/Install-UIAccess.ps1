# Builds, self-signs, and installs Cat Cursor with UIAccess into C:\Program Files\Cat Cursor.
# Must be run from an elevated (Administrator) PowerShell window.
# This lets the cursor stay above Start menu, taskbar, Windows toast notifications, and elevated apps.

$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host "Please run this script in PowerShell as Administrator." -ForegroundColor Red
    exit 1
}

$winDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$outDir = Join-Path $winDir "out-uiaccess"
$installDir = Join-Path $env:ProgramFiles "Cat Cursor"
$exeSrc = Join-Path $outDir "Cat Cursor.exe"
$exeDst = Join-Path $installDir "Cat Cursor.exe"
$dotnet = "C:\Program Files\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = (Get-Command dotnet).Source }

$signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits" -Recurse -Filter "signtool.exe" -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -like "*\x64\signtool.exe" } |
    Sort-Object FullName -Descending |
    Select-Object -First 1 -ExpandProperty FullName
if (-not $signtool) {
    throw "signtool.exe was not found under Windows Kits."
}

Write-Host "1/4 Stopping any running Cat Cursor..." -ForegroundColor Cyan
Get-Process "Cat Cursor" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

Write-Host "2/4 Building Cat Cursor with UIAccess..." -ForegroundColor Cyan
Push-Location $winDir
try {
    & $dotnet build -c Release -p:UiAccess=true -o $outDir -nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }
} finally {
    Pop-Location
}

Write-Host "3/4 Creating/reusing local code-signing certificate and trusting it..." -ForegroundColor Cyan
$subject = "CN=Cat Cursor Local UIAccess"
$cert = Get-ChildItem Cert:\LocalMachine\My |
    Where-Object { $_.Subject -eq $subject -and $_.NotAfter -gt (Get-Date).AddDays(7) } |
    Sort-Object NotAfter -Descending |
    Select-Object -First 1

if (-not $cert) {
    $cert = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject $subject `
        -CertStoreLocation "Cert:\LocalMachine\My" `
        -KeyAlgorithm RSA `
        -KeyLength 2048 `
        -HashAlgorithm SHA256 `
        -NotAfter (Get-Date).AddYears(5)
}

$tmpCer = Join-Path $env:TEMP "catcursor-uiaccess.cer"
Export-Certificate -Cert $cert -FilePath $tmpCer -Force | Out-Null
Import-Certificate -FilePath $tmpCer -CertStoreLocation "Cert:\LocalMachine\Root" | Out-Null
Import-Certificate -FilePath $tmpCer -CertStoreLocation "Cert:\LocalMachine\TrustedPublisher" | Out-Null
Remove-Item $tmpCer -Force -ErrorAction SilentlyContinue

Write-Host "    Signing $exeSrc..." -ForegroundColor Gray
& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint /s My /sm $exeSrc
if ($LASTEXITCODE -ne 0) { throw "signtool failed ($LASTEXITCODE)" }

Write-Host "4/4 Installing to $installDir..." -ForegroundColor Cyan
New-Item -ItemType Directory -Path $installDir -Force | Out-Null
Copy-Item $exeSrc $exeDst -Force

# Update startup registry entry if the user already has "Open when I sign in" enabled.
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
if ((Get-ItemProperty -Path $runKey -Name "Cat Cursor" -ErrorAction SilentlyContinue).'Cat Cursor') {
    Set-ItemProperty -Path $runKey -Name "Cat Cursor" -Value "`"$exeDst`" --background"
    Write-Host "    Updated startup entry to point to Program Files." -ForegroundColor Gray
}

# Create Start Menu shortcut.
$startMenu = Join-Path $env:ProgramData "Microsoft\Windows\Start Menu\Programs\Cat Cursor.lnk"
$ws = New-Object -ComObject WScript.Shell
$sc = $ws.CreateShortcut($startMenu)
$sc.TargetPath = $exeDst
$sc.WorkingDirectory = $installDir
$sc.Description = "Cat Cursor (UIAccess)"
$sc.Save()

Write-Host ""
Write-Host "Done! Launching Cat Cursor from $exeDst..." -ForegroundColor Green
Start-Process $exeDst
