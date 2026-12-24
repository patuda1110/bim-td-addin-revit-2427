@echo off
setlocal
chcp 65001 >nul
title bimTD - Claude Desktop
echo Ket noi bimTD voi Claude Desktop
echo.
powershell.exe -NoLogo -NoProfile -Command ^
  "$ErrorActionPreference='Stop'; try {" ^
  "$installs=@{}; foreach ($year in 2024..2027) {" ^
  "$manifest=Join-Path $env:APPDATA ('Autodesk\Revit\Addins\'+$year+'\BIMTD.Revit.addin'); if (!(Test-Path -LiteralPath $manifest -PathType Leaf)) {continue};" ^
  "$xml=New-Object System.Xml.XmlDocument; $xml.XmlResolver=$null; $xml.Load($manifest); $entry=$xml.RevitAddIns.AddIn;" ^
  "if ($entry.AddInId -ne 'd5ddba02-6966-4e40-bc43-7d1bb8ba8a2c' -or $entry.FullClassName -ne 'BimTd.Loader.App') {continue};" ^
  "$dll=Get-Item -LiteralPath $entry.Assembly -ErrorAction SilentlyContinue; if (!$dll -or $dll.Name -ne 'BimTd.Loader.dll') {continue};" ^
  "$root=$dll.Directory.Parent.Parent.Parent.Parent.Parent; if (!$root) {continue};" ^
  "$marker=Join-Path $root.FullName 'BIMTD.package.json'; if (!(Test-Path -LiteralPath $marker -PathType Leaf)) {continue};" ^
  "$package=Get-Content -Raw -Encoding UTF8 -LiteralPath $marker | ConvertFrom-Json; if ($package.product -ne 'BIM TD' -or $package.year -ne $year -or !$package.mcpIncluded) {continue};" ^
  "$installs[[string]$year]=$root.FullName };" ^
  "if (!$installs.Count) {throw 'Chua tim thay bimTD cho Revit 2024-2027. Hay chay bimTD-Revit-2024-2027.exe bang tai khoan Windows dang dung Claude.'};" ^
  "$years=@($installs.Keys | Sort-Object); $year=$years[0]; if ($years.Count -gt 1) {$year=Read-Host ('Nhap nam Revit dang dung ('+($years -join ', ')+')'); if (!$installs.ContainsKey($year)) {throw 'Nam Revit khong nam trong danh sach.'}};" ^
  "$root=$installs[$year]; Write-Host ('Revit '+$year+' - '+$root); $node=Join-Path $root 'node\node.exe'; $helper=Join-Path $root 'scripts\Configure-Desktop.mjs';" ^
  "if (!(Test-Path -LiteralPath $node -PathType Leaf) -or !(Test-Path -LiteralPath $helper -PathType Leaf) -or !(Test-Path -LiteralPath (Join-Path $root 'server\main.mjs') -PathType Leaf)) {throw 'Ban cai nay thieu cong cu MCP. Hay cai de bang bimTD-Revit-2024-2027.exe moi nhat, roi chay lai file nay.'};" ^
  "& $node $helper Claude; if ($LASTEXITCODE -ne 0) {exit $LASTEXITCODE}; Write-Host 'Mo du an Revit, bam bimTD > About > MCP Server > Start Server. Thoat han Claude Desktop (Quit), roi mo lai va hoi: Du an Revit nao dang mo?'; exit 0" ^
  "} catch {Write-Host $_.Exception.Message -ForegroundColor Red; exit 1}"
set "result=%errorlevel%"
pause
exit /b %result%
