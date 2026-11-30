$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$output = Join-Path ([IO.Path]::GetTempPath()) ('btd-ribbon-alignment-' + [Guid]::NewGuid().ToString('N') + '.exe')
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$referenceRoot = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
$arguments = @('PresentationFramework','PresentationCore','WindowsBase','System.Xaml') | ForEach-Object { '/reference:' + (Join-Path $referenceRoot ($_ + '.dll')) }
try {
    & $compiler /nologo /langversion:5 /target:exe "/out:$output" @arguments '/reference:D:\REVIT 2023\Revit 2023\AdWindows.dll' (Join-Path $projectRoot 'src/Addin/RibbonColumnAlignment.cs') (Join-Path $PSScriptRoot 'RibbonAlignmentTests.cs')
    if($LASTEXITCODE -ne 0) { throw 'Ribbon alignment test compilation failed.' }
    & $output
    $testExitCode = $LASTEXITCODE
} finally { if(Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output } }
exit $testExitCode
