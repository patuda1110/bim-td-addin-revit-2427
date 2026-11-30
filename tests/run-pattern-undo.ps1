$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$output = Join-Path ([IO.Path]::GetTempPath()) ('btd-pattern-undo-' + [Guid]::NewGuid().ToString('N') + '.exe')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /warnaserror /langversion:5 "/out:$output" (Join-Path $projectRoot 'src/Addin/PatternDefinitionModel.cs') (Join-Path $projectRoot 'src/Addin/PatternUndoHistory.cs') (Join-Path $PSScriptRoot 'PatternUndoTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Undo test compilation failed.' }
    & $output
    if ($LASTEXITCODE -ne 0) { throw 'Undo tests failed.' }
} finally { if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output } }
