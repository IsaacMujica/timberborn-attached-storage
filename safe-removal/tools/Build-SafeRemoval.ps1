#requires -Version 7.0
# Builds the safe-removal DLL into .build/dlls and runs the rewrite test on the given saves. Offline; writes nothing to the game or Mods folder.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$GamePath,
    [string[]]$TestSaves = @(),
    [string]$Version = '1.0.0.0'
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$managed = (Resolve-Path -LiteralPath (Join-Path $GamePath 'Timberborn_Data/Managed')).Path
$build = Join-Path $root '.build'
$dlls = Join-Path $build 'dlls'
$null = New-Item -ItemType Directory -Force -Path $dlls
$nugetConfig = Join-Path $build 'NuGet.Config'
Set-Content -LiteralPath $nugetConfig -Encoding utf8 -Value '<configuration><packageSources><clear /></packageSources></configuration>'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

function Invoke-Build([string]$Project, [string]$Name, [string[]]$Extra) {
    $common = @($Project, '--artifacts-path', (Join-Path $build $Name), "-p:TimberbornManagedDirectory=$managed") + $Extra
    & dotnet restore @common --configfile $nugetConfig -p:NuGetAudit=false | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Restore failed: $Name" }
    & dotnet build @common --no-restore --configuration Release --output (Join-Path $build "$Name/out") | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $Name" }
}

$assemblies = @{ Storage = 'TimberbornAttachedStorage' }
foreach ($mod in $assemblies.Keys) {
    $name = "$($assemblies[$mod]).SafeRemoval"
    Invoke-Build (Join-Path $root 'SafeRemoval.csproj') $name @("-p:AssemblyName=$name", "-p:Version=$Version", "-p:StandInMap=$(Join-Path $root "maps/$mod.txt")")
    Copy-Item -LiteralPath (Join-Path $build "$name/out/$name.dll") -Destination $dlls
}
if ($TestSaves) {
    Invoke-Build (Join-Path $root 'tests/SafeRemoval.Tests.csproj') 'tests' @()
    & dotnet (Join-Path $build 'tests/out/SafeRemoval.Tests.dll') $managed (Join-Path $root 'maps') @TestSaves | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Rewrite test failed' }
}
Get-ChildItem -LiteralPath $dlls | Select-Object -ExpandProperty FullName
