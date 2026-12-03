; Gözcü for Windows — kullanıcı kurulumu (yönetici izni İSTEMEZ).
; Kaldırma, Engelsiz Erişim açık kaldıysa onun sistem değişikliklerini de geri alır (yalnız o zaman yönetici onayı ister).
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

; Engelsiz Erişim'in sistemdeki izleri bundan ÖNCE geri alınır: [Code] CurUninstallStepChanged(usUninstall).
[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM Gozcu.exe /F"; Flags: runhidden; RunOnceId: "GozcuKapat"

[UninstallDelete]
Type: filesandordirs; Name: "{app}"
; Engelsiz Erişim'in indirdiği motor (zapret winws); Araclar klasörü yalnız boş kaldıysa silinir.
Type: filesandordirs; Name: "{localappdata}\Gozcu\Araclar\zapret-*"
Type: dirifempty; Name: "{localappdata}\Gozcu\Araclar"

[Code]
const
  ErisimHizmetAnahtari = 'SYSTEM\CurrentControlSet\Services\GozcuErisim';

function ShouldRelaunch: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:RELAUNCH|0}') = '1');
end;

{ AccessEngine.InstallDir: hizmetin ikilileri ve eski DNS ayarının yedeği (dns-yedek.json) burada durur. }
function ErisimKlasoru: String;
begin
  Result := ExpandConstant('{commonpf64}\Gozcu\Erisim');
end;

function EvetHayir(Deger: Boolean): String;
begin
  if Deger then Result := 'evet' else Result := 'hayır';
end;

function ErisimIziVar: Boolean;
begin
  Result := RegKeyExists(HKLM64, ErisimHizmetAnahtari)
    or FileExists(ErisimKlasoru + '\dns-yedek.json')
    or DirExists(ErisimKlasoru);
end;

{ Kullanıcı Engelsiz Erişim > Kaldır'a basmadan Gözcü'yü kaldırırsa: sayfanın Kaldır'ının yönetici adımı
  (AccessAdmin "kaldir") Gözcü dosyaları silinmeden önce çalışır. GozcuErisim hizmeti, WinDivert sürücüsü,
  Program Files\Gozcu\Erisim ve bağdaştırıcı DNS'i (dns-yedek.json) geri alınır.
  İz yoksa hiçbir şey çalışmaz. Kaldırıcı zaten yöneticiyse doğrudan çalışır (UAC yok); değilse bir kez onay ister.
  Hiçbir hata kaldırmayı durdurmaz. }
procedure ErisimGeriAl;
var
  Exe, Veri, Sonuc, Parametre, Neden, Icerik: String;
  Metin: AnsiString;
  Kod: Integer;
  Basladi, Tamam: Boolean;
begin
  if not ErisimIziVar then
  begin
    Log('Engelsiz Erişim: sistemde iz yok, yönetici adımı atlandı.');
    exit;
  end;
  Exe := ExpandConstant('{app}\Gozcu.exe');
  Veri := ExpandConstant('{userappdata}\Gozcu');
  Sonuc := Veri + '\erisim-sonuc.json';
  DeleteFile(Sonuc);
  { Ayar ve indirme klasörü açıkça verilir: başka bir yönetici hesabıyla onaylansa da bu kullanıcının klasörleri kullanılır. }
  Parametre := '--erisim-yonetici kaldir "' + Veri + '" "' + ExpandConstant('{localappdata}\Gozcu\Araclar') + '"';
  Kod := 0;
  Basladi := False;
  try
    if IsAdmin then
    begin
      Log('Engelsiz Erişim: geri alınıyor (kaldırıcı zaten yönetici, UAC sorulmadı).');
      Basladi := Exec(Exe, Parametre, '', SW_HIDE, ewWaitUntilTerminated, Kod);
    end
    else
    begin
      Log('Engelsiz Erişim: geri alınıyor (yönetici onayı isteniyor).');
      Basladi := ShellExec('runas', Exe, Parametre, '', SW_HIDE, ewWaitUntilTerminated, Kod);
    end;
  except
    Log('Engelsiz Erişim: yönetici adımı başlatılamadı: ' + GetExceptionMessage);
  end;
  if LoadStringFromFile(Sonuc, Metin) then
  begin
    Icerik := Metin;
    Log('Engelsiz Erişim sonucu: ' + Icerik);
    Tamam := Pos('"Ok":true', Icerik) > 0;
  end
  else
    Tamam := Basladi and (Kod = 0);
  DeleteFile(Sonuc);
  Log('Engelsiz Erişim: başladı=' + EvetHayir(Basladi) + ' kod=' + IntToStr(Kod) + ' tamam=' + EvetHayir(Tamam));
  if Tamam or UninstallSilent then exit;
  if not Basladi and (Kod = 1223) then Neden := 'yönetici izni verilmedi'
  else if not Basladi then Neden := SysErrorMessage(Kod)
  else Neden := 'ayrıntı Gözcü günlüğünde (%APPDATA%\Gozcu\gozcu.log)';
  MsgBox('Engelsiz Erişim’in sistemdeki ayarları (hizmet, WinDivert sürücüsü, DNS) geri alınamadı: ' + Neden + '.' + #13#10#13#10 +
    'Gözcü yine de kaldırılacak. Temizlemek için Gözcü’yü yeniden kurup Engelsiz Erişim > Kaldır’a bas.', mbError, MB_OK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then ErisimGeriAl;
end;
