@echo off
setlocal
set "pir=D:\Knx\Code\sensorinfrared\doc\database\MotionSensor-PIR\Test Project MotionSensor-PIR 0000000040.knxproj"
set "project=%ProgramData%\KNX\ETS6\ProjectStore\P-0007"
if not exist "%pir%" goto generic
if not exist "%project%\P" goto generic
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start.ps1" -Preview -ParameterFile "%pir%" -EtsProject "%project%" -ReadParameters
exit /b %errorlevel%
:generic
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start.ps1" -Preview
endlocal
