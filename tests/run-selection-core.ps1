$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$outputPath = Join-Path ([IO.Path]::GetTempPath()) ('btd-selection-core-' + [Guid]::NewGuid().ToString('N') + '.exe')
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
try {
    & $compiler /nologo /langversion:5 /warnaserror /target:exe "/out:$outputPath" (Join-Path $projectRoot 'src/Addin/SelectionFilter.cs') (Join-Path $PSScriptRoot 'SelectionFilterTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
    & $outputPath
    $testExitCode = $LASTEXITCODE
} finally {
    if (Test-Path -LiteralPath $outputPath) { Remove-Item -LiteralPath $outputPath }
}
exit $testExitCode
