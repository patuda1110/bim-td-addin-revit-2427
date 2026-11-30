$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$output = Join-Path ([IO.Path]::GetTempPath()) ('btd-pattern-window-' + [Guid]::NewGuid().ToString('N') + '.exe')
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$references = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
$arguments = @('PresentationFramework','PresentationCore','WindowsBase','System.Xaml') | ForEach-Object { '/reference:' + (Join-Path $references ($_ + '.dll')) }
try {
    & $compiler /nologo /langversion:5 /warnaserror /target:exe "/out:$output" @arguments (Join-Path $projectRoot 'src/Addin/RevitTableLayout.cs') (Join-Path $projectRoot 'src/Addin/RevitButtonLayout.cs') (Join-Path $projectRoot 'src/Addin/RevitToolWindow.cs') (Join-Path $projectRoot 'src/Addin/PatternDefinitionModel.cs') (Join-Path $projectRoot 'src/Addin/PatternBulkRename.cs') (Join-Path $projectRoot 'src/Addin/BulkRenameControls.cs') (Join-Path $projectRoot 'src/Addin/PatternDefinitionsWindow.cs') (Join-Path $projectRoot 'src/Addin/MaterialIdentityWindow.cs') (Join-Path $projectRoot 'src/Addin/PatternNotificationSound.cs') (Join-Path $PSScriptRoot 'PatternDefinitionsWindowTests.cs')
    if($LASTEXITCODE -ne 0) { throw 'Pattern UI compilation failed.' }
    & $output (Join-Path $projectRoot 'artifacts/pattern-definitions-preview.png')
    $testExitCode = $LASTEXITCODE
} finally { if(Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output } }
exit $testExitCode
