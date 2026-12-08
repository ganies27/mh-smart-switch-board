@echo off
setlocal
title MH Smart Switch Board - install

rem Installs the add-in for the current Windows user. No administrator rights needed.
rem Revit loads it the next time it starts.

set "SRC=%~dp0MH.SmartSwitchBoard.bundle"
set "TARGET=%APPDATA%\Autodesk\ApplicationPlugins\MH.SmartSwitchBoard.bundle"
set "BACKUP=%TEMP%\MH_SB_Data_backup"

if not exist "%SRC%\PackageContents.xml" (
    if exist "%~dp0..\build.cmd" (
        echo This is the SOURCE folder - it has no built add-in yet.
        echo.
        echo   1. Double-click build.cmd in the main folder ^(one level up^).
        echo   2. It creates  dist\MH.SmartSwitchBoard_1.0.0.zip
        echo   3. Unzip that file and run the Install.cmd inside it.
    ) else (
        echo Cannot find MH.SmartSwitchBoard.bundle next to this file.
        echo Unzip the whole download first, then run Install.cmd from the unzipped folder.
    )
    pause
    exit /b 1
)

tasklist /fi "imagename eq Revit.exe" 2>nul | find /i "Revit.exe" >nul
if not errorlevel 1 (
    echo Revit is running. Please close Revit, then run this installer again.
    pause
    exit /b 1
)

rem Keep the user's edited settings / BOM wording / size table when upgrading.
if exist "%BACKUP%" rmdir /s /q "%BACKUP%"
if exist "%TARGET%\Contents\Data" xcopy /e /i /y /q "%TARGET%\Contents\Data" "%BACKUP%" >nul

if exist "%TARGET%" rmdir /s /q "%TARGET%"
xcopy /e /i /y /q "%SRC%" "%TARGET%" >nul
if errorlevel 1 (
    echo Copy failed. Is the folder in use?  %TARGET%
    pause
    exit /b 1
)

if exist "%BACKUP%" (
    xcopy /e /i /y /q "%BACKUP%" "%TARGET%\Contents\Data" >nul
    rmdir /s /q "%BACKUP%"
    echo Your existing settings were kept.
)

rem Files from a downloaded zip carry a "downloaded from the internet" mark that makes Windows block DLLs.
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -Recurse -LiteralPath '%TARGET%' | Unblock-File" >nul 2>&1

echo.
echo Installed to:
echo   %TARGET%
echo.
echo Start Revit 2027. Revit asks once whether to trust the add-in: choose "Always Load".
echo You will find a "MH Switchboard" tab in the ribbon.
echo.
pause
endlocal
