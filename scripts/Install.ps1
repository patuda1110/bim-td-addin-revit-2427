[CmdletBinding(SupportsShouldProcess=$true)]
param(
    [ValidateRange(2022,2027)][int]$Year = 2023,
    [ValidateSet('auto','net48','net8.0-windows','net10.0-windows')][string]$Runtime = 'auto',
    [switch]$ConfigureCodex,
    [switch]$ReplacePreviousBridge
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if ($Runtime -eq 'auto') {
    $yearDir = Join-Path $root "bin\$Year"
    $builds = @(if (Test-Path -LiteralPath $yearDir) { Get-ChildItem -LiteralPath $yearDir -Directory | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'build-info.json') } })
    if ($builds.Count -ne 1) { throw "Can build dung Revit $Year truoc; neu co nhieu runtime thi truyen -Runtime ro rang." }
    $Runtime = $builds[0].Name
}
$buildDirectory = Join-Path $root "bin\$Year\$Runtime"
$buildFile = Join-Path $buildDirectory 'build-info.json'
if (-not (Test-Path -LiteralPath $buildFile)) { throw "Chua build BIM TD cho Revit $Year / $Runtime. Chay Build.ps1 voi API dung phien ban truoc." }
$build = Get-Content -LiteralPath $buildFile -Raw | ConvertFrom-Json
$assemblyFile = if ($build.assemblyFile) { [string]$build.assemblyFile } else { 'BimTd.Revit.dll' }
$dll = [IO.Path]::GetFullPath((Join-Path $buildDirectory $assemblyFile))
if (-not $dll.StartsWith(([IO.Path]::GetFullPath($buildDirectory).TrimEnd('\')+'\'),[StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $dll)) { throw 'Assembly path khong hop le hoac thieu DLL.' }
$sha = [Security.Cryptography.SHA256]::Create()
$dllStream = [IO.File]::OpenRead($dll)
try { $actualHash = [BitConverter]::ToString($sha.ComputeHash($dllStream)).Replace('-','') }
finally { $dllStream.Dispose(); $sha.Dispose() }
if ($build.year -ne $Year -or $build.runtime -ne $Runtime -or $actualHash -ne $build.sha256) { throw 'Build metadata/hash khong khop. Dung cai dat.' }
$assembly = [Reflection.AssemblyName]::GetAssemblyName($dll)
if ($assembly.Name -notmatch '^BimTd\.Revit\.R[a-f0-9]{32}$') { throw 'A reload-compatible BIM TD engine build is required.' }
$loader = [IO.Path]::GetFullPath((Join-Path $buildDirectory ([string]$build.loaderFile)))
if (-not $loader.StartsWith(([IO.Path]::GetFullPath($buildDirectory).TrimEnd('\')+'\loader\'),[StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $loader)) { throw 'The BIM TD loader path is invalid or missing.' }
$loaderSha = [Security.Cryptography.SHA256]::Create()
$loaderStream = [IO.File]::OpenRead($loader)
try { $actualLoaderHash = [BitConverter]::ToString($loaderSha.ComputeHash($loaderStream)).Replace('-','') }
finally { $loaderStream.Dispose(); $loaderSha.Dispose() }
if ($actualLoaderHash -ne $build.loaderSha256 -or [Reflection.AssemblyName]::GetAssemblyName($loader).Name -ne 'BimTd.Loader') { throw 'The BIM TD loader checksum or assembly identity does not match.' }
$addinDir = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$Year"
$manifest = Join-Path $addinDir 'BIMTD.Revit.addin'
$vendorId = 'BMTD'
$id = 'd5ddba02-6966-4e40-bc43-7d1bb8ba8a2c'
if (Test-Path -LiteralPath $manifest) {
    [xml]$prior = Get-Content -LiteralPath $manifest -Raw
    if ($prior.RevitAddIns.AddIn.AddInId -ne $id) { throw 'Manifest BIMTD.Revit.addin hien tai khong thuoc goi nay; khong ghi de.' }
}
$escapedDll = [Security.SecurityElement]::Escape($loader)
$xml = @"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>BIM TD</Name>
    <Assembly>$escapedDll</Assembly>
    <AddInId>$id</AddInId>
    <FullClassName>BimTd.Loader.App</FullClassName>
    <VendorId>$vendorId</VendorId>
    <VendorDescription>BIM TD - Local Revit MCP</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
[xml]$validate = $xml
$configHome = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
$configPath = Join-Path $configHome 'config.toml'
$server = Join-Path $root 'server\main.mjs'
if ($ConfigureCodex) {
    if (-not (Test-Path -LiteralPath $server)) { throw 'MCP server is not included in this package. Use an MCP-enabled package to configure Codex.' }
    $node = (Get-Command node.exe -ErrorAction Stop).Source
    $nodeMajor = [int]((& $node --version) -replace '^v(\d+).*','$1')
    if ($LASTEXITCODE -ne 0 -or $nodeMajor -lt 22) { throw 'Node.js >=22 is required to configure MCP.' }
    $codex = (Get-Command codex.cmd -ErrorAction Stop).Source
}
$oldManifest = Join-Path $addinDir 'RvtMcp.R23.addin'
$hasOldManifest = $ReplacePreviousBridge -and $Year -eq 2023 -and (Test-Path -LiteralPath $oldManifest)
if ($hasOldManifest) {
    [xml]$oldXml = Get-Content -LiteralPath $oldManifest -Raw
    if (($oldXml.RevitAddIns.AddIn.AddInId -replace '[{}]','') -ne '43bec7a5-3c7d-4547-9b4a-80b7914d6258') { throw 'Manifest cu khong dung goi da cai truoc do; khong vo hieu hoa.' }
}
Write-Output "Add-in : $manifest -> $loader"
Write-Output "Engine : $dll"
Write-Output "Tab    : BIM TD | Connect/Disconnect MCP | Status | Reload (three stacked buttons)"
if ($ConfigureCodex) { Write-Output "Codex  : $configPath; add bim-td-revit -> $node $server" }
if ($hasOldManifest) { Write-Output "Old    : disable $oldManifest (backup first)" }
if (-not $PSCmdlet.ShouldProcess($root, "Install BIM TD Revit $Year and requested Codex registration")) { return }

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$backup = Join-Path $root "backups\install-$stamp"
New-Item -ItemType Directory -Path $backup -Force | Out-Null
$privateAcl = New-Object Security.AccessControl.DirectorySecurity
$privateAcl.SetAccessRuleProtection($true,$false)
$currentIdentity = [Security.Principal.WindowsIdentity]::GetCurrent()
try { $ownerSid = $currentIdentity.User } finally { $currentIdentity.Dispose() }
$privateAcl.SetOwner($ownerSid)
foreach ($sid in @($ownerSid,(New-Object Security.Principal.SecurityIdentifier 'S-1-5-18'),(New-Object Security.Principal.SecurityIdentifier 'S-1-5-32-544'))) {
    $rule = New-Object Security.AccessControl.FileSystemAccessRule($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow')
    $privateAcl.AddAccessRule($rule)
}
([IO.DirectoryInfo]$backup).SetAccessControl($privateAcl)
New-Item -ItemType Directory -Path $addinDir -Force | Out-Null
$hadManifest = Test-Path -LiteralPath $manifest
$hadConfig = Test-Path -LiteralPath $configPath
if ($hadManifest) { Copy-Item -LiteralPath $manifest -Destination (Join-Path $backup 'BIMTD.Revit.addin') }
if ($ConfigureCodex -and $hadConfig) { Copy-Item -LiteralPath $configPath -Destination (Join-Path $backup 'config.toml') }
if ($hasOldManifest) { Copy-Item -LiteralPath $oldManifest -Destination (Join-Path $backup 'RvtMcp.R23.addin') }
$oldDisabled = "$oldManifest.bimtd-disabled-$stamp"
try {
    [IO.File]::WriteAllText($manifest, $xml, (New-Object Text.UTF8Encoding $false))
    if ($ConfigureCodex) {
        & $codex mcp add bim-td-revit -- $node $server
        if ($LASTEXITCODE -ne 0) { throw 'Khong dang ky duoc MCP trong Codex.' }
        $registered = & $codex mcp get bim-td-revit --json | ConvertFrom-Json
        if ($LASTEXITCODE -ne 0 -or $registered.transport.command -ne $node -or $registered.transport.args[0] -ne $server) { throw 'Codex verification failed.' }
        if ($ReplacePreviousBridge) {
            $entries = & $codex mcp list --json | ConvertFrom-Json
            if ($LASTEXITCODE -ne 0) { throw 'Khong doc duoc danh muc MCP Codex.' }
            $old = $entries | Where-Object { $_.name -eq 'rvt-mcp' }
            if ($old) {
                if ($old.transport.command -notlike '*\Bimwright\rvt-mcp\server\current\rvt-mcp.exe') { throw 'rvt-mcp khong dung duong dan da cai truoc; khong thay the.' }
                & $codex mcp remove rvt-mcp
                if ($LASTEXITCODE -ne 0) { throw 'Khong go duoc dang ky rvt-mcp cu.' }
            }
        }
    }
    if ($hasOldManifest) { Move-Item -LiteralPath $oldManifest -Destination $oldDisabled }
    Write-Output "Installed BIM TD for Revit $Year. Backup: $backup"
    if (Get-Process -Name Revit -ErrorAction SilentlyContinue) { Write-Warning 'Revit dang chay: luu cong viec va khoi dong lai de nap add-in moi. Khong tu dong dong Revit.' }
    if ($ConfigureCodex) {
        Write-Output 'Start Revit, open BIM TD, click Connect MCP, then reload the Codex connection.'
    } else {
        Write-Output 'Start Revit and use local BIM TD tools. No MCP connection or Codex setup is required.'
    }
} catch {
    if ($hadManifest) { Copy-Item -LiteralPath (Join-Path $backup 'BIMTD.Revit.addin') -Destination $manifest -Force }
    elseif (Test-Path -LiteralPath $manifest) { Remove-Item -LiteralPath $manifest -Force }
    if ($ConfigureCodex -and $hadConfig) { Copy-Item -LiteralPath (Join-Path $backup 'config.toml') -Destination $configPath -Force }
    elseif ($ConfigureCodex -and (Test-Path -LiteralPath $configPath)) { Remove-Item -LiteralPath $configPath -Force }
    if (Test-Path -LiteralPath $oldDisabled) { Move-Item -LiteralPath $oldDisabled -Destination $oldManifest }
    throw
}
