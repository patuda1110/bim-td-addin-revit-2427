$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ('bimtd-engine-test-compile-' + [Guid]::NewGuid().ToString('N'))
New-Item -Type Directory -Path $work | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
try {
    $old = Join-Path $work ('BimTd.Revit.R' + [Guid]::NewGuid().ToString('N') + '.exe')
    $new = Join-Path $work ('BimTd.Revit.R' + [Guid]::NewGuid().ToString('N') + '.dll')
    $fixture = Join-Path $work 'Fixture.cs'
    Set-Content -LiteralPath $fixture -Encoding UTF8 -Value 'public class Fixture {}'
    & $compiler /nologo /target:library "/out:$new" $fixture
    if ($LASTEXITCODE) { throw 'Could not compile the test release.' }
    & $compiler /nologo /langversion:5 /warnaserror /define:NETFRAMEWORK /r:System.Web.Extensions.dll "/out:$old" (Join-Path $project 'src\Addin\InternetEngineUpdate.cs') (Join-Path $project 'src\Core\RuntimeJson.cs') (Join-Path $PSScriptRoot 'InternetEngineUpdateTests.cs')
    if ($LASTEXITCODE) { throw 'Could not compile the update tests.' }
    & $old $new
    if ($LASTEXITCODE) { throw 'Engine update tests failed.' }
} finally {
    $resolved = (Resolve-Path -LiteralPath $work).Path
    if ([IO.Path]::GetDirectoryName($resolved) -eq ([IO.Path]::GetTempPath()).TrimEnd('\') -and [IO.Path]::GetFileName($resolved) -match '^bimtd-engine-test-compile-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
