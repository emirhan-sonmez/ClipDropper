#ifndef MyAppVersion
  #define MyAppVersion "2.0.0"
#endif
#ifndef PublishDir
  #define PublishDir AddBackslash(SourcePath) + "..\publish"
#endif
#define MyAppName "ClipDropper"
#define MyAppPublisher "Emirhan Sonmez"
#define MyAppExeName "ClipDropper.exe"
#define MyAppURL "https://github.com/emirhan-sonmez/ClipDropper"
#define MyAppUserModelId "EmirhanSonmez.ClipDropper"

[Setup]
AppId={{F05A8969-B9A3-4E12-B7EE-DB748B21DF6E}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/issues
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\{#MyAppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
DisableReadyPage=yes
PrivilegesRequired=lowest
OutputDir={#SourcePath}output
OutputBaseFilename=ClipDropper-Setup-{#MyAppVersion}
SetupIconFile={#SourcePath}..\src\ClipDropper.App\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
WizardStyle=modern
WizardImageFile={#SourcePath}installer-wizard.png
WizardSmallImageFile={#SourcePath}installer-small.png
Compression=lzma2/max
SolidCompression=yes
MinVersion=10.0.19041
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no
LicenseFile={#SourcePath}..\..\LICENSE

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[CustomMessages]
english.RemoveData=Also remove paired devices and settings?
turkish.RemoveData=Eşlenmiş cihazlar ve ayarlar da kaldırılsın mı?

[Tasks]
Name: "startup"; Description: "{cm:AutoStartProgram,{#MyAppName}}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; AppUserModelID: "{#MyAppUserModelId}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "ClipDropper"; ValueData: """{app}\{#MyAppExeName}"" --background"; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#MyAppExeName}"; Flags: runhidden; RunOnceId: "StopClipDropper"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\*\shell\ClipDropper.SendToIphone');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\Directory\shell\ClipDropper.SendToIphone');
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\AppUserModelId\{#MyAppUserModelId}');
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ClipDropper');
    if (not UninstallSilent) and (MsgBox(CustomMessage('RemoveData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES) then
    begin
      RegDeleteKeyIncludingSubkeys(HKCU, 'Software\ClipDropper\v2');
      DelTree(ExpandConstant('{localappdata}\ClipDropper'), True, True, True);
    end;
  end;
end;
