"""Nasadenie: výroba balíkov (zostav-baliky.sh) a Linux inštalácia (instalovat.sh) v skúšobnom režime.

Bez zásahu do systému: VPN_TEST_ROOT presmeruje všetky cesty, balíčkovač sa len vypíše.
Mená a servery sú fiktívne.
"""
import os
import shutil
import subprocess
import tempfile
import unittest
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
NAS = ROOT / "nasadenie"
PROFIL = """<?xml version="1.0" encoding="UTF-8"?>
<AnyConnectProfile xmlns="http://schemas.xmlsoap.org/encoding/"><ServerList><HostEntry>
<HostName>Betatech</HostName><HostAddress>vpn.firma.sk</HostAddress></HostEntry></ServerList></AnyConnectProfile>
"""


@unittest.skipUnless(shutil.which("zip") and shutil.which("openssl"), "treba zip a openssl")
class NasadenieTest(unittest.TestCase):
    def setUp(self):
        self.tmp = Path(tempfile.mkdtemp())
        s = self.sada = self.tmp / "sada"
        for d in ("profily", "ca", "cisco/macos", "cisco/linux", "aplikacia"):
            (s / d).mkdir(parents=True)
        (s / "verzia.txt").write_text("2026.12.1\n")
        (s / "FiremnaVPN.ini").write_text("[Vseobecne]\nNadpis=VPN\n")
        (s / "profily/betatech.xml").write_text(PROFIL)
        subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-keyout", str(self.tmp / "k.pem"),
                        "-subj", "/CN=Betatech Root CA", "-days", "30", "-out", str(s / "ca/betatech-root.crt")],
                       check=True, capture_output=True)
        subprocess.run(["openssl", "x509", "-in", str(s / "ca/betatech-root.crt"), "-outform", "DER",
                        "-out", str(s / "ca/druha.cer")], check=True, capture_output=True)
        for f in ("cisco/macos/cisco-secure-client-macos-5.1.13.177-predeploy-k9.dmg",
                  "cisco/linux/cisco-secure-client-vpn_5.1.13.177_amd64.deb",
                  "cisco/linux/cisco-secure-client-vpn_5.1.13.177_arm64.deb",
                  "cisco/linux/cisco-secure-client-vpn-5.1.13.177-1.aarch64.rpm",
                  "aplikacia/FiremnaVPN-0.4.1.pkg", "aplikacia/vpn-pripojenie_1.2.0_all.deb",
                  "aplikacia/vpn-pripojenie-1.2.0-1.noarch.rpm"):
            (s / f).write_bytes(b"x")
        self.osr = self.tmp / "os-release"
        self.osr.write_text('ID=ubuntu\nPRETTY_NAME="Ubuntu 24.04"\n')

    def tearDown(self):
        shutil.rmtree(self.tmp, ignore_errors=True)

    def zostav(self):
        out = self.tmp / "vystup"
        r = subprocess.run(["bash", str(NAS / "zostav-baliky.sh"), str(self.sada), str(out)], capture_output=True, text=True)
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        return out

    def rozbal(self, zip_path):
        dest = self.tmp / "x"
        with zipfile.ZipFile(zip_path) as z:
            for info in z.infolist():
                z.extract(info, dest)
                mode = (info.external_attr >> 16) & 0o777
                if mode:
                    os.chmod(dest / info.filename, mode)
        return dest

    def instaluj(self, root, **env):
        out = self.zostav()
        d = self.rozbal(out / "VPN-2026.12.1-Linux.zip") / "VPN-2026.12.1-Linux"
        e = dict(os.environ, VPN_TEST_ROOT=str(root), VPN_OS_RELEASE=str(self.osr), VPN_POUZIVATEL="jan", **env)
        return subprocess.run(["bash", str(d / "instalovat.sh")], capture_output=True, text=True, env=e)

    def test_zostav_baliky(self):
        out = self.zostav()
        self.assertTrue((out / "SHA256SUMS.txt").read_text().count("VPN-2026.12.1-") == 2)
        with zipfile.ZipFile(out / "VPN-2026.12.1-macOS.zip") as z:
            names = z.namelist()
            cmd = z.getinfo("VPN-2026.12.1-macOS/Instalovat.command")
            self.assertEqual((cmd.external_attr >> 16) & 0o111, 0o111, "Instalovat.command musí byť spustiteľný")
        for n in ("cisco/cisco-secure-client-macos-5.1.13.177-predeploy-k9.dmg", "aplikacia/FiremnaVPN-0.4.1.pkg",
                  "firma/profily/betatech.xml", "firma/ca/betatech-root.crt", "firma/FiremnaVPN.ini", "verzia.txt"):
            self.assertIn("VPN-2026.12.1-macOS/" + n, names)
        with zipfile.ZipFile(out / "VPN-2026.12.1-Linux.zip") as z:
            sh = z.getinfo("VPN-2026.12.1-Linux/instalovat.sh")
            self.assertEqual((sh.external_attr >> 16) & 0o111, 0o111)
            self.assertNotIn("VPN-2026.12.1-Linux/aplikacia/FiremnaVPN-0.4.1.pkg", z.namelist())

    def test_osobny_certifikat_v_sade_odmietne(self):
        (self.sada / "ca/jan.p12").write_bytes(b"x")
        r = subprocess.run(["bash", str(NAS / "zostav-baliky.sh"), str(self.sada), str(self.tmp / "v")], capture_output=True, text=True)
        self.assertNotEqual(r.returncode, 0)
        self.assertIn("osobné certifikáty", r.stdout)

    def test_linux_ubuntu_x64_aktualizuje_cisco(self):
        root = self.tmp / "root"
        (root / "etc/vpn-pripojenie").mkdir(parents=True)
        (root / "etc/vpn-pripojenie/config.json").write_text("{}")
        (root / "etc/xdg/autostart").mkdir(parents=True)
        (root / "etc/xdg/autostart/com.cisco.secureclient.gui.desktop").write_text(
            "[Desktop Entry]\nExec=/opt/cisco/secureclient/bin/vpnui\n")
        r = self.instaluj(root, VPN_PM="apt", VPN_ARCH="x86_64", VPN_CISCO_NA_PC="5.1.10.233")
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertIn("aktualizuje sa 5.1.10.233 → 5.1.13.177", r.stdout)
        self.assertIn("cisco-secure-client-vpn_5.1.13.177_amd64.deb", r.stdout)
        self.assertIn("vpn-pripojenie_1.2.0_all.deb", r.stdout)
        self.assertEqual((root / "opt/cisco/secureclient/vpn/profile/betatech.xml").read_text(), PROFIL)
        for n in ("betatech-root.pem", "druha.pem"):
            self.assertIn("BEGIN CERTIFICATE", (root / "opt/.cisco/certificates/ca" / n).read_text())
        self.assertTrue((root / "etc/vpn-pripojenie/FiremnaVPN.ini").exists())
        self.assertFalse((root / "etc/vpn-pripojenie/config.json").exists(), "config.json má prednosť – musí sa odložiť")
        self.assertEqual(len(list((root / "var/lib/vpn-pripojenie/backup").glob("*/config.json"))), 1)
        self.assertIn("Hidden=true", (root / "home/jan/.config/autostart/com.cisco.secureclient.gui.desktop").read_text())

    def test_linux_fedora_arm64_novsie_cisco_ponecha(self):
        self.osr.write_text('ID=fedora\nPRETTY_NAME="Fedora 41"\n')
        root = self.tmp / "root"
        r = self.instaluj(root, VPN_PM="dnf", VPN_ARCH="aarch64", VPN_CISCO_NA_PC="5.1.14.1")
        self.assertEqual(r.returncode, 0, r.stdout + r.stderr)
        self.assertIn("bez zmeny", r.stdout)
        self.assertNotIn("/cisco/cisco-secure-client", r.stdout, "novšie Cisco na PC sa nemá preinštalovať")
        self.assertIn("vpn-pripojenie-1.2.0-1.noarch.rpm", r.stdout)
        self.assertIn("Fedora nie je oficiálne podporovaná", r.stdout)

    def test_linux_bez_cisca_a_bez_balika_skonci(self):
        for f in (self.sada / "cisco/linux").iterdir():
            f.unlink()
        r = self.instaluj(self.tmp / "root", VPN_PM="apt", VPN_ARCH="x86_64", VPN_CISCO_NA_PC="")
        self.assertEqual(r.returncode, 1)
        self.assertIn("inštalácia nemôže pokračovať", r.stdout)

    def test_mac_skript_syntax(self):
        r = subprocess.run(["bash", "-n", str(NAS / "mac/Instalovat.command")], capture_output=True, text=True)
        self.assertEqual(r.returncode, 0, r.stderr)


if __name__ == "__main__":
    unittest.main()
