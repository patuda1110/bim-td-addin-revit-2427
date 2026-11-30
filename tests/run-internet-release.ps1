# Exercise the publisher against real build metadata using a disposable Windows key.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$BuildRoot)
$ErrorActionPreference = 'Stop'
$id = [Guid]::NewGuid().ToString('N')
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$testRoot = [IO.Path]::GetFullPath((Join-Path $tempRoot "bimtd-release-test-$id"))
$testContainer = "BIMTD-Release-Test-$id"
$project = Split-Path $PSScriptRoot -Parent
$utf8 = [Text.UTF8Encoding]::new($false)
$key = $null
try {
    $scriptDir = [IO.Directory]::CreateDirectory((Join-Path $testRoot 'scripts')).FullName
    $addin = [IO.Directory]::CreateDirectory((Join-Path $testRoot 'src\Addin')).FullName
    $publisher = Join-Path $scriptDir 'New-InternetRelease.ps1'
    $original = [IO.File]::ReadAllText((Join-Path $project 'scripts\New-InternetRelease.ps1'))
    if (-not $original.Contains("'BIMTD-Internet-Releases-v1'")) { throw 'Production container name changed. Update the test fixture.' }
    [IO.File]::WriteAllText($publisher, $original.Replace("'BIMTD-Internet-Releases-v1'", "'$testContainer'"), $utf8)
    $publicXml = & $publisher -InitializeSigningKey
    $settings = [Security.Cryptography.CspParameters]::new(24)
    $settings.KeyContainerName = $testContainer
    $settings.Flags = [Security.Cryptography.CspProviderFlags]::UseExistingKey
    $key = [Security.Cryptography.RSACryptoServiceProvider]::new($settings)
    $pin = Join-Path $addin 'UpdateTrust.cs'
    [IO.File]::WriteAllText($pin, ('const string PublicKey = "' + $publicXml + '";'), $utf8)
    $output = Join-Path $testRoot 'assets'
    & $publisher -BuildRoot $BuildRoot -Destination $output
    $latest = Join-Path $output 'latest.json'
    $first = [IO.File]::ReadAllText($latest)
    $envelope = $first | ConvertFrom-Json
    $bytes = [Convert]::FromBase64String($envelope.payload)
    $signature = [Convert]::FromBase64String($envelope.signature)
    $verifier = [Security.Cryptography.RSACryptoServiceProvider]::new()
    try {
        $verifier.PersistKeyInCsp = $false
        $verifier.FromXmlString($publicXml)
        if (-not $verifier.VerifyData($bytes, 'SHA256', $signature)) { throw 'Manifest signature is invalid.' }
    } finally { $verifier.Dispose() }
    $manifest = $utf8.GetString($bytes) | ConvertFrom-Json
    $variants = @('2024/net48','2025/net8.0-windows','2025/net10.0-windows','2026/net8.0-windows','2026/net10.0-windows','2027/net10.0-windows')
    if (Test-Path -LiteralPath (Join-Path $BuildRoot '2023\net48\build-info.json')) { $variants += '2023/net48' }
    $actual = @($manifest.builds | ForEach-Object { "$($_.year)/$($_.runtime)" })
    if ($manifest.format -ne 1 -or $manifest.product -cne 'BIM TD' -or (Compare-Object $variants $actual)) { throw 'Wrong manifest or variants.' }
    foreach ($build in $manifest.builds) {
        $source = [IO.File]::ReadAllText((Join-Path $BuildRoot "$($build.year)\$($build.runtime)\build-info.json")) | ConvertFrom-Json
        $asset = Join-Path $output "$($build.sha256).dll"
        if ($source.sha256 -ne $build.sha256 -or (Get-FileHash -LiteralPath $asset).Hash -cne $build.sha256) { throw 'Wrong asset bytes.' }
        if ($build.assemblyName -cne [Reflection.AssemblyName]::GetAssemblyName($asset).Name) { throw 'Wrong engine identity.' }
        if ([DateTimeOffset]$source.builtUtc -ne [DateTimeOffset]$build.builtUtc -or $build.version -cne $source.version -or $build.apiFileVersion -cne $source.apiFileVersion) { throw 'Wrong build metadata.' }
    }
    & $publisher -BuildRoot $BuildRoot -Destination $output
    if ([IO.File]::ReadAllText($latest) -cne $first) { throw 'Republishing identical inputs changed latest.json.' }
    [IO.File]::WriteAllBytes($asset, [byte[]]@(1,2,3))
    try {
        & $publisher -BuildRoot $BuildRoot -Destination $output
        throw 'The publisher accepted an invalid existing DLL.'
    } catch {
        if ($_.Exception.Message -notlike 'Existing release asset has different contents*') { throw }
    }
    if ([IO.File]::ReadAllText($latest) -cne $first) { throw 'A failed publish replaced latest.json.' }
    $wrongPin = $publicXml.Replace('<Exponent>AQAB</Exponent>','<Exponent>Aw==</Exponent>')
    [IO.File]::WriteAllText($pin, ('const string PublicKey = "' + $wrongPin + '";'), $utf8)
    try {
        & $publisher -InitializeSigningKey
        throw 'The publisher accepted a mismatched key.'
    } catch {
        if ($_.Exception.Message -notlike 'The release key does not match*') { throw }
    }
    Write-Output "Verified signature, $($variants.Count) variants, repeated publication, corrupt files and pinned-key enforcement."
} finally {
    if ($key) { $key.PersistKeyInCsp = $false; $key.Dispose() }
    if ([IO.Path]::GetDirectoryName($testRoot).TrimEnd('\') -ne $tempRoot.TrimEnd('\') -or [IO.Path]::GetFileName($testRoot) -cne "bimtd-release-test-$id") {
        throw 'Unexpected test directory.'
    }
    if (Test-Path -LiteralPath $testRoot) { Remove-Item -LiteralPath $testRoot -Recurse -Force }
}
