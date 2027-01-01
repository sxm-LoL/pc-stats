; Builds PcStats-Setup.exe from the published app in ..\dist
#ifndef Version
  #define Version "1.0.0"
#endif

[Setup]
AppId={{7C1E4B2A-9D3F-4E6B-A1C8-52F0B7D94E13}
AppName=PC Stats
AppVersion={#Version}
DefaultDirName={autopf}\PC Stats
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\PcStats.exe
CloseApplications=force
OutputDir=..\setup
OutputBaseFilename=PcStats-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked
Name: "startup"; Description: "Start PC Stats in the tray when I sign in"

[Files]
Source: "..\dist\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\PC Stats"; Filename: "{app}\PcStats.exe"
Name: "{autodesktop}\PC Stats"; Filename: "{app}\PcStats.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PcStats.exe"; Parameters: "--startup on"; Flags: runhidden; Tasks: startup; Check: not IsUpdate
; The app updating itself: open it again the way it was.
Filename: "{app}\PcStats.exe"; Parameters: "{code:ReopenArguments}"; Flags: nowait; Check: IsUpdate
Filename: "{app}\PcStats.exe"; Description: "Open PC Stats now"; Flags: postinstall nowait skipifsilent shellexec

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM PcStats.exe"; Flags: runhidden; RunOnceId: "Close"
Filename: "{app}\PcStats.exe"; Parameters: "--startup off"; Flags: runhidden; RunOnceId: "Startup"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\updates"

[Code]
function HasSwitch(Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then
      Result := True;
end;

// Passed by the app when it updates itself. The startup choice made in the app is then left alone.
function IsUpdate: Boolean;
begin
  Result := HasSwitch('/UPDATE');
end;

function ReopenArguments(Param: String): String;
begin
  Result := '';
  if HasSwitch('/TRAY') then
    Result := '--tray';
end;

// The app may be sitting in the tray; close it so an update can replace its files.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM PcStats.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := '';
end;
