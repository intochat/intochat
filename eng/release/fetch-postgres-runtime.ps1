<#
.SYNOPSIS
    Downloads and strips a portable PostgreSQL 18 runtime for Windows desktop bundles.
#>
[CmdletBinding()]
param(
    [string]$OutputDir = 'artifacts/runtime-bin/win-x64/postgres',
    [string]$Version = '18.1-1'
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$targetBin = Join-Path $OutputDir 'bin\postgres.exe'
if (Test-Path -LiteralPath $targetBin) {
    Write-Host "Portable PostgreSQL already cached at $OutputDir"
    exit 0
}

$url = "https://get.enterprisedb.com/postgresql/postgresql-$Version-windows-x64-binaries.zip"
$tmpRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("intochat-pg-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$zipPath = Join-Path $tmpRoot 'pg.zip'
$extractDir = Join-Path $tmpRoot 'extracted'
New-Item -ItemType Directory -Path $tmpRoot -Force | Out-Null

try {
    Write-Host "Downloading portable PostgreSQL $Version from $url..."
    Invoke-WebRequest -Uri $url -OutFile $zipPath -UseBasicParsing
    Write-Host "Extracting portable PostgreSQL..."
    Expand-Archive -LiteralPath $zipPath -DestinationPath $extractDir -Force

    $pgsql = Join-Path $extractDir 'pgsql'
    if (!(Test-Path -LiteralPath (Join-Path $pgsql 'bin\postgres.exe'))) {
        throw "Unexpected archive layout: pgsql\bin\postgres.exe not found."
    }

    if (Test-Path -LiteralPath $OutputDir) { Remove-Item -Recurse -Force $OutputDir }
    New-Item -ItemType Directory -Path (Join-Path $OutputDir 'bin'), (Join-Path $OutputDir 'lib'), (Join-Path $OutputDir 'share') -Force | Out-Null

    # Copy minimal runtime binaries (postgres, initdb, pg_ctl + required DLLs)
    foreach ($file in @('postgres.exe', 'initdb.exe', 'pg_ctl.exe', 'pg_isready.exe')) {
        $src = Join-Path $pgsql "bin\$file"
        if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination (Join-Path $OutputDir 'bin') -Force }
    }
    Get-ChildItem -LiteralPath (Join-Path $pgsql 'bin') -Filter '*.dll' | Copy-Item -Destination (Join-Path $OutputDir 'bin') -Force
    Get-ChildItem -LiteralPath (Join-Path $pgsql 'lib') -Filter '*.dll' | Copy-Item -Destination (Join-Path $OutputDir 'lib') -Force
    Copy-Item -LiteralPath (Join-Path $pgsql 'share') -Destination $OutputDir -Recurse -Force

    Write-Host "Staged portable PostgreSQL $Version into $OutputDir"
}
finally {
    if (Test-Path -LiteralPath $tmpRoot) { Remove-Item -Recurse -Force $tmpRoot -ErrorAction SilentlyContinue }
}
