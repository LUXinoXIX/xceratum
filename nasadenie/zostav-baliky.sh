#!/bin/bash
# VPN Pripojenie – výroba balíkov pre macOS a Linux z jednej sady nasadenia (na Macu alebo Linuxe).
# Windows inštalátor (.exe) sa robí na Windows: nasadenie\zostav-baliky.ps1 (Inno Setup).
#
#   ./nasadenie/zostav-baliky.sh <sada> [<výstup>]
#
# Funguje aj so starým bash 3.2 na macOS.
# Výstup: VPN-<verzia>-macOS.zip, VPN-<verzia>-Linux.zip, SHA256SUMS.txt, technik-navod.txt
# Sada aj výstup sú len lokálne – NIKDY nie na GitHub. Popis sady: nasadenie/README.md
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
[ $# -ge 1 ] || { echo "Použitie: $0 <sada> [<výstup>]"; exit 1; }
SADA="$(cd "$1" && pwd)"
VYSTUP="${2:-$(dirname "$SADA")/vystup}"
mkdir -p "$VYSTUP"; VYSTUP="$(cd "$VYSTUP" && pwd)"
VERZIA="$(head -n1 "$SADA/verzia.txt" 2>/dev/null | tr -d '\r' || true)"
[ -n "$VERZIA" ] || VERZIA="$(date +%Y.%m.%d)"
VERZIA="$(printf '%s' "$VERZIA" | tr -c '0-9A-Za-z._-' '-')"
echo "Sada nasadenia $VERZIA : $SADA"
echo "Výstup: $VYSTUP"
TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT
VYROBENE=()

shopt -s nullglob
cpy() { local dest="$1"; shift; [ $# -gt 0 ] || return 0; mkdir -p "$dest"; cp -p "$@" "$dest/"; }
firma() {
  local st="$1"
  cpy "$st/firma/profily" "$SADA"/profily/*.xml
  cpy "$st/firma/ca" "$SADA"/ca/*.cer "$SADA"/ca/*.crt "$SADA"/ca/*.pem
  cpy "$st/firma" "$SADA"/FiremnaVPN.in[i]
  [ "${2:-}" = linux ] && cpy "$st/firma" "$SADA"/linux/config.jso[n]
  printf '%s\n' "$VERZIA" >"$st/verzia.txt"
}
zipni() {   # $1 = priečinok v $TMP, $2 = zip
  rm -f "$2"
  (cd "$TMP" && zip -q -r -X -n .dmg:.pkg:.deb:.rpm:.gz:.zip "$2" "$1")
}
if find "$SADA" \( -name '*.p12' -o -name '*.pfx' -o -name '*.vpnid' \) | grep -q .; then
  echo "[CHYBA] V sade sú osobné certifikáty (.p12/.pfx/.vpnid) – do spoločného balíka nepatria."; exit 1
fi

echo; echo "[macOS]"
APP=("$SADA"/aplikacia/FiremnaVPN-*.pkg)
if [ ${#APP[@]} -eq 0 ]; then echo "  [!] v sade chýba aplikacia/FiremnaVPN-*.pkg – macOS sa preskočí"
else
  ST="$TMP/VPN-$VERZIA-macOS"; mkdir -p "$ST"
  install -m 755 "$HERE/mac/Instalovat.command" "$ST/"
  CIS=("$SADA"/cisco/macos/*.dmg "$SADA"/cisco/macos/*.pkg)
  [ ${#CIS[@]} -gt 0 ] || echo "  [!] cisco/macos je prázdny – Mac bez Cisca sa nenainštaluje"
  cpy "$ST/cisco" ${CIS[@]+"${CIS[@]}"} "$SADA"/cisco/macos/install_choice[s].xml
  cpy "$ST/aplikacia" "${APP[${#APP[@]}-1]}"
  firma "$ST"
  zipni "VPN-$VERZIA-macOS" "$VYSTUP/VPN-$VERZIA-macOS.zip"
  VYROBENE+=("VPN-$VERZIA-macOS.zip"); echo "  ✓ VPN-$VERZIA-macOS.zip"
fi

echo; echo "[Linux]"
APP=("$SADA"/aplikacia/vpn-pripojenie_*_all.deb "$SADA"/aplikacia/vpn-pripojenie-*.noarch.rpm)
if [ ${#APP[@]} -eq 0 ]; then echo "  [!] v sade chýba aplikacia/vpn-pripojenie_*_all.deb / *.noarch.rpm – Linux sa preskočí"
else
  ST="$TMP/VPN-$VERZIA-Linux"; mkdir -p "$ST"
  install -m 755 "$HERE/linux/instalovat.sh" "$ST/"
  CIS=("$SADA"/cisco/linux/*.deb "$SADA"/cisco/linux/*.rpm "$SADA"/cisco/linux/*.tar.gz)
  [ ${#CIS[@]} -gt 0 ] || echo "  [!] cisco/linux je prázdny – PC bez Cisca sa nenainštaluje"
  cpy "$ST/cisco" ${CIS[@]+"${CIS[@]}"}
  cpy "$ST/aplikacia" ${APP[@]+"${APP[@]}"}
  firma "$ST" linux
  zipni "VPN-$VERZIA-Linux" "$VYSTUP/VPN-$VERZIA-Linux.zip"
  VYROBENE+=("VPN-$VERZIA-Linux.zip"); echo "  ✓ VPN-$VERZIA-Linux.zip"
fi

[ ${#VYROBENE[@]} -gt 0 ] || { echo "Nič sa nevyrobilo."; exit 1; }
(cd "$VYSTUP" && if command -v sha256sum >/dev/null; then sha256sum "${VYROBENE[@]}"; else shasum -a 256 "${VYROBENE[@]}"; fi) >"$VYSTUP/SHA256SUMS.txt"
cp "$HERE/technik-navod.txt" "$VYSTUP/" 2>/dev/null || true
echo; echo "Hotovo: ${#VYROBENE[@]} balíky v $VYSTUP (Windows .exe: nasadenie\\zostav-baliky.ps1 na Windows)"
