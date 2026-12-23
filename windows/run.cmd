@echo off
setlocal
cd /d "%~dp0"
set "DOTNET_GENERATE_ASPNET_CERTIFICATE=false"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
if exist "%LOCALAPPDATA%\LineLens\dotnet\dotnet.exe" (
    set "DOTNET_ROOT=%LOCALAPPDATA%\LineLens\dotnet"
    set "PATH=%LOCALAPPDATA%\LineLens\dotnet;%PATH%"
)
dotnet run --project LineLens -c Release
if errorlevel 1 pause
