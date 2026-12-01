; Pulsar Windows Desktop Installer (Phase 7)
; Per-user standard installation (no administrator elevation required).
; Preserves %LocalAppData%\Pulsar settings and DPAPI paired-device grants across upgrades.

#define MyAppName "Pulsar"
#define MyAppVersion "0.7.0"
#define MyAppExeName "Pulsar.Desktop.exe"
#define PublishDir "..\artifacts\publish\win-x64"

[Setup]
AppId={{8D62A1B4-4F0F-4A4E-B8C3-9E2E6C41B912}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=Pulsar-Setup
SetupIconFile=..\backend\Pulsar.Desktop\Assets\Pulsar.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
CloseApplications=force
CloseApplicationsFilter=Pulsar.Desktop.exe
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\Pulsar.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\Assets\Pulsar.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  UserDataDir: string;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    UserDataDir := ExpandConstant('{localappdata}\Pulsar');
    if DirExists(UserDataDir) then
    begin
      if MsgBox('Do you also want to remove your personal Pulsar settings, TLS host identity, and paired-device credentials in:' + #13#10 + UserDataDir + #13#10#13#10 + 'Choose No to keep them for future installations.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      begin
        DelTree(UserDataDir, True, True, True);
      end;
    end;
  end;
end;
