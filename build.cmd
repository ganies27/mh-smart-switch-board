@echo off
rem Double-click this file. It runs build.ps1 and keeps this window open so you can read the result.
cd /d "%~dp0"
title MH Smart Switch Board - build
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
set "RC=%ERRORLEVEL%"
echo.
if "%RC%"=="0" (
    echo Build finished.
) else (
    echo Build FAILED. Everything printed above is also saved in build-log.txt next to this file.
)
if not defined CI pause
exit /b %RC%
