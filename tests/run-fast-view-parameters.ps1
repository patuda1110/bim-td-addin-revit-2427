param(
    [string]$ProjectRoot = (Split-Path $PSScriptRoot -Parent),
    [string]$RevitPath
)
$ErrorActionPreference = 'Stop'
if (!$RevitPath) {
    $RevitPath = @("$env:ProgramFiles/Autodesk/Revit 2023", 'D:/REVIT 2023/Revit 2023') |
        Where-Object { Test-Path -LiteralPath (Join-Path $_ 'RevitAPI.dll') } | Select-Object -First 1
}
if (!$RevitPath) { throw 'Supply the Revit 2023 installation folder with -RevitPath.' }
$exe = Join-Path $env:TEMP ('fast-view-parameters-' + [guid]::NewGuid().ToString('N') + '.exe')
$lib = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
$refs = @('mscorlib','System','System.Core','System.Xml','WindowsBase','PresentationCore','PresentationFramework','System.Xaml','System.Web.Extensions','System.Runtime.Serialization','System.Drawing','System.Windows.Forms') |
    ForEach-Object { '/r:' + (Join-Path $lib ($_ + '.dll')) }
$sources = Get-ChildItem -LiteralPath "$ProjectRoot/src/Core","$ProjectRoot/src/Addin" -Filter '*.cs' | ForEach-Object FullName
$env:PATH = "$RevitPath;$env:PATH"
try {
    & "$env:WINDIR/Microsoft.NET/Framework64/v4.0.30319/csc.exe" /nologo /noconfig /nostdlib+ /target:exe /platform:x64 '/define:NETFRAMEWORK;REVIT2023' /main:FastViewParameterTests "/out:$exe" @refs ("/r:" + (Join-Path $RevitPath 'RevitAPI.dll')) ("/r:" + (Join-Path $RevitPath 'RevitAPIUI.dll')) @sources (Join-Path $ProjectRoot 'src\Loader\McpServerIcon.cs') (Join-Path $PSScriptRoot 'FastViewParameterTests.cs')
    if ($LASTEXITCODE) { throw 'Fast Views parameter tests did not compile.' }
    & $exe $RevitPath
    if ($LASTEXITCODE) { throw 'Fast Views parameter tests failed.' }
} finally {
    if (Test-Path -LiteralPath $exe) { Remove-Item -LiteralPath $exe }
}
