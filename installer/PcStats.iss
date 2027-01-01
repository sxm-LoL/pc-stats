; Builds PcStats-Setup.exe from the published app in ..\dist
[Setup]
AppId={{7C1E4B2A-9D3F-4E6B-A1C8-52F0B7D94E13}
AppName=PC Stats
AppVersion=1.0.0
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
Filename: "{app}\PcStats.exe"; Parameters: "--startup on"; Flags: runhidden; Tasks: startup
Filename: "{app}\PcStats.exe"; Description: "Open PC Stats now"; Flags: postinstall nowait skipifsilent shellexec

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM PcStats.exe"; Flags: runhidden; RunOnceId: "Close"
Filename: "{app}\PcStats.exe"; Parameters: "--startup off"; Flags: runhidden; RunOnceId: "Startup"

[Code]
// The app may be sitting in the tray; close it so an update can replace its files.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM PcStats.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := '';
end;
