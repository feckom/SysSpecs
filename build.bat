@echo off
rem Builds the portable single-file SysSpecs.exe into .\publish
setlocal
cd /d "%~dp0"

echo Building SysSpecs (Release, win-x64, single file)...
dotnet publish SysSpecs.csproj -c Release -o publish
if errorlevel 1 (
    echo.
    echo BUILD FAILED
    if /i not "%~1"=="--ci" pause
    exit /b 1
)

echo.
echo Done: %~dp0publish\SysSpecs.exe
exit /b 0
