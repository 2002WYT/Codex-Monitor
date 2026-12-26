@echo off
setlocal
cd /d "%~dp0"
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
dotnet restore src\CodexMonitor.csproj -r win-x64 --locked-mode -p:SelfContained=true || goto :failed
dotnet publish src\CodexMonitor.csproj --no-restore -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o "%CD%\Windows" || goto :failed
if not exist "Windows\CodexMonitor.exe" goto :failed
echo Ready: "%CD%\Windows\CodexMonitor.exe"
exit /b 0
:failed
echo Build failed. Close Codex Monitor before rebuilding.
if not defined CM_CI pause
exit /b 1
