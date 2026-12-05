<#
.SYNOPSIS
    Build the repro mods, assemble a throwaway mods folder, launch SMAPI, and report the probe result.

.DESCRIPTION
    The repro has three parts:
      - [CP] I18nReproPack: adds an event and a dialogue entry whose text comes from its own {{i18n}} token.
      - [I18n] I18nReproOverride: a translation pack that targets that Content Patcher pack.
      - ReproProbe: loads the patched assets and writes the resolved text to repro-result.txt.

    A PASS means Content Patcher resolved {{i18n}} through the content pack's translation helper and
    I18n Overrider replaced the result. A FAIL means Content Patcher returned its own text.

    The script never touches your normal mods folder: it launches SMAPI with --mods-path pointing at
    Repro/runtime-mods. The game window opens and is closed again automatically.

.PARAMETER GamePath
    The Stardew Valley folder that contains StardewModdingAPI.exe.

.PARAMETER ContentPatcherPath
    The ContentPatcher mod folder to copy. Defaults to <GamePath>\Mods\ContentPatcher, then
    %APPDATA%\Stardrop\Data\Selected Mods\ContentPatcher.

.PARAMETER TimeoutSeconds
    How long to wait for the probe result before giving up.

.PARAMETER SkipOverridePack
    Run the negative control: leave out the [I18n] translation pack and expect Content Patcher's own
    CP-ZH text (proof that the PASS above is caused by the override, not by the test setup).

.EXAMPLE
    pwsh -File .\run-repro.ps1

.EXAMPLE
    pwsh -File .\run-repro.ps1 -SkipOverridePack
#>
[CmdletBinding()]
param(
    [string]$GamePath = 'E:\Games\SteamLibrary\steamapps\common\Stardew Valley',
    [string]$ContentPatcherPath = '',
    [int]$TimeoutSeconds = 180,
    [switch]$SkipOverridePack
)

$ErrorActionPreference = 'Stop'

$reproDir = $PSScriptRoot
$modRoot = Split-Path $reproDir -Parent
$runtimeDir = Join-Path $reproDir 'runtime-mods'
$resultFile = Join-Path $runtimeDir 'ReproProbe\repro-result.txt'
$smapiExe = Join-Path $GamePath 'StardewModdingAPI.exe'
$logFile = Join-Path $env:APPDATA 'StardewValley\ErrorLogs\SMAPI-latest.txt'

function Write-Step([string]$Message) {
    Write-Host "==> $Message" -ForegroundColor Cyan
}

# 1. validate the environment
if (-not (Test-Path $smapiExe)) {
    throw "StardewModdingAPI.exe not found at '$smapiExe'. Pass -GamePath '<your game folder>'."
}

if (-not $ContentPatcherPath) {
    $candidates = @(
        (Join-Path $GamePath 'Mods\ContentPatcher'),
        (Join-Path $env:APPDATA 'Stardrop\Data\Selected Mods\ContentPatcher')
    )
    $ContentPatcherPath = $candidates | Where-Object { Test-Path -LiteralPath (Join-Path $_ 'ContentPatcher.dll') } | Select-Object -First 1
}
if (-not $ContentPatcherPath -or -not (Test-Path -LiteralPath (Join-Path $ContentPatcherPath 'ContentPatcher.dll'))) {
    throw "ContentPatcher.dll not found. Pass -ContentPatcherPath '<your ContentPatcher folder>'."
}

$running = Get-Process -Name 'Stardew Valley', 'StardewModdingAPI' -ErrorAction SilentlyContinue
if ($running) {
    throw "Close Stardew Valley / SMAPI first; the repro launches its own instance."
}

# 2. build
Write-Step 'Building I18n Overrider'
dotnet build (Join-Path $modRoot 'I18nOverrider.sln') -v q --nologo -p:EnableModDeploy=false -p:EnableModZip=false
if ($LASTEXITCODE -ne 0) { throw 'I18n Overrider build failed.' }

Write-Step 'Building ReproProbe'
dotnet build (Join-Path $reproDir 'Probe\ReproProbe.csproj') -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'ReproProbe build failed.' }

# 3. assemble a throwaway mods folder
Write-Step "Assembling '$runtimeDir'"
if (Test-Path -LiteralPath $runtimeDir) { Remove-Item -LiteralPath $runtimeDir -Recurse -Force }

$copies = @(
    @($ContentPatcherPath, (Join-Path $runtimeDir 'ContentPatcher')),
    @((Join-Path $reproDir 'mods\[CP] I18nReproPack'), (Join-Path $runtimeDir '[CP] I18nReproPack')),
    @((Join-Path $reproDir 'mods\ReproProbe'), (Join-Path $runtimeDir 'ReproProbe'))
)
if (-not $SkipOverridePack) {
    $copies += ,@((Join-Path $reproDir 'mods\[I18n] I18nReproOverride'), (Join-Path $runtimeDir '[I18n] I18nReproOverride'))
}
foreach ($copy in $copies) {
    Copy-Item -LiteralPath $copy[0] -Destination $copy[1] -Recurse -Force
}

$loaderOut = Join-Path $modRoot 'I18nOverrider\bin\Debug\net6.0'
New-Item (Join-Path $runtimeDir 'I18nOverrider') -ItemType Directory -Force | Out-Null
Copy-Item (Join-Path $loaderOut 'I18nOverrider.dll') (Join-Path $runtimeDir 'I18nOverrider') -Force
Copy-Item (Join-Path $modRoot 'I18nOverrider\manifest.json') (Join-Path $runtimeDir 'I18nOverrider') -Force
Copy-Item (Join-Path $reproDir 'Probe\bin\Debug\net6.0\ReproProbe.dll') (Join-Path $runtimeDir 'ReproProbe') -Force

# 4. launch
if (Test-Path $logFile) {
    Copy-Item $logFile "$logFile.before-repro" -Force
}

Write-Step "Launching SMAPI (window opens; it closes automatically after the probe runs)"
$game = Start-Process -FilePath $smapiExe -ArgumentList "--mods-path `"$runtimeDir`"" -PassThru

try {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 2

        if (Test-Path $resultFile) {
            $lines = Get-Content $resultFile
            $kinds = $lines | ForEach-Object { ($_ -split '\|')[0] } | Sort-Object -Unique
            if ($kinds -contains 'dialogue' -and $kinds -contains 'event') { break }
        }

        if ($game.HasExited) { break }
    }
}
finally {
    Write-Step 'Closing the game'
    Get-Process -Name 'Stardew Valley', 'StardewModdingAPI' -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 2
}

# 5. report
Write-Host ''
if (-not (Test-Path $resultFile)) {
    Write-Host 'No probe result was written. Check the SMAPI log for load errors:' -ForegroundColor Red
    Write-Host "  $logFile"
    if (Test-Path $logFile) { Get-Content $logFile | Select-String 'I18nOverrider|Repro|Content Patcher|ERROR' | Select-Object -First 40 }
    exit 1
}

$results = Get-Content $resultFile
Write-Host 'Probe results:' -ForegroundColor Cyan
$results | ForEach-Object { Write-Host "  $_" }

Write-Host ''
Write-Host 'Relevant SMAPI log lines:' -ForegroundColor Cyan
if (Test-Path $logFile) {
    Get-Content $logFile | Select-String 'I18nOverrider|\[Repro\]|Content Patcher' | Select-Object -First 40 | ForEach-Object { Write-Host "  $_" }
}

$passed = ($results | Where-Object { ($_ -split '\|')[1] -eq 'PASS' }).Count
$baseline = ($results | Where-Object { ($_ -split '\|')[1] -eq 'FAIL' -and ($_ -split '\|')[2] -match 'CP-' }).Count

Write-Host ''
if ($SkipOverridePack) {
    if ($baseline -ge 2) {
        Write-Host 'CONTROL: PASS (without the translation pack, Content Patcher returned its own CP-ZH text)' -ForegroundColor Green
        exit 0
    }

    Write-Host 'CONTROL: FAIL (expected Content Patcher CP-ZH baseline text)' -ForegroundColor Red
    exit 1
}

if ($passed -ge 2) {
    Write-Host 'RESULT: PASS' -ForegroundColor Green
    exit 0
}

Write-Host 'RESULT: FAIL' -ForegroundColor Red
exit 1
