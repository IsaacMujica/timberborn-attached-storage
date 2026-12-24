#requires -Version 7.0
# Stages a copy of a mod folder with its safe-removal DLL and a new version number. The source folder is not touched.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ModFolder,
    [ValidateSet('TimberbornAttachedStorage')][string]$Name = 'TimberbornAttachedStorage',
    [Parameter(Mandatory)][version]$Version
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$build = Join-Path (Split-Path -Parent $PSScriptRoot) '.build'
$dll = (Resolve-Path -LiteralPath (Join-Path $build "dlls/$Name.SafeRemoval.dll")).Path
$source = (Resolve-Path -LiteralPath $ModFolder).Path
$target = Join-Path $build "staging/$Name"
if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
$null = New-Item -ItemType Directory -Force -Path $target
Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse
Copy-Item -LiteralPath $dll -Destination $target
$manifestPath = Join-Path $target 'manifest.json'
$text = Get-Content -LiteralPath $manifestPath -Raw
$old = [version]($text | ConvertFrom-Json).Version
if ($Version -le $old) { throw "Version $Version is not newer than $old." }
Set-Content -LiteralPath $manifestPath -Encoding utf8 -NoNewline -Value ($text -replace '("Version"\s*:\s*")[^"]+"', "`${1}$Version`"")
"Staged $target ($old -> $Version)"
