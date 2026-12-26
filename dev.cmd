@echo off
setlocal
cd /d "%~dp0"
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
dotnet restore src\CodexMonitor.csproj --locked-mode || goto :failed
dotnet run --project src\CodexMonitor.csproj --no-restore || goto :failed
exit /b 0
:failed
if not defined CM_CI pause
exit /b 1
