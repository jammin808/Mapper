@echo off
rem Starts the lab kit in the PowerShell every Windows has. PSModulePath is cleared for it alone: started from PowerShell 7, the older one
rem would be handed the newer one's modules. The kit's own answers are 0 done, 2 stopped before it measured, 3 a fault of its own; 1 is
rem PowerShell's, when the script did not start: Windows did not let it, or a word after lab-kit.cmd lacks what belongs to it.
setlocal
set "PSModulePath="
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%~dp0lab-kit.ps1" %*
set "ANSWER=%ERRORLEVEL%"
if "%ANSWER%"=="1" echo.
if "%ANSWER%"=="1" echo The kit did not start. Nothing was measured and nothing was written. The words above say why.
if "%ANSWER%"=="1" echo Either a rule set for this computer blocks scripts, and the kit does not work around that, or a word typed after lab-kit.cmd is not whole.
if "%~1"=="" pause
exit /b %ANSWER%
