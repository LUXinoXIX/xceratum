; VPN Pripojenie 9.1.1 – inštalátor Inno Setup (len aplikácia, bez Cisco MSI / XML / certifikátov)
; Od v9 jediný inštalátor – vlastný VPN-Pripojenie-Setup.exe sa už nezostavuje.
; Zostavenie: build.cmd (ak nájde Inno Setup 7 alebo 6.3+), alebo ručne: ISCC.exe VPN-Pripojenie.iss
; Predpoklad: out\FiremnaVPN.exe a out\FiremnaVPN-Nastavenia.exe už zostavené cez build.cmd.
;
; Čo robí:
;   - skontroluje, či je nainštalovaný Cisco Secure Client (VPN modul),
;   - nainštaluje aplikáciu do C:\Program Files\VPN Pripojenie, existujúci FiremnaVPN.ini ponechá,
;   - skratky v ponuke Štart (aplikácia, nastavenia správcu, kontrola, obnoviť pôvodné Cisco, odinštalovať), voliteľne na ploche,
;   - autoštart po prihlásení do lišty (HKLM\...\Run „VPN Pripojenie“ s /lista – len ikona pri hodinách),
;   - lokálna politika Cisca BypassDownloader=true (nesťahovať aktualizácie a profily zo servera; pri odinštalovaní sa nevracia),
;   - odstaví pôvodné okno Cisca (autoštart, ikony) – vratne, cez FiremnaVPN-Nastavenia.exe /odstavitcisco,
;   - na konci každej inštalácie (aj preinštalovania a aktualizácie) ukáže okno Kontrola inštalácie
;     (FiremnaVPN-Nastavenia.exe /kontrola /poinstalacii); pri tichej inštalácii /kontrola /opravit /quiet,
;     výsledok v C:\ProgramData\FiremnaVPN\kontrola.log,
;   - pri odinštalovaní vráti pôvodné okno Cisca a nastavenia odloží do C:\ProgramData\FiremnaVPN.

#define AppName "VPN Pripojenie"
#define AppVersion "9.1.1"
; vydavateľ: fiktívny; skutočný názov sa zadá pri zostavení: ISCC /DAppPublisher="…" VPN-Pripojenie.iss
#ifndef AppPublisher
  #define AppPublisher "Betatech, a.s."
#endif
#define AppExe "FiremnaVPN.exe"
#define SetExe "FiremnaVPN-Nastavenia.exe"

[Setup]
AppId={{6F2C1E0B-5D3A-4C8E-9B47-1A2F3C4D5E60}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
VersionInfoVersion=9.1.1.0
DefaultDirName={autopf}\VPN Pripojenie
DisableDirPage=yes
DefaultGroupName=VPN Pripojenie
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupIconFile=Setup.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir=out
OutputBaseFilename=VPN-Pripojenie-{#AppVersion}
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

[Files]
Source: "out\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "out\{#SetExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "FiremnaVPN.ini"; DestDir: "{app}"; Flags: onlyifdoesntexist uninsneveruninstall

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
; lokálna politika Cisca – záloha pôvodného súboru v C:\ProgramData\FiremnaVPN\backup, služba Cisca sa reštartuje len pri zmene
Filename: "{app}\{#SetExe}"; Parameters: "/bypassdownloader on /restartsluzby /quiet"; StatusMsg: "Nastavujem lokálnu politiku Cisca…"; Flags: runhidden waituntilterminated; Tasks: bypass
; kontrola inštalácie (v9) – po každej inštalácii, preinštalovaní aj aktualizácii; okno zavrie správca
Filename: "{app}\{#SetExe}"; Parameters: "/kontrola /poinstalacii"; StatusMsg: "Kontrola inštalácie…"; Flags: waituntilterminated; Check: not WizardSilent
; tichá inštalácia: bez okna, opraví čo vie, výsledok v C:\ProgramData\FiremnaVPN\kontrola.log
Filename: "{app}\{#SetExe}"; Parameters: "/kontrola /opravit /quiet"; Flags: runhidden waituntilterminated; Check: WizardSilent
Filename: "{app}\{#AppExe}"; Description: "Spustiť VPN Pripojenie"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM {#AppExe}"; Flags: runhidden; RunOnceId: "UkoncitAplikaciu"
Filename: "{app}\{#SetExe}"; Parameters: "/obnovitciscogui /quiet"; Flags: runhidden waituntilterminated; RunOnceId: "ObnovitCisco"

[Code]
function CiscoInstalled: Boolean;
begin
  Result :=
    FileExists(ExpandConstant('{commonpf32}\Cisco\Cisco Secure Client\vpncli.exe')) or
    FileExists(ExpandConstant('{commonpf32}\Cisco\Cisco AnyConnect Secure Mobility Client\vpncli.exe')) or
    FileExists(ExpandConstant('{commonpf64}\Cisco\Cisco Secure Client\vpncli.exe')) or
    FileExists(ExpandConstant('{commonpf64}\Cisco\Cisco AnyConnect Secure Mobility Client\vpncli.exe'));
end;

function InitializeSetup: Boolean;
begin
  Result := True;
  if not CiscoInstalled then
  begin
    if not WizardSilent then
      MsgBox('Nenašiel sa Cisco Secure Client (VPN modul).' + #13#10#13#10 +
             'Najprv nainštalujte Cisco Secure Client a potom spustite túto inštaláciu znova.', mbError, MB_OK);
    Result := False;
  end;
end;

// ukončiť bežiacu aplikáciu pred kopírovaním súborov
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#SetExe}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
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
