@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "MSBUILD=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
if not exist "%MSBUILD%" (
    echo DisplayKeep requires .NET Framework 4.8 on Windows x64. 1>&2
    exit /b 1
)
set "TARGET="
if "%~1"=="" set "TARGET=Build"
if /i "%~1"=="test" set "TARGET=Test"
if /i "%~1"=="uitest" set "TARGET=UiTest"
if not defined TARGET (
    echo Usage: build.cmd [test^|uitest] 1>&2
    exit /b 2
)
"%MSBUILD%" "%~dp0DisplayKeep.csproj" /nologo /v:normal /t:%TARGET% /p:Platform=x64 /p:Configuration=Release
exit /b %errorlevel%
