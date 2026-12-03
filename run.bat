@echo off
rem Starts SysSpecs. Builds it first if publish\SysSpecs.exe is missing.
setlocal
cd /d "%~dp0"

if not exist "publish\SysSpecs.exe" (
    call "%~dp0build.bat"
    if errorlevel 1 exit /b 1
)

start "" "%~dp0publish\SysSpecs.exe"
exit /b 0
