$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$files = @('package.json','src/BimTd.Loader.csproj','scripts/Build-McpServer.ps1','scripts/McpEntry.mjs',
    'scripts/Install.ps1','scripts/Uninstall.ps1','scripts/Configure-Desktop.mjs','scripts/Build.ps1',
    'scripts/Export-Package.ps1','scripts/Get-SupportFingerprint.ps1','installer/Pack-MultiSetup.ps1',
    'installer/Setup.manifest','installer/KnownPackageFiles.txt','installer/KET-NOI-MCP.cmd','installer/KET-NOI-MCP.txt')
foreach ($path in 'src/Loader','server','data','installer') {
    $directory = Join-Path $root $path
    if (!(Test-Path -LiteralPath $directory)) { continue }
    $items = if ($path -eq 'installer') { Get-ChildItem $directory -Filter '*.cs' -File }
             else { Get-ChildItem $directory -File -Recurse }
    $files += @($items | ForEach-Object { $_.FullName.Substring($root.Length + 1).Replace('\','/') })
}
[Array]::Sort($files, [StringComparer]::Ordinal)
$index = foreach ($file in $files) {
    $hash = (Get-FileHash -LiteralPath (Join-Path $root $file) -Algorithm SHA256).Hash
    "$hash $file"
}
$sha = [Security.Cryptography.SHA256]::Create()
try { [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($index -join "`n")))).Replace('-','') }
finally { $sha.Dispose() }
