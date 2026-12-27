#requires -Version 5.1
# Run with Windows PowerShell -STA. Supply BIMTD_QA_ENTRY in the test environment
# to additionally check successful submission in both visibility modes.
param([string]$BinFolder=(Join-Path $PSScriptRoot '..\bin\2024\net48'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework,PresentationCore,WindowsBase,System.Xaml
$metadata = Get-Content -LiteralPath "$BinFolder\build-info.json" -Raw | ConvertFrom-Json
$engine = [Reflection.Assembly]::LoadFrom((Join-Path $BinFolder $metadata.assemblyFile))
$windowType = $engine.GetType('BimTd.Revit.HelpChatWindow', $true)
$flags = [Reflection.BindingFlags]'Instance, NonPublic'
$ctor = $windowType.GetConstructor($flags, $null, [type[]]@([string],[string]), $null)
$owner = $ctor.Invoke([object[]]@([string]$metadata.year, [string](Join-Path $env:TEMP 'bimTD-Feedback-QA')))
$check = $windowType.GetMethod('ConfirmFeedbackFolderAccess', $flags)
$owner.WindowStartupLocation = 'Manual'
$owner.Left = -4500
$owner.Top = -4500
$owner.ShowActivated = $false

function Invoke-FeedbackButton([System.Windows.Controls.Button]$button) {
    $button.RaiseEvent([System.Windows.RoutedEventArgs]::new([System.Windows.Controls.Button]::ClickEvent))
}

$cases = @('cancel','retry')
if ($env:BIMTD_QA_ENTRY) { $cases += @('visible','edit-and-hide') }
try {
    $owner.Show()
    foreach ($case in $cases) {
        $script:problem = $null
        $script:boxes = $null
        $timer = [System.Windows.Threading.DispatcherTimer]::new()
        $timer.Interval = [TimeSpan]::FromMilliseconds(100)
        $timer.Add_Tick({
            $timer.Stop()
            $prompt = $owner.OwnedWindows[0]
            try {
                if ($prompt.Title -cne 'bimTD - Open Feedback Folder') { throw 'Incorrect dialog title.' }
                $children = $prompt.Content.Children
                $masked, $plain, $eye = $children[2].Children
                $script:boxes = @($masked, $plain)
                $warning = $children[3]
                $ok, $cancel = $children[4].Children
                if (!$ok.IsDefault -or !$cancel.IsCancel) { throw 'Default buttons missing.' }
                if (!$masked.IsVisible -or $plain.IsVisible -or $masked.Password -or $plain.Text -or
                    $eye.ToolTip -cne 'Show password') { throw 'Expected an empty, masked field.' }
                $masked.Password = [Guid]::NewGuid().ToString('N')
                $sample = $masked.Password
                Invoke-FeedbackButton $eye
                if ($masked.IsVisible -or $masked.Password -or !$plain.IsVisible -or $plain.Text -cne $sample -or
                    $eye.ToolTip -cne 'Hide password' -or $plain.IsUndoEnabled) { throw 'Reveal failed.' }
                if ($case -eq 'cancel') { $prompt.Close(); return }
                if ($case -eq 'retry') {
                    Invoke-FeedbackButton $ok
                    if (!$warning.IsVisible -or $plain.Text -or $masked.Password -or !$masked.IsVisible -or
                        $eye.ToolTip -cne 'Show password') { throw 'Invalid input was not cleared and masked.' }
                    if (!$env:BIMTD_QA_ENTRY) { $prompt.Close(); return }
                    $masked.Password = $env:BIMTD_QA_ENTRY
                    if ($warning.IsVisible) { throw 'Error retained on retry.' }
                } else {
                    $plain.Text = $env:BIMTD_QA_ENTRY
                    if ($case -eq 'edit-and-hide') {
                        Invoke-FeedbackButton $eye
                        if ($masked.Password -cne $env:BIMTD_QA_ENTRY -or $plain.Text) { throw 'Lost correction.' }
                        Invoke-FeedbackButton $eye
                        Invoke-FeedbackButton $eye
                    }
                }
                Invoke-FeedbackButton $ok
                if ($prompt.DialogResult -ne $true) { throw 'Valid input was rejected.' }
            } catch {
                $script:problem = $_.Exception.Message
                if ($prompt) { $prompt.Close() } else { $owner.Close() }
            }
        })
        $timer.Start()
        try { $answer = $check.Invoke($owner,$null) } finally { $timer.Stop() }
        if ($script:problem) { throw $script:problem }
        if (!$script:boxes -or $answer -ne ($case -ne 'cancel' -and [bool]$env:BIMTD_QA_ENTRY)) { throw "Unexpected result for $case." }
        if ($script:boxes[0].Password -or $script:boxes[1].Text) { throw 'Fields not cleared on close.' }
        Write-Output "PASS $case ($($metadata.version))"
    }
} finally { $owner.Close() }
