@echo off
setlocal
cd /d "%~dp0"
if not exist "Windows\CodexMonitor.exe" call build.cmd
if not exist "Windows\CodexMonitor.exe" exit /b 1
if not defined ISCC if exist "%ProgramFiles%\Inno Setup 7\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "%LocalAppData%\Programs\Inno Setup 7\ISCC.exe" set "ISCC=%LocalAppData%\Programs\Inno Setup 7\ISCC.exe"
if not defined ISCC if exist "evidence\installer-tools\Inno\ISCC.exe" set "ISCC=%CD%\evidence\installer-tools\Inno\ISCC.exe"
if not defined ISCC set "ISCC=ISCC.exe"
"%ISCC%" /Q "installer\Monitor.iss"
if errorlevel 1 goto :failed
exit /b 0
:failed
echo Build failed. Set ISCC to the full path of the Inno Setup 7 compiler.
if not defined CM_CI pause
exit /b 1
