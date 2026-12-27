# Windows x64 single executable. The build toolchain is not needed by desktop clients.
param([string]$Toolchain=(Join-Path $env:LOCALAPPDATA 'BIM TD\BuildTools\SeaNode'))
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$node=Join-Path $Toolchain 'node.exe'
if (!(Test-Path -LiteralPath $node -PathType Leaf)) { $node=(Get-Command node.exe -ErrorAction Stop).Source }
if ((Get-FileHash -LiteralPath $node).Hash -cne '96F768B95E8E9D443F5EEAD1CB2D199744923320BB8240D2C3129362E7AE2A5D') {
    throw 'Use the verified Windows x64 Node.js 26.2.0 build tool in BuildTools\SeaNode.'
}
$license=Join-Path $Toolchain 'LICENSE'
if (!(Test-Path -LiteralPath $license -PathType Leaf)) {
    [void][IO.Directory]::CreateDirectory($Toolchain)
    $web=New-Object System.Net.WebClient
    try { $web.DownloadFile("https://raw.githubusercontent.com/nodejs/node/v26.2.0/LICENSE",$license) }
    finally { $web.Dispose() }
}
if ((Get-FileHash -LiteralPath $license).Hash -cne '148EACF7863EF4329224A29398623077200A27194AA075569FAF4A0A85566CA5') {
    throw 'Incorrect Node.js license.'
}
$assets=[ordered]@{LICENSE=$license;'scripts/Configure-Desktop.mjs'=(Join-Path $root 'scripts\Configure-Desktop.mjs')}
foreach ($file in Get-ChildItem -LiteralPath (Join-Path $root 'server') -Filter '*.mjs' -File | Sort-Object Name) {
    $assets['server/'+$file.Name]=$file.FullName
}
$target=Join-Path $root 'bimTD-MCP.exe'
$tmp=Join-Path $root ('mcp-'+[Guid]::NewGuid().ToString('N'))
$config=@{main=(Join-Path $root 'scripts\McpEntry.mjs'); mainFormat='module'; output="$tmp.exe";
    disableExperimentalSEAWarning=$true; execArgvExtension='none'; assets=$assets}
try {
    [IO.File]::WriteAllText("$tmp.json",($config|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
    & $node "--build-sea=$tmp.json"
    if ($LASTEXITCODE) { throw 'MCP server build failed.' }
    $hello='{"jsonrpc":"2.0","method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"QA","version":"1"}},"id":1}'
    $reply=$hello | & "$tmp.exe" | ConvertFrom-Json
    if ($LASTEXITCODE -or $reply.result.serverInfo.name -ne 'bim-td-revit') { throw 'MCP executable handshake failed.' }
    if ([IO.File]::Exists($target)) { [IO.File]::Replace("$tmp.exe",$target,[System.Management.Automation.Language.NullString]::Value) }
    else { [IO.File]::Move("$tmp.exe",$target) }
} finally {
    foreach ($file in "$tmp.exe","$tmp.json") { if ([IO.File]::Exists($file)) { [IO.File]::Delete($file) } }
}
