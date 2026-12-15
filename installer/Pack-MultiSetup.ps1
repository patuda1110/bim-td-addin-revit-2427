param([string]$VerifiedBuildCache)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$output = Join-Path $root 'bimTD-Revit-2024-2027.exe'
$projectRoot = Split-Path $root -Parent
$support = & (Join-Path $projectRoot 'scripts\Get-SupportFingerprint.ps1')
$productVersion = & (Join-Path $projectRoot 'scripts\Get-ProductVersion.ps1') -CheckOnly
$exporter = Join-Path $projectRoot 'scripts\Export-Package.ps1'
$portableNode = Join-Path $projectRoot 'PortableNode'
$refs = 'C:\Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$variants = @(
    '2024/net48',
    '2025/net8.0-windows',
    '2025/net10.0-windows',
    '2026/net8.0-windows',
    '2026/net10.0-windows',
    '2027/net10.0-windows'
)

Add-Type -AssemblyName System.IO.Compression,System.IO.Compression.FileSystem
$payloadRoot = Join-Path $root ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $payloadRoot | Out-Null
$options = @('/nologo', '/codepage:65001', '/noconfig', '/nostdlib+', '/target:winexe', '/optimize+', '/platform:x64', "/out:$output")
$options += "/win32manifest:$(Join-Path $root 'Setup.manifest')"
$nodeArchive = Join-Path $payloadRoot 'node.zip'
$nodeZip = [IO.Compression.ZipFile]::Open($nodeArchive, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in @('node.exe','LICENSE')) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($nodeZip, (Join-Path $portableNode $file),
            "node/$file", [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $nodeZip.Dispose() }
$options += "/resource:$nodeArchive,BimTd.Node.WindowsX64"
foreach ($frameworkAssembly in @('mscorlib.dll', 'System.dll', 'System.Core.dll', 'System.IO.Compression.dll',
    'System.Xml.dll', 'System.Web.Extensions.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll')) {
    $options += "/reference:$(Join-Path $refs $frameworkAssembly)"
}
$inventory = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($file in 'node.exe','LICENSE') {
    [void]$inventory.Add((Get-FileHash -LiteralPath (Join-Path $portableNode $file)).Hash + " node\$file")
}
foreach ($variant in $variants) {
    $year, $runtime = $variant.Split('/')
    $payloadName = "BimTd.Revit.$year.$runtime"
    $folder = Join-Path $payloadRoot $payloadName
    $archive = "$folder.zip"
    & $exporter -Year ([int]$year) -Runtime $runtime -Destination $folder -IncludeMcp -SupportSha256 $support
    $info = Get-Content -Raw -LiteralPath (Join-Path $folder "bin\$year\$runtime\build-info.json") | ConvertFrom-Json
    if ($info.version -cne $productVersion) { throw "Rebuild $variant for bimTD $productVersion before packaging." }
    Copy-Item -LiteralPath (Join-Path $root 'KET-NOI-MCP.txt') -Destination $folder
    foreach ($file in Get-ChildItem -LiteralPath $folder -File -Recurse) {
        $relative = $file.FullName.Substring($folder.Length + 1)
        [void]$inventory.Add((Get-FileHash -LiteralPath $file.FullName).Hash + ' ' + $relative)
    }
    [IO.Compression.ZipFile]::CreateFromDirectory($folder, $archive, [IO.Compression.CompressionLevel]::Optimal, $false)
    $options += "/resource:$archive,$payloadName"
}
# The setup recognizes unchanged files from previously verified installers as well as this build.
$knownCatalog = Join-Path $payloadRoot 'known-package-files.txt'
$knownFiles = @(Get-Content -LiteralPath (Join-Path $root 'KnownPackageFiles.txt')) + @($inventory)
# Include inventories from locally verified earlier builds so a later setup recognizes
# their generated DLL names and build metadata. The checked-in catalog covers clean machines.
if ($VerifiedBuildCache -and (Test-Path -LiteralPath $VerifiedBuildCache -PathType Container)) {
    foreach ($build in Get-ChildItem -LiteralPath $VerifiedBuildCache -Directory) {
        if ($build.Name -cnotmatch '^[0-9a-f]{40}$') { continue }
        $receipt = Join-Path $build.FullName 'verified-uninstall.sha256'
        if (!(Test-Path -LiteralPath $receipt -PathType Leaf)) { continue }
        $previous = Join-Path $build.FullName 'source\installer\uninstall.exe'
        if ((Get-FileHash -LiteralPath $previous).Hash -cne [IO.File]::ReadAllText($receipt).Trim()) {
            throw "Previous package inventory differs from its QA receipt: $previous"
        }
        $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($previous))
        $reader = [IO.StreamReader]::new($assembly.GetManifestResourceStream('OwnedFiles'))
        try {
            while (($line = $reader.ReadLine()) -ne $null) { $knownFiles += $line }
        } finally { $reader.Dispose() }
    }
}
[IO.File]::WriteAllLines($knownCatalog, [string[]]($knownFiles | Sort-Object -Unique), [Text.UTF8Encoding]::new($false))
$worker = Join-Path $payloadRoot 'Cleanup.exe'
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /platform:x64 "/out:$worker" "/win32manifest:$(Join-Path $root 'Setup.manifest')" /reference:System.Web.Extensions.dll "/resource:$knownCatalog,KnownPackageFiles" (Join-Path $root 'OldPackages.cs') (Join-Path $root 'CleanupWorker.cs')
if ($LASTEXITCODE) { throw 'Cleanup worker compilation failed.' }
$options += "/resource:$worker,CleanupWorker"
$options += "/resource:$knownCatalog,KnownPackageFiles"
& $csc @options (Join-Path $root 'OldPackages.cs') (Join-Path $root 'MultiSetup.cs') (Join-Path $root 'SetupWindow.cs') (Join-Path $projectRoot 'src\Addin\ProductVersion.cs')
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $output -PathType Leaf)) {
    throw 'Setup compilation failed.'
}
$catalog = Join-Path $payloadRoot 'owned-files.txt'
[IO.File]::WriteAllLines($catalog, [string[]]($inventory | Sort-Object), [Text.UTF8Encoding]::new($false))
$uninstaller = Join-Path $root 'uninstall.exe'
& $csc /nologo /codepage:65001 /target:winexe /optimize+ /platform:x64 "/out:$uninstaller" "/win32manifest:$(Join-Path $root 'Setup.manifest')" /reference:System.Web.Extensions.dll "/resource:$catalog,OwnedFiles" "/resource:$knownCatalog,KnownPackageFiles" (Join-Path $root 'OldPackages.cs') (Join-Path $root 'Uninstall.cs') (Join-Path $projectRoot 'src\Addin\ProductVersion.cs')
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $uninstaller -PathType Leaf)) { throw 'Uninstaller compilation failed.' }
Get-Item -LiteralPath $output,$uninstaller | Select-Object FullName, Length

