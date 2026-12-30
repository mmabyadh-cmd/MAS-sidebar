@echo off
setlocal
cd /d "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework 4.x C# compiler was not found.
    echo Install the .NET Framework Developer Pack or build tools, then try again.
    pause
    exit /b 1
)

if not exist "Sidebar.cs" (
    echo ERROR: Sidebar.cs was not found.
    echo Place this script in the MAS-sidebar source root beside the .cs files and app.manifest.
    pause
    exit /b 1
)
if not exist "app.manifest" (
    echo ERROR: app.manifest was not found in the project root.
    pause
    exit /b 1
)

if not exist "dist" mkdir "dist"

echo Building MAS-sidebar from source files in the project root...
"%CSC%" /nologo /target:winexe /optimize+ /out:"dist\MAS-sidebar.exe" /win32manifest:"app.manifest" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll *.cs
if errorlevel 1 (
    echo.
    echo BUILD FAILED. No executable was launched.
    pause
    exit /b 1
)

if not exist "dist\MAS-sidebar.exe" (
    echo ERROR: Compiler returned success, but dist\MAS-sidebar.exe was not created.
    pause
    exit /b 1
)

echo.
echo BUILD SUCCEEDED: dist\MAS-sidebar.exe
 echo NOTE: This unsigned build will still show an unknown-publisher or SmartScreen warning.
start "" "%~dp0dist\MAS-sidebar.exe"
exit /b 0
