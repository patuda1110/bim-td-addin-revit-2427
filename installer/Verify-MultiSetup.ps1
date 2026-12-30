$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$exe = Join-Path $PSScriptRoot 'bimTD-Revit-2024-2027.exe'
$assembly = [Reflection.Assembly]::LoadFrom($exe)
$versionInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
if ($versionInfo.ProductName -cne 'bimTD' -or $versionInfo.FileDescription -cne 'bimTD Setup for Revit 2024–2027') {
    throw 'Incorrect installer branding in Windows file properties.'
}
$resources = [string[]]$assembly.GetManifestResourceNames()
$setupType = $assembly.GetType('BtdSetup', $true)
$instance = [Reflection.BindingFlags]'Instance, NonPublic'
$static = [Reflection.BindingFlags]'Static, NonPublic'
$constructor = $setupType.GetConstructor($instance, $null, [type[]]@([IO.Stream]), $null)
$install = $setupType.GetMethod('Install', $instance)
$detect = $setupType.GetMethod('RuntimeFor', $static)

$removeExe = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'uninstall.exe'))
$remove = $removeExe.GetType('Uninstall', $true).GetMethod('Remove', $static)
$cases = @(
    @(2024, 0, '', 'net48'),
    @(2025, 4, '{"runtimeOptions":{"tfm":"net8.0"}}', 'net8.0-windows'),
    @(2025, 5, '{"runtimeOptions":{"tfm":"net10.0"}}', 'net10.0-windows'),
    @(2026, 4, '', 'net8.0-windows'),
    @(2026, 5, '', 'net10.0-windows'),
    @(2027, 0, '', 'net10.0-windows')
)
$expected = @($cases | ForEach-Object { "BimTd.Revit.$($_[0]).$($_[3])" })
$expected += 'BimTd.Mcp.WindowsX64'
$expected += 'KnownPackageFiles','CleanupWorker'
if (Compare-Object $expected $resources) { throw 'Unexpected embedded packages.' }
$qa = Join-Path $PSScriptRoot ('QA ' + [Guid]::NewGuid().ToString('N'))
$env:USERPROFILE = Join-Path $qa 'User'
$env:LOCALAPPDATA = Join-Path $qa 'Local'
$env:PROGRAMDATA = Join-Path $qa 'Machine'
$env:APPDATA = Join-Path $qa 'Roaming'
$chosenFolder = [IO.Path]::Combine($qa, 'Thư mục cài bimTD')
New-Item -ItemType Directory -Path $env:APPDATA,$env:LOCALAPPDATA,$env:USERPROFILE,$env:PROGRAMDATA | Out-Null
$env:CODEX_HOME = Join-Path $qa 'CodexConfig'
New-Item -ItemType Directory -Path $env:CODEX_HOME | Out-Null
$codexConfig = Join-Path $env:CODEX_HOME 'config.toml'
$claudeConfig = Join-Path $env:APPDATA 'Claude\claude_desktop_config.json'
New-Item -ItemType Directory -Path (Split-Path $claudeConfig -Parent) | Out-Null
Set-Content -LiteralPath $codexConfig -Value '# Existing Codex settings'
Set-Content -LiteralPath $claudeConfig -Value '{"theme":"dark","mcpServers":{"other":{"command":"keep","args":["X"]},"bim-td-revit":{"command":"old","args":["old"],"env":{"KEEP":"yes"},"enabled":true}}}'
$codexHash = (Get-FileHash -LiteralPath $codexConfig).Hash

function Assert-ClaudeRegistration([string]$destination) {
    $config = Get-Content -LiteralPath $claudeConfig -Encoding UTF8 -Raw | ConvertFrom-Json
    $entry = $config.mcpServers.'bim-td-revit'
    if ($entry.command -ne (Join-Path $destination 'bimTD-MCP.exe') -or
        $entry.args.Count -ne 0 -or
        $entry.env.BIMTD_MCP_CLIENT -cne 'claude-desktop' -or $entry.env.KEEP -cne 'yes' -or
        $entry.enabled -ne $true -or $config.theme -cne 'dark' -or $config.mcpServers.other.command -cne 'keep' -or
        $config.mcpServers.other.args[0] -cne 'X') { throw 'Incorrect Claude registration or unrelated Claude settings changed.' }
}

$env:PATH = Join-Path $qa 'NoNodeOnPath'
$nodeReference = Join-Path (Split-Path $PSScriptRoot -Parent) 'bimTD-MCP.exe'
$nodeHash = (Get-FileHash -LiteralPath $nodeReference).Hash
$packagedSetups = [Array]::CreateInstance($setupType,4)
$setupIndex = 0
foreach ($case in $cases) {
    $year, $minor, $config, $runtime = $case
    $detected = $detect.Invoke($null, [object[]]@([int]$year, [int]$minor, [string]$config))
    if ($detected -ne $runtime) { throw "Incorrect runtime for Revit $year.$minor." }
    $stream = $assembly.GetManifestResourceStream("BimTd.Revit.$year.$runtime")
    try {
        $package = $constructor.Invoke([object[]]@($stream))
    } finally { $stream.Dispose() }
    if ($setupIndex -lt 4 -and ($year -eq 2024 -or $runtime -eq 'net10.0-windows')) {
        $packagedSetups.SetValue($package,$setupIndex)
        $setupIndex++
    }
    $destination = [string]$install.Invoke($package, [object[]]@($chosenFolder))
    if ((Split-Path -Leaf $destination) -notmatch '^bimTD(?: [1-9]\d*)?$') { throw 'Unexpected install folder name.' }
    Assert-ClaudeRegistration $destination
    if (!$destination.StartsWith([IO.Path]::Combine($chosenFolder, "Revit $year") + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Installer ignored the chosen folder for $year / $runtime."
    }
    $packageInfo = Get-Content -LiteralPath (Join-Path $destination 'BIMTD.package.json') -Raw | ConvertFrom-Json
    if ($packageInfo.year -ne $year -or $packageInfo.runtime -ne $runtime -or !$packageInfo.mcpIncluded) {
        throw 'Package metadata mismatch.'
    }
    $node = Join-Path $destination 'bimTD-MCP.exe'
    if ((Get-FileHash -LiteralPath $node).Hash -ne $nodeHash -or
        (Test-Path -LiteralPath (Join-Path $destination 'node')) -or
        (Test-Path -LiteralPath (Join-Path $destination 'server')) -or
        (Get-ChildItem -LiteralPath $destination -Filter '*.mjs' -File -Recurse) -or
        (Test-Path -LiteralPath (Join-Path $destination 'runtime'))) {
        throw 'Expected a self-contained MCP executable without separate scripts.'
    }
    $start = [Diagnostics.ProcessStartInfo]::new($node)
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.CreateNoWindow = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}')
        $hello = $process.StandardOutput.ReadLineAsync()
        if (!$hello.Wait(7000) -or !$hello.Result) { throw 'MCP initialization timed out.' }
        $helloResult = ($hello.Result | ConvertFrom-Json).result
        if ($helloResult.serverInfo.name -ne 'bim-td-revit' -or $helloResult.protocolVersion -ne '2025-06-18') {
            throw 'Unexpected server identity or protocol version.'
        }
        $process.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
        $process.StandardInput.WriteLine('{"jsonrpc":"2.0","id":2,"method":"tools/list"}')
        $catalog = $process.StandardOutput.ReadLineAsync()
        if (!$catalog.Wait(7000) -or !$catalog.Result) { throw 'MCP tools/list timed out.' }
        $tools = ($catalog.Result | ConvertFrom-Json).result.tools
        if ($tools.Count -ne 13) { throw 'MCP tool catalog is incomplete.' }
        $process.StandardInput.Close()
        if (!$process.WaitForExit(7000) -or $process.ExitCode -ne 0) { throw 'MCP server could not shut down cleanly.' }
    } finally {
        if (!$process.HasExited) { $process.Kill() }
        $process.Dispose()
    }
    $binaryFolder = Join-Path $destination "bin\$year\$runtime"
    $build = Get-Content -LiteralPath (Join-Path $binaryFolder 'build-info.json') -Raw | ConvertFrom-Json
    $dlls = @(Get-ChildItem -LiteralPath $binaryFolder -Recurse -Filter '*.dll')
    if ($dlls.Count -ne 2) { throw 'Expected only engine and loader DLLs.' }
    $manifest = Join-Path $env:APPDATA "Autodesk\Revit\Addins\$year\BIMTD.Revit.addin"
    $xml = [xml](Get-Content -LiteralPath $manifest -Raw -Encoding UTF8)
    $loader = Join-Path $binaryFolder $build.loaderFile
    if ($xml.RevitAddIns.AddIn.Name -cne 'bimTD' -or $xml.RevitAddIns.AddIn.VendorDescription -cne 'bimTD - Local Revit MCP' -or
        $xml.RevitAddIns.AddIn.Assembly -ne $loader -or $xml.RevitAddIns.AddIn.FullClassName -ne 'BimTd.Loader.App') {
        throw "Invalid Revit manifest on $year / $runtime."
    }
    if ((Get-FileHash -LiteralPath $loader -Algorithm SHA256).Hash -ne $build.loaderSha256 -or
        (Get-FileHash -LiteralPath (Join-Path $binaryFolder $build.assemblyFile) -Algorithm SHA256).Hash -ne $build.sha256) {
        throw "Binary hashes differ on $year / $runtime."
    }
    $claudeHash = (Get-FileHash -LiteralPath $claudeConfig).Hash
    $claudeBackups = @(Get-ChildItem -LiteralPath (Split-Path $claudeConfig) -Filter '*.bak').Count
    $rerun = [string]$install.Invoke($package, [object[]]@($chosenFolder))
    if ($rerun -ne $destination) { throw "Repeated installation extracted a duplicate for $year / $runtime." }
    if ($packageInfo.supportSha256 -cnotmatch '^[0-9A-F]{64}$') { throw 'Missing package update fingerprint.' }
    $startUpdate = [Diagnostics.ProcessStartInfo]::new($exe, ('--update-installed {0} {1} "{2}"' -f $year,$runtime,$destination))
    $startUpdate.UseShellExecute = $false
    $startUpdate.RedirectStandardError = $true
    $startUpdate.CreateNoWindow = $true
    $busy = $null
    if ($year -eq 2024) {
        # Simulate the engine still loaded by Revit when Update replaces the package.
        $sibling = Join-Path (Split-Path $destination) 'bimTD 98'
        Copy-Item -LiteralPath $destination -Destination $sibling -Recurse
        $busy = [IO.File]::OpenRead((Join-Path "$sibling\bin\$year\$runtime" $build.assemblyFile))
    }
    try {
        $updating = [Diagnostics.Process]::Start($startUpdate)
        try {
            $drain = $updating.StandardError.ReadToEndAsync()
            if (!$updating.WaitForExit(90000)) { throw 'Silent update timed out.' }
            if (!$drain.Wait(5000)) { throw 'Cleanup worker inherited the Update error pipe.' }
            $errorText = $drain.Result
            if ($updating.ExitCode) { throw "Silent update failed: $errorText" }
            if ($busy) {
                if ($errorText -notlike '*bimTD 98*' -or !(Test-Path -LiteralPath "$env:LOCALAPPDATA\bimTD\Maintenance\Cleanup.exe")) {
                    throw "Update did not defer cleanup of the locked package: $errorText"
                }
                Write-Output 'PASS Update releases its error pipe while a previous Revit engine stays open'
            }
        } finally { $updating.Dispose() }
    } finally { if ($busy) { $busy.Dispose() } }
    Assert-ClaudeRegistration $destination
    if ((Get-FileHash -LiteralPath $claudeConfig).Hash -ne $claudeHash -or
        @(Get-ChildItem -LiteralPath (Split-Path $claudeConfig) -Filter '*.bak').Count -ne $claudeBackups) {
        throw 'Repeated install changed the Claude configuration or added redundant backups.'
    }
    if ($year -eq 2024) {
        # Reproduce a previous installer with a 64-character folder and a long file path.
        $legacy = Join-Path (Split-Path $destination) ('A' * 64)
        Move-Item -LiteralPath $destination -Destination $legacy
        $oldManifest = [IO.File]::ReadAllText($manifest)
        [IO.File]::WriteAllText($manifest,$oldManifest.Replace($destination,$legacy))
        $deep = [IO.Path]::Combine($legacy,('long-directory-' * 8),'user-note.txt')
        [void][IO.Directory]::CreateDirectory(('\\?\' + [IO.Path]::GetDirectoryName($deep)))
        [IO.File]::WriteAllText(('\\?\' + $deep),'preserve')
        $destination = [string]$install.Invoke($package,[object[]]@($chosenFolder))
        Assert-ClaudeRegistration $destination
        if ([IO.Directory]::Exists($legacy) -or !(Get-ChildItem -LiteralPath (Join-Path $chosenFolder 'bimTD Recovered') -Filter user-note.txt -File -Recurse)) {
            throw 'Legacy hash migration failed or lost a user file.'
        }
        $oldDestination = $destination
        $movedFolder = Join-Path $qa 'Autre emplacement'
        $previousConfig = [IO.File]::ReadAllBytes($claudeConfig)
        $brokenConfig = '{"preferences":"bad\q"}'
        [IO.File]::WriteAllText($claudeConfig, $brokenConfig)
        $updating = [Diagnostics.Process]::Start($startUpdate)
        try {
            $warning = $updating.StandardError.ReadToEnd()
            $updating.WaitForExit()
            if ($updating.ExitCode -ne 0 -or $warning -notlike '*MCP Server*' -or
                [IO.File]::ReadAllText($claudeConfig) -cne $brokenConfig -or
                !(Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'BIM TD\Logs\Update.log'))) {
                throw "Malformed Claude config blocked silent Update, changed the file or lost its warning: $warning"
            }
        } finally { $updating.Dispose() }
        [IO.File]::WriteAllBytes($claudeConfig, $previousConfig)
        $lockedConfig = [IO.File]::Open($claudeConfig,'Open','Read','None')
        try {
            $install.Invoke($package,[object[]]@([string]$movedFolder)) | Out-Null
            $warning = $setupType.GetProperty('CleanupWarning', $instance).GetValue($package, $null)
            if ($warning -notlike '*MCP setup needs attention*') { throw "Expected registration warning: $warning" }
            $newManifest = [xml](Get-Content -LiteralPath $manifest -Raw -Encoding UTF8)
            if (!$newManifest.RevitAddIns.AddIn.Assembly.StartsWith($movedFolder + '\',[StringComparison]::OrdinalIgnoreCase) -or
                !(Test-Path -LiteralPath $node -PathType Leaf)) { throw 'Partial installation did not retain the old package.' }
        } finally { $lockedConfig.Dispose() }
        if ([Convert]::ToBase64String([IO.File]::ReadAllBytes($claudeConfig)) -ne [Convert]::ToBase64String($previousConfig)) {
            throw 'Failed Claude migration changed the previous configuration.'
        }
        $note = 'upgrade-user-note.txt'
        [IO.File]::WriteAllText((Join-Path $oldDestination $note), 'keep')
        $destination = [string]$install.Invoke($package,[object[]]@([string]$movedFolder))
        Assert-ClaudeRegistration $destination
        if ((Test-Path -LiteralPath $oldDestination) -or !(Get-ChildItem -LiteralPath $chosenFolder -Recurse -Filter $note) -or
            !(Test-Path -LiteralPath (Join-Path $destination 'bimTD-MCP.exe'))) {
            throw 'Retry did not recover the old install location or preserve its user files.'
        }
        $node = Join-Path $destination 'bimTD-MCP.exe'
        $loader = ([xml](Get-Content -LiteralPath $manifest -Raw -Encoding UTF8)).RevitAddIns.AddIn.Assembly
        Write-Output 'PASS changed installation folder, failed Claude setup preserved the old package, retry completed migration'
    }
    $userFile = Join-Path $destination 'user-note.txt'
    [IO.File]::WriteAllText($userFile, 'keep')
    $other = Join-Path (Split-Path $manifest) 'Other.addin'
    [IO.File]::WriteAllText($other, 'keep')
    $remove.Invoke($null,[object[]]@([int]$year))
    if ((Test-Path -LiteralPath $manifest) -or (Test-Path -LiteralPath $node) -or (Test-Path -LiteralPath $loader) -or
        !(Test-Path -LiteralPath $userFile) -or !(Test-Path -LiteralPath $other)) {throw 'Uninstall or data-preservation check failed.'}
    Write-Output "PASS uninstall Revit $year / $runtime and preserve unrelated files"
    Write-Output "PASS $year / $runtime -> chosen folder, manifest, single MCP executable, handshake and 13 tools, repeat install"
}
if ((Get-FileHash -LiteralPath $codexConfig).Hash -ne $codexHash) {
    throw 'Codex settings changed.'
}
Write-Output 'PASS automatic Claude migration, preservation of other MCP servers and settings, Codex configuration preserved'
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
[Windows.Forms.Application]::EnableVisualStyles()
$windowType = $assembly.GetType('SetupWindow', $true)
$windowConstructor = $windowType.GetConstructor($instance,$null,[type[]]@($packagedSetups.GetType()),$null)
$priorRoot=Join-Path $qa 'Prior version'
$priorInstall=$install.Invoke($packagedSetups[0],[object[]]@([string]$priorRoot))
$window = $windowConstructor.Invoke([object[]](,$packagedSetups))
try {
    $window.ShowInTaskbar = $false
    $window.StartPosition = [Windows.Forms.FormStartPosition]::Manual
    $window.Location = [Drawing.Point]::new(-30000,-30000)
    $window.Show()
    [Windows.Forms.Application]::DoEvents()
    $window.PerformLayout()
    $versions = $windowType.GetField('versions',$instance).GetValue($window)
    $all = $windowType.GetField('all',$instance).GetValue($window)
    $folder = $windowType.GetField('folder',$instance).GetValue($window)
    $button = $windowType.GetField('install',$instance).GetValue($window)
    $selection = $windowType.GetMethod('Selection',$instance)
    $batch = $setupType.GetMethod('InstallSelected',$static)
    if ($window.Text -cne 'bimTD - Setup' -or $versions.Count -ne 4 -or $folder.Text -notlike '*\bimTD\Packages' -or
        $folder.Width -lt 350 -or $button.Enabled -or !$all.Visible -or !$batch) {
        throw 'Version and destination chooser verification failed.'
    }
    if ($versions[0].AccessibleDescription -ne 'Cài đè' -or $versions[2].AccessibleDescription -ne 'Cài mới') {
        throw 'Existing and new installations should be distinguished.'
    }
    $linkClick = $all.GetType().GetMethod('OnLinkClicked',$instance)
    $eventArgs = [Windows.Forms.LinkLabelLinkClickedEventArgs]::new($all.Links[0])
    $linkClick.Invoke($all,@($eventArgs))
    if ($selection.Invoke($window,$null).Length -ne 4 -or !$button.Enabled) {throw 'Select all failed.'}
    $linkClick.Invoke($all,@($eventArgs))
    if ($selection.Invoke($window,$null).Length -or $button.Enabled) {throw 'Clear all failed.'}
    $versions[0].Checked=$true
    $versions[2].Checked=$true
    $two=$selection.Invoke($window,$null)
    if ($two.Length -ne 2 -or $two[0].ToString() -ne 'Revit 2024' -or $two[1].ToString() -ne 'Revit 2026') {
        throw 'Expected the two non-adjacent years.'
    }
    [Windows.Forms.Application]::DoEvents()
    $password = $windowType.GetField('password',$instance).GetValue($window)
    $reveal = $windowType.GetField('reveal',$instance).GetValue($window)
    $hint = $windowType.GetField('passwordHint',$instance).GetValue($window)
    $validate = $windowType.GetMethod('ValidatePassword',$instance)
    if (!$password.UseSystemPasswordChar -or !$hint.Visible -or $hint.Top -lt $password.Bottom -or
        !$hint.Text.EndsWith('hellotuandat') -or $validate.Invoke($window,$null)) { throw 'Password prompt failed.' }
    $password.Text = 'HelloTuandat'
    $button.PerformClick()
    if (!$window.Visible -or $hint.ForeColor -ne [Drawing.Color]::Firebrick -or !$button.Enabled) { throw 'Incorrect password accepted.' }
    if ($reveal.Text -or $reveal.AccessibleName -cne 'Hiện mật khẩu' -or $reveal.Left -le $password.Right -or
        $reveal.Width -gt 2 * $reveal.Height) { throw 'Expected a compact eye next to the password.' }
    $password.Text = 'hellotuandat'
    $password.Select(3,4)
    $reveal.PerformClick()
    if ($reveal.Text -or $reveal.AccessibleName -cne 'Ẩn mật khẩu' -or $password.SelectionStart -ne 3 -or
        $password.SelectionLength -ne 4) { throw 'The eye must keep the selection and expose its next action.' }
    if ($password.UseSystemPasswordChar -or !$validate.Invoke($window,$null)) { throw 'Show or validate password failed.' }
    $reveal.PerformClick()
    if (!$password.UseSystemPasswordChar -or $password.Text -cne 'hellotuandat') { throw 'Mask password failed.' }
    if ($reveal.Text -or $reveal.AccessibleName -cne 'Hiện mật khẩu') { throw 'Unexpected masked button.' }
    $password.Clear()
    $folder.Focus()
    Write-Output 'PASS interactive installation password, hint, blocked invalid input, reveal and mask'
    $folder.Text = 'D:\bimTD'
    $bitmap = New-Object Drawing.Bitmap($window.Width, $window.Height)
    try {
        $window.DrawToBitmap($bitmap, [Drawing.Rectangle]::new(0,0,$window.Width,$window.Height))
        $bitmap.Save((Join-Path $PSScriptRoot 'Setup-QA.png'),[Drawing.Imaging.ImageFormat]::Png)
    } finally { $bitmap.Dispose() }
    Write-Output 'PASS multi-select setup UI, Select all, clear, non-adjacent selection and destination'
} finally { $window.Dispose() }

$single=[Array]::CreateInstance($setupType,1)
$single.SetValue($packagedSetups[0],0)
$only=$windowConstructor.Invoke([object[]](,$single))
try {
    if (!$windowType.GetField('install',$instance).GetValue($only).Enabled -or $selection.Invoke($only,$null).Length -ne 1) {
        throw 'A single detected version should be preselected.'
    }
} finally { $only.Dispose() }

function Invoke-YearSelection($choices, [string]$base, [Func[int,string]]$runtimeCheck) {
    $params=[object[]]::new(4)
    $params[0]=$choices.PSObject.BaseObject
    $params[1]=[string]$base
    $params[2]=[Func[int,string]]$runtimeCheck
    $params[3]=$null
    $batch.Invoke($null,$params)
}
$detected=[Func[int,string]]{param($y) if($y -eq 2024){'net48'}else{'net10.0-windows'}}
$batchRoot=Join-Path $qa 'Cài nhiều năm'
$reg=Join-Path $env:APPDATA 'Autodesk\Revit\Addins'
$excluded=Join-Path $reg '2025\BIMTD.Revit.addin'
[IO.File]::WriteAllText($excluded,'<RevitAddIns/>')
$results=@(Invoke-YearSelection $two $batchRoot $detected)
$target=$setupType.GetNestedType('InstallResult',[Reflection.BindingFlags]::NonPublic)
$destinations=@()
foreach ($result in $results) {
    $errorMessage=$target.GetField('Error',$instance).GetValue($result)
    if ($errorMessage) { throw $errorMessage }
    $destinations+=$target.GetField('Destination',$instance).GetValue($result)
}
foreach ($y in 2024,2026) {
    $location=Join-Path $batchRoot "Revit $y\bimTD"
    $xml=[xml](Get-Content -LiteralPath "$reg\$y\BIMTD.Revit.addin" -Raw -Encoding UTF8)
    if ($destinations -notcontains $location -or !$xml.RevitAddIns.AddIn.Assembly.StartsWith("$location\bin\$y\") -or
        !(Test-Path -LiteralPath $xml.RevitAddIns.AddIn.Assembly -PathType Leaf)) { throw "Wrong registration for Revit $y." }
}
if ((Test-Path -LiteralPath $priorInstall) -or [IO.File]::ReadAllText($excluded) -cne '<RevitAddIns/>' -or
    (Test-Path -LiteralPath "$batchRoot\Revit 2025") -or (Test-Path -LiteralPath "$batchRoot\Revit 2027")) {
    throw 'An unselected version was affected or the selected older package was not retired.'
}
$shared=Join-Path $env:LOCALAPPDATA 'bimTD\MCP'
Assert-ClaudeRegistration $shared
if ((Get-FileHash -LiteralPath "$shared\bimTD-MCP.exe").Hash -ne $nodeHash) {throw 'Shared MCP differs from the packaged server.'}
$backupsBefore=@(Get-ChildItem -LiteralPath (Split-Path $claudeConfig) -Filter '*.bak').Count
$again=@(Invoke-YearSelection $two $batchRoot $detected)
for ($i=0;$i -lt 2;$i++) {
    if ($target.GetField('Destination',$instance).GetValue($again[$i]) -ne $destinations[$i]) {throw 'Repeat selection created duplicate packages.'}
}
if (@(Get-ChildItem -LiteralPath (Split-Path $claudeConfig) -Filter '*.bak').Count -ne $backupsBefore) {throw 'Repeated setup rewrote shared MCP settings.'}
$changed=[Func[int,string]]{param($y) 'net10.0-windows'}
$partial=@(Invoke-YearSelection $two $batchRoot $changed)
if (!$target.GetField('Error',$instance).GetValue($partial[0]) -or
    $target.GetField('Destination',$instance).GetValue($partial[1]) -ne $destinations[1]) {
    throw 'One incompatible version blocked installation of the next year.'
}
$remove.Invoke($null,[object[]]@(2024))
Assert-ClaudeRegistration $shared
if (!(Test-Path -LiteralPath "$shared\bimTD-MCP.exe") -or !(Test-Path -LiteralPath "$reg\2026\BIMTD.Revit.addin")) {
    throw 'Removing one year affected the remaining installation.'
}
Write-Output 'PASS one-click install and replacement across years, skipped years, partial failure, repeat install and shared MCP'
