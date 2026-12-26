param([string]$NodeDirectory=(Join-Path (Split-Path $PSScriptRoot) 'PortableNode'))
$ErrorActionPreference='Stop'
$base=Split-Path $PSScriptRoot -Parent
$target=Join-Path $base 'installer\bimTD-MCP-Setup.exe'
$zip=Join-Path $env:TEMP ('bimtd-mcp-'+[guid]::NewGuid().ToString('N')+'.zip')
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    $archive=[IO.Compression.ZipFile]::Open($zip,'Create')
    try {
        $files=[ordered]@{
            'node/node.exe'=(Join-Path $NodeDirectory 'node.exe')
            'node/LICENSE'=(Join-Path $NodeDirectory 'LICENSE')
            'scripts/Configure-Desktop.mjs'=(Join-Path $base 'scripts\Configure-Desktop.mjs')
        }
        foreach($file in Get-ChildItem -LiteralPath (Join-Path $base 'server') -Filter '*.mjs' -File) {
            $files['server/'+$file.Name]=$file.FullName
        }
        foreach ($entry in $files.Keys) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$files[$entry],$entry)
        }
    } finally { $archive.Dispose() }
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /warnaserror "/resource:$zip,payload" "/out:$target" "/win32manifest:$base\installer\Setup.manifest" /r:System.IO.Compression.dll /r:System.Windows.Forms.dll "$base\src\McpSetup\McpSetup.cs" "$base\src\Addin\DesktopMcpSetup.cs" "$base\src\Addin\ProductVersion.cs"
    if($LASTEXITCODE){throw 'MCP installer compilation failed.'}
    $test=Start-Process -FilePath $target -ArgumentList '--verify' -WindowStyle Hidden -Wait -PassThru
    if($test.ExitCode){throw "MCP installer payload verification failed ($($test.ExitCode))."}
    Write-Output "Verified standalone MCP installer: $target"
} finally { if(Test-Path -LiteralPath $zip){Remove-Item -LiteralPath $zip} }
