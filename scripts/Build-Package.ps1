#requires -Version 7.0
# Builds the mod offline against the installed game and stages it in staging/ (never the Mods folder).
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$GamePath,
    [string]$HarmonyPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$name = 'TimberbornAttachedStorage'
$project = Join-Path $root "$name.csproj"
$game = (Resolve-Path -LiteralPath $GamePath).Path
$managed = (Resolve-Path -LiteralPath (Join-Path $game 'Timberborn_Data/Managed')).Path
$gameVersion = (Get-Content -LiteralPath (Join-Path $game 'Timberborn_Data/StreamingAssets/VersionNumbers.json') -Raw | ConvertFrom-Json).CurrentVersion
if (!$HarmonyPath) {
    $HarmonyPath = Join-Path (Split-Path -Parent (Split-Path -Parent $game)) 'workshop/content/1062090/3284904751'
}
$harmony = (Resolve-Path -LiteralPath $HarmonyPath).Path
$harmonyManifest = Get-Content -LiteralPath (Join-Path $harmony 'manifest.json') -Raw | ConvertFrom-Json
if ($harmonyManifest.Id -ne 'Harmony' -or [version]$harmonyManifest.Version -lt [version]'2.4.1') {
    throw 'Build requires Harmony 2.4.1 or later.'
}

$run = Join-Path $root ".build/$([guid]::NewGuid().ToString('N'))"
$compiled = Join-Path $run 'compiled'
$nugetConfig = Join-Path $run 'NuGet.Config'
$null = New-Item -ItemType Directory -Path $run
Set-Content -LiteralPath $nugetConfig -Encoding utf8 -Value '<configuration><packageSources><clear /></packageSources></configuration>'
$dotnet = (Get-Command dotnet.exe -CommandType Application -ErrorAction Stop).Source
$projectArgs = @($project, '--artifacts-path', (Join-Path $run 'dotnet'), "-p:TimberbornManagedDirectory=$managed", "-p:TimberbornHarmonyDirectory=$harmony")
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
& $dotnet restore @projectArgs --configfile $nugetConfig -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw "Offline restore failed ($LASTEXITCODE)" }
& $dotnet build @projectArgs --no-restore --configuration Release --output $compiled
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
# The shared safe removal, unchanged from the Building Kit. Its DLL name must stay: saves hold the buildings under it.
$removalArgs = @((Join-Path $root 'removal/SafeRemoval.csproj'), '--artifacts-path', (Join-Path $run 'removal'),
    "-p:TimberbornManagedDirectory=$managed", "-p:AssemblyName=$name.SafeRemoval", "-p:DebugType=none", "-p:StandInMap=$(Join-Path $root 'removal/standins.txt')")
& $dotnet restore @removalArgs --configfile $nugetConfig -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw "Offline restore of the safe removal failed ($LASTEXITCODE)" }
& $dotnet build @removalArgs --no-restore --configuration Release --output (Join-Path $run 'removal-compiled')
if ($LASTEXITCODE -ne 0) { throw "Build of the safe removal failed ($LASTEXITCODE)" }

$package = Join-Path $root "staging/$name"
if (Test-Path -LiteralPath $package) { Remove-Item -LiteralPath $package -Recurse -Force }
$null = New-Item -ItemType Directory -Path $package
Copy-Item -Path (Join-Path $root 'mod/*') -Destination $package -Recurse
$dll = Join-Path $package "$name.dll"
Copy-Item -LiteralPath (Join-Path $compiled "$name.dll") -Destination $dll
Copy-Item -LiteralPath (Join-Path $run "removal-compiled/$name.SafeRemoval.dll") -Destination $package

# Offline checks: manifest fields and versions against the installed game.
$manifest = Get-Content -LiteralPath (Join-Path $package 'manifest.json') -Raw | ConvertFrom-Json -AsHashtable
foreach ($key in 'Name', 'Version', 'Id', 'MinimumGameVersion', 'Description', 'RequiredMods', 'OptionalMods') {
    if (-not $manifest.Contains($key)) { throw "Missing manifest field: $key" }
}
if ([version]$manifest.Version -ne [Reflection.AssemblyName]::GetAssemblyName($dll).Version) { throw 'Assembly and manifest versions differ.' }
if ([version]$gameVersion -lt [version]$manifest.MinimumGameVersion) { throw "Installed game $gameVersion is older than MinimumGameVersion." }

# Every building must flip with F like stock flippable buildings.
$notFlippable = Get-ChildItem -LiteralPath (Join-Path $package 'Buildings') -Recurse -Filter '*.blueprint.json' |
    Where-Object { (Get-Content -LiteralPath $_.FullName -Raw) -notmatch '"Flippable"\s*:\s*true' }
if ($notFlippable) { throw "Not flippable: $($notFlippable.Name -join ', ')" }

# The game's model reader takes only zlib's default level: a file that starts with anything but 78 9C stops the load.
$unreadable = Get-ChildItem -LiteralPath $package -Recurse -Filter '*.timbermesh' | Where-Object {
    $b = [IO.File]::ReadAllBytes($_.FullName); $b.Length -lt 2 -or $b[0] -ne 0x78 -or $b[1] -ne 0x9C }
if ($unreadable) { throw "Models the game can't read: $($unreadable.Name -join ', ')" }

"Staged $package (game $gameVersion)"


