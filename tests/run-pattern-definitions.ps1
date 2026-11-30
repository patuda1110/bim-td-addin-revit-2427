$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path ([IO.Path]::GetTempPath()) ('btd-pattern-tests-' + [Guid]::NewGuid().ToString('N') + '.exe')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /warn:4 /langversion:5 /out:$out (Join-Path $root 'src\Addin\PatternDefinitionModel.cs') (Join-Path $PSScriptRoot 'PatternDefinitionTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Pattern policy test compilation failed.' }
    & $out
    if ($LASTEXITCODE -ne 0) { throw 'Pattern policy tests failed.' }
} finally {
    if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out }
}
