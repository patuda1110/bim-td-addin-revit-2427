# Build a local release directory. Upload the immutable DLLs before latest.json.
[CmdletBinding(DefaultParameterSetName='Release')]
param(
    [Parameter(ParameterSetName='Release')][string]$BuildRoot,
    [Parameter(ParameterSetName='Release')][string]$SourceCommit,
    [Parameter(ParameterSetName='Release')][string]$SetupSha256,
    [Parameter(ParameterSetName='Release')][string]$McpSetupSha256,
    [Parameter(ParameterSetName='Release')][string]$SupportSha256,
    [Parameter(ParameterSetName='Release',Mandatory=$true)][string]$Destination,
    [Parameter(ParameterSetName='Initialize',Mandatory=$true)][switch]$InitializeSigningKey
)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
if (-not $BuildRoot) { $BuildRoot = Join-Path $project 'bin' }
$trustFile = Join-Path $project 'src\Addin\UpdateTrust.cs'
$pinnedKey = $null
if (Test-Path -LiteralPath $trustFile -PathType Leaf) {
    $trustText = [IO.File]::ReadAllText($trustFile)
    $keyLiteral = [regex]::Match($trustText, 'const\s+string\s+PublicKey\s*=\s*"(<RSAKeyValue><Modulus>[A-Za-z0-9+/=]+</Modulus><Exponent>[A-Za-z0-9+/=]+</Exponent></RSAKeyValue>)"')
    if (-not $keyLiteral.Success) { throw "Cannot read the pinned RSA public key from $trustFile." }
    $pinnedKey = $keyLiteral.Groups[1].Value
} elseif (-not $InitializeSigningKey) {
    throw "The pinned public key is missing from $trustFile."
}

function Open-SigningKey {
    $settings = [Security.Cryptography.CspParameters]::new(24)
    $settings.KeyContainerName = 'BIMTD-Internet-Releases-v1'
    $settings.Flags = [Security.Cryptography.CspProviderFlags]::UseExistingKey
    try {
        return [Security.Cryptography.RSACryptoServiceProvider]::new($settings)
    } catch {
        $errorCode = $_.Exception.GetBaseException().HResult
        # NTE_BAD_KEYSET, NTE_NO_KEY, or HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND).
        if ($errorCode -notin @(-2146893802,-2146893811,-2147024894)) { throw }
        if (-not $InitializeSigningKey -or $pinnedKey) {
            throw 'The original release signing key is required under the current Windows account.'
        }
        # Bootstrap only before a public key is pinned. Print only the public half.
        $settings.Flags = [Security.Cryptography.CspProviderFlags]::UseNonExportableKey
        return [Security.Cryptography.RSACryptoServiceProvider]::new(3072, $settings)
    }
}

function Get-BuildTimestamp($Value) {
    if ($Value -is [DateTime]) {
        if ($Value.Kind -eq [DateTimeKind]::Unspecified) { throw 'Build timestamp lacks a time zone.' }
        return $Value.ToUniversalTime().ToString('o')
    }
    if ($Value -is [DateTimeOffset]) { return $Value.UtcDateTime.ToString('o') }
    if ($Value -notmatch '(Z|[+-]\d{2}:\d{2})$') { throw 'Build timestamp lacks a time zone.' }
    $stamp = [DateTimeOffset]::Parse([string]$Value, [Globalization.CultureInfo]::InvariantCulture)
    return $stamp.UtcDateTime.ToString('o')
}

function Copy-VerifiedBuild([int]$Year, [string]$Runtime) {
    $buildDir = Join-Path $BuildRoot "$Year\$Runtime"
    $metadataFile = Join-Path $buildDir 'build-info.json'
    $metadata = [IO.File]::ReadAllText($metadataFile) | ConvertFrom-Json
    if ($metadata.product -cne 'BIM TD' -or $metadata.year -ne $Year -or $metadata.runtime -cne $Runtime) {
        throw "Build metadata does not match Revit $Year / $Runtime."
    }
    $hash = ([string]$metadata.sha256).ToUpperInvariant()
    $relativePath = ([string]$metadata.assemblyFile).Replace('/', '\')
    if ($hash -cnotmatch '^[0-9A-F]{64}$' -or $relativePath -notmatch '^revisions\\([0-9a-f]{64})\\(BimTd\.Revit\.R[0-9a-f]{32})\.dll$') {
        throw "Invalid engine revision path or checksum in $metadataFile."
    }
    $assemblyName = $Matches[2]
    if ($Matches[1] -ne $hash) { throw "Revision directory does not match the checksum in $metadataFile." }
    $apiVersion = [version]::Parse([string]$metadata.apiFileVersion)
    if ($apiVersion.Major -ne $Year - 2000) { throw "API version does not match Revit $Year." }
    $builtUtc = Get-BuildTimestamp $metadata.builtUtc

    # Validate the actual bytes to be distributed, even if an input is being rebuilt.
    $asset = Join-Path $stage "$hash.dll"
    [IO.File]::Copy((Join-Path $buildDir $relativePath), $asset)
    if ((Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash -cne $hash) { throw "Engine checksum mismatch for $asset." }
    if ([Reflection.AssemblyName]::GetAssemblyName($asset).Name -cne $assemblyName) { throw "Engine identity mismatch for $asset." }
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($asset).ProductVersion
    if ([string]::IsNullOrWhiteSpace($version) -or $metadata.version -cne $version) { throw "Engine product version mismatch for $asset." }
    return [ordered]@{
        year = $Year
        runtime = $Runtime
        version = $version
        builtUtc = $builtUtc
        sha256 = $hash
        assemblyName = $assemblyName
        apiFileVersion = [string]$metadata.apiFileVersion
    }
}

$signer = Open-SigningKey
$stage = $null
try {
    $publicKey = $signer.ToXmlString($false)
    if ($signer.PublicOnly -or $signer.KeySize -lt 2048) { throw 'A private RSA release key of at least 2048 bits is required.' }
    if ($pinnedKey -and $publicKey -cne $pinnedKey) { throw 'The release key does not match the public key pinned in UpdateTrust.cs.' }
    if ($InitializeSigningKey) {
        Write-Output $publicKey
        return
    }
    $BuildRoot = (Get-Item -LiteralPath $BuildRoot).FullName
    $output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
    $output = [IO.Directory]::CreateDirectory($output).FullName
    $stage = Join-Path $output ('.staging-' + [Guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($stage)
    $builds = @(
        if (Test-Path -LiteralPath (Join-Path $BuildRoot '2023\net48\build-info.json')) { Copy-VerifiedBuild 2023 'net48' }
        Copy-VerifiedBuild 2024 'net48'
        foreach ($year in 2025,2026) {
            Copy-VerifiedBuild $year 'net8.0-windows'
            Copy-VerifiedBuild $year 'net10.0-windows'
        }
        Copy-VerifiedBuild 2027 'net10.0-windows'
    )
    if (@($builds | ForEach-Object { $_.version } | Select-Object -Unique).Count -ne 1) {
        throw 'Rebuild all release targets with the same bimTD product version before signing.'
    }
    $utf8 = [Text.UTF8Encoding]::new($false)
    $manifest = [ordered]@{ format = 1; product = 'BIM TD'; builds = $builds }
    if ($SourceCommit -or $SetupSha256 -or $SupportSha256) {
        if ($SourceCommit -cnotmatch '^[a-f0-9]{40}$' -or $SetupSha256 -cnotmatch '^[A-F0-9]{64}$' -or $SupportSha256 -cnotmatch '^[A-F0-9]{64}$') { throw 'Incomplete commit build metadata.' }
        $manifest.sourceCommit = $SourceCommit
        $manifest.setupSha256 = $SetupSha256
        $manifest.supportSha256 = $SupportSha256
        if ($McpSetupSha256) {
            if ($McpSetupSha256 -cnotmatch '^[A-F0-9]{64}$') { throw 'Invalid MCP setup digest.' }
            $manifest.mcpSetupSha256 = $McpSetupSha256
        }
    }
    $payload = $manifest | ConvertTo-Json -Depth 5 -Compress
    $bytes = $utf8.GetBytes($payload)
    $sha256 = [Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256')
    $signature = $signer.SignData($bytes, $sha256)
    if (-not $signer.VerifyData($bytes, $sha256, $signature)) { throw 'Release signature verification failed.' }
    $envelope = [ordered]@{ payload = [Convert]::ToBase64String($bytes); signature = [Convert]::ToBase64String($signature) }
    $pending = Join-Path $stage 'latest.json'
    [IO.File]::WriteAllText($pending, ($envelope | ConvertTo-Json -Compress), $utf8)
    foreach ($build in $builds) {
        $filename = $build.sha256 + '.dll'
        $target = Join-Path $output $filename
        try {
            [IO.File]::Move((Join-Path $stage $filename), $target)
        } catch [IO.IOException] {
            if (-not [IO.File]::Exists($target)) { throw }
            if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -cne $build.sha256) {
                throw "Existing release asset has different contents: $target."
            }
        }
    }
    $manifest = Join-Path $output 'latest.json'
    try {
        [IO.File]::Move($pending, $manifest)
    } catch [IO.IOException] {
        if (-not [IO.File]::Exists($manifest)) { throw }
        [IO.File]::Replace($pending, $manifest, [System.Management.Automation.Language.NullString]::Value)
    }
    Write-Output "Prepared $($builds.Count) signed engine builds in $output."
} finally {
    $signer.Dispose()
    if ($stage -and [IO.Directory]::Exists($stage)) {
        foreach ($file in [IO.Directory]::GetFiles($stage)) { [IO.File]::Delete($file) }
        [IO.Directory]::Delete($stage)
    }
}
