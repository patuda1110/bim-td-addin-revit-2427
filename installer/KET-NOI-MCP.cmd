@echo off
setlocal
chcp 65001 >nul
echo 1. Claude Desktop
echo 2. Codex Desktop
choice /C 12 /N /M "Chọn ứng dụng [1/2]: "
set "selection=%errorlevel%"
if "%selection%"=="1" (set "app=Claude") else if "%selection%"=="2" (set "app=Codex") else exit /b 1
set "runtime=%~dp0node\node.exe"
if not exist "%runtime%" set "runtime=node.exe"
"%runtime%" "%~dp0scripts\Configure-Desktop.mjs" "%app%"
set "result=%errorlevel%"
if "%result%"=="0" echo Thoát hẳn rồi mở lại ứng dụng đã chọn để nạp cấu hình MCP.
pause
exit /b %result%

