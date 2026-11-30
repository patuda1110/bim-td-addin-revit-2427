param([string]$RevitPath = 'D:\REVIT 2023\Revit 2023')
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ('bimtd-loader-update-' + [guid]::NewGuid().ToString('N'))
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refRoot = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
$references = @('PresentationFramework','PresentationCore','WindowsBase','System.Xaml') |
    ForEach-Object { '/reference:' + (Join-Path $refRoot ($_ + '.dll')) }
$references += '/reference:' + (Join-Path $RevitPath 'RevitAPI.dll')
$references += '/reference:' + (Join-Path $RevitPath 'RevitAPIUI.dll')
$test = Join-Path $PSScriptRoot 'LoaderUpdateTests.cs'
try {
    New-Item -ItemType Directory -Path $work | Out-Null
    $engines = foreach ($flags in @('TEST_ENGINE','TEST_ENGINE;UPDATE_CHECK','TEST_ENGINE;UPDATE_CHECK;VERIFIED_UPDATE','TEST_ENGINE;VERIFIED_UPDATE')) {
        $engine = Join-Path $work ('BimTd.Revit.R' + [guid]::NewGuid().ToString('N') + '.dll')
        & $compiler /nologo /langversion:5 /platform:x64 "/define:$flags" /target:library "/out:$engine" @references $test | Out-Host
        if ($LASTEXITCODE) { throw 'Could not compile the update test fixture.' }
        $engine
    }
    $runner = Join-Path $work 'LoaderUpdateTests.exe'
    $source = (Get-ChildItem -LiteralPath (Join-Path $project 'src\Loader') -Filter '*.cs').FullName
    & $compiler /nologo /langversion:5 /platform:x64 /define:NETFRAMEWORK "/out:$runner" @references @source $test
    if ($LASTEXITCODE) { throw 'Could not compile the loader update tests.' }
    & $runner $RevitPath $work @engines
    if ($LASTEXITCODE) { throw 'Loader update tests failed.' }
} finally {
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ([IO.Path]::GetDirectoryName($resolved) -eq ([IO.Path]::GetTempPath()).TrimEnd('\') -and [IO.Path]::GetFileName($resolved) -match '^bimtd-loader-update-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
