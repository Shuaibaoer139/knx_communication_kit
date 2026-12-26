@echo off
setlocal
if not "%~1"=="" goto supplied
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start.ps1" -Preview
exit /b %errorlevel%
:supplied
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start.ps1" -Preview -ParameterFile "%~f1"
exit /b %errorlevel%
