[CmdletBinding(SupportsShouldProcess=$true)]
param([ValidateRange(2022,2027)][int]$Year=2023,[switch]$RemoveCodex)
$ErrorActionPreference='Stop'
$manifest=Join-Path $env:APPDATA "Autodesk\Revit\Addins\$Year\BIMTD.Revit.addin"
if (Test-Path -LiteralPath $manifest) {
    [xml]$xml=Get-Content -LiteralPath $manifest -Raw
    if ($xml.RevitAddIns.AddIn.AddInId -ne 'd5ddba02-6966-4e40-bc43-7d1bb8ba8a2c') { throw 'Manifest khong thuoc BIM TD; dung.' }
    if ($PSCmdlet.ShouldProcess($manifest,'Disable BIM TD registration')) { Move-Item -LiteralPath $manifest -Destination ($manifest+'.disabled-'+(Get-Date -Format 'yyyyMMddHHmmssfff')) }
}
if ($RemoveCodex -and $PSCmdlet.ShouldProcess('bim-td-revit','Remove MCP registration from Codex')) {
    $codex=(Get-Command codex.cmd -ErrorAction Stop).Source
    & $codex mcp remove bim-td-revit
    if ($LASTEXITCODE -ne 0) { throw 'Khong go duoc dang ky Codex.' }
}
Write-Output 'Ma nguon, binaries, backups va du lieu duoc giu nguyen. Khoi dong lai Revit neu dang mo.'
