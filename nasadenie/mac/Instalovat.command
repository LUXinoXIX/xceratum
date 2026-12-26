#!/bin/bash
# VPN Pripojenie (Firemná VPN) – inštalácia jedného balíka na macOS.
# Dvojklik v Finderi (prvýkrát: Nastavenia systému → Súkromie a bezpečnosť → Otvoriť aj tak),
# alebo v Termináli:  bash Instalovat.command
#
# Vedľa skriptu (balík vyrobený nástrojom nasadenie/zostav-baliky):
#   cisco/cisco-secure-client-macos-<v>-predeploy-k9.dmg   (alebo .pkg; nepovinné, ak Cisco už je)
#   cisco/install_choices.xml                              (nepovinné; inak sa nainštaluje len VPN modul)
#   aplikacia/FiremnaVPN-<v>.pkg                           (aplikácia z GitHubu, bez firemných údajov)
#   firma/profily/*.xml  firma/ca/*.cer|crt|pem  firma/FiremnaVPN.ini   (firemné súbory)
#   verzia.txt                                             (verzia balíka)
#
# Postup: Cisco (len VPN; rovnaká alebo novšia verzia sa ponechá) → nastavenia → aplikácia (jej postinstall
# uloží profily, CA, BypassDownloader a odstaví okno Cisca) → povolenie rozšírenia Cisca → kontrola.
# Osobný certifikát v balíku nie je – importuje ho aplikácia pod prihláseným používateľom.
# Log: /Library/Logs/FiremnaVPN/instalacia-balika.log
set -uo pipefail

DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
LOGDIR=/Library/Logs/FiremnaVPN
LOG="$LOGDIR/instalacia-balika.log"
SUPPORT="/Library/Application Support/FiremnaVPN"
APP=/Applications/FiremnaVPN.app
VERZIA="$(head -n1 "$DIR/verzia.txt" 2>/dev/null | tr -d '\r' || true)"
[ -n "$VERZIA" ] || VERZIA="?"

B=$'\033[1m'; G=$'\033[32m'; R=$'\033[31m'; Y=$'\033[33m'; N=$'\033[0m'
ok()   { echo "  ${G}✓${N} $*"; echo "OK    $*" >>"$LOG" 2>/dev/null || true; }
warn() { echo "  ${Y}!${N} $*"; echo "POZOR $*" >>"$LOG" 2>/dev/null || true; }
err()  { echo "  ${R}✗${N} $*"; echo "CHYBA $*" >>"$LOG" 2>/dev/null || true; }
step() { echo; echo "${B}$*${N}"; echo "== $*" >>"$LOG" 2>/dev/null || true; }
koniec() { echo; read -r -p "Stlačte Enter na zatvorenie okna… " _ </dev/tty 2>/dev/null || true; exit "${1:-0}"; }

# ---------------------------------------------------------------- 1. ako používateľ: karanténa, potom sudo
if [ "$(id -u)" -ne 0 ]; then
  echo "${B}VPN Pripojenie – inštalácia balíka $VERZIA${N}"
  echo "macOS $(sw_vers -productVersion) · $(uname -m) · používateľ $(id -un)"
  # súbory rozbalené z .zip majú príznak karantény → Gatekeeper by blokoval každý zvlášť
  xattr -dr com.apple.quarantine "$DIR" 2>/dev/null || true
  echo
  echo "Zadajte heslo správcu Macu (pri písaní sa nezobrazuje) a stlačte Enter."
  exec sudo /bin/bash "$0" --pouzivatel "$(id -un)"
fi

POUZIVATEL=""
[ "${1:-}" = "--pouzivatel" ] && POUZIVATEL="${2:-}"
[ -n "$POUZIVATEL" ] || POUZIVATEL="$(stat -f %Su /dev/console 2>/dev/null || true)"
mkdir -p "$LOGDIR"
echo "=== $(date '+%Y-%m-%d %H:%M:%S') balík $VERZIA z $DIR, používateľ $POUZIVATEL" >>"$LOG"
xattr -dr com.apple.quarantine "$DIR" 2>/dev/null || true
CHYBY=0

# ---------------------------------------------------------------- pomocné funkcie
ver_cmp() {   # vypíše 1 / 0 / -1 (a.b.c.d)
  local IFS=. i a b; local -a x y
  read -r -a x <<<"$1"; read -r -a y <<<"$2"
  for i in 0 1 2 3; do
    a=$((10#${x[$i]:-0})); b=$((10#${y[$i]:-0}))
    if [ "$a" -gt "$b" ]; then echo 1; return; fi
    if [ "$a" -lt "$b" ]; then echo -1; return; fi
  done
  echo 0
}

cisco_installed_version() {
  local v=""
  for id in com.cisco.pkg.anyconnect.vpn com.cisco.pkg.secureclient.vpn; do
    v=$(pkgutil --pkg-info "$id" 2>/dev/null | awk '/^version:/{print $2}')
    [ -n "$v" ] && { echo "$v"; return; }
  done
  for p in "/Applications/Cisco/Cisco Secure Client.app" "/Applications/Cisco/Cisco AnyConnect Secure Mobility Client.app"; do
    [ -d "$p" ] && v=$(/usr/libexec/PlistBuddy -c "Print :CFBundleShortVersionString" "$p/Contents/Info.plist" 2>/dev/null)
    [ -n "$v" ] && { echo "$v"; return; }
  done
  [ -x /opt/cisco/secureclient/bin/vpn ] || [ -x /opt/cisco/anyconnect/bin/vpn ] && echo "?"
}

cisco_cli() {
  for c in /opt/cisco/secureclient/bin/vpn /opt/cisco/anyconnect/bin/vpn; do [ -x "$c" ] && { echo "$c"; return; }; done
}

profile_dir() {
  if [ ! -d /opt/cisco/secureclient ] && [ -d /opt/cisco/anyconnect ]; then echo /opt/cisco/anyconnect/profile
  else echo /opt/cisco/secureclient/vpn/profile; fi
}

# install_choices.xml: všetky moduly 0, len VPN (choice_vpn / *anyconnect_vpn*) 1
make_choices() {   # $1 = pkg, $2 = výstup
  installer -pkg "$1" -showChoiceChangesXML >"$2" 2>/dev/null || return 1
  local n=0 id
  while id=$(/usr/libexec/PlistBuddy -c "Print :$n:choiceIdentifier" "$2" 2>/dev/null); do
    case "$id" in
      choice_vpn|*anyconnect_vpn*|*_vpn) /usr/libexec/PlistBuddy -c "Set :$n:attributeSetting 1" "$2" ;;
      *) /usr/libexec/PlistBuddy -c "Set :$n:attributeSetting 0" "$2" ;;
    esac
    n=$((n + 1))
  done
  [ "$n" -gt 0 ]
}

# ---------------------------------------------------------------- 2. Cisco Secure Client – len VPN
step "1/5 Cisco Secure Client (len VPN)"
CISCO_SRC=$(ls "$DIR"/cisco/*.dmg "$DIR"/cisco/*.pkg 2>/dev/null | head -n1)
BALIK_CISCO=""
[ -n "$CISCO_SRC" ] && BALIK_CISCO=$(basename "$CISCO_SRC" | grep -Eo '[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+' | head -n1)
MA_CISCO=$(cisco_installed_version)
ROBIT=0
if [ -z "$CISCO_SRC" ]; then
  [ -n "$MA_CISCO" ] && ok "na Macu je $MA_CISCO (balík Cisco neobsahuje)" || { err "Cisco nie je na Macu a balík ho neobsahuje – inštalácia nemôže pokračovať"; koniec 1; }
elif [ -z "$MA_CISCO" ]; then ROBIT=1; echo "  nainštaluje sa ${BALIK_CISCO:-z balíka}"
elif [ "$MA_CISCO" = "?" ] || [ -z "$BALIK_CISCO" ]; then ok "na Macu je Cisco (verziu sa nepodarilo porovnať) – ponechá sa"
elif [ "$(ver_cmp "$MA_CISCO" "$BALIK_CISCO")" -lt 0 ]; then ROBIT=1; echo "  aktualizuje sa $MA_CISCO → $BALIK_CISCO (preruší prípadné pripojenie VPN)"
else ok "na Macu je $MA_CISCO (v balíku $BALIK_CISCO) – bez zmeny"; fi

if [ "$ROBIT" = 1 ]; then
  TMP=$(mktemp -d /tmp/firemnavpn-cisco.XXXXXX)
  PKG="$CISCO_SRC"; MNT=""
  if [[ "$CISCO_SRC" == *.dmg ]]; then
    MNT="$TMP/dmg"; mkdir -p "$MNT"
    if ! hdiutil attach -nobrowse -readonly -noautoopen -mountpoint "$MNT" "$CISCO_SRC" >>"$LOG" 2>&1; then
      err "obraz $(basename "$CISCO_SRC") sa nepodarilo otvoriť"; koniec 1
    fi
    PKG=$(find "$MNT" -maxdepth 2 -name "*.pkg" ! -name "*Uninstall*" | head -n1)
  fi
  CHOICES="$DIR/cisco/install_choices.xml"
  if [ ! -f "$CHOICES" ]; then
    CHOICES="$TMP/install_choices.xml"
    make_choices "$PKG" "$CHOICES" || { warn "voľby modulov sa nepodarilo pripraviť – inštalujú sa predvolené moduly"; CHOICES=""; }
  fi
  echo "  inštalujem (1–3 min)…"
  if [ -n "$CHOICES" ]; then installer -pkg "$PKG" -applyChoiceChangesXML "$CHOICES" -target / >>"$LOG" 2>&1
  else installer -pkg "$PKG" -target / >>"$LOG" 2>&1; fi
  RC=$?
  [ -n "$MNT" ] && hdiutil detach "$MNT" -quiet >/dev/null 2>&1
  rm -rf "$TMP"
  if [ "$RC" -ne 0 ]; then err "inštalácia Cisca zlyhala (kód $RC) – podrobnosti v $LOG"; koniec 1; fi
  ok "Cisco Secure Client $(cisco_installed_version) – len VPN"
fi

# ---------------------------------------------------------------- 3. nastavenia (prepíšu miestne, záloha)
step "2/5 Nastavenia pripojení"
if [ -f "$DIR/firma/FiremnaVPN.ini" ]; then
  mkdir -p "$SUPPORT"; chmod 755 "$SUPPORT"
  if [ -f "$SUPPORT/FiremnaVPN.ini" ] && ! cmp -s "$DIR/firma/FiremnaVPN.ini" "$SUPPORT/FiremnaVPN.ini"; then
    mkdir -p "$SUPPORT/zaloha"
    cp -p "$SUPPORT/FiremnaVPN.ini" "$SUPPORT/zaloha/FiremnaVPN.ini.$(date +%Y%m%d-%H%M%S)"
  fi
  install -m 644 "$DIR/firma/FiremnaVPN.ini" "$SUPPORT/FiremnaVPN.ini" && ok "FiremnaVPN.ini z balíka"
else
  warn "balík nemá FiremnaVPN.ini – nastavenia na Macu ostávajú"
fi

# ---------------------------------------------------------------- 4. aplikácia (+ profily, CA cez jej postinstall)
step "3/5 VPN Pripojenie, profily a firemné CA"
APKG=$(ls "$DIR"/aplikacia/FiremnaVPN-*.pkg 2>/dev/null | sort | tail -n1)
if [ -z "$APKG" ]; then err "v balíku chýba aplikacia/FiremnaVPN-*.pkg"; koniec 1; fi
# postinstall aplikácie berie firemné súbory z priečinka „firma“ vedľa .pkg
rm -rf "$DIR/aplikacia/firma" 2>/dev/null
[ -d "$DIR/firma" ] && ln -s "$DIR/firma" "$DIR/aplikacia/firma"
if installer -pkg "$APKG" -target / >>"$LOG" 2>&1; then ok "$(basename "$APKG" .pkg) nainštalovaná"
else err "inštalácia aplikácie zlyhala – podrobnosti v $LOG"; CHYBY=$((CHYBY + 1)); fi
rm -f "$DIR/aplikacia/firma"

# ---------------------------------------------------------------- 5. rozšírenie siete Cisca (bez MDM ho musí povoliť človek)
step "4/5 Povolenie rozšírenia Cisca"
ext_state() { systemextensionsctl list 2>/dev/null | grep -i "acsock" | head -n1; }
ST=$(ext_state)
if echo "$ST" | grep -q "activated enabled"; then ok "rozšírenie Cisca je povolené"
else
  UIDN=$(id -u "$POUZIVATEL" 2>/dev/null || echo "")
  if [ -z "$ST" ] && [ -n "$UIDN" ]; then
    # požiadavku na rozšírenie vyvolá pomocná aplikácia Cisca
    SF=$(ls -d /Applications/Cisco/*Socket\ Filter*.app 2>/dev/null | head -n1)
    [ -n "$SF" ] && launchctl asuser "$UIDN" sudo -u "$POUZIVATEL" open "$SF" 2>/dev/null
    sleep 3; ST=$(ext_state)
  fi
  MAJOR=$(sw_vers -productVersion | cut -d. -f1)
  if [ "$MAJOR" -ge 15 ]; then
    URL="x-apple.systempreferences:com.apple.LoginItems-Settings.extension"
    KDE="Nastavenia systému → Všeobecné → Prihlasovacie položky a rozšírenia → Rozšírenia siete → zapnúť Cisco Secure Client"
  else
    URL="x-apple.systempreferences:com.apple.preference.security?General"
    KDE="Nastavenia systému → Súkromie a bezpečnosť → „Systémový softvér … Cisco … bol zablokovaný“ → Povoliť"
  fi
  echo "  ${Y}Treba kliknúť:${N} $KDE"
  echo "  (zadajte heslo správcu, ak sa ho macOS opýta). Otváram Nastavenia systému…"
  [ -n "$UIDN" ] && launchctl asuser "$UIDN" sudo -u "$POUZIVATEL" open "$URL" 2>/dev/null
  echo "  Čakám na povolenie (najviac 5 min, Enter = preskočiť)…"
  for _ in $(seq 1 100); do
    if ext_state | grep -q "activated enabled"; then break; fi
    if read -r -t 3 _ </dev/tty 2>/dev/null; then break; fi
  done
  if ext_state | grep -q "activated enabled"; then ok "rozšírenie Cisca je povolené"
  else warn "rozšírenie Cisca ešte nie je povolené – bez neho sa VPN nepripojí (povoľte a spustite kontrolu v aplikácii)"; fi
fi

# ---------------------------------------------------------------- 6. kontrola
step "5/5 Kontrola"
V=$(cisco_installed_version)
[ -n "$V" ] && ok "Cisco Secure Client $V" || { err "Cisco Secure Client chýba"; CHYBY=$((CHYBY + 1)); }
SLUZBA=""
for l in com.cisco.secureclient.vpn.service.agent com.cisco.secureclient.vpnagentd com.cisco.anyconnect.vpnagentd; do
  launchctl print "system/$l" >/dev/null 2>&1 && { SLUZBA=$l; break; }
done
[ -n "$SLUZBA" ] && ok "služba Cisca beží ($SLUZBA)" || { err "služba Cisca nebeží"; CHYBY=$((CHYBY + 1)); }
PD=$(profile_dir)
for f in "$DIR"/firma/profily/*.xml; do
  [ -f "$f" ] || continue
  if cmp -s "$f" "$PD/$(basename "$f")"; then ok "profil $(basename "$f")"; else err "profil $(basename "$f") nie je v $PD"; CHYBY=$((CHYBY + 1)); fi
done
CLI=$(cisco_cli)
if [ -n "$CLI" ]; then
  H=$("$CLI" hosts 2>/dev/null | sed -n 's/^.*> *//p' | grep -v -i "^hosts\|^$" | tr '\n' ',' | sed 's/,$//; s/,/, /g')
  [ -n "$H" ] && ok "pripojenia v Cisco: $H"
fi
for f in "$DIR"/firma/ca/*.crt "$DIR"/firma/ca/*.cer "$DIR"/firma/ca/*.pem; do
  [ -f "$f" ] || continue
  SHA=$( (openssl x509 -noout -fingerprint -sha1 -in "$f" 2>/dev/null || openssl x509 -inform DER -noout -fingerprint -sha1 -in "$f" 2>/dev/null) | sed 's/.*=//; s/://g')
  if [ -n "$SHA" ] && security find-certificate -a -Z /Library/Keychains/System.keychain 2>/dev/null | grep -qi "$SHA"; then ok "CA $(basename "$f") v systémovej kľúčenke"
  else err "CA $(basename "$f") nie je v systémovej kľúčenke"; CHYBY=$((CHYBY + 1)); fi
done
[ -d "$APP" ] && ok "VPN Pripojenie $(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$APP/Contents/Info.plist" 2>/dev/null)" || { err "aplikácia chýba v /Applications"; CHYBY=$((CHYBY + 1)); }
UIDN=$(id -u "$POUZIVATEL" 2>/dev/null || echo "")
if [ -n "$UIDN" ]; then
  if launchctl print-disabled "gui/$UIDN" 2>/dev/null | grep -Eq '"com.cisco.(secureclient|anyconnect).gui" => (true|disabled)'; then ok "pôvodné okno Cisca odstavené"
  else warn "pôvodné okno Cisca nie je odstavené – opraví kontrola v aplikácii"; fi
fi
ext_state | grep -q "activated enabled" && ok "rozšírenie siete Cisca povolené" || { err "rozšírenie siete Cisca nie je povolené"; CHYBY=$((CHYBY + 1)); }

echo
if [ "$CHYBY" -eq 0 ]; then
  echo "${G}${B}Hotovo.${N} VPN Pripojenie sa otvorilo – importujte osobný certifikát (súbor .vpnid alebo .p12) a skúste pripojiť."
else
  echo "${R}${B}Hotovo s chybami ($CHYBY).${N} Pošlite správcovi $LOG."
fi
echo "Log: $LOG"
koniec "$([ "$CHYBY" -eq 0 ] && echo 0 || echo 2)"
