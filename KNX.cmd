@echo off
setlocal
set "pir=D:\Knx\Code\sensorinfrared\doc\database\MotionSensor-PIR\Test Project MotionSensor-PIR 0000000040.knxproj"
set "project=%ProgramData%\KNX\ETS6\ProjectStore\P-0007"
if not "%~1"=="" goto supplied
if not exist "%pir%" goto generic
if not exist "%project%\P" goto product
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start.ps1" -Preview -ParameterFile "%pir%" -EtsProject "%project%"
exit /b %errorlevel%
:supplied
set "pir=%~f1"
:product
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start.ps1" -Preview -ParameterFile "%pir%"
exit /b %errorlevel%
:generic
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start.ps1" -Preview
endlocal
