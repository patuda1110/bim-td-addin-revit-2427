$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path $PSScriptRoot -Parent
$outputPath = Join-Path ([IO.Path]::GetTempPath()) ('btd-selection-window-' + [Guid]::NewGuid().ToString('N') + '.exe')
$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$referenceRoot = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies/Microsoft/Framework/.NETFramework/v4.8'
$referenceArgs = @('PresentationFramework', 'PresentationCore', 'WindowsBase', 'System.Xaml') | ForEach-Object { '/reference:' + (Join-Path $referenceRoot ($_ + '.dll')) }
try {
    & $compiler /nologo /langversion:5 /warnaserror /target:exe "/out:$outputPath" @referenceArgs (Join-Path $projectRoot 'src/Addin/RevitTableLayout.cs') (Join-Path $projectRoot 'src/Addin/RevitButtonLayout.cs') (Join-Path $projectRoot 'src/Addin/RevitToolWindow.cs') (Join-Path $projectRoot 'src/Addin/SelectionFilter.cs') (Join-Path $projectRoot 'src/Addin/SelectionPresetStore.cs') (Join-Path $projectRoot 'src/Addin/SelectionIcon.cs') (Join-Path $projectRoot 'src/Addin/SelectionWindow.cs') (Join-Path $PSScriptRoot 'SelectionWindowTests.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
    & $outputPath (Join-Path $projectRoot 'artifacts/select-elements-preview.png')
    $testExitCode = $LASTEXITCODE
} finally {
    if (Test-Path -LiteralPath $outputPath) { Remove-Item -LiteralPath $outputPath }
}
exit $testExitCode
