@echo off
setlocal
cd /d "%~dp0"
set DOTNET_CLI_TELEMETRY_OPTOUT=1
set DOTNET_NOLOGO=1
dotnet restore tests\Monitor.Tests.csproj --locked-mode || goto :failed
dotnet run --project tests\Monitor.Tests.csproj --no-restore -c Release || goto :failed
dotnet run --project tests\Monitor.Tests.csproj --no-build -c Release -- --clipboard || goto :failed
dotnet run --project tests\Monitor.Tests.csproj --no-build -c Release -- --editor || goto :failed
if not exist "Windows\CodexMonitor.exe" call build.cmd
if errorlevel 1 goto :failed
start "" /wait "Windows\CodexMonitor.exe" --check-demo
if errorlevel 1 goto :failed
start "" /wait "Windows\CodexMonitor.exe" --check-ui
if errorlevel 1 goto :failed
start "" /wait "Windows\CodexMonitor.exe" --check-frames
if errorlevel 1 goto :failed
start "" /wait "Windows\CodexMonitor.exe" --check-locales
if errorlevel 1 goto :failed
start "" /wait "Windows\CodexMonitor.exe" --check-stress
if errorlevel 1 goto :failed
start "" /wait "Windows\CodexMonitor.exe" --check-terminal
if errorlevel 1 goto :failed
type evidence\stress.txt
exit /b 0
:failed
echo Check failed.
if not defined CM_CI pause
exit /b 1
