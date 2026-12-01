$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$dest=Join-Path $env:TEMP ('bimtd-sheet-ui-'+[Guid]::NewGuid().ToString('N')+'.exe')
$lib=Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
$refs=@('WindowsBase','PresentationCore','PresentationFramework','System.Xaml') | ForEach-Object { '/r:'+(Join-Path $lib ($_+'.dll')) }
try {
 & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe "/out:$dest" @refs "$repo\src\Addin\SheetSelectionUi.cs" "$repo\src\Addin\RevitButtonLayout.cs" "$repo\tests\SheetSelectionUiTests.cs"
 if($LASTEXITCODE){throw 'Compilation failed'}
 & $dest
 if($LASTEXITCODE){throw 'Checkbox regression test failed'}
} finally { if(Test-Path -LiteralPath $dest){ Remove-Item -LiteralPath $dest } }

