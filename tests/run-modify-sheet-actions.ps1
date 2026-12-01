[CmdletBinding()]
param([string]$Screenshot)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$framework = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
$output = Join-Path ([IO.Path]::GetTempPath()) ('bimtd-sheet-actions-' + [Guid]::NewGuid().ToString('N') + '.exe')
$references = @('PresentationFramework','PresentationCore','WindowsBase','System.Xaml','UIAutomationProvider','UIAutomationTypes') |
    ForEach-Object { '/reference:' + (Join-Path $framework ($_ + '.dll')) }
$source = @('RevitButtonLayout.cs','RevitToolWindow.cs','ModifySheetActionWindow.cs') |
    ForEach-Object { Join-Path $project ('src\Addin\' + $_) }
$source += Join-Path $PSScriptRoot 'ModifySheetActionTests.cs'
try {
    & $compiler /nologo /target:exe /define:STANDALONE_ACTION_QA /platform:x64 "/out:$output" @references @source
    if ($LASTEXITCODE -ne 0) { throw 'Modify Sheets action window test build failed.' }
    [string[]]$arguments = if ($Screenshot) { @($Screenshot) } else { @() }
    & $output @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Modify Sheets action window tests failed.' }
}
finally {
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output }
}
