; VPN Pripojenie 9.2 – inštalátor Inno Setup (Inno Setup 7 alebo 6.3+)
; Od v9 jediný inštalátor. Od v9.2 voliteľne JEDEN BALÍK: Cisco Secure Client (len VPN, MSI x64 aj ARM64),
; XML profily, firemné CA, nastavenia pripojení a aplikácia v jednom .exe.
;
; Zostavenie: build.cmd (zistí obsah priečinka balik\ a odovzdá ho ako /D…), ručne:
;   ISCC.exe VPN-Pripojenie.iss                          – len aplikácia (Cisco musí byť na PC)
;   ISCC.exe /DBalik /DCiscoX64=… /DCiscoArm64=… /DCiscoVersion=… /DBalikVerzia=… VPN-Pripojenie.iss
; Predpoklad: out\FiremnaVPN.exe a out\FiremnaVPN-Nastavenia.exe už zostavené cez build.cmd.
;
; Sada nasadenia (priečinok balik\ vedľa build.cmd alebo cesta v premennej VPN_SADA; len lokálne, NIKDY nie na GitHub):
;   cisco\windows-x64\cisco-secure-client-win-<v>-core-vpn-predeploy-k9.msi
;   cisco\windows-arm64\cisco-secure-client-win-arm64-<v>-core-vpn-predeploy-k9.msi
;   profily\*.xml     ca\*.cer|*.crt|*.pem     FiremnaVPN.ini     verzia.txt (nepovinné)
;   (tá istá sada slúži aj pre macOS a Linux – nasadenie\README.md; ich priečinky Windows ignoruje)
;
; Čo robí:
;   - balík: na stránke „Pripravené na inštaláciu“ ukáže, čo sa urobí (Cisco nainštaluje / aktualizuje / bez zmeny, profily, CA),
;   - balík: Cisco MSI (x64 alebo ARM64 podľa PC) sa nainštaluje PRED kopírovaním súborov; pri chybe sa nič ďalšie nezmení,
;     rovnaká alebo novšia verzia Cisca na PC sa ponechá; log C:\ProgramData\FiremnaVPN\cisco-msi.log,
;   - balík: profily a CA sa uložia do C:\ProgramData\FiremnaVPN\balik a cez FiremnaVPN-Nastavenia.exe /balik
;     sa doplnia do Cisca (iný profil s rovnakým menom sa zálohuje) a do úložiska počítača (Root / CA),
;   - nainštaluje aplikáciu do C:\Program Files\VPN Pripojenie; FiremnaVPN.ini z balíka prepíše miestny (záloha v ProgramData),
;     bez balíka existujúci FiremnaVPN.ini ponechá,
;   - skratky v ponuke Štart, voliteľne na ploche; autoštart do lišty; BypassDownloader; odstavenie okna Cisca (vratné),
;   - na konci každej inštalácie okno Kontrola inštalácie (pri tichej /kontrola /opravit /quiet → kontrola.log),
;   - spustí aplikáciu ako prihlásený používateľ (sprievodca: osobný certifikát – ten v balíku nie je),
;   - odinštalovanie: odstráni aplikáciu a kópiu balíka, vráti okno Cisca; Cisco, profily a CA ponechá.

#define AppName "VPN Pripojenie"
#define AppVersion "9.2"
; vydavateľ: fiktívny; skutočný názov sa zadá pri zostavení: ISCC /DAppPublisher="…" VPN-Pripojenie.iss
#ifndef AppPublisher
#define AppPublisher "Betatech, a.s."
#endif
#define AppExe "FiremnaVPN.exe"
#define SetExe "FiremnaVPN-Nastavenia.exe"

#ifdef Balik
#ifndef BalikDir
#define BalikDir "balik"
#endif
#define BalikIni BalikDir + "\FiremnaVPN.ini"
#ifndef BalikVerzia
#define BalikVerzia GetDateTimeString('yyyy.mm.dd', '', '')
#endif
#ifndef CiscoVersion
#define CiscoVersion ""
#endif
#ifndef PocetProfilov
#define PocetProfilov "0"
#endif
#ifndef PocetCA
#define PocetCA "0"
#endif
#ifndef NazvyProfilov
#define NazvyProfilov ""
#endif
#ifndef NazvyCA
#define NazvyCA ""
#endif
#define OutName "VPN-Pripojenie-" + AppVersion + "-balik-" + BalikVerzia
#else
#define BalikIni ""
#define OutName "VPN-Pripojenie-" + AppVersion
#endif

[Setup]
AppId={{6F2C1E0B-5D3A-4C8E-9B47-1A2F3C4D5E60}
AppName={#AppName}
AppVersion={#AppVersion}
#ifdef Balik
AppVerName={#AppName} {#AppVersion} (balík {#BalikVerzia})
#else
AppVerName={#AppName} {#AppVersion}
#endif
AppPublisher={#AppPublisher}
VersionInfoVersion=9.2.0.0
DefaultDirName={autopf}\VPN Pripojenie
DisableDirPage=yes
DefaultGroupName=VPN Pripojenie
DisableProgramGroupPage=yes
DisableReadyPage=no
PrivilegesRequired=admin
; x64compatible = Windows x64 aj Windows 11 na ARM64 (aplikácia je AnyCPU, Cisco MSI sa vyberie podľa PC)
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=Setup.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir=out
OutputBaseFilename={#OutName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
MinVersion=10.0

#if FileExists(AddBackslash(CompilerPath) + "Languages\Slovak.isl")
[Languages]
Name: "sk"; MessagesFile: "compiler:Languages\Slovak.isl"
#else
[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
#endif

[Tasks]
Name: "desktopicon"; Description: "Skratka na ploche"
Name: "autostart"; Description: "Spúšťať po prihlásení (len ikona v lište pri hodinách)"
Name: "bypass"; Description: "Nesťahovať aktualizácie a profily Cisca zo servera (BypassDownloader, odporúčané)"

[InstallDelete]
; skratky a kópia z vlastného inštalátora (VPN-Pripojenie-Setup.exe), aby neostali dvakrát
Type: files; Name: "{group}\*.lnk"
Type: files; Name: "{app}\VPN-Pripojenie-Setup.exe"
#ifdef Balik
; kópia predchádzajúceho balíka – profil/CA, ktoré v novom balíku nie sú, kontrola už nemá vyžadovať
Type: filesandordirs; Name: "{commonappdata}\FiremnaVPN\balik"
#endif

[Files]
#ifdef Balik
#ifdef CiscoX64
Source: "{#BalikDir}\cisco\windows-x64\{#CiscoX64}"; Flags: dontcopy
#endif
#ifdef CiscoArm64
Source: "{#BalikDir}\cisco\windows-arm64\{#CiscoArm64}"; Flags: dontcopy
#endif
Source: "{#BalikDir}\profily\*.xml"; DestDir: "{commonappdata}\FiremnaVPN\balik\profily"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#BalikDir}\ca\*.cer"; DestDir: "{commonappdata}\FiremnaVPN\balik\ca"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#BalikDir}\ca\*.crt"; DestDir: "{commonappdata}\FiremnaVPN\balik\ca"; Flags: ignoreversion skipifsourcedoesntexist
Source: "{#BalikDir}\ca\*.pem"; DestDir: "{commonappdata}\FiremnaVPN\balik\ca"; Flags: ignoreversion skipifsourcedoesntexist
#endif
Source: "out\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "out\{#SetExe}"; DestDir: "{app}"; Flags: ignoreversion
#if defined(Balik) && FileExists(BalikIni)
; nastavenia pripojení z balíka – prepíšu miestne (záloha v CurStepChanged), pri odinštalovaní sa odložia
Source: "{#BalikIni}"; DestDir: "{app}"; Flags: ignoreversion uninsneveruninstall
#else
Source: "FiremnaVPN.ini"; DestDir: "{app}"; Flags: onlyifdoesntexist uninsneveruninstall
#endif

#ifdef Balik
[INI]
Filename: "{commonappdata}\FiremnaVPN\balik\balik.ini"; Section: "Balik"; Key: "Verzia"; String: "{#BalikVerzia}"
Filename: "{commonappdata}\FiremnaVPN\balik\balik.ini"; Section: "Balik"; Key: "CiscoVerzia"; String: "{#CiscoVersion}"
Filename: "{commonappdata}\FiremnaVPN\balik\balik.ini"; Section: "Balik"; Key: "Aplikacia"; String: "{#AppVersion}"
Filename: "{commonappdata}\FiremnaVPN\balik\balik.ini"; Section: "Balik"; Key: "Nainstalovane"; String: "{code:NowText}"
#endif

[Icons]
Name: "{group}\VPN Pripojenie"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Comment: "Pripojenie k firemnej VPN"
Name: "{group}\VPN Pripojenie – nastavenia (správca)"; Filename: "{app}\{#SetExe}"; WorkingDir: "{app}"; Comment: "Pripojenia, profily, certifikáty – len správca"
Name: "{group}\VPN Pripojenie – kontrola (správca)"; Filename: "{app}\{#SetExe}"; Parameters: "/kontrola"; WorkingDir: "{app}"; Comment: "Kontrola inštalácie VPN Pripojenia – len správca"
Name: "{group}\Obnoviť pôvodné Cisco (správca)"; Filename: "{app}\{#SetExe}"; Parameters: "/obnovitcisco"; WorkingDir: "{app}"; Comment: "Vráti pôvodné okno Cisco Secure Client a vypne autoštart VPN Pripojenia"
Name: "{group}\Odinštalovať VPN Pripojenie"; Filename: "{uninstallexe}"
Name: "{commondesktop}\VPN Pripojenie"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Comment: "Pripojenie k firemnej VPN"; Tasks: desktopicon

[Registry]
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "VPN Pripojenie"; ValueData: """{app}\{#AppExe}"" /lista"; Tasks: autostart; Flags: uninsdeletevalue
Root: HKLM; Subkey: "SOFTWARE\FiremnaVPN"; ValueType: string; ValueName: "Rezim"; ValueData: "VPNPripojenie"; Flags: uninsdeletekey
; želaný stav pre kontrolu inštalácie (v9) – podľa zvolených úloh
Root: HKLM; Subkey: "SOFTWARE\FiremnaVPN"; ValueType: string; ValueName: "Autostart"; ValueData: "lista"; Tasks: autostart
Root: HKLM; Subkey: "SOFTWARE\FiremnaVPN"; ValueType: string; ValueName: "Autostart"; ValueData: "nie"; Tasks: not autostart
Root: HKLM; Subkey: "SOFTWARE\FiremnaVPN"; ValueType: dword; ValueName: "BypassDownloader"; ValueData: 1; Tasks: bypass
Root: HKLM; Subkey: "SOFTWARE\FiremnaVPN"; ValueType: dword; ValueName: "BypassDownloader"; ValueData: 0; Tasks: not bypass

[Run]
; odstaviť pôvodné okno Cisca (autoštart, ikony) – vratné, stav v HKLM\SOFTWARE\FiremnaVPN\CiscoGui
Filename: "{app}\{#SetExe}"; Parameters: "/odstavitcisco /quiet"; StatusMsg: "Odstavujem pôvodné okno Cisco…"; Flags: runhidden waituntilterminated
#ifdef Balik
; XML profily do Cisca a firemné CA do úložiska počítača; pri zmene profilov reštart služby Cisca
Filename: "{app}\{#SetExe}"; Parameters: "/balik /restartsluzby /quiet"; StatusMsg: "Ukladám VPN profily a firemné certifikáty…"; Flags: runhidden waituntilterminated
#endif
; lokálna politika Cisca – záloha pôvodného súboru v C:\ProgramData\FiremnaVPN\backup, služba Cisca sa reštartuje len pri zmene
Filename: "{app}\{#SetExe}"; Parameters: "/bypassdownloader on /restartsluzby /quiet"; StatusMsg: "Nastavujem lokálnu politiku Cisca…"; Flags: runhidden waituntilterminated; Tasks: bypass
; kontrola inštalácie (v9) – po každej inštalácii, preinštalovaní aj aktualizácii; okno zavrie správca
Filename: "{app}\{#SetExe}"; Parameters: "/kontrola /poinstalacii"; StatusMsg: "Kontrola inštalácie…"; Flags: waituntilterminated; Check: not WizardSilent
; tichá inštalácia: bez okna, opraví čo vie, výsledok v C:\ProgramData\FiremnaVPN\kontrola.log
Filename: "{app}\{#SetExe}"; Parameters: "/kontrola /opravit /quiet"; Flags: runhidden waituntilterminated; Check: WizardSilent
; aplikácia pod prihláseným používateľom (nie pod účtom zadaným v UAC) – sprievodca osobným certifikátom
Filename: "{app}\{#AppExe}"; Description: "Spustiť VPN Pripojenie"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden; RunOnceId: "UkoncitAplikaciu"
Filename: "{app}\{#SetExe}"; Parameters: "/obnovitciscogui /quiet"; Flags: runhidden waituntilterminated; RunOnceId: "ObnovitCisco"

[UninstallDelete]
Type: filesandordirs; Name: "{commonappdata}\FiremnaVPN\balik"

[Code]
var
  CiscoNeedsRestart: Boolean;

function NowText(Param: String): String;
begin
  Result := GetDateTimeString('yyyy-mm-dd hh:nn', '-', ':');
end;

function CiscoCliPath: String;
var
  I: Integer;
  P: array[0..3] of String;
begin
  P[0] := ExpandConstant('{commonpf32}\Cisco\Cisco Secure Client\vpncli.exe');
  P[1] := ExpandConstant('{commonpf64}\Cisco\Cisco Secure Client\vpncli.exe');
  P[2] := ExpandConstant('{commonpf32}\Cisco\Cisco AnyConnect Secure Mobility Client\vpncli.exe');
  P[3] := ExpandConstant('{commonpf64}\Cisco\Cisco AnyConnect Secure Mobility Client\vpncli.exe');
  Result := '';
  for I := 0 to 3 do
    if (Result = '') and FileExists(P[I]) then Result := P[I];
end;

function CiscoInstalled: Boolean;
begin
  Result := CiscoCliPath <> '';
end;

function InstalledCiscoVersion: String;
var
  V: String;
begin
  Result := '';
  if CiscoInstalled and GetVersionNumbersString(CiscoCliPath, V) then Result := V;
end;

// porovnanie verzií a.b.c.d: 1 = A novšia, 0 = rovnaká, -1 = A staršia
function NextPart(var S: String): Integer;
var
  P: Integer;
begin
  P := Pos('.', S);
  if P = 0 then begin Result := StrToIntDef(Trim(S), 0); S := ''; end
  else begin Result := StrToIntDef(Trim(Copy(S, 1, P - 1)), 0); Delete(S, 1, P); end;
end;

function CompareVer(A, B: String): Integer;
var
  I, X, Y: Integer;
begin
  Result := 0;
  for I := 1 to 4 do
  begin
    X := NextPart(A); Y := NextPart(B);
    if X > Y then begin Result := 1; Exit; end;
    if X < Y then begin Result := -1; Exit; end;
  end;
end;

// MSI Cisca z balíka pre architektúru tohto PC ('' = v balíku nie je)
function PackMsi: String;
begin
  Result := '';
#ifdef CiscoArm64
  if IsArm64 then Result := '{#CiscoArm64}';
#endif
#ifdef CiscoX64
  if not IsArm64 then Result := '{#CiscoX64}';
#endif
end;

function PackCiscoVersion: String;
begin
#ifdef Balik
  Result := '{#CiscoVersion}';
#else
  Result := '';
#endif
end;

// 0 = nič, 1 = nainštalovať, 2 = aktualizovať
function CiscoAction: Integer;
var
  Have: String;
begin
  Result := 0;
  if PackMsi = '' then Exit;
  if not CiscoInstalled then begin Result := 1; Exit; end;
  Have := InstalledCiscoVersion;
  if (Have <> '') and (PackCiscoVersion <> '') and (CompareVer(Have, PackCiscoVersion) < 0) then Result := 2;
end;

function ArchText: String;
begin
  if IsArm64 then Result := 'ARM64' else Result := 'x64';
end;

function InitializeSetup: Boolean;
var
  Msg: String;
begin
  Result := True;
  if (not CiscoInstalled) and (PackMsi = '') then
  begin
#ifdef Balik
    Msg := 'Nenašiel sa Cisco Secure Client (VPN modul) a tento balík neobsahuje jeho inštalačku pre ' + ArchText + '.' + #13#10#13#10 +
           'Požiadajte správcu o balík s Cisco MSI pre ' + ArchText + ' alebo najprv nainštalujte Cisco Secure Client.';
#else
    Msg := 'Nenašiel sa Cisco Secure Client (VPN modul).' + #13#10#13#10 +
           'Najprv nainštalujte Cisco Secure Client a potom spustite túto inštaláciu znova.';
#endif
    if not WizardSilent then MsgBox(Msg, mbError, MB_OK);
    Log(Msg);
    Result := False;
  end;
end;

// stránka „Pripravené na inštaláciu“: čo sa urobí
function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
var
  S, Have: String;
begin
  Have := InstalledCiscoVersion;
  S := 'Počítač: Windows ' + ArchText + NewLine;
#ifdef Balik
  S := S + 'Balík nasadenia: {#BalikVerzia}' + NewLine + NewLine;
#endif
  S := S + 'Cisco Secure Client (len VPN):' + NewLine;
  case CiscoAction of
    1: S := S + Space + 'nainštaluje sa ' + PackCiscoVersion + ' (' + PackMsi + ')' + NewLine;
    2: S := S + Space + 'aktualizuje sa ' + Have + ' → ' + PackCiscoVersion + ' (preruší prípadné pripojenie VPN)' + NewLine;
  else
    if PackMsi <> '' then
      S := S + Space + 'bez zmeny – na PC je ' + Have + ' (v balíku ' + PackCiscoVersion + ')' + NewLine
    else
      S := S + Space + 'bez zmeny – na PC je ' + Have + NewLine;
  end;
#ifdef Balik
  if {#PocetProfilov} > 0 then
    S := S + NewLine + 'XML profily ({#PocetProfilov}): {#NazvyProfilov}' + NewLine + Space + 'doplnia sa do Cisca, iný profil s rovnakým menom sa zálohuje' + NewLine;
  if {#PocetCA} > 0 then
    S := S + NewLine + 'Firemné CA ({#PocetCA}): {#NazvyCA}' + NewLine + Space + 'pridajú sa pre všetkých používateľov (Dôveryhodné koreňové / Sprostredkujúce CA)' + NewLine;
#if FileExists(BalikIni)
  S := S + NewLine + 'Nastavenia pripojení: FiremnaVPN.ini z balíka (miestny sa zálohuje)' + NewLine;
#endif
#endif
  S := S + NewLine + 'VPN Pripojenie {#AppVersion}: aplikácia, nástroj správcu, skratky' + NewLine;
  S := S + 'Pôvodné okno Cisca: odstaví sa (služba Cisca beží ďalej)' + NewLine;
  if MemoTasksInfo <> '' then S := S + NewLine + MemoTasksInfo + NewLine;
  S := S + NewLine + 'Osobný certifikát sa importuje po inštalácii v aplikácii (pod prihláseným používateľom).';
  Result := S;
end;

// Cisco MSI – pred kopírovaním súborov; pri chybe sa inštalácia zastaví a nič ďalšie sa nezmení
function InstallCisco: String;
var
  Msi, LogFile, Params: String;
  Code: Integer;
  Page: TOutputMarqueeProgressWizardPage;
begin
  Result := '';
  Msi := PackMsi;
  LogFile := ExpandConstant('{commonappdata}\FiremnaVPN\cisco-msi.log');
  ForceDirectories(ExtractFileDir(LogFile));
  ExtractTemporaryFile(Msi);
  Params := '/i "' + ExpandConstant('{tmp}\') + Msi + '" /qn /norestart /l*v "' + LogFile + '"';
  Log('Cisco MSI: msiexec ' + Params);
  Page := CreateOutputMarqueeProgressPage('Cisco Secure Client', 'Inštalujem Cisco Secure Client ' + PackCiscoVersion + ' (len VPN) pre ' + ArchText + '…');
  try
    Page.SetText('Môže to trvať 1–3 minúty. Pripojenie TeamViewer/VNC sa neprerušuje.', PackMsi);
    Page.Show;
    Page.Animate;
    if not Exec(ExpandConstant('{sys}\msiexec.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
      Code := -1;
  finally
    Page.Hide;
  end;
  Log('Cisco MSI: kód ' + IntToStr(Code));
  case Code of
    0: Log('Cisco MSI: v poriadku');
    3010, 1641: CiscoNeedsRestart := True;
    1618: Result := 'Práve prebieha iná inštalácia (Windows Installer). Počkajte, kým skončí, a spustite inštaláciu znova.';
    1602: Result := 'Inštalácia Cisco Secure Client bola zrušená.';
  else
    Result := 'Inštalácia Cisco Secure Client zlyhala (kód ' + IntToStr(Code) + ').' + #13#10 + 'Podrobnosti: ' + LogFile;
  end;
  if (Result = '') and not CiscoInstalled then
    Result := 'Cisco Secure Client sa po inštalácii nenašiel (vpncli.exe). Podrobnosti: ' + LogFile;
end;

// ukončiť bežiacu aplikáciu, potom Cisco z balíka
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#SetExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
  if CiscoAction > 0 then Result := InstallCisco;
end;

function NeedRestart: Boolean;
begin
  Result := CiscoNeedsRestart;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Ini, Backup: String;
begin
  if CurStep = ssInstall then
  begin
#if defined(Balik) && FileExists(BalikIni)
    // FiremnaVPN.ini z balíka prepíše miestny – pôvodný sa zálohuje
    Ini := ExpandConstant('{app}\FiremnaVPN.ini');
    if FileExists(Ini) then
    begin
      Backup := ExpandConstant('{commonappdata}\FiremnaVPN\backup');
      ForceDirectories(Backup);
      FileCopy(Ini, Backup + '\FiremnaVPN.ini.' + GetDateTimeString('yyyymmdd-hhnnss', #0, #0), False);
    end;
#endif
  end;
  if CurStep = ssPostInstall then
  begin
    // záznam vlastného inštalátora v „Aplikácie a funkcie“ – po prechode na Inno Setup by bol dvakrát
    RegDeleteKeyIncludingSubkeys(HKLM, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\VPNPripojenie');
    if not WizardIsTaskSelected('autostart') then
      RegDeleteValue(HKLM, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Run', 'VPN Pripojenie');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Ini, Backup: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    // nastavenia pre istotu odložiť (ako vlastný inštalátor)
    Ini := ExpandConstant('{app}\FiremnaVPN.ini');
    Backup := ExpandConstant('{commonappdata}\FiremnaVPN');
    if FileExists(Ini) then
    begin
      ForceDirectories(Backup);
      FileCopy(Ini, Backup + '\FiremnaVPN.ini.odinstalovane', False);
      DeleteFile(Ini);
      DeleteFile(Ini + '.bak');
    end;
  end;
end;
