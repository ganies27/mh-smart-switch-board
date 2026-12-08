; Inno Setup script - makes a single Setup.exe that installs the bundle for the current user.
; Build:  ISCC /DAppVersion=1.0.0 installer\MH.SmartSwitchBoard.iss   (build.cmd does this when Inno Setup is installed)
; Input:  dist\bundle\MH.SmartSwitchBoard.bundle  (created by build.cmd)

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{B7C9E2D4-3A15-4F08-9E6B-2D8A41C5F7E3}
AppName=MH Smart Switch Board
AppVersion={#AppVersion}
AppPublisher=Genesis Tech Engineers
; Per-user install into the Autodesk plug-in folder: no admin rights, Revit finds it on next start.
PrivilegesRequired=lowest
DefaultDirName={userappdata}\Autodesk\ApplicationPlugins\MH.SmartSwitchBoard.bundle
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=no
OutputDir=..\dist
OutputBaseFilename=MH.SmartSwitchBoard_Setup_{#AppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName=MH Smart Switch Board (Revit 2027)
CloseApplications=no

[Files]
; Program files: always replaced.
Source: "..\dist\bundle\MH.SmartSwitchBoard.bundle\*"; DestDir: "{app}"; Excludes: "Contents\Data\*"; Flags: recursesubdirs createallsubdirs ignoreversion
; User-editable data: copied only if missing, so an upgrade never overwrites the user's edits.
Source: "..\dist\bundle\MH.SmartSwitchBoard.bundle\Contents\Data\*"; DestDir: "{app}\Contents\Data"; Flags: onlyifdoesntexist

[Code]
function InitializeSetup(): Boolean;
var
  ResultCode: Integer;
begin
  Result := True;
  // tasklist returns 0 when Revit.exe is found.
  if Exec('cmd.exe', '/c tasklist /fi "imagename eq Revit.exe" | find /i "Revit.exe"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    if ResultCode = 0 then
    begin
      MsgBox('Revit is running. Please close Revit and run the installer again.', mbError, MB_OK);
      Result := False;
    end;
end;
