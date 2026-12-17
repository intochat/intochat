<#
.SYNOPSIS
    Verifies automated Phase 0-3 technical launch gates for IntoChat OS.
.PARAMETER RunBuilds
    Also runs single-project C# Release build and Flutter dart analyze.
#>
[CmdletBinding()]
param(
    [switch]$RunBuilds
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$failures = [System.Collections.Generic.List[string]]::new()

function Add-Check {
    param([string]$Name, [bool]$Passed, [string]$Detail)
    if ($Passed) {
        Write-Host "[PASS] $Name — $Detail" -ForegroundColor Green
    } else {
        Write-Host "[FAIL] $Name — $Detail" -ForegroundColor Red
        $failures.Add("${Name}: ${Detail}")
    }
}

# 1. Installer & Winget binary targets (0 references to IntoChat.OS.Desktop.exe)
$installerFiles = @(
    (Join-Path $repoRoot 'eng\install\install.ps1'),
    (Join-Path $repoRoot 'eng\release\winget\IntoChat.OS.yaml')
)
foreach ($file in $installerFiles) {
    $rel = $file.Substring($repoRoot.Path.Length + 1)
    if (-not (Test-Path $file)) {
        Add-Check "Installer ($rel)" $false 'File missing'
        continue
    }
    $content = Get-Content -Raw $file
    $hasDead = $content -match 'IntoChat\.OS\.Desktop\.exe'
    $hasTarget = ($content -match 'intochat_os_flutter\.exe') -or ($content -match 'IntoChat\.OS\.Kernel\.exe')
    Add-Check "Installer ($rel)" ((-not $hasDead) -and $hasTarget) $(if ($hasDead) { 'Contains deleted IntoChat.OS.Desktop.exe' } elseif (-not $hasTarget) { 'Missing intochat_os_flutter.exe / IntoChat.OS.Kernel.exe' } else { 'Valid binary targets' })
}

# 2. Security architecture doc present
$secDoc = Join-Path $repoRoot 'ARCHITECTURE-SECURITY.md'
Add-Check 'ARCHITECTURE-SECURITY.md' (Test-Path $secDoc) $(if (Test-Path $secDoc) { 'Present at repo root' } else { 'Missing at repo root' })

# 3. Lottie asset budget (<= 51,200 bytes, no orbit.lottie)
$lottieDir = Join-Path $repoRoot 'ui\assets\lottie'
if (Test-Path $lottieDir) {
    $orbitExists = Test-Path (Join-Path $lottieDir 'orbit.lottie')
    $oversized = @(Get-ChildItem -File $lottieDir | Where-Object { $_.Length -gt 51200 })
    Add-Check 'Lottie orbit.lottie removed' (-not $orbitExists) $(if ($orbitExists) { 'orbit.lottie still present' } else { 'Removed' })
    Add-Check 'Lottie <= 50 KB budget' ($oversized.Count -eq 0) $(if ($oversized.Count -eq 0) { 'All assets <= 51,200 bytes' } else { "Oversized: $(($oversized | ForEach-Object { "$($_.Name) ($($_.Length) B)" }) -join ', ')" })
} else {
    Add-Check 'Lottie directory' $false 'ui/assets/lottie missing'
}

# 4. Zero Rive runtime in ui/pubspec.yaml
$pubspec = Join-Path $repoRoot 'ui\pubspec.yaml'
if (Test-Path $pubspec) {
    $hasRive = (Get-Content -Raw $pubspec) -match '(?m)^\s*rive\s*:'
    Add-Check 'Zero Rive runtime' (-not $hasRive) $(if ($hasRive) { 'rive dependency found in ui/pubspec.yaml' } else { 'No rive package' })
} else {
    Add-Check 'ui/pubspec.yaml' $false 'Missing'
}

# 5. Optional build & static analysis checks
if ($RunBuilds) {
    Push-Location $repoRoot
    try {
        dotnet build src/IntoChat.OS.Core/IntoChat.OS.Core.csproj -c Release --nologo | Out-Null
        Add-Check 'dotnet build IntoChat.OS.Core' ($LASTEXITCODE -eq 0) "Exit $LASTEXITCODE"
    } finally {
        Pop-Location
    }

    Push-Location (Join-Path $repoRoot 'ui')
    try {
        dart analyze --fatal-infos | Out-Null
        Add-Check 'dart analyze --fatal-infos' ($LASTEXITCODE -eq 0) "Exit $LASTEXITCODE"
    } finally {
        Pop-Location
    }
}

if ($failures.Count -gt 0) {
    Write-Host "`nLaunch gate check failed ($($failures.Count) issue(s))." -ForegroundColor Red
    exit 1
}

Write-Host "`nAll automated launch gates passed." -ForegroundColor Green
exit 0
