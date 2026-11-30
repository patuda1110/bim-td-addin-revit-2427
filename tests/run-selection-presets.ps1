$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path ([IO.Path]::GetTempPath()) ('btd-preset-tests-' + [Guid]::NewGuid().ToString('N') + '.exe')
try {
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /warn:4 /nowarn:0649 /langversion:5 /r:System.Runtime.Serialization.dll /out:$out (Join-Path $root 'src\Addin\SelectionFilter.cs') (Join-Path $root 'src\Addin\SelectionPresetStore.cs') (Join-Path $PSScriptRoot 'SelectionPresetStoreTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Preset test compilation failed.' }
    & $out
    if ($LASTEXITCODE -ne 0) { throw 'Preset tests failed.' }
} finally {
    if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out }
}
