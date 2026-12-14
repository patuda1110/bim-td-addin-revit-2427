param([string]$Screenshot)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$output = Join-Path ([IO.Path]::GetTempPath()) ('btd-information-window-' + [Guid]::NewGuid().ToString('N') + '.exe')
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$refs = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
$references = @('PresentationFramework','PresentationCore','WindowsBase','System.Xaml') | ForEach-Object { '/reference:' + (Join-Path $refs ($_ + '.dll')) }
$sources = @('RevitButtonLayout','RevitToolWindow','InformationWindow','McpServerWindow','DesktopMcpSetup') | ForEach-Object { Join-Path $root ("src/Addin/" + $_ + ".cs") }
$sources += Join-Path $root 'src/Loader/McpServerIcon.cs'
try {
    & $compiler /nologo /langversion:5 /warnaserror "/out:$output" @references @sources (Join-Path $PSScriptRoot 'InformationWindowTests.cs')
    if ($LASTEXITCODE) { throw 'Information window tests could not compile.' }
    if ($Screenshot) { & $output $Screenshot } else { & $output }
    if ($LASTEXITCODE) { throw 'Information window tests failed.' }
} finally {
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output }
}
