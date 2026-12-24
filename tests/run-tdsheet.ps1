[CmdletBinding()]
param(
    [string]$RevitPath = 'D:\REVIT 2023\Revit 2023',
    [string]$Screenshot
)
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$framework = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
$output = Join-Path ([IO.Path]::GetTempPath()) ('bimtd-tdsheet-' + [Guid]::NewGuid().ToString('N') + '.exe')
$references = @('mscorlib','System','System.Core','System.Xml','System.Xaml','System.Web.Extensions',
    'System.Runtime.Serialization','System.Drawing','System.Windows.Forms','WindowsBase','PresentationCore','PresentationFramework','UIAutomationProvider','UIAutomationTypes') |
    ForEach-Object {
        $file = Join-Path $framework ($_ + '.dll')
        if (!(Test-Path -LiteralPath $file)) { $file = Join-Path $framework ('WPF\' + $_ + '.dll') }
        '/reference:' + $file
    }
$references += '/reference:' + (Join-Path $RevitPath 'RevitAPI.dll')
$references += '/reference:' + (Join-Path $RevitPath 'RevitAPIUI.dll')
$source = @(Get-ChildItem -LiteralPath "$project\src\Addin","$project\src\Core" -Filter '*.cs' | ForEach-Object FullName)
$source += Join-Path $project 'src\Loader\McpServerIcon.cs'
$source += Join-Path $PSScriptRoot 'TDSheetTests.cs'
$source += Join-Path $PSScriptRoot 'TagsCheckTests.cs'
$previousPath = $env:PATH
try {
    & $compiler /nologo /noconfig /nostdlib+ /platform:x64 /target:exe /main:TDSheetTests '/define:NETFRAMEWORK;REVIT2023' "/out:$output" @references @source
    if ($LASTEXITCODE -ne 0) { throw 'TDSheet test build failed.' }
    $env:PATH = "$RevitPath;$previousPath"
    $arguments = @($RevitPath)
    if ($Screenshot) { $arguments += $Screenshot }
    & $output @arguments
    if ($LASTEXITCODE -ne 0) { throw 'TDSheet tests failed.' }
}
finally {
    $env:PATH = $previousPath
    if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output }
}
