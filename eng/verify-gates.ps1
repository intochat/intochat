<#
.SYNOPSIS
    Verifies automated phased migration and release gates (Phases 0..6) for IntoChat OS.
.PARAMETER Phase
    Target migration phase (0..6). Higher phases include all lower-phase checks.
.PARAMETER SkipBuilds
    Skip slow compiler, analyzer, and test runner invocations (runs fast static gates only).
#>
[CmdletBinding()]
param(
    [ValidateRange(0, 6)]
    [int]$Phase = 0,
    [switch]$SkipBuilds
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$failures = [System.Collections.Generic.List[string]]::new()

function Add-Check {
    param(
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][bool]$Passed,
        [Parameter(Mandatory = $true)][string]$Detail
    )
    if ($Passed) {
        Write-Host "[PASS] $Name -- $Detail" -ForegroundColor Green
    } else {
        Write-Host "[FAIL] $Name -- $Detail" -ForegroundColor Red
        $failures.Add("${Name}: ${Detail}")
    }
}

function Test-Phase0Gates {
    # 1. Zero IntoChat.OS.Desktop references in installer, winget manifest, and ci.yaml
    $desktopTargets = @(
        @{ Path = 'eng\install\install.ps1'; RequireBinaryTarget = $true },
        @{ Path = 'eng\release\winget\IntoChat.OS.yaml'; RequireBinaryTarget = $true },
        @{ Path = '.github\workflows\ci.yaml'; RequireBinaryTarget = $false }
    )
    foreach ($entry in $desktopTargets) {
        $rel = $entry.Path
        $fullPath = Join-Path $repoRoot $rel
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
            Add-Check "Zero Desktop ref ($rel)" $false 'File missing'
            continue
        }
        $content = Get-Content -Raw -LiteralPath $fullPath
        $hasDead = $content -match 'IntoChat\.OS\.Desktop'
        if ($entry.RequireBinaryTarget) {
            $hasTarget = ($content -match 'intochat_os_flutter\.exe') -or ($content -match 'IntoChat\.OS\.Kernel\.exe')
            $passed = (-not $hasDead) -and $hasTarget
            $detail = if ($hasDead) {
                'Contains deleted IntoChat.OS.Desktop reference'
            } elseif (-not $hasTarget) {
                'Missing intochat_os_flutter.exe / IntoChat.OS.Kernel.exe'
            } else {
                'Valid binary targets and zero IntoChat.OS.Desktop'
            }
        } else {
            $passed = -not $hasDead
            $detail = if ($hasDead) { 'Contains deleted IntoChat.OS.Desktop reference' } else { 'Zero IntoChat.OS.Desktop references' }
        }
        Add-Check "Zero Desktop ref ($rel)" $passed $detail
    }

    # 2. ARCHITECTURE-SECURITY.md present
    $secDoc = Join-Path $repoRoot 'ARCHITECTURE-SECURITY.md'
    $secExists = Test-Path -LiteralPath $secDoc -PathType Leaf
    Add-Check 'ARCHITECTURE-SECURITY.md' $secExists $(if ($secExists) { 'Present at repo root' } else { 'Missing at repo root' })

    # 3. ui/assets/lottie has no orbit.lottie and all .lottie/.json assets <= 51200 bytes
    $lottieDir = Join-Path $repoRoot 'ui\assets\lottie'
    if (Test-Path -LiteralPath $lottieDir -PathType Container) {
        $orbitHits = @(Get-ChildItem -LiteralPath $lottieDir -Recurse -File -Filter 'orbit.lottie')
        $oversized = @(
            Get-ChildItem -LiteralPath $lottieDir -Recurse -File |
                Where-Object { ($_.Extension -in @('.lottie', '.json')) -and ($_.Length -gt 51200) }
        )
        Add-Check 'Lottie orbit.lottie removed' ($orbitHits.Count -eq 0) $(if ($orbitHits.Count -gt 0) { 'orbit.lottie still present' } else { 'Removed' })
        Add-Check 'Lottie <= 50 KB budget' ($oversized.Count -eq 0) $(
            if ($oversized.Count -eq 0) {
                'All .lottie/.json assets <= 51,200 bytes'
            } else {
                "Oversized: $(($oversized | ForEach-Object { "$($_.Name) ($($_.Length) B)" }) -join ', ')"
            }
        )
    } else {
        Add-Check 'Lottie directory' $false 'ui/assets/lottie missing'
    }

    # 4. Zero rive: dependency in ui/pubspec.yaml
    $pubspec = Join-Path $repoRoot 'ui\pubspec.yaml'
    if (Test-Path -LiteralPath $pubspec -PathType Leaf) {
        $hasRive = (Get-Content -Raw -LiteralPath $pubspec) -match '(?m)^\s*rive\s*:'
        Add-Check 'Zero Rive runtime' (-not $hasRive) $(if ($hasRive) { 'rive: dependency found in ui/pubspec.yaml' } else { 'No rive package' })
    } else {
        Add-Check 'ui/pubspec.yaml' $false 'Missing'
    }

    # 5. .github/dependabot.yaml points pub to /ui
    $dependabot = Join-Path $repoRoot '.github\dependabot.yaml'
    if (Test-Path -LiteralPath $dependabot -PathType Leaf) {
        $depText = Get-Content -Raw -LiteralPath $dependabot
        $pubPointsToUi = $depText -match '(?ms)package-ecosystem:\s*pub\s*\r?\n\s*directory:\s*/ui\b'
        $hasLegacyFlutterPath = $depText -match 'IntoChat\.OS\.Modules/Google/Flutter'
        Add-Check 'Dependabot pub -> /ui' ($pubPointsToUi -and (-not $hasLegacyFlutterPath)) $(
            if (-not $pubPointsToUi) { 'pub ecosystem does not point to directory: /ui' }
            elseif ($hasLegacyFlutterPath) { 'Legacy Flutter module path still present' }
            else { 'Points pub ecosystem to /ui' }
        )
    } else {
        Add-Check '.github/dependabot.yaml' $false 'Missing'
    }

    # 6. No /home/vlad literal anywhere in src/
    $srcDir = Join-Path $repoRoot 'src'
    if (Test-Path -LiteralPath $srcDir -PathType Container) {
        $vladHits = @(
            Get-ChildItem -LiteralPath $srcDir -Recurse -File |
                Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
                Select-String -Pattern '/home/vlad' -SimpleMatch
        )
        Add-Check 'No /home/vlad in src/' ($vladHits.Count -eq 0) $(
            if ($vladHits.Count -eq 0) {
                'Zero occurrences'
            } else {
                $locs = ($vladHits | ForEach-Object { "$($_.Path.Substring($repoRoot.Length + 1)):$($_.LineNumber)" }) -join ', '
                "Found /home/vlad at: $locs"
            }
        )
    } else {
        Add-Check 'src/ directory' $false 'Missing'
    }
}

function Test-StaticHygieneGates {
    param([int]$TargetPhase)

    $csTargets = @(
        (Join-Path $repoRoot 'intochat.cs'),
        (Join-Path $repoRoot 'eng\openapi.cs')
    )
    foreach ($dirName in @('src', 'framework\src')) {
        $dirPath = Join-Path $repoRoot $dirName
        if (Test-Path -LiteralPath $dirPath -PathType Container) {
            $csTargets += @(
                Get-ChildItem -LiteralPath $dirPath -Recurse -File -Filter '*.cs' |
                    Where-Object {
                        $_.FullName -notmatch '[\\/](bin|obj|artifacts)[\\/]' -and
                        $_.Name -notmatch '\.(g|feature)\.cs$' -and
                        $_.FullName -notmatch '[\\/]Features[\\/].*[\\/]Scripts[\\/]' -and
                        $_.FullName -notmatch '[\\/]Experiences[\\/]'
                    } |
                    ForEach-Object { $_.FullName }
            )
        }
    }

    $maxCsLoc = if ($TargetPhase -ge 6) { 250 } else { 350 }
    $oversizedCs = [System.Collections.Generic.List[string]]::new()
    $pragmaHits = [System.Collections.Generic.List[string]]::new()
    $commentHits = [System.Collections.Generic.List[string]]::new()

    foreach ($file in $csTargets) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { continue }
        $lines = Get-Content -LiteralPath $file
        $rel = $file.Substring($repoRoot.Length + 1)
        if ($lines.Count -gt $maxCsLoc) {
            $oversizedCs.Add("$rel ($($lines.Count) LOC)")
        }
        $content = $lines -join "`n"
        if ($content -match '(?m)^\s*#pragma\s+warning\s+disable\b') {
            $pragmaHits.Add($rel)
        }
        if ($TargetPhase -ge 6 -and ($content -match '(?m)^\s*(//|/\*|\*)')) {
            $commentHits.Add($rel)
        }
    }

    Add-Check "C# file LOC <= $maxCsLoc" ($oversizedCs.Count -eq 0) $(
        if ($oversizedCs.Count -eq 0) { "All checked files <= $maxCsLoc LOC" } else { "$($oversizedCs.Count) oversized file(s): $($oversizedCs[0..([Math]::Min(4, $oversizedCs.Count - 1))] -join ', ')" }
    )
    Add-Check 'Zero #pragma warning disable' ($pragmaHits.Count -eq 0) $(
        if ($pragmaHits.Count -eq 0) { 'Zero #pragma warning disable hits' } else { "$($pragmaHits.Count) file(s): $($pragmaHits[0..([Math]::Min(4, $pragmaHits.Count - 1))] -join ', ')" }
    )
    if ($TargetPhase -ge 6) {
        Add-Check 'Zero C# comments (Phase 6)' ($commentHits.Count -eq 0) $(
            if ($commentHits.Count -eq 0) { 'Zero comment lines' } else { "$($commentHits.Count) file(s) contain comments" }
        )
    }

    $dartDir = Join-Path $repoRoot 'ui\lib'
    if (Test-Path -LiteralPath $dartDir -PathType Container) {
        $dartFiles = @(
            Get-ChildItem -LiteralPath $dartDir -Recurse -File -Filter '*.dart' |
                Where-Object { $_.Name -notmatch '\.(g|pb|pbenum|pbgrpc|pbjson)\.dart$' }
        )
        $oversizedDart = [System.Collections.Generic.List[string]]::new()
        $dartIgnoreHits = [System.Collections.Generic.List[string]]::new()
        foreach ($df in $dartFiles) {
            $lines = Get-Content -LiteralPath $df.FullName
            $rel = $df.FullName.Substring($repoRoot.Length + 1)
            if ($lines.Count -gt 350) {
                $oversizedDart.Add("$rel ($($lines.Count) LOC)")
            }
            if (($lines -join "`n") -match '//\s*ignore(_for_file)?:') {
                $dartIgnoreHits.Add($rel)
            }
        }
        Add-Check 'Dart ui/lib LOC <= 350' ($oversizedDart.Count -eq 0) $(
            if ($oversizedDart.Count -eq 0) { 'All hand-written Dart files <= 350 LOC' } else { "$($oversizedDart.Count) oversized file(s)" }
        )
        Add-Check 'Zero Dart // ignore:' ($dartIgnoreHits.Count -eq 0) $(
            if ($dartIgnoreHits.Count -eq 0) { 'Zero Dart ignore directives' } else { "$($dartIgnoreHits.Count) file(s) contain // ignore:" }
        )
    }
}

function Test-BuildGates {
    param([int]$TargetPhase)

    Push-Location $repoRoot
    try {
        $buildArgs = @('build', 'Intochat.OS.slnx', '-c', 'Release', '--nologo', '-p:IntoChatOSNightly=false')
        if ($TargetPhase -ge 1) {
            $buildArgs += @('-p:TreatWarningsAsErrors=true', '-p:EnforceCodeStyleInBuild=true')
        }
        & dotnet @buildArgs | Out-Null
        Add-Check 'dotnet build Intochat.OS.slnx' ($LASTEXITCODE -eq 0) "Exit $LASTEXITCODE"
    } finally {
        Pop-Location
    }

    Push-Location (Join-Path $repoRoot 'ui')
    try {
        & dart analyze --fatal-infos | Out-Null
        Add-Check 'dart analyze --fatal-infos' ($LASTEXITCODE -eq 0) "Exit $LASTEXITCODE"
    } finally {
        Pop-Location
    }
}

Write-Host "Running IntoChat OS Phase $Phase gate verification (SkipBuilds=$($SkipBuilds.IsPresent))..." -ForegroundColor Cyan

Test-Phase0Gates

if ($Phase -ge 1) {
    Test-StaticHygieneGates -TargetPhase $Phase
}

if (-not $SkipBuilds) {
    Test-BuildGates -TargetPhase $Phase
}

if ($failures.Count -gt 0) {
    Write-Host "`nGate verification failed ($($failures.Count) issue(s))." -ForegroundColor Red
    exit 1
}

Write-Host "`nAll Phase $Phase gates passed." -ForegroundColor Green
exit 0
