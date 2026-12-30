@echo off
setlocal
cd /d "%~dp0" || exit /b 1
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo Could not find the 64-bit .NET Framework C# compiler.
    exit /b 1
)
if not defined TEMP exit /b 1
set "WORK=%TEMP%\FloppyLab-%RANDOM%-%RANDOM%"
mkdir "%WORK%" || exit /b 1
"%CSC%" /nologo /codepage:65001 /target:exe /define:TEST /main:FloppyLab.Tests /out:"%WORK%\Tests.exe" Engine.cs Device.cs IoWatch.cs Tests.cs
if errorlevel 1 exit /b 1
pushd "%WORK%" || exit /b 1
Tests.exe
set "RC=%errorlevel%"
if "%RC%"=="0" echo FAT12 test image: "%WORK%\test.img"
popd
exit /b %RC%
