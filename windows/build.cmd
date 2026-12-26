@echo off
setlocal
cd /d "%~dp0"
title VPN Pripojenie 9.1.2 - kompilacia

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [CHYBA] Nenasiel sa kompilator csc.exe z .NET Framework 4.x.
  echo Na Windows 10/11 je standardne pritomny. Skontroluj, ci je zapnuty .NET Framework 4.8.
  if not defined CI pause
  exit /b 1
)

if not exist "FiremnaVPN.cs" (
  echo [CHYBA] V tomto priecinku chyba FiremnaVPN.cs
  if not defined CI pause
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

echo [1/2] Kompilujem FiremnaVPN.exe (aplikacia) ...
"%CSC%" %OPTS% %ICON_APP% /out:"out\FiremnaVPN.exe" %REFS% FiremnaVPN.cs
if errorlevel 1 goto :chyba

echo [2/2] Kompilujem FiremnaVPN-Nastavenia.exe (nastroj spravcu) ...
"%CSC%" %OPTS% /define:SETTINGS_TOOL %ICON_SET% %MANIFEST% /out:"out\FiremnaVPN-Nastavenia.exe" %REFS% FiremnaVPN.cs
if errorlevel 1 goto :chyba

rem v9: vlastny instalator VPN-Pripojenie-Setup.exe sa uz nezostavuje (jediny instalator je Inno Setup).
if exist "out\VPN-Pripojenie-Setup.exe" del /q "out\VPN-Pripojenie-Setup.exe"

if not exist "out\FiremnaVPN.ini" copy /y "FiremnaVPN.ini" "out\" >nul

rem Na GitHube (premenna CI) sa okno nezastavuje na pause.
rem Volitelne: instalator Inno Setup (Inno Setup 7 alebo 6.3+; hlada sa aj v PATH).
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
  echo [+] Kompilujem instalator Inno Setup ...
  "%ISCC%" /Q %PUBLISHER_ARG% "VPN-Pripojenie.iss"
  if errorlevel 1 goto :chyba
)

echo.
echo Hotovo:
if defined ISCC echo   %~dp0out\VPN-Pripojenie-9.1.2.exe    - instalator (Inno Setup, staci tento jeden subor)
if not defined ISCC echo   [!] Inno Setup nenajdeny - instalator sa nezostavil. Nainstalujte Inno Setup 7 alebo 6.3+ a spustite build.cmd znova.
echo   %~dp0out\FiremnaVPN.exe             - aplikacia (na skusku bez instalacie)
echo   %~dp0out\FiremnaVPN-Nastavenia.exe  - nastroj spravcu
if not defined CI pause
exit /b 0

:chyba
echo.
echo [CHYBA] Kompilacia zlyhala, pozri chyby vyssie.
if not defined CI pause
exit /b 1
