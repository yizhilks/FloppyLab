@echo off
setlocal
cd /d "%~dp0"
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /platform:x64 /win32res:app.res /out:..\FloppyLab-local.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll Main.cs Engine.cs Device.cs IoWatch.cs
exit /b %errorlevel%
