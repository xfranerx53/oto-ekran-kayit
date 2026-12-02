; OtoEkranKayıt — Inno Setup betiği
; Derleme: ISCC.exe /DMyAppVersion=1.0.0 installer\setup.iss
#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif
#define MyAppName "OtoEkranKayıt"
#define MyAppExe "OtoEkranKayit.exe"

[Setup]
AppId={{B3F6C2A0-7D1E-4C55-9A3B-2E8F5D6A1C90}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=MAG AMBALAJ
DefaultDirName={autopf}\OtoEkranKayit
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=OtoEkranKayit-Setup
SetupIconFile=..\src\OtoEkranKayit\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExe}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=no
RestartApplications=no

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExe}"; Description: "{#MyAppName} uygulamasını şimdi başlat"; Flags: nowait postinstall skipifsilent
; Sessiz kurulumda (otomatik güncelleme dahil) uygulama kendiliğinden yeniden açılır
Filename: "{app}\{#MyAppExe}"; Parameters: "--tray"; Flags: nowait skipifnotsilent

[UninstallDelete]
Type: filesandordirs; Name: "{userappdata}\OtoEkranKayit"

[Code]
procedure StopRunningApp();
var
  R: Integer;
  AppDir, Ps: String;
begin
  { Çalışan örneği kapat (/T yok: güncellemeyi başlatan uygulamanın çocuğu olan kurulum da ölmesin).
    Yarım kalan kayıt bir sonraki açılışta onarılır. }
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#MyAppExe}', '', SW_HIDE, ewWaitUntilTerminated, R);

  { Yalnızca bu uygulamanın klasöründeki ffmpeg işlemini kapat (dosya kilidi kurulumu engellemesin) }
  AppDir := ExpandConstant('{app}');
  StringChangeEx(AppDir, '''', '''''', True);
  Ps := '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command "Get-Process ffmpeg -ErrorAction SilentlyContinue | Where-Object { $_.Path -like ''' + AppDir + '\ffmpeg\*'' } | Stop-Process -Force"';
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Ps, '', SW_HIDE, ewWaitUntilTerminated, R);
  Sleep(700);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningApp();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningApp();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', 'OtoEkranKayit');
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers',
      ExpandConstant('{app}\ffmpeg\ffmpeg.exe'));
  end;
end;
