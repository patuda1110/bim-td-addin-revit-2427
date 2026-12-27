#requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Local')]
param([string]$BuildTools = (Join-Path $env:LOCALAPPDATA 'BIM TD\BuildTools'),
      [string]$Cache = (Join-Path $env:LOCALAPPDATA 'BIM TD\ReleaseBuilds'),
      [Parameter(ParameterSetName='Local')][switch]$PrepareOnly,
      [Parameter(ParameterSetName='Commit',Mandatory=$true)][switch]$CommitUpdate,
      [Parameter(ParameterSetName='Publish',Mandatory=$true)][switch]$Release)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$commit = git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE -or $commit -cnotmatch '^[0-9a-f]{40}$') { throw 'Cannot identify the release commit.' }
$branch = git -C $root branch --show-current
$changes = git -C $root status --porcelain
if ($LASTEXITCODE -or $branch -cne 'main' -or $changes) { throw 'Commit the intended files and ProductVersion.cs on main first.' }
$version = & (Join-Path $PSScriptRoot 'Get-ProductVersion.ps1') -CheckOnly
$work = [IO.Directory]::CreateDirectory((Join-Path $Cache $commit)).FullName
$lock = [IO.File]::Open((Join-Path $work 'release.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
$oldNuget = $env:NUGET_PACKAGES
$oldAudit = $env:NuGetAudit
$oldPython = $env:PYTHON
try {
    $source = Join-Path $work 'source'
    $releaseDir = Join-Path $work 'release'
    $installer = Join-Path $source 'installer\bimTD-Revit-2024-2027.exe'
    $receipt = Join-Path $work 'verified-installer.sha256'
    if (!(Test-Path -LiteralPath $receipt)) {
        # Use only tracked files from the exact revision that will be published.
        $zip = Join-Path $work 'source.zip'
        git -C $root archive --format=zip -o $zip $commit
        if ($LASTEXITCODE) { throw 'Could not export the release commit.' }
        Expand-Archive -LiteralPath $zip -DestinationPath $source -Force
        $env:NUGET_PACKAGES = (Get-Item -LiteralPath (Join-Path $BuildTools 'NuGetCache')).FullName
        $env:NuGetAudit = 'false'
        $nodeDir = Join-Path $source 'PortableNode'
        [void][IO.Directory]::CreateDirectory($nodeDir)
        foreach ($name in 'node.exe','LICENSE') {
            Copy-Item -LiteralPath (Join-Path $BuildTools "PortableNode\$name") -Destination $nodeDir -Force
        }
        Push-Location $source
        try {
            foreach ($target in '2023/net48','2024/net48','2025/net8.0-windows','2025/net10.0-windows','2026/net8.0-windows','2026/net10.0-windows','2027/net10.0-windows') {
                $year,$runtime = $target.Split('/')
                $refs = Join-Path $BuildTools "References\$year"
                $options = @{Year=[int]$year; Runtime=$runtime; ReleaseVersion=$version}
                if (Test-Path -LiteralPath $refs -PathType Container) { $options.RevitPath = $refs }
                & .\scripts\Build.ps1 @options
            }
            if (!$env:PYTHON) {
                $localPython = Join-Path $env:LOCALAPPDATA 'Python\pythoncore-3.14-64\python.exe'
                if (Test-Path -LiteralPath $localPython) { $env:PYTHON = $localPython }
            }
            & .\scripts\Build-McpServer.ps1 -Toolchain (Join-Path $BuildTools 'SeaNode')
            & (Join-Path $nodeDir 'node.exe') --test 'tests/*.test.mjs'
            if ($LASTEXITCODE) { throw 'The product test suite failed.' }
            & .\installer\Pack-MultiSetup.ps1 -VerifiedBuildCache $Cache
            # The installer tests isolate Windows profile variables in their own process.
            & "$PSHOME\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File .\installer\Verify-MultiSetup.ps1
            if ($LASTEXITCODE) { throw 'Installer verification failed.' }
            & .\scripts\Pack-McpSetup.ps1
            $mcpHash=(Get-FileHash -LiteralPath (Join-Path $source 'installer\bimTD-MCP-Setup.exe')).Hash
            $support = & .\scripts\Get-SupportFingerprint.ps1
            & .\scripts\New-InternetRelease.ps1 -BuildRoot (Join-Path $source bin) -Destination $releaseDir -SourceCommit $commit -McpSetupSha256 $mcpHash -SetupSha256 (Get-FileHash -LiteralPath $installer).Hash -SupportSha256 $support
        } finally { Pop-Location }
        $uninstallHash = (Get-FileHash -LiteralPath (Join-Path (Split-Path $installer) 'uninstall.exe')).Hash
        [IO.File]::WriteAllText((Join-Path $work 'verified-uninstall.sha256'), $uninstallHash, [Text.Encoding]::ASCII)
        $hash = (Get-FileHash -LiteralPath $installer).Hash
        [IO.File]::WriteAllText("$receipt.tmp", $hash, [Text.Encoding]::ASCII)
        [IO.File]::Move("$receipt.tmp", $receipt)
    }
    $digest = [IO.File]::ReadAllText($receipt).Trim()
    if ($digest -cnotmatch '^[0-9A-F]{64}$' -or (Get-FileHash -LiteralPath $installer).Hash -cne $digest) { throw 'Cached installer does not match its QA receipt.' }
    if ((git -C $root rev-parse HEAD) -cne $commit) { throw 'The checkout moved during the build. Retry from the intended commit.' }
    $publish = @{SourceCheckout=$root; ReleaseDirectory=$releaseDir; BootstrapInstaller=$installer; BootstrapSha256=$digest; UninstallSha256=[IO.File]::ReadAllText((Join-Path $work 'verified-uninstall.sha256')).Trim()}
    & (Join-Path $PSScriptRoot 'Publish-GitHubRelease.ps1') @publish -VerifyOnly
    if ($CommitUpdate -or $Release) { & (Join-Path $PSScriptRoot 'Publish-GitHubRelease.ps1') @publish -CommitUpdate }
    if ($Release) { & (Join-Path $PSScriptRoot 'Publish-GitHubRelease.ps1') @publish -Release }
    Write-Output "bimTD $version | $commit | $installer"
} finally {
    $env:NUGET_PACKAGES = $oldNuget
    $env:NuGetAudit = $oldAudit
    $env:PYTHON = $oldPython
    $lock.Dispose()
}
