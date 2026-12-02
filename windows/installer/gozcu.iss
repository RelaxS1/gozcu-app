; Gözcü for Windows — kullanıcı kurulumu (yönetici izni İSTEMEZ).
; Derleme (GitHub Actions): ISCC /DAppVersion=2.2.0 /DSourceDir=<publish klasörü> /DOutDir=<çıktı> gozcu.iss
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\out"
#endif
#ifndef OutDir
  #define OutDir "..\..\dist"
#endif

[Setup]
AppId={{8C3B6E2A-5D41-4C7B-9E0A-6F2D1B9A7C11}
AppName=Gözcü
AppVersion={#AppVersion}
AppVerName=Gözcü {#AppVersion}
AppPublisher=Gözcü
DefaultDirName={localappdata}\Programs\Gozcu
DefaultGroupName=Gözcü
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
OutputDir={#OutDir}
OutputBaseFilename=Gozcu-Kurulum-{#AppVersion}
SetupIconFile=..\Gozcu.App\Assets\gozcu.ico
UninstallDisplayIcon={app}\Gozcu.exe
UninstallDisplayName=Gözcü
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=force
RestartApplications=no
MinVersion=10.0.17763

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "autostart"; Description: "Windows oturumu açılınca Gözcü'yü başlat"
Name: "desktopicon"; Description: "Masaüstüne kısayol koy"; Flags: unchecked

[Files]
Source: "{#SourceDir}\Gozcu.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Gözcü"; Filename: "{app}\Gozcu.exe"
Name: "{autodesktop}\Gözcü"; Filename: "{app}\Gozcu.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Gözcü"; ValueData: """{app}\Gozcu.exe"" --tray"; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Gozcu.exe"; Description: "Gözcü'yü şimdi başlat"; Flags: nowait postinstall skipifsilent
; Uygulama içi güncelleme ve terminal kurulumu: sessiz kurulum bitince Gözcü kendiliğinden açılır (/RELAUNCH=1).
Filename: "{app}\Gozcu.exe"; Parameters: "--tray"; Flags: nowait; Check: ShouldRelaunch

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM Gozcu.exe /F"; Flags: runhidden; RunOnceId: "GozcuKapat"

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
function ShouldRelaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;
