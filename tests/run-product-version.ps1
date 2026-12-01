#requires -Version 5.1
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$name = 'bimtd-version-test-' + [guid]::NewGuid().ToString('N')
$fixture = [IO.Directory]::CreateDirectory((Join-Path $temp $name)).FullName
$utf8 = [Text.UTF8Encoding]::new($false)
$jobs = @()
try {
    foreach ($dir in 'src/Addin', 'src/Core', 'src/Loader', 'server', 'installer', 'scripts') {
        [void][IO.Directory]::CreateDirectory((Join-Path $fixture $dir))
    }
    foreach ($path in 'package.json', 'scripts/Build.ps1', 'scripts/Export-Package.ps1',
            'scripts/Install.ps1', 'scripts/Uninstall.ps1', 'installer/Pack-MultiSetup.ps1',
            'installer/KnownPackageFiles.txt', 'installer/KET-NOI-MCP.txt', 'installer/KET-NOI-MCP.cmd', 'scripts/Configure-Desktop.mjs', 'src/Addin/Engine.cs', 'src/Core/Contracts.cs',
            'src/Loader/App.cs', 'src/BimTd.Revit.csproj', 'server/main.mjs', 'installer/MultiSetup.cs',
            'src/Addin/ProductVersion.cs', 'scripts/Get-SupportFingerprint.ps1', 'scripts/Get-ProductVersion.ps1') {
        Copy-Item -LiteralPath (Join-Path $project $path) -Destination (Join-Path $fixture $path)
    }
    $tool = Join-Path $fixture 'scripts/Get-ProductVersion.ps1'
    $first = & $tool -Details
    $engine = Join-Path $fixture 'src/Addin/Engine.cs'
    [IO.File]::WriteAllText($engine, [IO.File]::ReadAllText($engine).Replace("`r`n", "`n"), $utf8)
    [IO.File]::WriteAllText((Join-Path $fixture 'README.md'), 'Docs-only edit', $utf8)
    if ((& $tool -CheckOnly) -cne $first.Version) { throw 'A documentation or line-ending change allocated another version.' }
    [IO.File]::AppendAllText($engine, "`n// additional product behavior", $utf8)
    try {
        & $tool -CheckOnly
        throw 'CheckOnly accepted a stale reservation.'
    } catch { if ($_.Exception.Message -notlike 'Product sources changed.*') { throw } }
    $jobs = @(1..3 | ForEach-Object { Start-Job -ArgumentList $tool -ScriptBlock { param($Tool) & $Tool } })
    $results = @($jobs | Wait-Job | Receive-Job -ErrorAction Stop)
    $next = & $tool -CheckOnly -Details
    if ($results.Count -ne 3 -or @($results | Where-Object { $_ -cne $next.Version }).Count -ne 0) {
        throw 'Concurrent reservations disagreed.'
    }
    if ([version]::Parse($next.Version).Build -ne [version]::Parse($first.Version).Build + 1 -or
        $next.SourceSha256 -ceq $first.SourceSha256 -or [DateTimeOffset]$next.ReservedUtc -le [DateTimeOffset]$first.ReservedUtc) {
        throw 'The next product revision or its timestamp did not advance exactly once.'
    }
    $added = Join-Path $fixture 'src/Addin/Added.cs'
    [IO.File]::WriteAllText($added, 'class Added {}', $utf8)
    $third = & $tool -Details
    if ([version]::Parse($third.Version).Build -ne [version]::Parse($next.Version).Build + 1) { throw 'New product source files were missed.' }
    [IO.File]::Delete($added)
    $fourth = & $tool -Details
    if ($fourth.SourceSha256 -cne $next.SourceSha256 -or [version]$fourth.Version -le [version]$third.Version) { throw 'A product revert went backwards.' }
    Write-Output 'PASS unchanged builds, docs-only edits, line endings, stale reservations, concurrent builds, additions and reverts.'
} finally {
    if ($jobs) { $jobs | Remove-Job -Force }
    if ([IO.Path]::GetDirectoryName($fixture).TrimEnd('\') -ine $temp.TrimEnd('\') -or [IO.Path]::GetFileName($fixture) -cne $name) {
        throw 'Unexpected test fixture directory.'
    }
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
