@echo off
setlocal
chcp 65001 >nul
echo 1. Claude Desktop
echo 2. Codex
echo 3. Antigravity
choice /C 123 /N /M "Choose [1/2/3] "
set "selection=%errorlevel%"
if "%selection%"=="1" (set "app=claude") else if "%selection%"=="2" (set "app=codex") else if "%selection%"=="3" (set "app=antigravity") else exit /b 1
"%~dp0bimTD-MCP.exe" --configure "%app%"
set "result=%errorlevel%"
if "%result%"=="0" echo Thoát hẳn rồi mở lại ứng dụng đã chọn để nạp cấu hình MCP.
pause
exit /b %result%

