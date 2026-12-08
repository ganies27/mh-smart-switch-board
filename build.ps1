# Builds the add-in and packages it. Started by build.cmd (double-click that, not this file).
#
# Needs:    .NET 10 SDK  https://dotnet.microsoft.com/download/dotnet/10.0   (choose "SDK", x64)
#           internet access once, to download the Revit API reference packages from NuGet
# Optional: Inno Setup 6, for a one-file Setup.exe
# Output:   dist\MH.SmartSwitchBoard_<version>.zip   -> unzip it and run Install.cmd inside
# Log:      build-log.txt next to this file holds everything printed here - send it if a step fails.
#
# The ONE place to change the version number is the next line.
$Version = '1.0.0'

# Native tools (dotnet) report failure through $LASTEXITCODE, which is checked after each call below.
$ErrorActionPreference = 'Continue'
Set-Location -LiteralPath $PSScriptRoot
Start-Transcript -Path (Join-Path $PSScriptRoot 'build-log.txt') -Force | Out-Null

function Fail([string]$message) {
    Write-Host ''
    Write-Host "FAILED: $message" -ForegroundColor Red
    Stop-Transcript | Out-Null
    exit 1
}
function Step([string]$text) { Write-Host ''; Write-Host $text -ForegroundColor Cyan }

Write-Host "MH Smart Switch Board build $Version  ($(Get-Date -Format 'yyyy-MM-dd HH:mm'))"
Write-Host "Folder: $PSScriptRoot"

# ---- 0. sanity checks --------------------------------------------------------------------------
if (-not (Test-Path 'src\MH.SmartSwitchBoard\MH.SmartSwitchBoard.csproj')) {
    Fail 'The source files were not found next to build.cmd. Unzip the WHOLE download into a normal folder first (do not run it from inside the zip).'
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Fail 'The .NET SDK is not installed. Install the .NET 10 SDK (x64) from https://dotnet.microsoft.com/download/dotnet/10.0 and run build.cmd again.'
}
$sdk = (& dotnet --version 2>&1 | Select-Object -First 1).ToString().Trim()
Write-Host ".NET SDK found: $sdk"
if ($sdk -match '-') { Write-Host 'Note: this is a preview SDK. It usually works; if the build misbehaves, install the stable .NET 10 SDK.' -ForegroundColor Yellow }
if ($sdk -notmatch '^(\d+)\.' -or [int]$Matches[1] -lt 10) {
    Fail "This needs the .NET 10 SDK or newer, but found $sdk. Install .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 and run build.cmd again."
}

if (Test-Path 'dist') { Remove-Item 'dist' -Recurse -Force }
New-Item -ItemType Directory -Path 'dist\stage' | Out-Null

# ---- 1. logic tests -----------------------------------------------------------------------------
Step '[1/4] Running the logic tests...'
& dotnet run --project tests\CoreTests -c Release -- (Join-Path $env:TEMP 'mh_sb_coretests')
if ($LASTEXITCODE -ne 0) { Fail 'The logic tests failed (see the lines above). Nothing was packaged.' }

# ---- 2. build the add-in ------------------------------------------------------------------------
Step '[2/4] Building the add-in (the first run downloads the Revit API packages)...'
& dotnet publish src\MH.SmartSwitchBoard\MH.SmartSwitchBoard.csproj -c Release "-p:Version=$Version" -o dist\stage 2>&1 |
    Tee-Object -Variable buildOutput | ForEach-Object { Write-Host $_ }
if ($LASTEXITCODE -ne 0) {
    Write-Host ''
    Write-Host '---- Errors found in the build output ----' -ForegroundColor Yellow
    $buildOutput | ForEach-Object { "$_" } | Where-Object { $_ -match '\berror\b' } | Select-Object -Unique -First 25 | ForEach-Object { Write-Host $_ }
    Fail 'The build failed. Send me build-log.txt (it is in the same folder as build.cmd) or the error lines above.'
}

# ---- 3. assemble the bundle ---------------------------------------------------------------------
Step '[3/4] Assembling the bundle...'
$bundle   = 'dist\bundle\MH.SmartSwitchBoard.bundle'
$contents = Join-Path $bundle 'Contents'
New-Item -ItemType Directory -Path $contents -Force | Out-Null
Copy-Item 'dist\stage\*' $contents -Recurse -Force
# Revit supplies its own API assemblies; never ship copies.
Get-ChildItem $contents -Recurse -Include 'RevitAPI*.dll', 'AdWindows.dll' | Remove-Item -Force

New-Item -ItemType Directory -Path (Join-Path $contents 'Docs') -Force | Out-Null
Copy-Item 'README.md' (Join-Path $contents 'Docs\README.md') -Force
(Get-Content 'installer\PackageContents.xml' -Raw).Replace('__VERSION__', $Version) |
    Set-Content -Encoding UTF8 (Join-Path $bundle 'PackageContents.xml')

# The package must contain everything the add-in loads at run time.
$required = @(
    'MH.SmartSwitchBoard.dll', 'MH.SmartSwitchBoard.Core.dll', 'MH.SmartSwitchBoard.addin',
    'Families\MH_Smart_Switch_Board.rfa', 'Families\MH_ID_SB.rfa',
    'Data\settings.json', 'Data\bom_catalog.json', 'Data\Orbit_Switchboard_Dimensions.xlsx'
)
$missing = $required | Where-Object { -not (Test-Path (Join-Path $contents $_)) }
if ($missing) { Fail ("The build finished but these files are missing from the package: " + ($missing -join ', ')) }

# ---- 4. zip (+ optional Setup.exe) --------------------------------------------------------------
Step '[4/4] Zipping...'
$pkg = "dist\MH.SmartSwitchBoard_$Version"
New-Item -ItemType Directory -Path $pkg | Out-Null
Copy-Item $bundle (Join-Path $pkg 'MH.SmartSwitchBoard.bundle') -Recurse
Copy-Item 'installer\Install.cmd', 'installer\Uninstall.cmd' $pkg
Compress-Archive -Path (Join-Path $pkg '*') -DestinationPath "dist\MH.SmartSwitchBoard_$Version.zip" -Force

$iscc = Get-Command ISCC -ErrorAction SilentlyContinue
if (-not $iscc) {
    $candidate = Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'
    if (Test-Path $candidate) { $iscc = $candidate }
}
if ($iscc) {
    Write-Host 'Building Setup.exe with Inno Setup...'
    & $iscc /Q "/DAppVersion=$Version" installer\MH.SmartSwitchBoard.iss
} else {
    Write-Host '(Inno Setup not found - skipping Setup.exe. The zip with Install.cmd is enough.)'
}

Write-Host ''
Write-Host "DONE:  dist\MH.SmartSwitchBoard_$Version.zip" -ForegroundColor Green
Write-Host 'Unzip it, close Revit, and double-click Install.cmd inside.'
Stop-Transcript | Out-Null
exit 0
