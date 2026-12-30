@echo off
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (echo The .NET Framework compiler was not found. & pause & exit /b 1)
echo Building PulseBar...
"%CSC%" /nologo /target:winexe /optimize+ /out:PulseBar.exe /win32manifest:app.manifest /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll src\*.cs
if errorlevel 1 (echo. & echo Build failed. If PulseBar is running, exit it first. Otherwise copy the text above and send it to me. & pause & exit /b 1)
start "" "%~dp0PulseBar.exe"
