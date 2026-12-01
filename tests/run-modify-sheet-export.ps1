param([string]$Screenshot)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$base = Join-Path ([IO.Path]::GetTempPath()) ('btd-sheet-export-' + [guid]::NewGuid().ToString('N'))
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$refs = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
$references = @('WindowsBase','PresentationCore','PresentationFramework','System.Xaml') | ForEach-Object {
    '/reference:' + (Join-Path $refs ($_ + '.dll'))
}
$sources = @('RevitToolWindow','RevitTableLayout','RevitButtonLayout','SheetSelectionUi','ModifySheetExportLayout','ModifySheetExportWorkbook','ModifySheetExportWindow') | ForEach-Object {
    Join-Path $root ('src/Addin/' + $_ + '.cs')
}
try {
    & $compiler /nologo /warnaserror /target:exe "/out:$base.exe" @references @sources (Join-Path $PSScriptRoot 'ModifySheetExportTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Sheet Export test compilation failed.' }
    if ($Screenshot) { & "$base.exe" "$base.xlsx" $Screenshot } else { & "$base.exe" "$base.xlsx" }
    if ($LASTEXITCODE -ne 0) { throw 'Sheet Export tests failed.' }
} finally {
    foreach ($file in @("$base.exe", "$base.xlsx")) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
}
