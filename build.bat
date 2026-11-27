@echo off
setlocal
title Build BF3 VU Server Studio v2.1

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
    echo [ERROR] .NET Framework 4.0 compiler ^(csc.exe^) was not found on this PC.
    pause
    exit /b 1
)

echo Compiling BF3 VU Server Studio v2.1 from source...
if exist "src\vu.ico" (
    "%CSC%" /nologo /warn:4 /target:winexe /out:"BF3-VU-Server-Studio.exe" /win32icon:"src\vu.ico" "src\LauncherBF3.cs"
) else (
    "%CSC%" /nologo /warn:4 /target:winexe /out:"BF3-VU-Server-Studio.exe" "src\LauncherBF3.cs"
)

if errorlevel 1 (
    echo.
    echo [ERROR] Compilation failed.
    pause
    exit /b 1
)

echo.
echo [OK] Compiled successfully: BF3-VU-Server-Studio.exe
echo You can now run BF3-VU-Server-Studio.exe directly.
pause
