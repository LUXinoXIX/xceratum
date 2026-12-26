#!/bin/bash
# VPN Pripojenie – inštalácia jedného balíka na Linuxe (Ubuntu / Debian a Fedora / RHEL), x64 aj ARM64.
# Spustenie v priečinku balíka:   sudo bash instalovat.sh        (alebo sudo ./instalovat.sh)
#
# Vedľa skriptu (balík vyrobený nástrojom nasadenie/zostav-baliky):
#   cisco/   Cisco Secure Client – VPN: *_amd64.deb / *_arm64.deb, *.x86_64.rpm / *.aarch64.rpm,
#            alebo cisco-secure-client-linux*-predeploy-k9.tar.gz (záloha, inštalácia cez vpn_install.sh)
#   aplikacia/  vpn-pripojenie_<v>_all.deb, vpn-pripojenie-<v>-1.noarch.rpm (z GitHubu, bez firemných údajov)
#   firma/   profily/*.xml, ca/*.cer|crt|pem, FiremnaVPN.ini (alebo config.json)
#   verzia.txt
#
# Postup: Cisco (len VPN; rovnaká alebo novšia verzia sa ponechá) → aplikácia → profily, CA, nastavenia
# (pôvodné sa zálohujú do /var/lib/vpn-pripojenie/backup) → reštart služby Cisca → okno Cisca pre
# používateľa odstavené → kontrola. Osobný certifikát v balíku nie je – importuje ho aplikácia.
# Log: /var/log/vpn-pripojenie-instalacia.log
#
# Na skúšku bez zásahu do systému: VPN_TEST_ROOT=<priečinok> (všetky cesty pod ním, balíčkovač len vypíše príkaz).
set -uo pipefail

DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
T="${VPN_TEST_ROOT:-}"
LOG="$T/var/log/vpn-pripojenie-instalacia.log"
BACKUP="$T/var/lib/vpn-pripojenie/backup/$(date +%Y%m%d-%H%M%S)"
ETC="$T/etc/vpn-pripojenie"
CA_DIR="$T/opt/.cisco/certificates/ca"
VERZIA="$(head -n1 "$DIR/verzia.txt" 2>/dev/null | tr -d '\r' || true)"
[ -n "$VERZIA" ] || VERZIA="?"

if [ -t 1 ]; then B=$'\033[1m'; G=$'\033[32m'; R=$'\033[31m'; Y=$'\033[33m'; N=$'\033[0m'; else B=""; G=""; R=""; Y=""; N=""; fi
ok()   { echo "  ${G}✓${N} $*"; echo "OK    $*" >>"$LOG"; }
warn() { echo "  ${Y}!${N} $*"; echo "POZOR $*" >>"$LOG"; }
err()  { echo "  ${R}✗${N} $*"; echo "CHYBA $*" >>"$LOG"; }
step() { echo; echo "${B}$*${N}"; echo "== $*" >>"$LOG"; }
run()  { echo "\$ $*" >>"$LOG"; if [ -n "$T" ]; then echo "    [skúška] $*"; return 0; fi; "$@" >>"$LOG" 2>&1; }

if [ -z "$T" ] && [ "$(id -u)" -ne 0 ]; then
  echo "Spustite ako správca:  sudo bash $0"
  exec sudo /bin/bash "$0" "$@"
fi
mkdir -p "$(dirname "$LOG")"
echo "=== $(date '+%Y-%m-%d %H:%M:%S') balík $VERZIA z $DIR" >>"$LOG"
CHYBY=0

# ---------------------------------------------------------------- systém
. "${VPN_OS_RELEASE:-/etc/os-release}" 2>/dev/null || true
ARCH="${VPN_ARCH:-$(uname -m)}"
case "$ARCH" in x86_64|amd64) DEBARCH=amd64; RPMARCH=x86_64 ;; aarch64|arm64) DEBARCH=arm64; RPMARCH=aarch64 ;; *) DEBARCH="$ARCH"; RPMARCH="$ARCH" ;; esac
if [ -n "${VPN_PM:-}" ]; then PM="$VPN_PM"
elif command -v apt-get >/dev/null 2>&1; then PM=apt
elif command -v dnf >/dev/null 2>&1; then PM=dnf
else PM=""; fi
USR="${SUDO_USER:-${VPN_POUZIVATEL:-}}"
[ "$USR" = "root" ] && USR=""

echo "${B}VPN Pripojenie – inštalácia balíka $VERZIA${N}"
echo "${PRETTY_NAME:-Linux} · $ARCH · balíčkovač ${PM:-?} · používateľ ${USR:-?}"
[ -n "$PM" ] || { err "nenašiel sa apt ani dnf – podporované sú Ubuntu/Debian a Fedora/RHEL"; exit 1; }
[ "${ID:-}" = fedora ] && warn "Fedora nie je oficiálne podporovaná Ciscom (balík pre RHEL zvyčajne funguje)"

ver_cmp() {   # 1 / 0 / -1 (a.b.c.d)
  local IFS=. i a b; local -a x y
  read -r -a x <<<"$1"; read -r -a y <<<"$2"
  for i in 0 1 2 3; do
    a="${x[$i]:-0}"; b="${y[$i]:-0}"; a=$((10#${a//[^0-9]/0})); b=$((10#${b//[^0-9]/0}))
    if [ "$a" -gt "$b" ]; then echo 1; return; fi
    if [ "$a" -lt "$b" ]; then echo -1; return; fi
  done
  echo 0
}

cisco_installed_version() {
  [ -n "${VPN_CISCO_NA_PC+x}" ] && { echo "$VPN_CISCO_NA_PC"; return; }
  local v=""
  if [ "$PM" = apt ]; then v=$(dpkg-query -W -f='${Version}\n' 'cisco-secure-client*vpn*' 2>/dev/null | grep -m1 .)
  else v=$(rpm -qa --qf '%{NAME} %{VERSION}\n' 2>/dev/null | awk '/^cisco-secure-client.*vpn/{print $2; exit}'); fi
  [ -n "$v" ] && { echo "${v%%-*}"; return; }
  for f in /opt/cisco/secureclient/vpn/update.txt /opt/cisco/anyconnect/update.txt; do
    [ -f "$f" ] && { tr ',' '.' <"$f" | head -n1; return; }
  done
  [ -x /opt/cisco/secureclient/bin/vpn ] || [ -x /opt/cisco/anyconnect/bin/vpn ] && echo "?"
}

profile_dir() {
  if [ ! -d "$T/opt/cisco/secureclient" ] && [ -d "$T/opt/cisco/anyconnect" ]; then echo "$T/opt/cisco/anyconnect/profile"
  else echo "$T/opt/cisco/secureclient/vpn/profile"; fi
}

backup() {   # záloha súboru pred prepísaním
  [ -f "$1" ] || return 0
  mkdir -p "$BACKUP" && cp -p "$1" "$BACKUP/" && echo "záloha $1 → $BACKUP" >>"$LOG"
}

# ---------------------------------------------------------------- 1. Cisco Secure Client – len VPN
step "1/5 Cisco Secure Client (len VPN)"
CISCO_PKG=""
if [ "$PM" = apt ]; then CISCO_PKG=$(ls "$DIR"/cisco/*_"$DEBARCH".deb 2>/dev/null | head -n1)
else CISCO_PKG=$(ls "$DIR"/cisco/*."$RPMARCH".rpm 2>/dev/null | head -n1); fi
CISCO_TGZ=""
if [ -z "$CISCO_PKG" ]; then
  if [ "$DEBARCH" = arm64 ]; then CISCO_TGZ=$(ls "$DIR"/cisco/*linux*arm64*predeploy*.tar.gz 2>/dev/null | head -n1)
  else CISCO_TGZ=$(ls "$DIR"/cisco/*linux64*predeploy*.tar.gz 2>/dev/null | grep -v arm64 | head -n1); fi
fi
SRC="${CISCO_PKG:-$CISCO_TGZ}"
BALIK_CISCO=""
[ -n "$SRC" ] && BALIK_CISCO=$(basename "$SRC" | grep -Eo '[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+' | head -n1)
MA_CISCO=$(cisco_installed_version)
ROBIT=0
if [ -z "$SRC" ]; then
  if [ -n "$MA_CISCO" ]; then ok "na PC je $MA_CISCO (balík Cisco pre $ARCH neobsahuje)"
  else err "Cisco nie je na PC a balík ho pre $ARCH/$PM neobsahuje – inštalácia nemôže pokračovať"; exit 1; fi
elif [ -z "$MA_CISCO" ]; then ROBIT=1; echo "  nainštaluje sa ${BALIK_CISCO:-z balíka} ($(basename "$SRC"))"
elif [ "$MA_CISCO" = "?" ] || [ -z "$BALIK_CISCO" ]; then ok "na PC je Cisco (verziu sa nepodarilo porovnať) – ponechá sa"
elif [ "$(ver_cmp "$MA_CISCO" "$BALIK_CISCO")" -lt 0 ]; then ROBIT=1; echo "  aktualizuje sa $MA_CISCO → $BALIK_CISCO (preruší prípadné pripojenie VPN)"
else ok "na PC je $MA_CISCO (v balíku $BALIK_CISCO) – bez zmeny"; fi

if [ "$ROBIT" = 1 ]; then
  echo "  inštalujem…"
  RC=0
  if [ -n "$CISCO_PKG" ]; then
    if [ "$PM" = apt ]; then run env DEBIAN_FRONTEND=noninteractive apt-get install -y "$CISCO_PKG" || RC=$?
    else run dnf install -y "$CISCO_PKG" || RC=$?; fi
  else
    TMPD=$(mktemp -d)
    if tar -xzf "$CISCO_TGZ" -C "$TMPD"; then
      INST=$(find "$TMPD" -path "*vpn/vpn_install.sh" | head -n1)
      # vpn_install.sh sa pýta na licenčné podmienky → „y“ (yes skončí SIGPIPE, preto bez pipefail)
      if [ -n "$INST" ]; then (cd "$(dirname "$INST")" && set +o pipefail && yes y | run bash ./vpn_install.sh) || RC=$?
      else RC=9; fi
    else RC=8; fi
    rm -rf "$TMPD"
  fi
  if [ "$RC" -ne 0 ]; then err "inštalácia Cisca zlyhala (kód $RC) – podrobnosti v $LOG"; exit 1; fi
  ok "Cisco Secure Client ${BALIK_CISCO:-} – len VPN"
fi

# ---------------------------------------------------------------- 2. aplikácia VPN Pripojenie
step "2/5 VPN Pripojenie"
if [ "$PM" = apt ]; then APKG=$(ls "$DIR"/aplikacia/vpn-pripojenie_*_all.deb 2>/dev/null | sort -V | tail -n1)
else APKG=$(ls "$DIR"/aplikacia/vpn-pripojenie-*.noarch.rpm 2>/dev/null | sort -V | tail -n1); fi
if [ -z "$APKG" ]; then err "v balíku chýba aplikácia pre $PM (aplikacia/vpn-pripojenie…)"; CHYBY=$((CHYBY + 1))
else
  if [ "$PM" = apt ]; then run env DEBIAN_FRONTEND=noninteractive apt-get install -y "$APKG"
  else run dnf install -y "$APKG"; fi
  if [ $? -eq 0 ]; then ok "$(basename "$APKG")"; else err "inštalácia $(basename "$APKG") zlyhala – log $LOG"; CHYBY=$((CHYBY + 1)); fi
fi

# ---------------------------------------------------------------- 3. profily, CA, nastavenia
step "3/5 Profily, firemné CA a nastavenia"
PD=$(profile_dir)
ZMENA_PROFILOV=0
for f in "$DIR"/firma/profily/*.xml; do
  [ -f "$f" ] || continue
  d="$PD/$(basename "$f")"
  if cmp -s "$f" "$d"; then ok "profil $(basename "$f") – bez zmeny"; continue; fi
  backup "$d"
  mkdir -p "$PD" && install -m 644 "$f" "$d" && ok "profil $(basename "$f")" && ZMENA_PROFILOV=1
  [ -z "$T" ] && command -v restorecon >/dev/null 2>&1 && restorecon "$d" 2>/dev/null
done
for f in "$DIR"/firma/ca/*.crt "$DIR"/firma/ca/*.cer "$DIR"/firma/ca/*.pem; do
  [ -f "$f" ] || continue
  name="$(basename "${f%.*}").pem"
  mkdir -p "$CA_DIR"
  if openssl x509 -in "$f" -noout 2>/dev/null; then openssl x509 -in "$f" -out "$CA_DIR/$name" 2>>"$LOG"
  elif openssl x509 -inform DER -in "$f" -noout 2>/dev/null; then openssl x509 -inform DER -in "$f" -out "$CA_DIR/$name" 2>>"$LOG"
  else err "$(basename "$f") nie je certifikát (PEM ani DER)"; CHYBY=$((CHYBY + 1)); continue; fi
  chmod 644 "$CA_DIR/$name"; ok "CA $(basename "$f") → $CA_DIR"
  [ -z "$T" ] && command -v restorecon >/dev/null 2>&1 && restorecon "$CA_DIR/$name" 2>/dev/null
done
mkdir -p "$ETC"
if [ -f "$DIR/firma/config.json" ]; then
  backup "$ETC/config.json"; install -m 644 "$DIR/firma/config.json" "$ETC/config.json" && ok "nastavenia: config.json z balíka"
elif [ -f "$DIR/firma/FiremnaVPN.ini" ]; then
  backup "$ETC/FiremnaVPN.ini"; install -m 644 "$DIR/firma/FiremnaVPN.ini" "$ETC/FiremnaVPN.ini" && ok "nastavenia: FiremnaVPN.ini z balíka"
  if [ -f "$ETC/config.json" ]; then   # config.json má prednosť pred ini → odložiť, aby platili nastavenia z balíka
    backup "$ETC/config.json"; rm -f "$ETC/config.json"; warn "pôvodný config.json odložený do $BACKUP (platí FiremnaVPN.ini z balíka)"
  fi
else warn "balík nemá nastavenia – na PC ostávajú pôvodné"; fi

# ---------------------------------------------------------------- 4. služba Cisca, okno Cisca
step "4/5 Služba a pôvodné okno Cisca"
if [ "$ZMENA_PROFILOV" = 1 ] || [ "$ROBIT" = 1 ]; then
  if run systemctl restart vpnagentd; then ok "služba vpnagentd reštartovaná (načíta profily)"; else warn "reštart vpnagentd zlyhal"; fi
fi
if [ -n "$USR" ]; then
  HOME_U=$(getent passwd "$USR" | cut -d: -f6); HOME_U="$T${HOME_U:-/home/$USR}"
  n=0
  for d in "$T"/etc/xdg/autostart/*.desktop; do
    [ -f "$d" ] || continue
    grep -qiE '^Exec=.*(/opt/cisco/(secureclient|anyconnect)/bin/vpnui|cisco.*ui)' "$d" || continue
    mkdir -p "$HOME_U/.config/autostart"
    printf '[Desktop Entry]\nType=Application\nName=Cisco Secure Client (odstavené – VPN Pripojenie)\nHidden=true\n' >"$HOME_U/.config/autostart/$(basename "$d")"
    [ -z "$T" ] && chown -R "$USR": "$HOME_U/.config/autostart"
    n=$((n + 1))
  done
  [ "$n" -gt 0 ] && ok "pôvodné okno Cisca sa po prihlásení nespúšťa ($USR)" || ok "autoštart okna Cisca sa nenašiel"
  [ -z "$T" ] && pkill -f '/opt/cisco/(secureclient|anyconnect)/bin/vpnui' 2>/dev/null
fi

# ---------------------------------------------------------------- 5. kontrola
step "5/5 Kontrola"
V=$(cisco_installed_version)
[ -n "$V" ] && ok "Cisco Secure Client $V" || { err "Cisco Secure Client chýba"; CHYBY=$((CHYBY + 1)); }
if [ -z "$T" ]; then
  systemctl is-active --quiet vpnagentd && ok "služba vpnagentd beží" || { err "služba vpnagentd nebeží"; CHYBY=$((CHYBY + 1)); }
fi
for f in "$DIR"/firma/profily/*.xml; do
  [ -f "$f" ] || continue
  cmp -s "$f" "$PD/$(basename "$f")" && ok "profil $(basename "$f")" || { err "profil $(basename "$f") chýba v $PD"; CHYBY=$((CHYBY + 1)); }
done
if [ -z "$T" ]; then
  [ -x /usr/bin/vpn-pripojenie ] && ok "VPN Pripojenie nainštalované" || { err "VPN Pripojenie chýba"; CHYBY=$((CHYBY + 1)); }
  CLI=""; for c in /opt/cisco/secureclient/bin/vpn /opt/cisco/anyconnect/bin/vpn; do [ -x "$c" ] && CLI=$c && break; done
  if [ -n "$CLI" ]; then
    H=$(timeout 20 "$CLI" hosts 2>/dev/null | sed -n 's/^ *> *//p' | grep -vi '^hosts\|^$' | paste -sd, - | sed 's/,/, /g')
    [ -n "$H" ] && ok "pripojenia v Cisco: $H"
  fi
fi

echo
if [ "$CHYBY" -eq 0 ]; then
  echo "${G}${B}Hotovo.${N} Spustite VPN Pripojenie (ponuka aplikácií) – importujte osobný certifikát (.vpnid alebo .p12) a skúste pripojiť."
  echo "Kontrola inštalácie v aplikácii:  vpn-pripojenie --kontrola"
else
  echo "${R}${B}Hotovo s chybami ($CHYBY).${N} Pošlite správcovi $LOG."
fi
echo "Log: $LOG"
# aplikácia pre prihláseného používateľa (grafická relácia)
if [ -z "$T" ] && [ -n "$USR" ] && [ -x /usr/bin/vpn-pripojenie ]; then
  UIDN=$(id -u "$USR")
  WD=""; for w in /run/user/"$UIDN"/wayland-*; do [ -S "$w" ] && WD=$(basename "$w") && break; done
  runuser -u "$USR" -- env XDG_RUNTIME_DIR="/run/user/$UIDN" DBUS_SESSION_BUS_ADDRESS="unix:path=/run/user/$UIDN/bus" \
    DISPLAY="${DISPLAY:-:0}" ${WD:+WAYLAND_DISPLAY=$WD} setsid /usr/bin/vpn-pripojenie >/dev/null 2>&1 &
fi
[ "$CHYBY" -eq 0 ] && exit 0 || exit 2
