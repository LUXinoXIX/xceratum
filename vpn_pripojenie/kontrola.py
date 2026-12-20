"""Kontrola inštalácie (podľa Windows v9): čo je na počítači v poriadku a čo treba opraviť.

Bez Qt, aby sa dala testovať. Plná kontrola má 10 riadkov a opravy; zbežná kontrola (pri štarte
a raz denne, bez hesla) len tie riadky, ktoré sa často pokazia po aktualizácii Cisca.
"""
from __future__ import annotations

import re
import shutil
import subprocess
import time
from dataclasses import dataclass, field
from pathlib import Path
from typing import Optional

from . import APP_ID, __version__, certs, system
from . import config as C
from .profiles import PROFILE_DIRS, list_profile_files

POLKIT_POLICY = Path("/usr/share/polkit-1/actions/sk.vpnpripojenie.policy")
OUR_AUTOSTART = system.AUTOSTART_SYSTEM / f"{APP_ID}.desktop"

OK, WARN, ERROR, INFO = "ok", "warn", "error", "info"
STATUS_TEXT = {OK: "V poriadku", WARN: "Upozornenie", ERROR: "Chyba", INFO: "Info"}


@dataclass
class Row:
    key: str
    title: str
    finding: str
    status: str = OK
    fix: str = ""          # agent | bypass | cisco_gui | settings | profiles | "" (nič)
    fix_label: str = ""    # text v stĺpci Stav namiesto „Chyba“ (Opraví sa / Odstaví sa / Otvoriť)


@dataclass
class Report:
    rows: list = field(default_factory=list)
    at: str = ""

    @property
    def problems(self) -> list:
        return [r for r in self.rows if r.status in (WARN, ERROR)]

    @property
    def errors(self) -> int:
        return sum(1 for r in self.rows if r.status == ERROR)

    @property
    def warnings(self) -> int:
        return sum(1 for r in self.rows if r.status == WARN)

    @property
    def fixable(self) -> list:
        return [r for r in self.rows if r.status in (WARN, ERROR) and r.fix in ("agent", "bypass", "cisco_gui")]

    def summary(self) -> str:
        e, w = self.errors, self.warnings
        if not e and not w:
            return "Všetko je v poriadku"
        parts = []
        if e:
            parts.append(f"{e} {_veci(e)} treba opraviť")
        if w:
            parts.append(f"{w} {'upozornenie' if w == 1 else 'upozornenia' if w < 5 else 'upozornení'}")
        return ", ".join(parts)

    def as_text(self) -> str:
        lines = [f"VPN Pripojenie {__version__} – kontrola inštalácie {self.at}", self.summary(), ""]
        for r in self.rows:
            lines.append(f"[{STATUS_TEXT[r.status]}] {r.title}: {r.finding}")
        return "\n".join(lines) + "\n"


def _veci(n: int) -> str:
    return "vec" if n == 1 else ("veci" if n < 5 else "vecí")


def helper_version(path: Optional[Path] = None) -> str:
    path = path or system.helper_path()
    try:
        m = re.search(r'^VERZIA\s*=\s*"([^"]+)"', Path(path).read_text(errors="replace"), re.M)
    except (OSError, TypeError):
        return ""
    return m.group(1) if m else ""


def package_version() -> str:
    """Verzia nainštalovaného balíka (.deb / .rpm); "" = spustené bez inštalácie."""
    for cmd in (["dpkg-query", "-W", "-f=${Version}", APP_ID], ["rpm", "-q", "--qf", "%{VERSION}", APP_ID]):
        if not shutil.which(cmd[0]):
            continue
        try:
            p = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=10)
        except (OSError, subprocess.SubprocessError):
            continue
        out = p.stdout.decode(errors="replace").strip()
        if p.returncode == 0 and out and "not installed" not in out:
            return out.split("-")[0]
    return ""


# ------------------------------------------------------------------ jednotlivé riadky

def row_cisco(cli) -> Row:
    if not cli.available:
        return Row("cisco", "Cisco + služba vpnagentd", "Cisco Secure Client sa nenašiel (/opt/cisco/…/bin/vpn)",
                   ERROR)
    ver = cli.version() or "?"
    if not system.agent_running():
        return Row("cisco", "Cisco + služba vpnagentd", f"{ver}, služba nebeží", ERROR, "agent", "Spustí sa")
    return Row("cisco", "Cisco + služba vpnagentd", f"{ver}, služba beží")


def row_profiles(cli) -> Row:
    files = list_profile_files(PROFILE_DIRS)
    hosts = [h.host_name for f in files for h in f.hosts]
    if not files:
        return Row("profiles", "VPN profily", "žiadny XML profil – pripojiť sa nedá", ERROR, "profiles", "Otvoriť")
    bad = [f.path.name for f in files if f.error]
    if bad:
        return Row("profiles", "VPN profily", "poškodený profil: " + ", ".join(bad), WARN, "profiles", "Otvoriť")
    if cli.available and system.agent_running():
        loaded = {n.lower() for n in cli.hosts()}
        missing = [h for h in hosts if h.lower() not in loaded]
        if missing:
            return Row("profiles", "VPN profily", "Cisco ešte neponúka: " + ", ".join(missing), WARN, "agent",
                       "Reštart služby")
    return Row("profiles", "VPN profily",
               f"{len(files)} {'súbor' if len(files) == 1 else 'súbory' if len(files) < 5 else 'súborov'}, "
               f"{len(hosts)} pripojení" + (", Cisco ich ponúka" if cli.available else ""))


def row_app() -> Row:
    hv = helper_version()
    if system.helper_path() is None:
        return Row("app", "Aplikácia a pomocný skript", "pomocný skript chýba – preinštalujte balík", ERROR)
    if system.helper_path() != system.HELPER_INSTALLED:
        return Row("app", "Aplikácia a pomocný skript", f"{__version__}, spustené bez inštalácie (vývojová verzia)",
                   INFO)
    if hv and hv != __version__:
        return Row("app", "Aplikácia a pomocný skript", f"aplikácia {__version__}, pomocný skript {hv} – nesedia",
                   WARN)
    if not POLKIT_POLICY.is_file():
        return Row("app", "Aplikácia a pomocný skript", "chýba pravidlo polkit – preinštalujte balík", WARN)
    return Row("app", "Aplikácia a pomocný skript", f"{__version__} / {hv or '?'}, pravidlo polkit nainštalované")


def row_items(cfg: C.AdminConfig, cli) -> Row:
    if not cfg.Polozky or not (cli.available and system.agent_running()):
        return Row("items", "Nastavenia pripojení",
                   "nastavené automaticky" if not cfg.Polozky else "nedá sa overiť – služba Cisca nebeží", INFO)
    known = {i.Cisco.lower() for i in cfg.Polozky}
    new = [n for n in cli.hosts() if n.lower() not in known]
    if new:
        return Row("items", "Nastavenia pripojení", ", ".join(new) + " z Cisca nie je zaradené v nastaveniach",
                   WARN, "settings", "Otvoriť")
    return Row("items", "Nastavenia pripojení", f"{len(cfg.Polozky)} položiek, všetky pripojenia zaradené")


def row_cisco_gui() -> Row:
    if system.mode() == "cisco":
        return Row("gui", "Pôvodné okno Cisca", "používa sa pôvodné okno Cisca (režim zvolil správca)", INFO)
    if not system.cisco_autostart_files():
        return Row("gui", "Pôvodné okno Cisca", "autoštart okna Cisca sa nenašiel", INFO)
    if not system.cisco_gui_disabled():
        return Row("gui", "Pôvodné okno Cisca", "spúšťa sa po prihlásení (asi po aktualizácii Cisca)", ERROR,
                   "cisco_gui", "Odstaví sa")
    return Row("gui", "Pôvodné okno Cisca", "po prihlásení odstavené")


def row_bypass(cfg: C.AdminConfig) -> Row:
    st = system.bypass_state()
    path = system.local_policy_path()
    want = cfg.BypassDownloader
    if st is want:
        return Row("bypass", "BypassDownloader", f"{'zapnuté' if st else 'vypnuté'} ({path.name})")
    if st is None and not path.parent.is_dir():
        return Row("bypass", "BypassDownloader", "Cisco nie je nainštalovaný", INFO)
    return Row("bypass", "BypassDownloader",
               f"v {path.name} je {system.bypass_label(st)}, má byť {'zapnuté' if want else 'vypnuté'}",
               ERROR, "bypass", "Opraví sa")


def row_autostart(cfg: C.AdminConfig) -> Row:
    if system.mode() == "cisco":
        return Row("start", "Štart po prihlásení", "VPN Pripojenie sa nespúšťa (režim pôvodné Cisco)", INFO)
    if not OUR_AUTOSTART.is_file():
        return Row("start", "Štart po prihlásení", f"chýba {OUR_AUTOSTART} – preinštalujte balík", WARN)
    how = {"Lista": "v lište", "Okno": "otvorí okno", "Nespustat": "nespúšťa sa (nastavenie správcu)"}
    return Row("start", "Štart po prihlásení", f"{OUR_AUTOSTART.parent}, {how[cfg.po_prihlaseni]}")


def row_tray(tray_ok: Optional[bool]) -> Row:
    if tray_ok is None:
        return Row("tray", "Ikona v lište", "nezistené", INFO)
    if tray_ok:
        return Row("tray", "Ikona v lište", "lišta je dostupná", INFO)
    return Row("tray", "Ikona v lište", "lišta chýba – na GNOME zapnite rozšírenie AppIndicator", WARN)


def row_certs(cfg: C.AdminConfig, needed: bool) -> Row:
    if not needed:
        return Row("certs", "Certifikáty", "žiadne pripojenie sa neprihlasuje certifikátom", INFO)
    w = certs.watch(certs.list_client(), cfg.CertDni, cfg.watched_issuers)
    if w.level == "ok":
        return Row("certs", "Certifikáty", f"{w.cert.cn} do {w.cert.valid_to}", INFO)
    title, _ = certs.watch_text(w, cfg.kontakt)
    return Row("certs", "Certifikáty", title + (f" ({w.cert.cn})" if w.cert else ""), INFO)


def row_package() -> Row:
    v = package_version()
    if not v:
        return Row("package", "Balík", "aplikácia nie je nainštalovaná z balíka", INFO)
    if v != __version__:
        return Row("package", "Balík", f"balík {v}, beží {__version__} – reštartujte aplikáciu", WARN)
    return Row("package", "Balík", f"{APP_ID} {v}")


# ------------------------------------------------------------------ celá kontrola

def full(cli, cfg: Optional[C.AdminConfig] = None, tray_ok: Optional[bool] = None, cert_needed: bool = False) -> Report:
    cfg = cfg or C.AdminConfig.load()
    rows = [row_cisco(cli), row_profiles(cli), row_app(), row_items(cfg, cli), row_cisco_gui(), row_bypass(cfg),
            row_autostart(cfg), row_tray(tray_ok), row_certs(cfg, cert_needed), row_package()]
    return Report(rows, time.strftime("%Y-%m-%d %H:%M"))


def quick(cli, cfg: Optional[C.AdminConfig] = None) -> Report:
    """Zbežná kontrola bez práv správcu: služba Cisca, okno Cisca, BypassDownloader, verzie."""
    cfg = cfg or C.AdminConfig.load()
    rows = [row_cisco(cli), row_cisco_gui(), row_bypass(cfg), row_app()]
    return Report(rows, time.strftime("%Y-%m-%d %H:%M"))


def log_path() -> Path:
    return C.user_state_dir() / "kontrola.log"


def save_log(report: Report) -> Path:
    p = log_path()
    p.parent.mkdir(parents=True, exist_ok=True)
    with open(p, "a", encoding="utf-8") as f:
        f.write(report.as_text() + "\n")
    return p
