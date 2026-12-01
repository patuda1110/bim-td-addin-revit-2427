[CmdletBinding()]
param(
    [ValidateRange(2022,2027)][int]$Year = 2023,
    [ValidateSet('auto','net48','net8.0-windows','net10.0-windows')][string]$Runtime = 'auto',
    [Parameter(Mandatory=$true)][string]$Destination,
    [switch]$IncludeMcp,
    [ValidatePattern('^[A-F0-9]{64}$')][string]$SupportSha256
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$destinationRoot = [IO.Path]::GetFullPath($Destination)
if (Test-Path -LiteralPath $destinationRoot) { throw 'Destination already exists. Choose a new folder.' }
if ($Runtime -eq 'auto') {
    $yearDirectory = Join-Path $root "bin\$Year"
    $builds = @(if (Test-Path -LiteralPath $yearDirectory) {
        Get-ChildItem -LiteralPath $yearDirectory -Directory | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'build-info.json') }
    })
    if ($builds.Count -ne 1) { throw 'Build the requested Revit year first, or specify Runtime when multiple builds exist.' }
    $Runtime = $builds[0].Name
}
$buildDirectory = Join-Path $root "bin\$Year\$Runtime"
$metadata = Join-Path $buildDirectory 'build-info.json'
$build = Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json
if ($build.product -ne 'BIM TD' -or $build.year -ne $Year -or $build.runtime -ne $Runtime) { throw 'Build metadata does not match the requested package.' }
if ([int]$build.packageFormatVersion -ne 1) { throw 'Rebuild both engine and loader using Build.ps1 without EngineOnly before exporting this package.' }
function Get-VerifiedBinary([string]$RelativePath, [string]$ExpectedHash, [string]$Subdirectory, [string]$AssemblyPattern) {
    if ([string]::IsNullOrWhiteSpace($RelativePath)) { throw 'Missing binary path in build metadata.' }
    $binary = [IO.Path]::GetFullPath((Join-Path $buildDirectory $RelativePath))
    $allowedRoot = [IO.Path]::GetFullPath((Join-Path $buildDirectory $Subdirectory)).TrimEnd('\') + '\'
    if (-not $binary.StartsWith($allowedRoot, [StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $binary -PathType Leaf)) { throw 'Binary path is invalid or missing.' }
    if ($ExpectedHash -notmatch '^[A-Fa-f0-9]{64}$' -or (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash -ne $ExpectedHash) { throw 'Binary checksum does not match build metadata.' }
    if ([Reflection.AssemblyName]::GetAssemblyName($binary).Name -notmatch $AssemblyPattern) { throw 'Binary assembly identity is invalid.' }
    return $binary
}
$engine = Get-VerifiedBinary ([string]$build.assemblyFile) ([string]$build.sha256) 'revisions' '^BimTd\.Revit\.R[a-f0-9]{32}$'
$loader = Get-VerifiedBinary ([string]$build.loaderFile) ([string]$build.loaderSha256) 'loader' '^BimTd\.Loader$'
$requiredFiles = @('scripts\Install.ps1', 'scripts\Uninstall.ps1')
if ($IncludeMcp) { $requiredFiles += @('server\main.mjs', 'package.json', 'scripts\Configure-Desktop.mjs', 'installer\KET-NOI-MCP.cmd', 'installer\KET-NOI-MCP.txt') }
foreach ($file in $requiredFiles) {
    if (-not (Test-Path -LiteralPath (Join-Path $root $file) -PathType Leaf)) { throw "Package file is missing: $file" }
}
New-Item -ItemType Directory -Path $destinationRoot | Out-Null
$targetBuild = Join-Path $destinationRoot "bin\$Year\$Runtime"
foreach ($entry in @(@($engine, [string]$build.assemblyFile), @($loader, [string]$build.loaderFile))) {
    $target = Join-Path $targetBuild $entry[1]
    New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
    Copy-Item -LiteralPath $entry[0] -Destination $target
}
Copy-Item -LiteralPath $metadata -Destination (Join-Path $targetBuild 'build-info.json')
$targetScripts = Join-Path $destinationRoot 'scripts'
New-Item -ItemType Directory -Path $targetScripts | Out-Null
foreach ($name in @('Install.ps1','Uninstall.ps1')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $targetScripts
}
if ($IncludeMcp) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Configure-Desktop.mjs') -Destination $targetScripts
    Copy-Item -LiteralPath (Join-Path $root 'installer\KET-NOI-MCP.txt') -Destination $destinationRoot
    $launcher = [IO.File]::ReadAllText((Join-Path $root 'installer\KET-NOI-MCP.cmd')) -replace '\r?\n',"`r`n"
    [IO.File]::WriteAllText((Join-Path $destinationRoot 'KET-NOI-MCP.cmd'), $launcher, [Text.UTF8Encoding]::new($false))
    Copy-Item -LiteralPath (Join-Path $root 'server') -Destination $destinationRoot -Recurse
    Copy-Item -LiteralPath (Join-Path $root 'package.json') -Destination $destinationRoot
    if (Test-Path -LiteralPath (Join-Path $root 'data')) { Copy-Item -LiteralPath (Join-Path $root 'data') -Destination $destinationRoot -Recurse }
}
$metadataFields = [ordered]@{product='BIM TD'; packageFormatVersion=1; year=$Year; runtime=$Runtime; mcpIncluded=[bool]$IncludeMcp}
if ($SupportSha256) { $metadataFields.supportSha256 = $SupportSha256 }
$marker = $metadataFields | ConvertTo-Json
[IO.File]::WriteAllText((Join-Path $destinationRoot 'BIMTD.package.json'), $marker, [Text.UTF8Encoding]::new($false))
$codexOption = if ($IncludeMcp) { ' Run KET-NOI-MCP.cmd to configure Claude Desktop or Codex Desktop. See KET-NOI-MCP.txt. Standalone folder exports require Node.js >=22 on PATH when node\node.exe is absent.' } else { ' This package does not include the MCP server.' }
@"
bimTD - Revit $Year / $Runtime

Keep this folder in a permanent location writable by your Windows user.
Close Revit before installation. Open PowerShell in this folder and run:
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Install.ps1 -Year $Year -Runtime $Runtime -WhatIf
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Install.ps1 -Year $Year -Runtime $Runtime

Local tools do not need Node.js, Codex, or an MCP connection.$codexOption
Keep the entire bin folder and BIMTD.package.json together; do not move the folder after installation.
Start Revit and allow bimTD to load if prompted.

To unregister, close Revit and run:
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\Uninstall.ps1 -Year $Year

This package is built for the Revit year/runtime above. Other versions require their own build.
Compilation and packaging checks do not replace testing on the destination Revit installation.
"@ | Set-Content -LiteralPath (Join-Path $destinationRoot 'INSTALL.txt') -Encoding UTF8
Write-Output "Exported bimTD: $destinationRoot (MCP included: $([bool]$IncludeMcp))"
