[CmdletBinding()]
param(
    [ValidateRange(2022,2027)][int]$Year = 2023,
    [string]$RevitPath,
    [ValidateSet('auto','net48','net8.0-windows','net10.0-windows')][string]$Runtime = 'auto',
    [switch]$EngineOnly,
    [string]$ReleaseVersion
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$versionTool = Join-Path $PSScriptRoot 'Get-ProductVersion.ps1'
$stamp = & $versionTool -CheckOnly:([bool]$ReleaseVersion) -Details
if ($ReleaseVersion -and $ReleaseVersion -cne $stamp.Version) { throw 'The requested release version does not match these product sources.' }

function Test-CachedRelease($Info) {
    if ($Info.product -cne 'BIM TD' -or $Info.year -ne $Year -or $Info.runtime -cne $Runtime -or
        !$Info.releaseBuild -or $Info.sourceSha256 -cne $stamp.SourceSha256 -or $Info.version -cne $stamp.Version -or
        $Info.packageFormatVersion -ne 1 -or $Info.apiFileVersion -cne $apiVersion) { return $false }
    $hash = [string]$Info.sha256
    $loaderHash = [string]$Info.loaderSha256
    if ($hash -cnotmatch '^[0-9A-F]{64}$' -or $loaderHash -cnotmatch '^[0-9A-F]{64}$' -or
        $Info.loaderFile -cne "loader\$loaderHash\BimTd.Loader.dll" -or
        $Info.assemblyFile -cnotmatch ('^revisions\\' + $hash + '\\(BimTd\.Revit\.R[0-9a-f]{32})\.dll$')) { return $false }
    $engineName = $Matches[1]
    $engine = Join-Path $output $Info.assemblyFile
    $loader = Join-Path $output $Info.loaderFile
    if (!(Test-Path -LiteralPath $engine -PathType Leaf) -or !(Test-Path -LiteralPath $loader -PathType Leaf)) { return $false }
    return ((Get-FileHash -LiteralPath $engine).Hash -ceq $hash -and (Get-FileHash -LiteralPath $loader).Hash -ceq $loaderHash -and
        [Diagnostics.FileVersionInfo]::GetVersionInfo($engine).ProductVersion -ceq $stamp.Version -and
        [Reflection.AssemblyName]::GetAssemblyName($engine).Name -ceq $engineName -and
        [Reflection.AssemblyName]::GetAssemblyName($loader).Name -ceq 'BimTd.Loader')
}

function Set-CurrentMetadata([string]$Source) {
    $pending = Join-Path $output ('build-info.' + [Guid]::NewGuid().ToString('N') + '.tmp')
    [IO.File]::Copy($Source, $pending)
    try {
        if ([IO.File]::Exists($metadata)) { [IO.File]::Replace($pending, $metadata, [System.Management.Automation.Language.NullString]::Value) }
        else { [IO.File]::Move($pending, $metadata) }
    } finally { if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) } }
}
if (-not $RevitPath) {
    $candidates = @("$env:ProgramFiles\Autodesk\Revit $Year", "D:\REVIT $Year\Revit $Year")
    $key = "HKLM:\SOFTWARE\Autodesk\Revit\$Year"
    if (Test-Path -LiteralPath $key) {
        $candidates += @(Get-ChildItem -LiteralPath $key | ForEach-Object { (Get-ItemProperty -LiteralPath $_.PSPath).InstallationLocation })
    }
    $RevitPath = $candidates | Where-Object { $_ -and (Test-Path -LiteralPath (Join-Path $_ 'RevitAPI.dll')) } | Select-Object -First 1
}
if (-not $RevitPath -or -not (Test-Path -LiteralPath (Join-Path $RevitPath 'RevitAPI.dll'))) { throw "Khong co Revit API $Year. Truyen -RevitPath den thu muc Revit dung nam; khong dung API nam khac." }
$api = Join-Path $RevitPath 'RevitAPI.dll'
$uiApi = Join-Path $RevitPath 'RevitAPIUI.dll'
if (-not (Test-Path -LiteralPath $uiApi)) { throw 'Thieu RevitAPIUI.dll cung phien ban.' }
$apiMajor = [Diagnostics.FileVersionInfo]::GetVersionInfo($api).FileMajorPart
if ($apiMajor -ne ($Year - 2000)) { throw "API $apiMajor khong khop Revit $Year." }
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($uiApi).FileMajorPart -ne ($Year - 2000)) { throw 'RevitAPIUI.dll khong khop nam Revit.' }
if ($Runtime -eq 'auto') {
    if ($Year -le 2024) { $Runtime = 'net48' }
    elseif ($Year -eq 2027) { $Runtime = 'net10.0-windows' }
    else {
        $runtimeConfig = Join-Path $RevitPath 'Revit.runtimeconfig.json'
        $runtimeText = if (Test-Path -LiteralPath $runtimeConfig) { Get-Content -LiteralPath $runtimeConfig -Raw } else { '' }
        if ($runtimeText -match 'net10\.0|"version"\s*:\s*"10\.') { $Runtime = 'net10.0-windows' } else { $Runtime = 'net8.0-windows' }
    }
}
if (($Year -le 2024 -and $Runtime -ne 'net48') -or ($Year -ge 2025 -and $Runtime -eq 'net48') -or ($Year -eq 2027 -and $Runtime -ne 'net10.0-windows')) { throw 'Runtime khong phu hop nam Revit.' }
$output = Join-Path $root "bin\$Year\$Runtime"
New-Item -ItemType Directory -Path $output -Force | Out-Null
$apiVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($api).FileVersion
$metadata = Join-Path $output 'build-info.json'
function Invoke-TargetBuild {
    if ($ReleaseVersion) {
        if ($EngineOnly) { throw 'A release requires a full engine and loader build.' }
        $archive = Join-Path $output "releases\$ReleaseVersion\build-info.json"
        if ([IO.File]::Exists($archive)) {
            $cached = Get-Content -LiteralPath $archive -Raw | ConvertFrom-Json
            if (!(Test-CachedRelease $cached)) { throw "The archived $ReleaseVersion build differs from its source, SDK or checksums. Verify $archive." }
            Set-CurrentMetadata $archive
            Write-Output "Using verified bimTD $ReleaseVersion for Revit $Year / $Runtime."
            return
        }
    }
    $previousBuild = $null
    if ($EngineOnly) {
        $previousBuild = Get-Content -LiteralPath (Join-Path $output 'build-info.json') -Raw | ConvertFrom-Json
        $existingLoader = [IO.Path]::GetFullPath((Join-Path $output ([string]$previousBuild.loaderFile)))
        if ($previousBuild.year -ne $Year -or $previousBuild.runtime -ne $Runtime -or -not $existingLoader.StartsWith(([IO.Path]::GetFullPath($output).TrimEnd('\')+'\loader\'),[StringComparison]::OrdinalIgnoreCase)) { throw 'A matching installed loader build is required for EngineOnly.' }
        if ((Get-FileHash -LiteralPath $existingLoader -Algorithm SHA256).Hash -ne $previousBuild.loaderSha256 -or [Reflection.AssemblyName]::GetAssemblyName($existingLoader).Name -ne 'BimTd.Loader') { throw 'The existing loader build is invalid.' }
    }
    $staging = Join-Path $output ('build-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $staging | Out-Null
    $engineName = 'BimTd.Revit.R' + [Guid]::NewGuid().ToString('N')
    $engineFile = "$engineName.dll"
    if ($Runtime -eq 'net48') {
        $refs = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
        $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
        if (-not (Test-Path -LiteralPath $refs)) { throw '.NET Framework 4.8 Developer Pack can duoc cai truoc khi build.' }
        $argsList = @('/nologo','/noconfig','/nostdlib+','/target:library','/platform:x64','/optimize+','/utf8output',"/define:NETFRAMEWORK;REVIT$Year",("/out:" + (Join-Path $staging $engineFile)))
        foreach ($name in @('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Xaml.dll','System.Web.Extensions.dll','System.Runtime.Serialization.dll','System.Drawing.dll','System.Windows.Forms.dll','WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll')) {
            $refFile = Join-Path $refs $name
            if (-not (Test-Path -LiteralPath $refFile)) { $refFile = Join-Path $refs "WPF\$name" }
            $argsList += "/reference:$refFile"
        }
        $argsList += "/reference:$api",("/reference:" + (Join-Path $RevitPath 'RevitAPIUI.dll'))
        $argsList += @(Get-ChildItem -LiteralPath (Join-Path $root 'src\Core'),(Join-Path $root 'src\Addin') -Filter '*.cs' | ForEach-Object FullName)
        $argsList += Join-Path $root 'src\Loader\McpServerIcon.cs'
        & $csc @argsList
        if ($LASTEXITCODE -ne 0) { throw "Engine build failed for Revit $Year." }
        if (-not $EngineOnly) {
            $loaderArgs = @($argsList | Where-Object { $_ -notlike '/out:*' -and $_ -notlike '*.cs' })
            $loaderArgs += '/out:' + (Join-Path $staging 'BimTd.Loader.dll')
            $loaderArgs += @(Get-ChildItem -LiteralPath (Join-Path $root 'src\Loader') -Filter '*.cs' | ForEach-Object FullName)
            & $csc @loaderArgs
        }
    } else {
        & dotnet build (Join-Path $root 'src\BimTd.Revit.csproj') -c Release "-p:BaseIntermediateOutputPath=obj/BimTd.Revit/" "-p:AssemblyName=$engineName" "-p:RevitYear=$Year" "-p:RevitPath=$RevitPath" "-p:BtdTargetRuntime=$Runtime" "-p:OutputPath=$staging" --nologo
        if ($LASTEXITCODE -ne 0) { throw "Engine build failed for Revit $Year." }
        if (-not $EngineOnly) { & dotnet build (Join-Path $root 'src\BimTd.Loader.csproj') -c Release "-p:BaseIntermediateOutputPath=obj/BimTd.Loader/" "-p:RevitPath=$RevitPath" "-p:BtdTargetRuntime=$Runtime" "-p:OutputPath=$staging" --nologo }
    }
    if ($LASTEXITCODE -ne 0) { throw "Build Revit $Year that bai." }
    $compiled = Join-Path $staging $engineFile
    $hash = (Get-FileHash -LiteralPath $compiled -Algorithm SHA256).Hash
    $revision = Join-Path $output "revisions\$hash"
    New-Item -ItemType Directory -Path $revision -Force | Out-Null
    foreach ($file in Get-ChildItem -LiteralPath $staging -File) { Copy-Item -LiteralPath $file.FullName -Destination $revision -Force }
    $dll = Join-Path $revision $engineFile
    if ($EngineOnly) { $loaderHash = $previousBuild.loaderSha256 }
    else {
        $loader = Join-Path $staging 'BimTd.Loader.dll'
        $loaderHash = (Get-FileHash -LiteralPath $loader -Algorithm SHA256).Hash
        $loaderRevision = Join-Path $output "loader\$loaderHash"
        New-Item -ItemType Directory -Path $loaderRevision -Force | Out-Null
        $loaderDestination = Join-Path $loaderRevision 'BimTd.Loader.dll'
        if (Test-Path -LiteralPath $loaderDestination) {
            if ((Get-FileHash -LiteralPath $loaderDestination -Algorithm SHA256).Hash -ne $loaderHash) { throw 'The existing loader revision checksum does not match.' }
        } else { Copy-Item -LiteralPath $loader -Destination $loaderDestination }
    }
    $finished = & $versionTool -CheckOnly -Details
    $productVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion
    if ($finished.SourceSha256 -cne $stamp.SourceSha256 -or $productVersion -cne $stamp.Version -or
        [Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -cne $stamp.Version) { throw 'Product version changed during compilation or does not match the engine.' }
    $builtUtc = [DateTimeOffset]::UtcNow
    $reservedUtc = [DateTimeOffset]::Parse($stamp.ReservedUtc)
    if ($builtUtc -lt $reservedUtc) { $builtUtc = $reservedUtc }
    $info = [ordered]@{ product='BIM TD'; version=$productVersion; sourceSha256=$stamp.SourceSha256; reservedUtc=$stamp.ReservedUtc; releaseBuild=[bool]($ReleaseVersion -and !$EngineOnly); year=$Year; runtime=$Runtime; assemblyFile="revisions\$hash\$engineFile"; apiFileVersion=$apiVersion; sha256=$hash; builtUtc=$builtUtc.UtcDateTime.ToString('o'); runtimeTested=$false; loaderFile="loader\$loaderHash\BimTd.Loader.dll"; loaderSha256=$loaderHash }
    $info.packageFormatVersion = if ($EngineOnly) { [int]$previousBuild.packageFormatVersion } else { 1 }
    $pendingMetadata = Join-Path $output ('build-info.' + [Guid]::NewGuid().ToString('N') + '.tmp')
    $info | ConvertTo-Json | Set-Content -LiteralPath $pendingMetadata -Encoding UTF8
    try {
        if ($ReleaseVersion) {
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($archive))
            [IO.File]::Move($pendingMetadata, $archive)
            Set-CurrentMetadata $archive
        } elseif ([IO.File]::Exists($metadata)) {
            [IO.File]::Replace($pendingMetadata, $metadata, [System.Management.Automation.Language.NullString]::Value)
        } else { [IO.File]::Move($pendingMetadata, $metadata) }
    } finally { if ([IO.File]::Exists($pendingMetadata)) { [IO.File]::Delete($pendingMetadata) } }
    Write-Output "Built bimTD: $dll"
}

# Modern SDK builds share obj across targets. Serialize compilation and pointer updates
# across both direct Build calls and multi-target release invocations in this checkout.
$lockFile = Join-Path $root 'bin\.build.lock'
$lock = $null
$deadline = [DateTime]::UtcNow.AddMinutes(15)
while (!$lock) {
    try { $lock = [IO.File]::Open($lockFile, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None) }
    catch [IO.IOException] {
        if (($_.Exception.GetBaseException().HResult -band 0xFFFF) -notin @(32, 33) -or [DateTime]::UtcNow -ge $deadline) { throw }
        Start-Sleep -Milliseconds 200
    }
}
try { Invoke-TargetBuild } finally { $lock.Dispose() }
