# Nasadenie – jeden inštalačný balík pre Windows, macOS a Linux

Správca pripraví jednu **sadu nasadenia** (priečinok s Ciscom, profilmi, CA a nastaveniami) a nástroj
z nej vyrobí pre každý systém jeden balík. Technik ho cez TeamViewer/VNC skopíruje na cieľové PC
a preklikne. Po inštalácii je na PC Cisco Secure Client (len VPN), profily, firemné CA, nastavenia
a VPN Pripojenie; pôvodné okno Cisca je odstavené. Osobný certifikát v balíku **nie je** – importuje
ho aplikácia pri prvom spustení pod prihláseným používateľom (súbor .vpnid alebo .p12 + heslo).

> Sada aj výstupy obsahujú licencované inštalačky Cisca a firemné údaje – **nikdy ich nedávajte na
> GitHub** (`.gitignore` ich vylučuje). V repozitári sú len nástroje a fiktívne príklady.

## Sada nasadenia

```
sada/
  verzia.txt                    verzia balíka na prvom riadku, napr. 2026.12.1
  FiremnaVPN.ini                nastavenia pripojení (uložené z nástroja správcu) – Windows, Mac aj Linux
  profily/*.xml                 XML profily Cisca
  ca/*.cer|*.crt|*.pem          firemné CA (len verejné certifikáty)
  cisco/windows-x64/            cisco-secure-client-win-<v>-core-vpn-predeploy-k9.msi
  cisco/windows-arm64/          cisco-secure-client-win-arm64-<v>-core-vpn-predeploy-k9.msi
  cisco/macos/                  cisco-secure-client-macos-<v>-predeploy-k9.dmg (+ nepovinne install_choices.xml)
  cisco/linux/                  VPN balíky Cisca: *_amd64.deb, *_arm64.deb, *.x86_64.rpm, *.aarch64.rpm
                                (záloha: cisco-secure-client-linux*-predeploy-k9.tar.gz)
  aplikacia/                    FiremnaVPN-<v>.pkg (Mac), vpn-pripojenie_<v>_all.deb, vpn-pripojenie-<v>-1.noarch.rpm
  linux/config.json             nepovinné – nastavenia vo formáte Linuxu (inak platí FiremnaVPN.ini)
```

Prázdna kostra je v `sada-priklad/`. Aplikáciu pre Mac a Linux stiahnete z GitHubu (Releases alebo
Actions → Artifacts); Windows aplikáciu nástroj zostaví zo zdrojov v `windows/`.

## Výroba balíkov

**Na Windows (bežne)** – potrebné Inno Setup 6.3+ alebo 7:

```
powershell -ExecutionPolicy Bypass -File nasadenie\zostav-baliky.ps1 -Sada C:\VPN\sada
```

**Na Macu alebo Linuxe** – len macOS a Linux balík (Windows .exe vyžaduje Inno Setup):

```
./nasadenie/zostav-baliky.sh ~/VPN/sada
```

Výstup (priečinok `vystup/` vedľa sady):

| Súbor | Pre | Obsah |
|---|---|---|
| `VPN-Pripojenie-9.2-balik-<verzia>.exe` | Windows 10/11 x64 a Windows 11 ARM64 | Cisco MSI (vyberie sa podľa PC), profily, CA, nastavenia, aplikácia |
| `VPN-<verzia>-macOS.zip` | macOS 13+ Intel aj Apple čip | `Instalovat.command`, Cisco .dmg, FiremnaVPN.pkg, `firma/` |
| `VPN-<verzia>-Linux.zip` | Ubuntu/Debian, Fedora/RHEL, x64 aj ARM64 | `instalovat.sh`, Cisco .deb/.rpm, naše .deb/.rpm, `firma/` |
| `SHA256SUMS.txt`, `technik-navod.txt` | technik | kontrolné súčty, postup |

Zip sa vyrába s unixovými právami (spustiteľný skript) – nebaľte ho znova cez Prieskumníka.
Samotný Windows inštalátor sa dá zostaviť aj priamo: `set VPN_SADA=C:\VPN\sada` a `windows\build.cmd`
(alebo sadu dajte do `windows\balik\`).

## Čo robí inštalácia

| Krok | Windows | macOS | Linux |
|---|---|---|---|
| Cisco – len VPN (rovnaká/novšia verzia sa ponechá) | `msiexec /qn` x64 alebo ARM64 | `installer` s voľbami len VPN | `apt`/`dnf` podľa architektúry |
| Profily | `C:\ProgramData\Cisco\Cisco Secure Client\VPN\Profile` | `/opt/cisco/secureclient/vpn/profile` | to isté |
| Firemné CA | úložisko počítača (Root / CA) | systémová kľúčenka | `/opt/.cisco/certificates/ca` |
| Nastavenia (pôvodné sa zálohujú) | `C:\Program Files\VPN Pripojenie\FiremnaVPN.ini` | `/Library/Application Support/FiremnaVPN` | `/etc/vpn-pripojenie` |
| Okno Cisca | odstavené (vratne) | `launchctl disable` | autoštart `Hidden=true` |
| Ručný krok | – | povoliť rozšírenie siete Cisca (skript ukáže kam) | – |
| Kontrola a log | okno Kontrola inštalácie, `C:\ProgramData\FiremnaVPN\` | výpis, `/Library/Logs/FiremnaVPN/` | výpis, `/var/log/vpn-pripojenie-instalacia.log` |

Windows si kópiu profilov a CA nechá v `C:\ProgramData\FiremnaVPN\balik`, takže okno Kontrola
inštalácie vie neskôr chýbajúci profil alebo CA doplniť (riadok „Balík nasadenia“, Opraviť všetko).

## Skúška Linux skriptu bez zásahu do systému

```
VPN_TEST_ROOT=/tmp/skuska VPN_PM=apt VPN_ARCH=x86_64 bash instalovat.sh
```

Všetky cesty sú pod `/tmp/skuska`, inštalácie balíkov sa len vypíšu. Testy: `tests/test_nasadenie.py`.
