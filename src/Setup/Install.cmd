@echo off
rem Installs Navisworks MCP for the current Windows user (see Manual.html).
rem Runs the setup with dotnet.exe: managed PCs often block new unsigned .exe files, dotnet.exe is allowed.
setlocal
set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
set "SETUP=%~dp0setup\NavisworksMcp.Setup.dll"

if not exist "%SETUP%" (
    echo The setup files are missing next to Install.cmd.
    echo Unzip the whole download into a folder first, then run Install.cmd from that folder.
    pause
    exit /b 1
)
if not exist "%DOTNET%" (
    echo .NET is not installed. Install the ASP.NET Core Runtime 8 first:
    echo     winget install Microsoft.DotNet.AspNetCore.8
    echo or download "ASP.NET Core Runtime 8 - Windows x64" from https://dotnet.microsoft.com/download/dotnet/8.0
    pause
    exit /b 1
)

"%DOTNET%" "%SETUP%" %*
set "CODE=%ERRORLEVEL%"
rem A negative code comes from dotnet itself (e.g. .NET 8 missing); the setup pauses on its own errors.
if %CODE% lss 0 (
    echo.
    echo Install the ASP.NET Core Runtime 8 ^(x64^): winget install Microsoft.DotNet.AspNetCore.8
    pause
)
exit /b %CODE%
