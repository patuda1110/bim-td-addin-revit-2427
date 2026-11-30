[CmdletBinding()]
param(
    [ValidateRange(2022,2027)][int]$Year = 2023,
    [string]$RevitPath,
    [ValidateSet('auto','net48','net8.0-windows','net10.0-windows')][string]$Runtime = 'auto',
    [switch]$EngineOnly
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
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
    foreach ($name in @('mscorlib.dll','System.dll','System.Core.dll','System.Xml.dll','System.Xaml.dll','System.Web.Extensions.dll','System.Runtime.Serialization.dll','System.Windows.Forms.dll','WindowsBase.dll','PresentationCore.dll','PresentationFramework.dll')) {
        $refFile = Join-Path $refs $name
        if (-not (Test-Path -LiteralPath $refFile)) { $refFile = Join-Path $refs "WPF\$name" }
        $argsList += "/reference:$refFile"
    }
    $argsList += "/reference:$api",("/reference:" + (Join-Path $RevitPath 'RevitAPIUI.dll'))
    $argsList += @(Get-ChildItem -LiteralPath (Join-Path $root 'src\Core'),(Join-Path $root 'src\Addin') -Filter '*.cs' | ForEach-Object FullName)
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
$info = [ordered]@{ product='BIM TD'; version=[Diagnostics.FileVersionInfo]::GetVersionInfo($dll).ProductVersion; year=$Year; runtime=$Runtime; assemblyFile="revisions\$hash\$engineFile"; apiFileVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($api).FileVersion; sha256=$hash; builtUtc=[DateTime]::UtcNow.ToString('o'); runtimeTested=$false; loaderFile="loader\$loaderHash\BimTd.Loader.dll"; loaderSha256=$loaderHash }
$info.packageFormatVersion = if ($EngineOnly) { [int]$previousBuild.packageFormatVersion } else { 1 }
$metadata = Join-Path $output 'build-info.json'
$pendingMetadata = Join-Path $output ('build-info.' + [Guid]::NewGuid().ToString('N') + '.tmp')
$info | ConvertTo-Json | Set-Content -LiteralPath $pendingMetadata -Encoding UTF8
if (Test-Path -LiteralPath $metadata) { [IO.File]::Replace($pendingMetadata, $metadata, [System.Management.Automation.Language.NullString]::Value) }
else { [IO.File]::Move($pendingMetadata, $metadata) }
Write-Output "Built BIM TD: $dll"
