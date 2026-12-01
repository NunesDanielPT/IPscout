; Instalador do IPscout (Inno Setup 6)
; Compilado automaticamente no GitHub Actions: iscc /DMyAppVersion=1.0.N installer\IPscout.iss

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#define MyAppName "IPscout"
#define MyAppExe "IPscout.exe"
#define MyAppPublisher "Daniel Nunes"
#define MyAppUrl "https://github.com/NunesDanielPT/ipscout"

[Setup]
AppId={{3E7B9A51-2C4D-4F8E-A6B1-9D0E5C2F7A13}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppUrl}
AppSupportURL={#MyAppUrl}
AppUpdatesURL={#MyAppUrl}/releases
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=IPscout-Setup-{#MyAppVersion}
SetupIconFile=..\assets\ipscout.ico
UninstallDisplayIcon={app}\{#MyAppExe}
UninstallDisplayName={#MyAppName}
WizardStyle=modern
WizardImageFile=..\assets\installer-side.bmp
WizardSmallImageFile=..\assets\installer-small.bmp
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
ShowLanguageDialog=yes
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=IPscout — encontrar e ligar equipamentos de rede

[Languages]
Name: "pt"; MessagesFile: "compiler:Languages\Portuguese.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
pt.DesktopIcon=Criar atalho no ambiente de trabalho
en.DesktopIcon=Create a desktop shortcut
pt.Launch=Abrir o IPscout
en.Launch=Launch IPscout

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Registry]
; idioma escolhido no instalador -> idioma inicial da app
Root: HKCU; Subkey: "Software\IPscout"; ValueType: string; ValueName: "InstallLanguage"; ValueData: "{language}"; Flags: uninsdeletekey

[Run]
; firewall: respostas de descoberta (mDNS, ONVIF, UPnP) na rede local
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""IPscout"""; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""IPscout"" dir=in action=allow program=""{app}\{#MyAppExe}"" enable=yes profile=any"; Flags: runhidden waituntilterminated
Filename: "{app}\{#MyAppExe}"; Description: "{cm:Launch}"; Flags: nowait postinstall shellexec; Check: not IsVerySilent

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""IPscout"""; Flags: runhidden; RunOnceId: "DelFirewall"

[Code]
function IsVerySilent: Boolean;
var
  i: Integer;
begin
  Result := False;
  for i := 1 to ParamCount do
    if CompareText(ParamStr(i), '/VERYSILENT') = 0 then
      Result := True;
end;
