@echo off
setlocal
cd /d "%~dp0"
title VPN Pripojenie 9.2 - kompilacia

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [CHYBA] Nenasiel sa kompilator csc.exe z .NET Framework 4.x.
  echo Na Windows 10/11 je standardne pritomny. Skontroluj, ci je zapnuty .NET Framework 4.8.
  pause
  exit /b 1
)

if not exist "FiremnaVPN.cs" (
  echo [CHYBA] V tomto priecinku chyba FiremnaVPN.cs
  pause
  exit /b 1
)

rem Ikony (v6): FiremnaVPN.ico = aplikacia, Nastavenia.ico = nastroj spravcu, Setup.ico = instalator Inno Setup.
set "ICON_APP="
set "ICON_SET="
if exist "FiremnaVPN.ico" set "ICON_APP=/win32icon:FiremnaVPN.ico"
if exist "Nastavenia.ico" (set "ICON_SET=/win32icon:Nastavenia.ico") else set "ICON_SET=%ICON_APP%"
set "MANIFEST="
if exist "nastavenia.manifest" set "MANIFEST=/win32manifest:nastavenia.manifest"
set "REFS=/reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Xml.dll /reference:System.Security.dll /reference:System.ServiceProcess.dll"
set "OPTS=/nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001"

if not exist "out" mkdir "out"

echo [1/3] Kompilujem FiremnaVPN.exe (aplikacia) ...
"%CSC%" %OPTS% %ICON_APP% /out:"out\FiremnaVPN.exe" %REFS% FiremnaVPN.cs
if errorlevel 1 goto :chyba

echo [2/3] Kompilujem FiremnaVPN-Nastavenia.exe (nastroj spravcu) ...
"%CSC%" %OPTS% /define:SETTINGS_TOOL %ICON_SET% %MANIFEST% /out:"out\FiremnaVPN-Nastavenia.exe" %REFS% FiremnaVPN.cs
if errorlevel 1 goto :chyba

rem v9: vlastny instalator VPN-Pripojenie-Setup.exe sa uz nezostavuje (jediny instalator je Inno Setup).
if exist "out\VPN-Pripojenie-Setup.exe" del /q "out\VPN-Pripojenie-Setup.exe"

if not exist "out\FiremnaVPN.ini" copy /y "FiremnaVPN.ini" "out\" >nul

rem v9.2: JEDEN BALIK - ak existuje sada nasadenia (priecinok balik\ vedla build.cmd alebo cesta v premennej
rem VPN_SADA): Cisco MSI x64/arm64, XML profily, CA, FiremnaVPN.ini -> vsetko sa prida do instalatora.
rem Sada je len lokalna - NIKDY ju nedavat na GitHub. Popis: ..\nasadenie\README.md
set "OUTNAME=VPN-Pripojenie-9.2"
set "ISCC_ARGS="
set "BALIK_BALIK=0"
set "SADA=%VPN_SADA%"
if not defined SADA if exist "balik\" set "SADA=balik"
if defined SADA for %%I in ("%SADA%") do set "SADA=%%~fI"
rem (bez blokov v zatvorkach - cesta k sade moze obsahovat zatvorky, napr. "Program Files (x86)")
if not defined SADA echo [3/3] Sada nasadenia nie je - instalator bude len s aplikaciou (Cisco musi byt na PC).
if not defined SADA goto :bezsady
if not exist "%SADA%\" echo [CHYBA] Sada nasadenia "%SADA%" neexistuje.
if not exist "%SADA%\" goto :chyba
echo [3/3] Sada nasadenia: "%SADA%" - kontrolujem obsah ...
if exist "out\balik-info.txt" del /q "out\balik-info.txt"
powershell -NoProfile -ExecutionPolicy Bypass -File "balik-info.ps1" -Dir "%SADA%" -Out "out\balik-info.txt"
if errorlevel 1 goto :chyba
if not exist "out\balik-info.txt" goto :chyba
chcp 65001 >nul
for /f "usebackq tokens=1,* delims==" %%A in ("out\balik-info.txt") do set "BALIK_%%A=%%B"
:bezsady
if "%BALIK_BALIK%"=="1" set "OUTNAME=VPN-Pripojenie-9.2-balik-%BALIK_VERZIA%"
if "%BALIK_BALIK%"=="1" set ISCC_ARGS="/DBalik" "/DBalikDir=%SADA%" "/DBalikVerzia=%BALIK_VERZIA%" "/DCiscoVersion=%BALIK_CISCO_VER%" "/DPocetProfilov=%BALIK_PROFILY%" "/DNazvyProfilov=%BALIK_PROFILY_NAZVY%" "/DPocetCA=%BALIK_CA%" "/DNazvyCA=%BALIK_CA_NAZVY%"
if defined BALIK_CISCO_X64 set ISCC_ARGS=%ISCC_ARGS% "/DCiscoX64=%BALIK_CISCO_X64%"
if defined BALIK_CISCO_ARM64 set ISCC_ARGS=%ISCC_ARGS% "/DCiscoArm64=%BALIK_CISCO_ARM64%"

rem Instalator Inno Setup (Inno Setup 7 alebo 6.3+; hlada sa aj v PATH).
set "ISCC="
for %%V in (7 6) do (
  if not defined ISCC if exist "%ProgramFiles(x86)%\Inno Setup %%V\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup %%V\ISCC.exe"
  if not defined ISCC if exist "%ProgramFiles%\Inno Setup %%V\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup %%V\ISCC.exe"
  if not defined ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup %%V\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup %%V\ISCC.exe"
)
if not defined ISCC for /f "delims=" %%I in ('where ISCC.exe 2^>nul') do if not defined ISCC set "ISCC=%%I"
if defined ISCC echo [i] Inno Setup: %ISCC%
rem Skutocny nazov vydavatela (zobrazi sa v Aplikacie a funkcie) - volitelne v subore vydavatel.txt (len lokalne).
set "PUBLISHER_ARG="
if exist "vydavatel.txt" (
  set /p PUBLISHER=<"vydavatel.txt"
)
if defined PUBLISHER set PUBLISHER_ARG="/DAppPublisher=%PUBLISHER%"
if defined ISCC if exist "VPN-Pripojenie.iss" (
  echo [+] Kompilujem instalator Inno Setup ^(s Ciscom to trva dlhsie^) ...
  "%ISCC%" /Q %PUBLISHER_ARG% %ISCC_ARGS% "VPN-Pripojenie.iss"
  if errorlevel 1 goto :chyba
)

echo.
echo Hotovo:
if defined ISCC echo   %~dp0out\%OUTNAME%.exe  - instalator (staci tento jeden subor)
if defined ISCC if "%BALIK_BALIK%"=="1" echo       obsahuje: Cisco %BALIK_CISCO_VER% ^(x64: %BALIK_CISCO_X64%, arm64: %BALIK_CISCO_ARM64%^), profily %BALIK_PROFILY%, CA %BALIK_CA%
if not defined ISCC echo   [!] Inno Setup nenajdeny - instalator sa nezostavil. Nainstalujte Inno Setup 7 alebo 6.3+ a spustite build.cmd znova.
echo   %~dp0out\FiremnaVPN.exe             - aplikacia (na skusku bez instalacie)
echo   %~dp0out\FiremnaVPN-Nastavenia.exe  - nastroj spravcu
if not defined VPN_NOPAUSE pause
exit /b 0

:chyba
echo.
echo [CHYBA] Kompilacia zlyhala, pozri chyby vyssie.
if not defined VPN_NOPAUSE pause
exit /b 1
