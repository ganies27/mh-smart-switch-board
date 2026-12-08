@echo off
setlocal
title MH Smart Switch Board - uninstall

set "TARGET=%APPDATA%\Autodesk\ApplicationPlugins\MH.SmartSwitchBoard.bundle"

tasklist /fi "imagename eq Revit.exe" 2>nul | find /i "Revit.exe" >nul
if not errorlevel 1 (
    echo Revit is running. Please close Revit, then run this again.
    pause
    exit /b 1
)

if exist "%TARGET%" (
    rmdir /s /q "%TARGET%"
    echo Removed: %TARGET%
) else (
    echo Nothing to remove - the add-in is not installed for this user.
)
echo.
echo (Your project files are not touched. Boards already placed stay in your models.)
pause
endlocal
