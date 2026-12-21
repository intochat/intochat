#ifndef AppVersion
  #define AppVersion "0.0.0-local"
#endif
#ifndef Rid
  #define Rid "win-x64"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\..\artifacts\bundle\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\..\artifacts\release"
#endif
#ifndef OutputBaseFilename
  #define OutputBaseFilename "IntoChat-Setup-" + AppVersion + "-" + Rid
#endif

[Setup]
AppId={{7E8E1E56-7D9F-4C46-9F6A-34B8D4B74E21}
AppName=IntoChat OS
AppVersion={#AppVersion}
AppVerName=IntoChat OS {#AppVersion}
AppPublisher=IntoChat
AppPublisherURL=https://intochat.io
AppSupportURL=https://github.com/intochat/intochat/issues
AppUpdatesURL=https://releases.intochat.io
DefaultDirName={localappdata}\IntoChat OS
DefaultGroupName=IntoChat OS
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
SetupIconFile=..\..\..\ui\windows\runner\resources\app_icon.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\intochat_os_flutter.exe
UninstallDisplayName=IntoChat OS
ChangesEnvironment=yes
#if Rid == "win-arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif
#ifdef UseSignTool
SignTool=azsign
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "addtopath"; Description: "Add IntoChat CLI to User PATH"; GroupDescription: "System Integration"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\IntoChat OS"; Filename: "{app}\intochat_os_flutter.exe"
Name: "{autodesktop}\IntoChat OS"; Filename: "{app}\intochat_os_flutter.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Classes\intochat"; ValueType: string; ValueName: ""; ValueData: "URL:IntoChat OS Protocol"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\intochat"; ValueType: string; ValueName: "URL Protocol"; ValueData: ""
Root: HKCU; Subkey: "Software\Classes\intochat\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: """{app}\intochat_os_flutter.exe"",0"
Root: HKCU; Subkey: "Software\Classes\intochat\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\intochat_os_flutter.exe"" ""%1"""

[Run]
Filename: "{app}\intochat_os_flutter.exe"; Description: "{cm:LaunchProgram,IntoChat OS}"; Flags: nowait postinstall skipifsilent

[Code]
const
  EnvironmentKey = 'Environment';

procedure AddToUserPath(DirToAdd: string);
var
  CurrentPath: string;
begin
  if not RegQueryStringValue(HKCU, EnvironmentKey, 'Path', CurrentPath) then
    CurrentPath := '';
  if Pos(';' + Uppercase(DirToAdd) + ';', ';' + Uppercase(CurrentPath) + ';') > 0 then
    exit;
  if CurrentPath <> '' then
    CurrentPath := DirToAdd + ';' + CurrentPath
  else
    CurrentPath := DirToAdd;
  RegWriteExpandStringValue(HKCU, EnvironmentKey, 'Path', CurrentPath);
end;

procedure RemoveFromUserPath(DirToRemove: string);
var
  CurrentPath, UpperTarget, Segment, Rebuilt: string;
  P: Integer;
begin
  if not RegQueryStringValue(HKCU, EnvironmentKey, 'Path', CurrentPath) then
    exit;
  UpperTarget := Uppercase(DirToRemove);
  Rebuilt := '';
  while CurrentPath <> '' do
  begin
    P := Pos(';', CurrentPath);
    if P = 0 then
    begin
      Segment := CurrentPath;
      CurrentPath := '';
    end
    else
    begin
      Segment := Copy(CurrentPath, 1, P - 1);
      Delete(CurrentPath, 1, P);
    end;
    if (Segment <> '') and (Uppercase(Segment) <> UpperTarget) then
    begin
      if Rebuilt <> '' then
        Rebuilt := Rebuilt + ';' + Segment
      else
        Rebuilt := Segment;
    end;
  end;
  RegWriteExpandStringValue(HKCU, EnvironmentKey, 'Path', Rebuilt);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and WizardIsTaskSelected('addtopath') then
    AddToUserPath(ExpandConstant('{app}'));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RemoveFromUserPath(ExpandConstant('{app}'));
end;
