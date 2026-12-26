// VPN Pripojenie (FiremnaVPN) – vlastné prihlasovacie okno nad Cisco Secure Client (vpncli.exe)
//
// Dizajn v2 (claude/dizajn-okna-v2.md), variant A – svetlý. Všetky farby sú v triede Theme,
// tmavý variant sa doplní ako Theme.Dark() a prepne v ini (Vzhlad=Tmavy).
//
// Heslo a kód z autentifikátora sa zadávajú zvlášť, na server sa však pošlú spojené
// (heslo + kód) presne tak, ako doteraz v Cisco klientovi. Heslo sa nikam neukladá.
// Viac pripojení (profilov): roletka „Pripojenie (profil)“, spôsob prihlásenia na pripojenie v ini.
//
// v9.2: jeden inštalačný balík – Cisco Secure Client (MSI x64 / ARM64), XML profily, firemné CA a aplikácia
// v jednom Inno Setup (priečinok balik\), FiremnaVPN-Nastavenia.exe /balik, riadok „Balík nasadenia“ v kontrole.
// v9.1: tlačidlo Kontrola inštalácie v bloku „Na tomto počítači“, ponuka aplikácie bez úpravy ini a ručného načítania.
// v9: riadok „Prenesené“ v okne Pripojené, kontrola inštalácie (FiremnaVPN-Nastavenia.exe /kontrola,
// po každej inštalácii Inno Setup), zbežná kontrola v aplikácii; vlastný VPN-Pripojenie-Setup.exe zrušený.
// v8: BypassDownloader v lokálnej politike Cisca, štart do lišty po prihlásení (/lista),
// prehľad osobných certifikátov všetkých používateľov v nástroji správcu.
// v7: správa certifikátov (okno Certifikáty, upozornenie na koniec platnosti), nástroj nastavení
// so záložkami Pripojenia / Profily / Certifikáty / Všeobecné, slovenské hlášky Cisca.
//
// Kompilácia: build.cmd (csc.exe z .NET Framework 4.x). Kód je zámerne v C# 5.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using System.Security.Principal;
using Microsoft.Win32;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.ServiceProcess;

[assembly: AssemblyTitle("VPN Pripojenie")]
[assembly: AssemblyProduct("VPN Pripojenie")]
[assembly: AssemblyVersion("9.2.0.0")]
[assembly: AssemblyFileVersion("9.2.0.0")]

namespace FiremnaVPN
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int processId);

        [STAThread]
        static void Main(string[] args)
        {
            bool settingsTool = false, modeCisco = false, modeVpn = false, quietArg = false;
            bool guiOff = false, guiOn = false, startInTray = false, restartService = false;
            bool check = false, afterInstall = false, fixArg = false, applyPackage = false;
            string importCa = null, bypassArg = null;
#if SETTINGS_TOOL
            settingsTool = true;   // FiremnaVPN-Nastavenia.exe
#endif
            for (int i = 0; i < args.Length; i++)
            {
                string x = args[i].Trim().TrimStart('/', '-').ToLowerInvariant();
                if (x == "nastavenia" || x == "settings") settingsTool = true;
                if (x == "obnovitcisco") modeCisco = true;
                if (x == "vpnpripojenie") modeVpn = true;
                if (x == "odstavitcisco") guiOff = true;        // len odstaviť okno Cisca (inštalátor Inno Setup)
                if (x == "obnovitciscogui") guiOn = true;       // len vrátiť okno Cisca (odinštalovanie)
                if (x == "quiet" || x == "q") quietArg = true;
                if (x == "importca" && i + 1 < args.Length) importCa = args[++i];
                if (x == "bypassdownloader" && i + 1 < args.Length) bypassArg = args[++i].Trim().ToLowerInvariant();
                if (x == "restartsluzby") restartService = true;
                if (x == "lista" || x == "tray") startInTray = true;   // autoštart: len ikona v lište, bez okna
                if (x == "kontrola" || x == "check") check = true;      // kontrola inštalácie (v9)
                if (x == "poinstalacii") afterInstall = true;           // spustené inštalátorom Inno Setup
                if (x == "opravit" || x == "fix") fixArg = true;        // s /quiet: opraviť bez okna
                if (x == "balik" || x == "package") applyPackage = true; // v9.2: profily a CA z balíka (Inno Setup)
            }

            if (Environment.OSVersion.Version.Major >= 6) SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Ui.InitScale();

            // import CA pre všetkých používateľov (volá okno Certifikáty cez UAC)
            if (importCa != null)
            {
                if (!IsAdmin())
                {
                    if (!LaunchElevated("/importca \"" + importCa + "\"") && !quietArg)
                        MessageBox.Show("CA certifikát pre všetkých používateľov môže pridať len správca počítača.",
                            "VPN Pripojenie", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try
                {
                    string r = CertStore.ImportCa(importCa, true);
                    if (!quietArg) MessageBox.Show(r, "VPN Pripojenie – certifikáty", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Environment.ExitCode = 0;
                }
                catch (Exception ex)
                {
                    if (!quietArg) MessageBox.Show("CA certifikát sa nepodarilo pridať:\r\n" + ex.Message,
                        "VPN Pripojenie – certifikáty", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    Environment.ExitCode = 3;
                }
                return;
            }

            // v9.2: /balik [/restartsluzby] [/quiet] – XML profily a firemné CA z C:\ProgramData\FiremnaVPN\balik (inštalátor)
            if (applyPackage)
            {
                if (!IsAdmin()) { Environment.ExitCode = 5; return; }
                try
                {
                    var r = DeployPackage.Apply(restartService);
                    if (!quietArg) MessageBox.Show(string.Join("\r\n", r.Lines.ToArray()), "VPN Pripojenie – balík nasadenia",
                        MessageBoxButtons.OK, r.Errors > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                    Environment.ExitCode = r.Errors > 0 ? 2 : 0;
                }
                catch (Exception ex) { SetupLog.Write("Balík nasadenia: " + ex); Environment.ExitCode = 3; }
                return;
            }

            // lokálna politika Cisca: /bypassdownloader on|off [/restartsluzby] [/quiet] – len správca
            if (bypassArg != null)
            {
                bool on = bypassArg == "on" || bypassArg == "1" || bypassArg == "true" || bypassArg == "ano" || bypassArg == "áno";
                if (!IsAdmin())
                {
                    if (quietArg) { Environment.ExitCode = 5; return; }
                    if (!LaunchElevated("/bypassdownloader " + (on ? "on" : "off") + (restartService ? " /restartsluzby" : "")))
                        MessageBox.Show("Lokálnu politiku Cisca môže zmeniť len správca počítača.",
                            "VPN Pripojenie", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try
                {
                    bool changed;
                    string r = LocalPolicy.SetBypass(on, out changed);
                    if (changed && restartService)
                    {
                        string err = CiscoService.Restart();
                        r += err == null ? " Služba Cisca je reštartovaná." : " Reštart služby Cisca zlyhal: " + err;
                    }
                    if (!quietArg) MessageBox.Show(r, "VPN Pripojenie – lokálna politika Cisca", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    Environment.ExitCode = 0;
                }
                catch (Exception ex)
                {
                    SetupLog.Write("BypassDownloader: " + ex);
                    if (!quietArg) MessageBox.Show("Lokálnu politiku Cisca sa nepodarilo zmeniť:\r\n" + ex.Message,
                        "VPN Pripojenie", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    Environment.ExitCode = 3;
                }
                return;
            }

            // len odstaviť / vrátiť okno Cisca (bez spúšťania aplikácií) – pre inštalátor Inno Setup
            if (guiOff || guiOn)
            {
                if (!IsAdmin()) { Environment.ExitCode = 5; return; }
                try
                {
                    if (guiOff) { CiscoGui.Disable(); ModeSwitch.SetModeValue("VPNPripojenie"); }
                    else CiscoGui.Restore();
                    Environment.ExitCode = 0;
                }
                catch (Exception ex) { SetupLog.Write("Okno Cisca (" + (guiOff ? "odstavenie" : "obnova") + "): " + ex); Environment.ExitCode = 3; }
                return;
            }

            // prepnutie režimu (obnoviť pôvodné Cisco / späť na VPN Pripojenie) – len správca
            if (modeCisco || modeVpn)
            {
                if (!IsAdmin())
                {
                    if (!LaunchElevated(modeCisco ? "/obnovitcisco" : "/vpnpripojenie") && !quietArg)
                        MessageBox.Show("Prepnúť režim môže len správca počítača (Windows administrátor).",
                            "VPN Pripojenie", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Environment.ExitCode = ModeSwitch.RunFromArgs(modeCisco, quietArg);
                return;
            }
            // kontrola inštalácie (v9): /kontrola [/poinstalacii] [/opravit /quiet] – len správca
            if (check)
            {
                string origin = afterInstall ? "po inštalácii" : "spustené ručne";
                if (quietArg) { Environment.ExitCode = InstallCheck.RunQuiet(fixArg, afterInstall ? "tichá inštalácia" : "bez okna"); return; }
                if (!IsAdmin())
                {
                    if (!LaunchElevated("/kontrola"))
                        MessageBox.Show("Kontrolu inštalácie môže spustiť len správca počítača.",
                            "VPN Pripojenie", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                bool openSettings;
                using (var f = new CheckForm(origin, false))
                {
                    f.ShowInTaskbar = true;
                    Application.Run(f);
                    openSettings = f.OpenSettingsRequested;
                }
                if (openSettings) RunSettingsTool();
                return;
            }
            if (settingsTool) { RunSettingsTool(); return; }

            bool createdNew;
            using (var mutex = new Mutex(true, "Betatech_FiremnaVPN_SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    // už beží: pri autoštarte nič, inak otvoriť okno bežiacej aplikácie (v8)
                    if (startInTray) return;
                    try
                    {
                        using (var ev = EventWaitHandle.OpenExisting(ShowEventName))
                        {
                            try { AllowSetForegroundWindow(-1); } catch { }   // bežiaca kópia smie dať okno do popredia
                            ev.Set();
                        }
                        return;
                    }
                    catch { }
                    MessageBox.Show("Aplikácia už beží. Nájdete ju v lište pri hodinách.",
                        "VPN Pripojenie", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.Run(new MainForm(Config.Load(), false, startInTray));
                GC.KeepAlive(mutex);
            }
        }

        // Samostatný nástroj správcu: len okno Nastaviť pripojenia (bez pripájania, môže bežať popri aplikácii).
        public const string ReloadEventName = "Betatech_FiremnaVPN_Reload";
        public const string ShowEventName = "Betatech_FiremnaVPN_Show";     // druhé spustenie → otvoriť okno

        public static bool IsAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }

        // Spustí nástroj nastavení (alebo tento program) s argumentom a právami správcu (UAC).
        public static bool LaunchElevated(string arguments)
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string tool = Path.Combine(dir, "FiremnaVPN-Nastavenia.exe");
            var psi = new ProcessStartInfo(File.Exists(tool) ? tool : Application.ExecutablePath, arguments);
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.WorkingDirectory = dir;
            try { Process.Start(psi); return true; }
            catch (System.ComponentModel.Win32Exception) { return false; }   // UAC zrušené
        }

        // Spustí nástroj nastavení s právami správcu (UAC). Vráti false, ak to používateľ zrušil.
        public static bool LaunchSettingsElevated()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string tool = Path.Combine(dir, "FiremnaVPN-Nastavenia.exe");
            var psi = File.Exists(tool)
                ? new ProcessStartInfo(tool)
                : new ProcessStartInfo(Application.ExecutablePath, "/nastavenia");
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.WorkingDirectory = dir;
            try { Process.Start(psi); return true; }
            catch (System.ComponentModel.Win32Exception) { return false; }   // UAC zrušené
        }

        // Nástroj správcu: len okno Nastaviť pripojenia. Bez práv správcu sa znova spustí cez UAC.
        static void RunSettingsTool()
        {
            if (!IsAdmin())
            {
                if (!LaunchSettingsElevated())
                    MessageBox.Show("Nastavenia pripojení môže meniť len správca počítača (Windows administrátor).",
                        "Nastaviť pripojenia", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var cfg = Config.Load();
            var vpn = new VpnClient(cfg);
            if (vpn.CliPath == null)
            {
                MessageBox.Show("Nenašiel sa Cisco Secure Client (vpncli.exe). Bez neho sa pripojenia nedajú načítať.",
                    "Nastaviť pripojenia", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            List<CiscoHost> hosts;
            Cursor.Current = Cursors.WaitCursor;
            try { hosts = ProfileCatalog.LoadHosts(vpn); }
            finally { Cursor.Current = Cursors.Default; }
            var items = ProfileCatalog.Build(cfg, hosts);
            bool saved, profilesChanged;
            using (var f = new SettingsForm(Theme.Light(), cfg, items, hosts, vpn))
            {
                f.ShowInTaskbar = true;
                f.Icon = Ui.ExeIcon();
                saved = f.ShowDialog() == DialogResult.OK;
                profilesChanged = f.ProfilesChanged;
            }
            if (!saved && !profilesChanged) return;
            // dať vedieť bežiacej aplikácii, aby si nastavenia načítala (bez reštartu)
            bool notified = false;
            try
            {
                using (var ev = EventWaitHandle.OpenExisting(ReloadEventName)) { ev.Set(); notified = true; }
            }
            catch { }
            if (saved)
                MessageBox.Show(notified
                        ? "Uložené – aplikácia nastavenia prevzala."
                        : "Uložené. Aplikácia ich použije pri najbližšom spustení.",
                    "Nastavenia (správca)", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    // ================================================================== farby (Theme)

    class Theme
    {
        public bool IsDark;
        public Color WindowBg, HeaderBg, HeaderText, HeaderSubText, HeaderDivider, HeaderBottomLine;
        public int HeaderBottomLineWidth;
        public Color FieldBg, FieldBorder, FieldBorderFocus, Muted, Text;
        public Color Accent, AccentText, DisabledBg, DisabledText, ToggleOff;
        public Color ErrBg, ErrBorder, ErrText, ErrIcon;
        public Color OkBg, OkBorder, OkText, OkIcon, OnOk;
        public Color InfoBg, InfoBorder, InfoText, InfoIcon;
        public Color WarnBg, WarnBorder, WarnText, WarnIcon;
        public Color DangerBg, DangerBorder, DangerText;      // výrazné červené upozornenie (certifikát)
        public Color SecondaryBg, SecondaryBorder;
        public Color FooterLine, FooterText, TableDivider;
        public Color MenuBg, MenuHover;

        static Color C(int rgb) { return Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        // Variant A – svetlý (dizajn v2)
        public static Theme Light()
        {
            var t = new Theme();
            t.IsDark = false;
            t.WindowBg = C(0xFFFFFF);
            t.HeaderBg = C(0x1F4A86);
            t.HeaderText = C(0xFFFFFF);
            t.HeaderSubText = C(0xD5E0F0);
            t.HeaderDivider = Color.FromArgb(140, 255, 255, 255);
            t.HeaderBottomLine = C(0x1F4A86);
            t.HeaderBottomLineWidth = 0;
            t.FieldBg = C(0xF4F7FB);
            t.FieldBorder = C(0xCDD6E3);
            t.FieldBorderFocus = C(0x1F4A86);
            t.Muted = C(0x4F5F75);
            t.Text = C(0x0F1E33);
            t.Accent = C(0x1F4A86);
            t.AccentText = C(0xFFFFFF);
            t.DisabledBg = C(0xE3E8EF);
            t.DisabledText = C(0x5C6878);
            t.ToggleOff = C(0xB4BFCD);
            t.ErrBg = C(0xFDF3F4); t.ErrBorder = C(0xEEACB2); t.ErrText = C(0x8A0B16); t.ErrIcon = C(0xB10E1C);
            t.OkBg = C(0xF1FAF1); t.OkBorder = C(0x9FD89F); t.OkText = C(0x0E5C0D); t.OkIcon = C(0x0E7A0D); t.OnOk = C(0xFFFFFF);
            t.InfoBg = C(0xF4F7FB); t.InfoBorder = C(0xCDD6E3); t.InfoText = C(0x0F1E33); t.InfoIcon = C(0x1F4A86);
            t.WarnBg = C(0xFFF6E5); t.WarnBorder = C(0xF2C779); t.WarnText = C(0x6B4700); t.WarnIcon = C(0xC77700);
            t.DangerBg = C(0xFDECEC); t.DangerBorder = C(0xE0605A); t.DangerText = C(0x9B1C1C);
            t.SecondaryBg = C(0xFFFFFF);
            t.SecondaryBorder = C(0xCDD6E3);
            t.FooterLine = C(0xEDEDED);
            t.FooterText = C(0x5C6878);
            t.TableDivider = C(0xDFE5EE);
            t.MenuBg = C(0xFFFFFF);
            t.MenuHover = C(0xEEF2F8);
            return t;
        }

        // Variant B – tmavý (dizajn v2, stĺpec B)
        public static Theme Dark()
        {
            var t = new Theme();
            t.IsDark = true;
            t.WindowBg = C(0x102C54);
            t.HeaderBg = C(0x102C54);
            t.HeaderText = C(0xFFFFFF);
            t.HeaderSubText = C(0xA9BCD6);
            t.HeaderDivider = Color.FromArgb(110, 255, 255, 255);
            t.HeaderBottomLine = C(0x34588C);
            t.HeaderBottomLineWidth = 2;
            t.FieldBg = C(0x1A3A68);
            t.FieldBorder = C(0x34588C);
            t.FieldBorderFocus = C(0x6CC3BD);
            t.Muted = C(0xA9BCD6);
            t.Text = C(0xFFFFFF);
            t.Accent = C(0x6CC3BD);
            t.AccentText = C(0x0B1F3A);
            t.DisabledBg = C(0x23426F);
            t.DisabledText = C(0xA9BCD6);
            t.ToggleOff = C(0x4A6894);
            t.ErrBg = C(0x4A1A2C); t.ErrBorder = C(0xD04462); t.ErrText = C(0xFFD9E0); t.ErrIcon = C(0xFF8FA3);
            t.OkBg = C(0x12424A); t.OkBorder = C(0x4BA39E); t.OkText = C(0xD4F2EF); t.OkIcon = C(0x6CC3BD); t.OnOk = C(0x0B1F3A);
            t.InfoBg = C(0x1A3A68); t.InfoBorder = C(0x34588C); t.InfoText = C(0xFFFFFF); t.InfoIcon = C(0x6CC3BD);
            t.WarnBg = C(0x4A3A14); t.WarnBorder = C(0xC9A13B); t.WarnText = C(0xFFE9B8); t.WarnIcon = C(0xFFC857);
            t.DangerBg = C(0x5A1B26); t.DangerBorder = C(0xFF6B7D); t.DangerText = C(0xFFD9E0);
            t.SecondaryBg = C(0x102C54);
            t.SecondaryBorder = C(0x34588C);
            t.FooterLine = C(0x23426F);
            t.FooterText = C(0xA9BCD6);
            t.TableDivider = C(0x2A4C7E);
            t.MenuBg = C(0x1A3A68);
            t.MenuHover = C(0x23426F);
            return t;
        }

        // Vzhlad=Svetly | Tmavy | Systemovy (podľa režimu aplikácií vo Windows)
        public static Theme For(string appearance)
        {
            string a = (appearance ?? "").Trim().ToLowerInvariant();
            if (a == "tmavy" || a == "tmavý" || a == "dark") return Dark();
            if (a == "systemovy" || a == "systémový" || a == "system")
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    {
                        object v = k != null ? k.GetValue("AppsUseLightTheme") : null;
                        if (v is int && (int)v == 0) return Dark();
                    }
                }
                catch { }
            }
            return Light();
        }
    }

    // ================================================================== nastavenia

    enum AuthMode { MenoHesloKod, MenoHeslo, Heslo, Certifikat, DveHesla, HesloKod }

    // Jedna položka v roletke – odkazuje na pripojenie z Cisca (viac položiek môže mať to isté pripojenie).
    class ItemSettings
    {
        public string Cisco = "";   // HostName v Cisco
        public string Name;         // Nazov=
        public AuthMode? Auth;      // Auth=
        public string User;         // Meno= (predvyplní sa, dá sa prepísať)
        public string Group;        // Group=
        public bool Hidden;         // Skryt=
        public bool Default;        // Predvolene=
    }

    // Vydavateľ certifikátov, ktorých platnosť sa sleduje (CN vydavateľa obsahuje Text).
    class IssuerRule
    {
        public string Text = "";
        public bool Watch = true;
        public IssuerRule() { }
        public IssuerRule(string text, bool watch) { Text = text; Watch = watch; }
    }

    class Config
    {
        public string AppTitle = "VPN Pripojenie";
        public string DefaultConnection = "";   // starý formát (HostName)
        public AuthMode DefaultAuth = AuthMode.MenoHesloKod;
        public string Group = "";
        public string VpncliPath = "";
        public int ConnectTimeoutSeconds = 90;
        public bool RestartCiscoUI = false;
        public string Appearance = "Svetly";
        public int HideAfterSeconds = 3;        // po pripojení skryť okno: 0 = hneď, -1 = neskrývať
        public bool OpenWindowOnDrop = true;    // pri prerušení spojenia otvoriť okno na prihlásenie
        // [Certifikaty] (v7)
        public int CertWarnDays = 30;           // 0 = neupozorňovať
        public string CertContact = "";         // napr. „Helpdesk (kl. 1234)“
        public List<IssuerRule> CertIssuers = DefaultIssuers();
        public List<ItemSettings> Items = new List<ItemSettings>();
        public List<string> LoadedFiles = new List<string>();

        public static string AppIniPath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FiremnaVPN.ini"); } }

        public static string Unquote(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length >= 2 && s.StartsWith("\"") && s.EndsWith("\"")) s = s.Substring(1, s.Length - 2).Trim();
            return s;
        }

        public static AuthMode? ParseAuth(string v)
        {
            switch ((v ?? "").Trim().ToLowerInvariant())
            {
                case "menoheslokod": return AuthMode.MenoHesloKod;
                case "heslokod": return AuthMode.HesloKod;
                case "menoheslo": return AuthMode.MenoHeslo;
                case "heslo": return AuthMode.Heslo;
                case "certifikat": case "certifikát": return AuthMode.Certifikat;
                case "dvehesla": return AuthMode.DveHesla;
            }
            return null;
        }

        static bool IsYes(string v)
        {
            v = (v ?? "").Trim().ToLowerInvariant();
            return v == "1" || v == "true" || v == "ano" || v == "áno";
        }

        public static List<IssuerRule> DefaultIssuers()
        {
            var l = new List<IssuerRule>();
            // prázdne = sledujú sa všetky osobné certifikáty; skutočných vydavateľov nastaví správca v ini
            return l;
        }

        public static Config Load()
        {
            var c = new Config();
            c.Reload();
            return c;
        }

        public void Reload()
        {
            var f = new Config();
            f.ParseFile(AppIniPath);
            AppTitle = f.AppTitle; DefaultConnection = f.DefaultConnection; DefaultAuth = f.DefaultAuth;
            Group = f.Group; VpncliPath = f.VpncliPath; ConnectTimeoutSeconds = f.ConnectTimeoutSeconds;
            RestartCiscoUI = f.RestartCiscoUI; Appearance = f.Appearance; HideAfterSeconds = f.HideAfterSeconds;
            OpenWindowOnDrop = f.OpenWindowOnDrop;
            CertWarnDays = f.CertWarnDays; CertContact = f.CertContact; CertIssuers = f.CertIssuers;
            Items = f.Items; LoadedFiles = f.LoadedFiles;
        }

        static readonly Regex LegacySection = new Regex(@"^\[?\s*pripojenie\s*:\s*(.+?)\s*\]?$", RegexOptions.IgnoreCase);

        public void ParseFile(string path)
        {
            if (!File.Exists(path)) return;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); } catch { return; }
            LoadedFiles.Add(path);
            ItemSettings item = null;
            bool general = true, certs = false;
            List<IssuerRule> issuers = null;
            foreach (var raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#")) continue;
                int eq = line.IndexOf('=');

                // starý formát [Pripojenie:XY] (aj bez zátvoriek)
                var lm = eq < 0 ? LegacySection.Match(line) : Match.Empty;
                if (lm.Success)
                {
                    item = new ItemSettings();
                    item.Cisco = Unquote(lm.Groups[1].Value);
                    Items.Add(item);
                    general = false; certs = false;
                    continue;
                }
                if (line.StartsWith("["))
                {
                    string name = line.Trim('[', ']').Trim().ToLowerInvariant();
                    certs = false;
                    if (name == "vseobecne" || name == "všeobecné" || name == "general") { item = null; general = true; }
                    else if (name == "certifikaty" || name == "certifikáty") { item = null; general = false; certs = true; }
                    else { item = new ItemSettings(); Items.Add(item); general = false; }
                    continue;
                }
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                string val = line.Substring(eq + 1).Trim();
                int sc = val.IndexOf(" ;");
                if (sc >= 0) val = val.Substring(0, sc).Trim();

                if (certs)
                {
                    if (key == "upozornitdni")
                    {
                        int d;
                        if (int.TryParse(val, out d)) CertWarnDays = Math.Max(0, Math.Min(365, d));
                    }
                    else if (key == "kontakt") CertContact = val;
                    else if (key.StartsWith("vydavatel") || key.StartsWith("vydavateľ"))
                    {
                        if (issuers == null) issuers = new List<IssuerRule>();
                        string txt = val, flag = "1";
                        int bar = val.LastIndexOf('|');
                        if (bar >= 0) { txt = val.Substring(0, bar).Trim(); flag = val.Substring(bar + 1).Trim(); }
                        if (txt.Length > 0) issuers.Add(new IssuerRule(txt, flag != "0"));
                    }
                    continue;
                }
                if (item != null && !general)
                {
                    switch (key)
                    {
                        case "cisco": item.Cisco = Unquote(val); break;
                        case "nazov": case "názov": item.Name = val; break;
                        case "auth": item.Auth = ParseAuth(val); break;
                        case "meno": item.User = val; break;
                        case "group": item.Group = val; break;
                        case "skryt": case "skryť": item.Hidden = IsYes(val); break;
                        case "predvolene": case "predvolené": item.Default = IsYes(val); break;
                    }
                    continue;
                }
                switch (key)
                {
                    case "nazovaplikacie": case "názovaplikácie": if (val.Length > 0) AppTitle = val; break;
                    case "defaultconnection": case "server": DefaultConnection = Unquote(val); break;
                    case "defaultauth":
                        var a = ParseAuth(val);
                        if (a.HasValue) DefaultAuth = a.Value;
                        break;
                    case "group": Group = val; break;
                    case "vpnclipath": VpncliPath = val; break;
                    case "connecttimeoutseconds":
                        int t;
                        if (int.TryParse(val, out t) && t >= 10) ConnectTimeoutSeconds = t;
                        break;
                    case "restartciscoui": RestartCiscoUI = IsYes(val); break;
                    case "vzhlad": case "vzhľad": if (val.Length > 0) Appearance = val; break;
                    case "skrytposekundach": case "skryťposekundách":
                        int hs;
                        if (int.TryParse(val, out hs)) HideAfterSeconds = Math.Max(-1, Math.Min(60, hs));
                        break;
                    case "priodpojeniotvoritokno": OpenWindowOnDrop = IsYes(val); break;
                }
            }
            Items.RemoveAll(delegate(ItemSettings i) { return string.IsNullOrEmpty(i.Cisco); });
            if (issuers != null) CertIssuers = issuers;   // riadky VydavatelN; bez nich sa sledujú všetky certifikáty
        }

        // Zapíše kompletný ini – zapisuje ho nástroj nastavení, ručne netreba.
        public void Save(List<VpnProfile> items)
        {
            var sb = new StringBuilder();
            sb.AppendLine("; VPN Pripojenie (FiremnaVPN) – nastavenia");
            sb.AppendLine("; Zapisuje nástroj FiremnaVPN-Nastavenia.exe (len správca). Ručne upravovať netreba.");
            sb.AppendLine("; Uložené " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " (" + Environment.UserName + ")");
            sb.AppendLine();
            sb.AppendLine("NazovAplikacie=" + AppTitle);
            sb.AppendLine("DefaultAuth=" + DefaultAuth);
            if (Group.Length > 0) sb.AppendLine("Group=" + Group);
            sb.AppendLine();
            sb.AppendLine("; Každá [Polozka] = jedna voľba v roletke. Cisco = názov pripojenia v Cisco Secure Client.");
            sb.AppendLine("; Auth: MenoHesloKod | HesloKod | MenoHeslo | Heslo | Certifikat | DveHesla");
            int n = 0;
            foreach (var p in items)
            {
                n++;
                sb.AppendLine();
                sb.AppendLine("[Polozka " + n + "]");
                sb.AppendLine("Cisco=" + p.HostName);
                sb.AppendLine("Nazov=" + p.Name);
                sb.AppendLine("Auth=" + p.Auth);
                if (!string.IsNullOrEmpty(p.PresetUser)) sb.AppendLine("Meno=" + p.PresetUser);
                if (!string.IsNullOrEmpty(p.Group) && p.Group != Group) sb.AppendLine("Group=" + p.Group);
                if (p.Hidden) sb.AppendLine("Skryt=1");
                if (p.IsDefault) sb.AppendLine("Predvolene=1");
            }
            sb.AppendLine();
            sb.AppendLine("[Vseobecne]");
            sb.AppendLine("VpncliPath=" + VpncliPath);
            sb.AppendLine("ConnectTimeoutSeconds=" + ConnectTimeoutSeconds);
            sb.AppendLine("RestartCiscoUI=" + (RestartCiscoUI ? "1" : "0"));
            sb.AppendLine("Vzhlad=" + Appearance);
            sb.AppendLine("; po pripojení skryť okno do lišty: počet sekúnd, 0 = hneď, -1 = neskrývať");
            sb.AppendLine("SkrytPoSekundach=" + HideAfterSeconds);
            sb.AppendLine("; pri prerušení spojenia otvoriť okno na prihlásenie: 1 = áno, 0 = len upozornenie v lište");
            sb.AppendLine("PriOdpojeniOtvoritOkno=" + (OpenWindowOnDrop ? "1" : "0"));
            sb.AppendLine();
            sb.AppendLine("[Certifikaty]");
            sb.AppendLine("; upozorniť na koniec platnosti osobného certifikátu: počet dní vopred, 0 = neupozorňovať");
            sb.AppendLine("UpozornitDni=" + CertWarnDays);
            sb.AppendLine("Kontakt=" + (CertContact ?? ""));
            sb.AppendLine("; sledujú sa certifikáty, ktorých vydavateľ obsahuje text; |1 = sledovať, |0 = nesledovať");
            sb.AppendLine("; bez riadkov VydavatelN sa sledujú všetky osobné certifikáty na prihlásenie");
            int vn = 0;
            foreach (var r in CertIssuers)
            {
                if (string.IsNullOrEmpty(r.Text)) continue;
                vn++;
                sb.AppendLine("Vydavatel" + vn + "=" + r.Text.Replace("|", "/") + "|" + (r.Watch ? "1" : "0"));
            }

            if (File.Exists(AppIniPath)) File.Copy(AppIniPath, AppIniPath + ".bak", true);
            File.WriteAllText(AppIniPath, sb.ToString(), new UTF8Encoding(true));
        }
    }

    // ================================================================== pripojenia (položky v roletke)

    class VpnProfile
    {
        public string HostName;   // pripojenie v Cisco (posiela sa do vpncli connect)
        public string Address;    // HostAddress z XML
        public string XmlFile;    // z ktorého XML profilu
        public string Name;       // názov v aplikácii
        public AuthMode Auth;
        public string Group;
        public string PresetUser; // predvyplnené meno (dá sa prepísať)
        public bool Hidden;
        public bool IsDefault;
        public bool Missing;      // položka v ini, ale pripojenie v Cisco už nie je
        public bool Configured;   // má v ini nastavený spôsob prihlásenia

        public string Key { get { return HostName + "|" + Name; } }

        public bool NeedsUser(bool learned)
        {
            return Auth == AuthMode.MenoHesloKod || Auth == AuthMode.MenoHeslo || Auth == AuthMode.DveHesla || learned;
        }
        public bool NeedsPassword { get { return Auth != AuthMode.Certifikat; } }
        public bool NeedsCode { get { return Auth == AuthMode.MenoHesloKod || Auth == AuthMode.HesloKod; } }
        public bool NeedsSecond { get { return Auth == AuthMode.DveHesla; } }

        public string AuthLabel
        {
            get
            {
                switch (Auth)
                {
                    case AuthMode.MenoHesloKod: return "meno, heslo a kód";
                    case AuthMode.HesloKod: return "heslo a kód";
                    case AuthMode.MenoHeslo: return "meno a heslo";
                    case AuthMode.Heslo: return "len heslo";
                    case AuthMode.Certifikat: return "osobný certifikát";
                    default: return "meno a dve heslá";
                }
            }
        }
    }

    class CiscoHost { public string HostName, Address, File, Protocol; public AuthMode? Guess; }

    // Riadok na karte Profily: jeden HostEntry, alebo XML súbor bez pripojení / s chybou.
    class XmlProfileEntry { public string File, FullPath, HostName, Address, Protocol, State; public bool Ok; }

    static class ProfileCatalog
    {
        static string[] ProfileDirs()
        {
            string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return new[] {
                Path.Combine(pd, @"Cisco\Cisco Secure Client\VPN\Profile"),
                Path.Combine(pd, @"Cisco\Cisco AnyConnect Secure Mobility Client\Profile") };
        }

        // Priečinok, kam sa pridávajú nové XML profily (Secure Client 5; starý AnyConnect, ak je len ten).
        public static string ProfileDir
        {
            get
            {
                var d = ProfileDirs();
                if (Directory.Exists(d[0]) || !Directory.Exists(d[1])) return d[0];
                return d[1];
            }
        }

        public static List<XmlProfileEntry> ListXml()
        {
            var list = new List<XmlProfileEntry>();
            foreach (var dir in ProfileDirs())
            {
                if (!Directory.Exists(dir)) continue;
                string[] files;
                try { files = Directory.GetFiles(dir, "*.xml"); } catch { continue; }
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var f in files)
                {
                    int n = 0;
                    try
                    {
                        var doc = new XmlDocument();
                        doc.Load(f);
                        foreach (XmlNode he in doc.GetElementsByTagName("HostEntry"))
                        {
                            var e = new XmlProfileEntry();
                            e.File = Path.GetFileName(f); e.FullPath = f; e.Ok = true; e.State = "OK"; e.Protocol = "SSL";
                            foreach (XmlNode ch in he.ChildNodes)
                            {
                                if (ch.LocalName == "HostName") e.HostName = ch.InnerText.Trim();
                                else if (ch.LocalName == "HostAddress") e.Address = ch.InnerText.Trim();
                                else if (ch.LocalName == "PrimaryProtocol")
                                {
                                    string pr = ch.ChildNodes.Count > 0 && ch.FirstChild.NodeType == XmlNodeType.Text ? ch.FirstChild.Value : ch.InnerText;
                                    pr = (pr ?? "").Trim();
                                    if (pr.Length > 0) e.Protocol = pr.Split(' ', '\r', '\n')[0];
                                }
                            }
                            if (!string.IsNullOrEmpty(e.HostName)) { list.Add(e); n++; }
                        }
                        if (n == 0)
                        {
                            var e = new XmlProfileEntry();
                            e.File = Path.GetFileName(f); e.FullPath = f; e.HostName = "–"; e.Address = "–"; e.Protocol = "–";
                            e.State = "bez pripojení"; e.Ok = false;
                            list.Add(e);
                        }
                    }
                    catch (Exception ex)
                    {
                        var e = new XmlProfileEntry();
                        e.File = Path.GetFileName(f); e.FullPath = f; e.HostName = "–"; e.Address = "–"; e.Protocol = "–";
                        e.State = "chyba XML: " + ex.Message; e.Ok = false;
                        list.Add(e);
                    }
                }
            }
            return list;
        }

        static List<CiscoHost> ReadXml()
        {
            var list = new List<CiscoHost>();
            foreach (var dir in ProfileDirs())
            {
                if (!Directory.Exists(dir)) continue;
                string[] files;
                try { files = Directory.GetFiles(dir, "*.xml"); } catch { continue; }
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (var f in files)
                {
                    try
                    {
                        var doc = new XmlDocument();
                        doc.Load(f);
                        foreach (XmlNode he in doc.GetElementsByTagName("HostEntry"))
                        {
                            var h = new CiscoHost();
                            h.File = Path.GetFileName(f);
                            foreach (XmlNode ch in he.ChildNodes)
                            {
                                if (ch.LocalName == "HostName") h.HostName = ch.InnerText.Trim();
                                else if (ch.LocalName == "HostAddress") h.Address = ch.InnerText.Trim();
                                else if (ch.LocalName == "PrimaryProtocol")
                                {
                                    if (ch.InnerXml.IndexOf("IKE-RSA", StringComparison.OrdinalIgnoreCase) >= 0) h.Guess = AuthMode.Certifikat;
                                    string pr = ch.FirstChild != null && ch.FirstChild.NodeType == XmlNodeType.Text ? ch.FirstChild.Value : "";
                                    h.Protocol = (pr ?? "").Trim();
                                }
                            }
                            if (!string.IsNullOrEmpty(h.HostName)) list.Add(h);
                        }
                    }
                    catch { }
                }
            }
            return list;
        }

        // Pripojenia, ktoré ponúka Cisco (vpncli hosts, doplnené o údaje z XML).
        public static List<CiscoHost> LoadHosts(VpnClient vpn)
        {
            var xml = ReadXml();
            var names = new List<string>();
            try { if (vpn.CliPath != null) names = vpn.ListHosts(); } catch { }
            // aj pripojenia z XML, ktoré Cisco ešte nenačítalo (nový profil pred reštartom služby)
            foreach (var x in xml)
            {
                bool known = false;
                foreach (var n0 in names) if (string.Equals(n0, x.HostName, StringComparison.OrdinalIgnoreCase)) { known = true; break; }
                if (!known) names.Add(x.HostName);
            }
            var result = new List<CiscoHost>();
            foreach (var n in names)
            {
                CiscoHost found = null;
                foreach (var x in xml) if (string.Equals(x.HostName, n, StringComparison.OrdinalIgnoreCase)) { found = x; break; }
                if (found == null) { found = new CiscoHost(); found.HostName = n; }
                else found.HostName = n;
                result.Add(found);
            }
            return result;
        }

        // Položky: najprv tie z ini (v ich poradí), potom nové pripojenia z Cisca, ktoré v ini ešte nie sú.
        public static List<VpnProfile> Build(Config cfg, List<CiscoHost> hosts)
        {
            var result = new List<VpnProfile>();
            var used = new List<string>();
            foreach (var it in cfg.Items)
            {
                CiscoHost h = null;
                foreach (var x in hosts) if (string.Equals(x.HostName, it.Cisco, StringComparison.OrdinalIgnoreCase)) { h = x; break; }
                var p = new VpnProfile();
                p.HostName = h != null ? h.HostName : it.Cisco;
                p.Address = h != null ? h.Address : null;
                p.XmlFile = h != null ? h.File : null;
                p.Missing = h == null;
                p.Name = string.IsNullOrEmpty(it.Name) ? p.HostName : it.Name;
                p.Auth = it.Auth.HasValue ? it.Auth.Value : (h != null && h.Guess.HasValue ? h.Guess.Value : cfg.DefaultAuth);
                p.Configured = it.Auth.HasValue;
                p.Group = !string.IsNullOrEmpty(it.Group) ? it.Group : cfg.Group;
                p.PresetUser = it.User;
                p.Hidden = it.Hidden;
                p.IsDefault = it.Default || (!string.IsNullOrEmpty(cfg.DefaultConnection) &&
                    string.Equals(cfg.DefaultConnection, p.HostName, StringComparison.OrdinalIgnoreCase));
                result.Add(p);
                if (!used.Contains(p.HostName.ToLowerInvariant())) used.Add(p.HostName.ToLowerInvariant());
            }
            int n = 0;
            foreach (var h in hosts)
            {
                n++;
                if (used.Contains(h.HostName.ToLowerInvariant())) continue;
                var p = new VpnProfile();
                p.HostName = h.HostName; p.Address = h.Address; p.XmlFile = h.File;
                p.Name = "Pripojenie " + n;
                p.Auth = h.Guess.HasValue ? h.Guess.Value : cfg.DefaultAuth;
                p.Group = cfg.Group;
                result.Add(p);
            }
            // predvolená môže byť len jedna
            bool seen = false;
            foreach (var p in result) { if (p.IsDefault && seen) p.IsDefault = false; if (p.IsDefault) seen = true; }
            return result;
        }

        public static List<VpnProfile> Load(Config cfg, VpnClient vpn)
        {
            return Build(cfg, LoadHosts(vpn));
        }
    }

    // ================================================================== práca s vpncli.exe

    enum ConnectResult { Connected, LoginFailed, OtherClientRunning, Cancelled, NeedUser, Failed }

    class VpnClient
    {
        public readonly string CliPath;
        public string LastError = "";
        readonly Config cfg;
        public volatile bool CancelRequested;

        public static readonly string LogPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FiremnaVPN", "vpncli-log.txt");

        public VpnClient(Config cfg)
        {
            this.cfg = cfg;
            CliPath = FindCli(cfg);
        }

        static string FindCli(Config cfg)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrEmpty(cfg.VpncliPath))
                candidates.Add(Environment.ExpandEnvironmentVariables(cfg.VpncliPath));
            foreach (var root in new[] {
                Environment.GetEnvironmentVariable("ProgramFiles(x86)"),
                Environment.GetEnvironmentVariable("ProgramFiles") })
            {
                if (string.IsNullOrEmpty(root)) continue;
                candidates.Add(Path.Combine(root, @"Cisco\Cisco Secure Client\vpncli.exe"));
                candidates.Add(Path.Combine(root, @"Cisco\Cisco AnyConnect Secure Mobility Client\vpncli.exe"));
            }
            foreach (var p in candidates)
                if (File.Exists(p)) return p;
            return null;
        }

        public string CiscoVersion
        {
            get
            {
                try
                {
                    var v = FileVersionInfo.GetVersionInfo(CliPath);
                    return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart + "." + v.FilePrivatePart;
                }
                catch { return ""; }
            }
        }

        static void KillTree(Process p)
        {
            try
            {
                var psi = new ProcessStartInfo("taskkill", "/PID " + p.Id + " /T /F");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (var k = Process.Start(psi)) { k.WaitForExit(5000); }
            }
            catch { }
            try { if (!p.HasExited) p.Kill(); } catch { }
        }

        ProcessStartInfo MakePsi(string args)
        {
            var psi = new ProcessStartInfo(CliPath, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardInput = true;
            psi.WorkingDirectory = Path.GetDirectoryName(CliPath);
            return psi;
        }

        // Jednoduchý príkaz (state, stats, hosts, disconnect) – vždy s časovým limitom.
        string Run(string args, int timeoutMs, out bool timedOut)
        {
            var sb = new StringBuilder();
            object lk = new object();
            var outDone = new ManualResetEvent(false);
            var errDone = new ManualResetEvent(false);
            using (var p = new Process())
            {
                p.StartInfo = MakePsi(args);
                p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) outDone.Set(); else lock (lk) sb.AppendLine(e.Data);
                };
                p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) errDone.Set(); else lock (lk) sb.AppendLine(e.Data);
                };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                try { p.StandardInput.Close(); } catch { }
                timedOut = !p.WaitForExit(timeoutMs);
                if (timedOut) KillTree(p);
                outDone.WaitOne(2000);
                errDone.WaitOne(2000);
            }
            lock (lk) return sb.ToString();
        }

        static Thread StartReader(StreamReader r, StringBuilder buf, object lk)
        {
            var t = new Thread(delegate()
            {
                var chunk = new char[512];
                try
                {
                    int n;
                    while ((n = r.Read(chunk, 0, chunk.Length)) > 0)
                        lock (lk) buf.Append(chunk, 0, n);
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
            return t;
        }

        // Okná Cisco klienta (csc_ui.exe / vpnui.exe) a zabudnuté vpncli.exe si držia právo pripájať sa.
        public static void CloseCiscoUI()
        {
            int self = Process.GetCurrentProcess().Id;
            foreach (var name in new[] { "csc_ui", "vpnui", "vpncli" })
            {
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try { if (p.Id != self) { p.Kill(); p.WaitForExit(3000); } }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            Thread.Sleep(500);
        }

        void StartCiscoUI()
        {
            try
            {
                string dir = Path.GetDirectoryName(CliPath);
                foreach (var ui in new[] {
                    Path.Combine(dir, @"UI\csc_ui.exe"),
                    Path.Combine(dir, "csc_ui.exe"),
                    Path.Combine(dir, "vpnui.exe") })
                {
                    if (File.Exists(ui)) { Process.Start(ui); return; }
                }
            }
            catch { }
        }

        static bool Ends(string text, string pattern)
        {
            return Regex.IsMatch(text, pattern + @"\s*$", RegexOptions.IgnoreCase);
        }

        static string LastLine(string text)
        {
            string[] lines = text.Replace("\r", "").Split('\n');
            for (int i = lines.Length - 1; i >= 0; i--)
                if (lines[i].Trim().Length > 0) return lines[i].Trim();
            return "";
        }

        public static string QuoteHost(string host)
        {
            host = Config.Unquote(host);
            return host.IndexOf(' ') >= 0 ? "\"" + host + "\"" : host;
        }

        // Zoznam pripojení presne tak, ako ich ponúka Cisco („vpncli hosts“).
        public List<string> ListHosts()
        {
            var list = new List<string>();
            bool timedOut;
            string o = Run("hosts", 15000, out timedOut);
            foreach (var raw in o.Replace("\r", "").Split('\n'))
            {
                var m = Regex.Match(raw, @"^\s*>\s+(\S.*?)\s*$");   // „  > Betatech RSA+EAP“ (nie „>> …“)
                if (m.Success && !raw.TrimStart().StartsWith(">>"))
                {
                    string h = m.Groups[1].Value;
                    if (!list.Contains(h)) list.Add(h);
                }
            }
            return list;
        }

        // Pripojenie: vpncli -s, aplikácia odpovedá na otázky, ktoré naozaj položí.
        // progress(krok, posledná správa Cisca): 0 kontaktujem server, 1 overujem prihlásenie, 2 nastavujem pripojenie, 4 hotovo
        public int Step;
        string lastShown = "";
        int lastStepShown = -1;
        static readonly Regex StepConnecting = new Regex(@"establishing|state:\s*connecting|connecting to|reconnecting", RegexOptions.IgnoreCase);

        static string LastCiscoMessage(string all)
        {
            string found = "";
            foreach (var raw in all.Replace("\r", "").Split('\n'))
            {
                string l = raw.Trim();
                if (!l.StartsWith(">>")) continue;
                l = l.TrimStart('>').Trim();
                foreach (var pre in new[] { "notice:", "warning:", "error:", "state:" })
                    if (l.StartsWith(pre, StringComparison.OrdinalIgnoreCase)) { l = l.Substring(pre.Length).Trim(); break; }
                if (l.Length > 0) found = l;
            }
            return found;
        }

        public ConnectResult Connect(VpnProfile prof, string user, string password, string second, Action<int, string> progress)
        {
            Step = 0;
            lastShown = "";
            lastStepShown = -1;
            LastError = "";
            CancelRequested = false;
            CloseCiscoUI();

            var buf = new StringBuilder();
            var sent = new StringBuilder();
            object lk = new object();
            ConnectResult? result = null;
            string final;
            string connectCmd = "connect " + QuoteHost(prof.HostName);

            using (var p = new Process())
            {
                p.StartInfo = MakePsi("-s");
                p.Start();
                p.StandardInput.AutoFlush = true;
                Thread rOut = StartReader(p.StandardOutput, buf, lk);
                Thread rErr = StartReader(p.StandardError, buf, lk);

                int handled = 0, users = 0, passwords = 0, seconds = 0, lastLen = 0;
                DateTime start = DateTime.Now, lastChange = DateTime.Now;

                Action<string, string> send = delegate(string line, string shown)
                {
                    try { p.StandardInput.WriteLine(line); } catch { }
                    sent.AppendLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] odoslané: " + shown);
                };

                send(connectCmd, connectCmd);
                if (progress != null) progress(0, "");

                while (true)
                {
                    Thread.Sleep(150);
                    string all;
                    lock (lk) all = buf.ToString();
                    if (all.Length != lastLen)
                    {
                        lastLen = all.Length;
                        lastChange = DateTime.Now;
                        WriteLog("connect (prebieha)", Mask(all, password, second), sent.ToString());
                    }
                    string tail = all.Substring(Math.Min(handled, all.Length));
                    string low = tail.ToLowerInvariant();

                    // priebeh pre okno (kroky s fajkami)
                    if (Step < 2 && StepConnecting.IsMatch(tail) && (passwords > 0 || users > 0 || !prof.NeedsPassword || all.ToLowerInvariant().Contains("establishing")))
                        Step = 2;
                    string msg = LastCiscoMessage(all);
                    if (progress != null && (msg != lastShown || Step != lastStepShown))
                    {
                        lastShown = msg; lastStepShown = Step;
                        progress(Step, msg);
                    }

                    if (CancelRequested) { result = ConnectResult.Cancelled; break; }
                    if (Regex.IsMatch(tail, @"state:\s*Connected", RegexOptions.IgnoreCase)) { result = ConnectResult.Connected; Step = 4; if (progress != null) progress(4, "Connected"); break; }
                    if (low.Contains("login failed") || low.Contains("authentication failed") || low.Contains("access denied"))
                    { result = ConnectResult.LoginFailed; break; }
                    if (low.Contains("connect capability is unavailable") || (low.Contains("another") && (low.Contains("running") || low.Contains("acquired"))))
                    { result = ConnectResult.OtherClientRunning; break; }
                    if (p.HasExited) break;

                    if (low.Contains("error:") && Ends(tail, "VPN>"))
                    {
                        LastError = FriendlyError(tail, prof);
                        result = ConnectResult.Failed; break;
                    }

                    if (Ends(tail, @"\[y/n\]:?"))
                    { send("y", "y"); handled = all.Length; continue; }
                    if (Ends(tail, @"Second Password:"))
                    {
                        if (prof.Auth != AuthMode.DveHesla || string.IsNullOrEmpty(second))
                        {
                            LastError = "Pripojenie si pýta druhé heslo. V súbore FiremnaVPN.ini nastavte pre toto pripojenie Auth=DveHesla.";
                            result = ConnectResult.Failed; break;
                        }
                        if (++seconds > 1) { result = ConnectResult.LoginFailed; break; }
                        if (Step < 1) Step = 1; send(second, "********"); handled = all.Length; continue;
                    }
                    if (Ends(tail, @"Password:"))
                    {
                        if (!prof.NeedsPassword || string.IsNullOrEmpty(password))
                        {
                            LastError = "Pripojenie si pýta heslo, ale je nastavené na „" + prof.AuthLabel + "“. Upravte Auth= v súbore FiremnaVPN.ini.";
                            result = ConnectResult.Failed; break;
                        }
                        if (++passwords > 1) { result = ConnectResult.LoginFailed; break; }
                        if (Step < 1) Step = 1; send(password, "********"); handled = all.Length; continue;
                    }
                    if (Ends(tail, @"Username:(\s*\[[^\]]*\])?"))
                    {
                        if (string.IsNullOrEmpty(user)) { result = ConnectResult.NeedUser; break; }
                        if (++users > 1) { result = ConnectResult.LoginFailed; break; }
                        if (Step < 1) Step = 1; send(user, user); handled = all.Length; continue;
                    }
                    if (Ends(tail, @"Group:(\s*\[[^\]]*\])?"))
                    {
                        string g = prof.Group ?? "";
                        if (Step < 1) Step = 1; send(g, g.Length > 0 ? g : "(Enter – predvolená skupina)"); handled = all.Length; continue;
                    }

                    if ((DateTime.Now - lastChange).TotalSeconds > 20 && tail.TrimEnd().EndsWith(":"))
                    {
                        LastError = "vpncli čaká na otázku, ktorú aplikácia nepozná: \"" + LastLine(tail) + "\"";
                        result = ConnectResult.Failed; break;
                    }
                    if ((DateTime.Now - start).TotalSeconds > cfg.ConnectTimeoutSeconds)
                    {
                        LastError = "Pripájanie trvalo príliš dlho. Posledná správa: \"" + LastLine(all) + "\"";
                        result = ConnectResult.Failed; break;
                    }
                }

                if (!p.HasExited)
                {
                    if (result == ConnectResult.Connected)
                    {
                        try { p.StandardInput.WriteLine("exit"); p.StandardInput.Close(); } catch { }
                        if (!p.WaitForExit(3000)) KillTree(p);
                    }
                    else KillTree(p);
                }
                rOut.Join(2000);
                rErr.Join(2000);
                lock (lk) final = buf.ToString();
            }

            WriteLog("connect", Mask(final, password, second), sent.ToString());

            if (result == ConnectResult.Cancelled || result == ConnectResult.NeedUser)
            {
                if (GetState() == "Connected") return ConnectResult.Connected;
                return result.Value;
            }
            if (result == ConnectResult.Connected || result == null)
            {
                if (GetState() == "Connected")
                {
                    if (cfg.RestartCiscoUI) StartCiscoUI();
                    return ConnectResult.Connected;
                }
                if (result == null)
                {
                    LastError = FriendlyError(final, prof);
                    return ConnectResult.Failed;
                }
            }
            return result.Value;
        }

        // Chyba Cisca po slovensky s radou; pôvodný anglický text ostáva pod ňou (v6).
        string FriendlyError(string output, VpnProfile prof)
        {
            string raw = LastErrorLine(output);
            if (raw.Length == 0) raw = LastLine(output);
            string sk = CiscoMessages.Translate(output, prof);
            if (sk == null) return raw.Length > 0 ? raw : "Posledná správa vpncli: \"" + LastLine(output) + "\"";
            return raw.Length > 0 ? sk + "\r\n(Cisco: " + raw + ")" : sk;
        }

        static string Mask(string text, string a, string b)
        {
            if (!string.IsNullOrEmpty(a)) text = text.Replace(a, "********");
            if (!string.IsNullOrEmpty(b)) text = text.Replace(b, "********");
            return text;
        }

        public string GetState()
        {
            bool timedOut;
            string o = Run("state", 20000, out timedOut);
            var ms = Regex.Matches(o, @"state:\s*(\w+)", RegexOptions.IgnoreCase);
            if (ms.Count == 0) return "Unknown";
            return ms[ms.Count - 1].Groups[1].Value;
        }

        public void GetStats(out string ip, out TimeSpan? duration, out string server)
        {
            ip = null;
            duration = null;
            server = null;
            bool timedOut;
            string o = Run("stats", 20000, out timedOut);
            var m = Regex.Match(o, @"Client Address \(IPv4\):\s*(\S+)", RegexOptions.IgnoreCase);
            if (m.Success) ip = m.Groups[1].Value;
            m = Regex.Match(o, @"Server Address:\s*(\S+)", RegexOptions.IgnoreCase);
            if (m.Success) server = m.Groups[1].Value;
            m = Regex.Match(o, @"Duration:\s*(\d+):(\d{2}):(\d{2})", RegexOptions.IgnoreCase);
            if (m.Success)
                duration = new TimeSpan(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            LastBytesSent = ParseBytes(o, "Bytes Sent");
            LastBytesReceived = ParseBytes(o, "Bytes Received");
        }

        // Prenesené dáta z posledného „stats“ (v9); null = Cisco údaj neposlalo
        public long? LastBytesSent, LastBytesReceived;

        static long? ParseBytes(string output, string label)
        {
            var m = Regex.Match(output, "^\\s*" + Regex.Escape(label) + "\\s*:\\s*(.+?)\\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);
            if (!m.Success) return null;
            string digits = Regex.Replace(m.Groups[1].Value, "[^0-9]", "");
            long v;
            if (digits.Length == 0 || digits.Length > 18 || !long.TryParse(digits, out v)) return null;
            return v;
        }

        // 4,2 MB – po 1024, jedno desatinné miesto, desatinná čiarka
        public static string FormatBytes(long? n)
        {
            if (!n.HasValue) return "–";
            double v = n.Value;
            if (v < 1024) return n.Value + " B";
            string[] units = { "kB", "MB", "GB", "TB" };
            int i = -1;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            return v.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + " " + units[i];
        }

        public static string FormatTransfer(long? sent, long? received)
        {
            if (!sent.HasValue && !received.HasValue) return "–";
            return "↑ " + FormatBytes(sent) + "   ↓ " + FormatBytes(received);
        }

        public void Disconnect()
        {
            bool timedOut;
            string o = Run("disconnect", 30000, out timedOut);
            WriteLog("disconnect", o, "");
        }

        static string LastErrorLine(string output)
        {
            string found = null;
            foreach (var raw in output.Split('\n'))
            {
                string line = raw.Trim().TrimStart('>').Trim();
                if (line.ToLowerInvariant().Contains("error")) found = line;
            }
            return found ?? "";
        }

        static void WriteLog(string what, string output, string sentLog)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                File.WriteAllText(LogPath,
                    "=== " + what + " " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ===\r\n" +
                    "--- čo poslala aplikácia ---\r\n" + sentLog + "\r\n" +
                    "--- výstup vpncli ---\r\n" + output,
                    Encoding.UTF8);
            }
            catch { }
        }
    }

    // ================================================================== hlášky Cisca po slovensky (v6)

    static class CiscoMessages
    {
        // Vráti slovenský text s radou, alebo null, ak hlášku nepoznáme.
        public static string Translate(string output, VpnProfile prof)
        {
            string low = (output ?? "").ToLowerInvariant();
            string host = prof != null ? prof.HostName : "";
            if (low.Contains("vpn establishment capability") && (low.Contains("remote user") || low.Contains("remote desktop")))
                return "Pripojenie cez Vzdialenú plochu (RDP) je v profile Cisca zakázané. Pripojte sa priamo pri počítači " +
                       "(alebo cez AnyDesk / TeamViewer), prípadne požiadajte správcu o povolenie (AllowRemoteUsers).";
            if (low.Contains("could not connect to server") || low.Contains("unable to contact") || low.Contains("unable to establish a connection"))
                return "Server pripojenia „" + host + "“ sa nedá kontaktovať. Skontrolujte pripojenie na internet.";
            if (low.Contains("no valid certificates available") || low.Contains("certificate is required") ||
                low.Contains("no certificate") || low.Contains("client certificate"))
                return "Na tomto počítači chýba platný osobný certifikát pre toto pripojenie. Importujte ho (koliesko → Certifikáty…) " +
                       "alebo požiadajte správcu o nový.";
            if (low.Contains("certificate") && (low.Contains("expired") || low.Contains("not yet valid")))
                return "Certifikát vypršal alebo ešte neplatí. Ak ide o váš osobný certifikát, požiadajte o nový; inak skontrolujte dátum a čas v počítači.";
            if (low.Contains("untrusted") || low.Contains("certificate validation failure") || low.Contains("server certificate") ||
                low.Contains("certificate on the secure gateway is invalid"))
                return "Server sa nedal overiť – na počítači chýba alebo nesedí certifikát certifikačnej autority (CA). " +
                       "Importujte CA (koliesko → Certifikáty…) alebo kontaktujte správcu.";
            if (low.Contains("password has expired") || low.Contains("password expired") || low.Contains("new password"))
                return "Platnosť hesla vypršala. Zmeňte si heslo (napr. pri prihlásení do Windows alebo v portáli) a pripojte sa znova.";
            if (low.Contains("vpn service is unavailable") || low.Contains("vpn agent service") || low.Contains("interprocess communication depot"))
                return "Služba Cisca (vpnagent) nebeží. Reštartujte počítač alebo požiadajte správcu o reštart služby Cisco Secure Client.";
            if (low.Contains("rejected the connection attempt"))
                return "Server pokus o pripojenie odmietol. Skúste to o chvíľu znova; ak to pretrváva, kontaktujte správcu.";
            if (low.Contains("network is not reachable") || low.Contains("no network") || low.Contains("network interface"))
                return "Počítač nie je pripojený k sieti. Pripojte sa na internet (Wi-Fi alebo kábel) a skúste znova.";
            if (low.Contains("captive portal") || low.Contains("hotspot"))
                return "Sieť vyžaduje prihlásenie cez webovú stránku (hotel, letisko…). Otvorte prehliadač, prihláste sa do siete a skúste znova.";
            if (low.Contains("local proxy") || low.Contains("proxy"))
                return "Pripojeniu bráni nastavenie proxy servera. Kontaktujte správcu.";
            return null;
        }
    }

    // ================================================================== kreslenie (DPI, ikony)

    static class Ui
    {
        public static float S = 1f;   // mierka voči 96 DPI

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // tmavý titulok okna (Windows 10 20H1+ / 11), na starších sa nič nestane
        public static void DarkTitle(IntPtr handle)
        {
            int on = 1;
            try
            {
                if (DwmSetWindowAttribute(handle, 20, ref on, 4) != 0)
                    DwmSetWindowAttribute(handle, 19, ref on, 4);
            }
            catch { }
        }

        public static void InitScale()
        {
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) S = g.DpiX / 96f; } catch { S = 1f; }
        }

        public static int Px(float v) { return (int)Math.Round(v * S); }

        // písmo v pixeloch pri 96 DPI (GDI si ho prepočíta podľa DPI samo)
        public static Font Font(float px, bool semibold)
        {
            return new Font(semibold ? "Segoe UI Semibold" : "Segoe UI", px * 0.75f);
        }

        public static Font Mono(float px)
        {
            return new Font("Consolas", px * 0.75f);
        }

        public static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Quality(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }

        public static Icon MakeIcon(bool connected, Theme t) { return MakeIcon(connected ? 1 : 0); }

        // Ikona okna a lišty (v6, variant A): modrá dlaždica, biely štít, tyrkysový zámok + bodka stavu.
        // stav: 0 = nepripojené (sivá bodka), 1 = pripojené (zelená), 2 = obnovuje sa (oranžová)
        public static Icon MakeIcon(int state)
        {
            using (var bmp = new Bitmap(32, 32))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    using (var tile = Round(new RectangleF(0.5f, 0.5f, 31, 31), 7f))
                    using (var b = new SolidBrush(Color.FromArgb(0x1F, 0x4A, 0x86)))
                        g.FillPath(b, tile);
                    using (var path = Icons.ShieldPath(3f, 2.5f, 26f))
                    using (var pen = new Pen(Color.White, 2.4f))
                    {
                        pen.LineJoin = LineJoin.Round;
                        g.DrawPath(pen, path);
                    }
                    using (var b = new SolidBrush(Color.FromArgb(0x6C, 0xC3, 0xBD)))
                    using (var pen = new Pen(Color.FromArgb(0x6C, 0xC3, 0xBD), 1.8f))
                    {
                        g.FillRectangle(b, 12.2f, 14.2f, 7.6f, 6f);
                        g.DrawArc(pen, 13.6f, 11.2f, 4.8f, 6f, 180, 180);
                    }
                    Color dot = state == 1 ? Color.FromArgb(0x16, 0xA3, 0x14)
                              : state == 2 ? Color.FromArgb(0xF0, 0x9A, 0x1A)
                              : Color.FromArgb(0x9A, 0x9A, 0x9A);
                    using (var b = new SolidBrush(dot))
                    using (var pen = new Pen(Color.White, 2f))
                    {
                        g.FillEllipse(b, 19, 19, 12, 12);
                        g.DrawEllipse(pen, 19, 19, 12, 12);
                    }
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        // Ikona tohto .exe (FiremnaVPN.ico / Nastavenia.ico / Setup.ico z build.cmd); inak kreslená.
        public static Icon ExeIcon()
        {
            try
            {
                var ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (ic != null) return ic;
            }
            catch { }
            return MakeIcon(0);
        }
    }

    enum Ico { ShieldLock, Globe, Person, Lock, Eye, EyeOff, ShieldCheck, Gear, Check, ArrowDownBar, Chevron, Alert, Info, Certificate, Warning }

    // Ikony kreslené čiarou na mriežke 24 × 24 (ako v návrhu).
    static class Icons
    {
        public static GraphicsPath ShieldPath(float x, float y, float size)
        {
            float k = size / 24f;
            var p = new GraphicsPath();
            p.AddLine(x + 12 * k, y + 2.5f * k, x + 20 * k, y + 5.5f * k);
            p.AddLine(x + 20 * k, y + 5.5f * k, x + 20 * k, y + 12 * k);
            p.AddBezier(x + 20 * k, y + 12 * k, x + 20 * k, y + 17 * k, x + 16.5f * k, y + 20.3f * k, x + 12 * k, y + 21.5f * k);
            p.AddBezier(x + 12 * k, y + 21.5f * k, x + 7.5f * k, y + 20.3f * k, x + 4 * k, y + 17 * k, x + 4 * k, y + 12 * k);
            p.AddLine(x + 4 * k, y + 12 * k, x + 4 * k, y + 5.5f * k);
            p.CloseFigure();
            return p;
        }

        public static void Draw(Graphics g, Ico icon, RectangleF r, Color color, float stroke)
        {
            float k = Math.Min(r.Width, r.Height) / 24f;
            float ox = r.X + (r.Width - 24 * k) / 2f, oy = r.Y + (r.Height - 24 * k) / 2f;
            Func<float, float, PointF> P = delegate(float x, float y) { return new PointF(ox + x * k, oy + y * k); };
            Func<float, float, float, float, RectangleF> R = delegate(float x, float y, float w, float h)
            { return new RectangleF(ox + x * k, oy + y * k, w * k, h * k); };

            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, stroke * k))
            using (var brush = new SolidBrush(color))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                switch (icon)
                {
                    case Ico.ShieldLock:
                        using (var sp = ShieldPath(ox, oy, 24 * k)) g.DrawPath(pen, sp);
                        using (var rr = Ui.Round(R(8.5f, 11, 7, 5.5f), 1 * k)) g.DrawPath(pen, rr);
                        g.DrawArc(pen, R(10, 7.5f, 4, 4), 180, 180);
                        g.DrawLine(pen, P(10, 9.5f), P(10, 11));
                        g.DrawLine(pen, P(14, 9.5f), P(14, 11));
                        break;
                    case Ico.ShieldCheck:
                        using (var sp = ShieldPath(ox, oy, 24 * k)) g.DrawPath(pen, sp);
                        g.DrawLines(pen, new[] { P(9, 12), P(11, 14), P(15, 10) });
                        break;
                    case Ico.Globe:
                        g.DrawEllipse(pen, R(3, 3, 18, 18));
                        g.DrawEllipse(pen, R(8.2f, 3, 7.6f, 18));
                        g.DrawLine(pen, P(3, 12), P(21, 12));
                        break;
                    case Ico.Person:
                        g.DrawEllipse(pen, R(8, 4, 8, 8));
                        g.DrawArc(pen, R(4, 14, 16, 14), 180, 180);
                        break;
                    case Ico.Lock:
                        using (var rr = Ui.Round(R(5, 11, 14, 10), 2 * k)) g.DrawPath(pen, rr);
                        g.DrawArc(pen, R(8, 3, 8, 8), 180, 180);
                        g.DrawLine(pen, P(8, 7), P(8, 11));
                        g.DrawLine(pen, P(16, 7), P(16, 11));
                        break;
                    case Ico.Eye:
                    case Ico.EyeOff:
                        using (var ep = new GraphicsPath())
                        {
                            ep.AddBezier(P(2, 12), P(5, 6.5f), P(19, 6.5f), P(22, 12));
                            ep.AddBezier(P(22, 12), P(19, 17.5f), P(5, 17.5f), P(2, 12));
                            g.DrawPath(pen, ep);
                        }
                        g.DrawEllipse(pen, R(9, 9, 6, 6));
                        if (icon == Ico.EyeOff) g.DrawLine(pen, P(4, 4), P(20, 20));
                        break;
                    case Ico.Gear:
                        g.DrawEllipse(pen, R(9, 9, 6, 6));
                        g.DrawEllipse(pen, R(5, 5, 14, 14));
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            g.DrawLine(pen,
                                P(12 + (float)(7 * Math.Cos(a)), 12 + (float)(7 * Math.Sin(a))),
                                P(12 + (float)(9.6 * Math.Cos(a)), 12 + (float)(9.6 * Math.Sin(a))));
                        }
                        break;
                    case Ico.Check:
                        g.DrawLines(pen, new[] { P(5, 12.5f), P(10, 17), P(19, 7) });
                        break;
                    case Ico.ArrowDownBar:
                        g.DrawLine(pen, P(12, 4), P(12, 15));
                        g.DrawLines(pen, new[] { P(7, 10), P(12, 15), P(17, 10) });
                        g.DrawLine(pen, P(5, 20), P(19, 20));
                        break;
                    case Ico.Chevron:
                        g.DrawLines(pen, new[] { P(6, 9), P(12, 15), P(18, 9) });
                        break;
                    case Ico.Alert:
                        g.DrawEllipse(pen, R(2.5f, 2.5f, 19, 19));
                        g.DrawLine(pen, P(12, 7), P(12, 13));
                        g.FillEllipse(brush, R(10.8f, 16, 2.4f, 2.4f));
                        break;
                    case Ico.Info:
                        g.DrawEllipse(pen, R(2.5f, 2.5f, 19, 19));
                        g.DrawLine(pen, P(12, 11), P(12, 17));
                        g.FillEllipse(brush, R(10.8f, 6, 2.4f, 2.4f));
                        break;
                    case Ico.Certificate:
                        using (var rr = Ui.Round(R(3, 4, 18, 12), 2 * k)) g.DrawPath(pen, rr);
                        g.DrawLine(pen, P(7, 8), P(17, 8));
                        g.DrawLine(pen, P(7, 11), P(12, 11));
                        g.DrawEllipse(pen, R(12.5f, 14.5f, 5, 5));
                        g.DrawLines(pen, new[] { P(13.5f, 19.5f), P(13, 22), P(15, 21), P(17, 22), P(16.5f, 19.5f) });
                        break;
                    case Ico.Warning:
                        g.DrawLines(pen, new[] { P(12, 3), P(22, 20.5f), P(2, 20.5f), P(12, 3) });
                        g.DrawLine(pen, P(12, 9.5f), P(12, 14));
                        g.FillEllipse(brush, R(10.8f, 16.4f, 2.4f, 2.4f));
                        break;
                }
            }
            g.Restore(st);
        }
    }

    // ================================================================== ovládacie prvky

    // Hlavička: [štít] Názov / Cisco Secure Client │ Pripojenie k / profil   [koliesko]
    class HeaderBar : Control
    {
        readonly Theme t;
        public string Title = "VPN Pripojenie";
        public string Caption = "Pripojenie k";
        public string ProfileName = "";
        public readonly IconButton Gear;

        public HeaderBar(Theme theme)
        {
            t = theme;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = t.HeaderBg;
            Gear = new IconButton(Ico.Gear, t.HeaderText, t.HeaderBg, Color.FromArgb(40, 255, 255, 255));
            Gear.AccessibleName = "Nastavenia a podrobnosti";
            Controls.Add(Gear);
        }

        public void Refresh2() { Invalidate(); }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int sz = Ui.Px(44);
            Gear.Bounds = new Rectangle(Width - Ui.Px(16) - sz, (Height - sz) / 2, sz, sz);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            using (var bg = new SolidBrush(t.HeaderBg)) g.FillRectangle(bg, ClientRectangle);
            if (t.HeaderBottomLineWidth > 0)
                using (var b = new SolidBrush(t.HeaderBottomLine))
                    g.FillRectangle(b, 0, Height - Ui.Px(t.HeaderBottomLineWidth), Width, Ui.Px(t.HeaderBottomLineWidth));

            float S = Ui.S;
            float x = 22 * S;
            // ikona štítu so zámkou – bez rámčeka, väčšia (v3)
            Icons.Draw(g, Ico.ShieldLock, new RectangleF(x - 2 * S, (Height - 44 * S) / 2f, 44 * S, 44 * S), t.HeaderText, 1.6f);

            x += 44 * S + 14 * S;
            using (var fTitle = new Font("Segoe UI", 15 * 0.75f, FontStyle.Bold))
            using (var fSmall = Ui.Font(11, false))
            using (var fProf = Ui.Font(14, true))
            using (var white = new SolidBrush(t.HeaderText))
            using (var sub = new SolidBrush(t.HeaderSubText))
            {
                SizeF s1 = g.MeasureString(Title, fTitle);
                SizeF s2 = g.MeasureString("Cisco Secure Client", fSmall);
                float top = (Height - s1.Height - s2.Height) / 2f;
                g.DrawString(Title, fTitle, white, x - 3 * S, top);
                g.DrawString("Cisco Secure Client", fSmall, sub, x - 2 * S, top + s1.Height - 2 * S);
                x += Math.Max(s1.Width, s2.Width) + 8 * S;

                using (var div = new SolidBrush(t.HeaderDivider))
                    g.FillRectangle(div, x, (Height - 40 * S) / 2f, Math.Max(1, S), 40 * S);
                x += 14 * S;

                float right = Gear.Left - 8 * S;
                SizeF s3 = g.MeasureString(Caption, fSmall);
                SizeF s4 = g.MeasureString("Ag", fProf);
                top = (Height - s3.Height - s4.Height) / 2f + S;
                g.DrawString(Caption, fSmall, sub, x - 2 * S, top);
                var fmt = new StringFormat(StringFormatFlags.NoWrap);
                fmt.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(ProfileName, fProf, white, new RectangleF(x - 3 * S, top + s3.Height - S, Math.Max(10, right - x), s4.Height), fmt);
            }
        }
    }

    // Tlačidlo len s ikonou (oko, koliesko).
    class IconButton : Control
    {
        public Ico Icon;
        readonly Color fg, bg, hover;
        bool over;

        public IconButton(Ico icon, Color fg, Color bg, Color hover)
        {
            Icon = icon; this.fg = fg; this.bg = bg; this.hover = hover;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            BackColor = bg;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            using (var b = new SolidBrush(bg)) g.FillRectangle(b, ClientRectangle);
            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            if (over)
                using (var b = new SolidBrush(hover))
                using (var p = Ui.Round(r, 6 * Ui.S))
                    g.FillPath(b, p);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(fg, 1.5f * Ui.S))
                using (var p = Ui.Round(new RectangleF(1, 1, Width - 3, Height - 3), 6 * Ui.S))
                    g.DrawPath(pen, p);
            float s = 20 * Ui.S;
            Icons.Draw(g, Icon, new RectangleF((Width - s) / 2f, (Height - s) / 2f, s, s), fg, 1.8f);
        }
    }

    // Pole: zaoblený box s ikonou vľavo, malým popisom a hodnotou (TextBox bez rámika) – alebo roletka.
    class FieldBox : Control
    {
        readonly Theme t;
        public readonly Ico Icon;
        public string Caption;
        public readonly TextBox Box;        // null pri roletke
        public readonly IconButton Eye;     // pri hesle
        public string DisplayValue = "";    // pri roletke
        public bool IsDropdown;
        public bool ShowChevron = true;     // pri roletke; false = len zobrazenie hodnoty (pole Osobný certifikát)
        public bool Danger;                 // červený rámik a text (vypršaný / chýbajúci certifikát)
        bool focused, over;

        public FieldBox(Theme theme, Ico icon, string caption, bool dropdown, bool mono, bool password)
        {
            t = theme; Icon = icon; Caption = caption; IsDropdown = dropdown;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = t.WindowBg;
            if (dropdown)
            {
                SetStyle(ControlStyles.Selectable, true);
                TabStop = true;
                Cursor = Cursors.Hand;
            }
            else
            {
                Box = new TextBox();
                Box.BorderStyle = BorderStyle.None;
                Box.BackColor = t.FieldBg;
                Box.ForeColor = t.Text;
                Box.Font = mono ? Ui.Mono(18) : Ui.Font(16, false);
                Box.GotFocus += delegate { focused = true; Invalidate(); };
                Box.LostFocus += delegate { focused = false; Invalidate(); };
                Controls.Add(Box);
                if (password)
                {
                    Box.UseSystemPasswordChar = true;
                    Eye = new IconButton(Ico.Eye, t.Muted, t.FieldBg, t.DisabledBg);
                    Eye.AccessibleName = "Zobraziť heslo";
                    Eye.Click += delegate
                    {
                        Box.UseSystemPasswordChar = !Box.UseSystemPasswordChar;
                        Eye.Icon = Box.UseSystemPasswordChar ? Ico.Eye : Ico.EyeOff;
                        Eye.AccessibleName = Box.UseSystemPasswordChar ? "Zobraziť heslo" : "Skryť heslo";
                        Eye.Invalidate();
                        Box.Focus();
                    };
                    Controls.Add(Eye);
                }
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            float S = Ui.S;
            int left = Ui.Px(14 + 20 + 12);
            int right = Eye != null ? Ui.Px(6 + 44) : Ui.Px(14);
            if (Box != null)
            {
                int top = Ui.Px(27);
                Box.SetBounds(left, top, Width - left - right, Box.PreferredHeight);
            }
            if (Eye != null) Eye.SetBounds(Width - Ui.Px(6 + 44), (Height - Ui.Px(44)) / 2, Ui.Px(44), Ui.Px(44));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Box != null) Box.Focus(); else Focus();
        }
        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { if (IsDropdown) { focused = true; Invalidate(); } base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { if (IsDropdown) { focused = false; Invalidate(); } base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (IsDropdown && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || e.KeyCode == Keys.Down || (e.Alt && e.KeyCode == Keys.Down)))
            { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override bool IsInputKey(Keys keyData)
        {
            if (IsDropdown && (keyData == Keys.Down || keyData == Keys.Enter)) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (Box != null) Box.Enabled = Enabled;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            float S = Ui.S;
            using (var bg = new SolidBrush(t.WindowBg)) g.FillRectangle(bg, ClientRectangle);
            bool f = focused;
            float bw = f ? 2 * S : 1 * S;
            var r = new RectangleF(bw / 2f, bw / 2f, Width - bw - 1, Height - bw - 1);
            using (var path = Ui.Round(r, 8 * S))
            using (var fill = new SolidBrush(t.FieldBg))
            using (var pen = new Pen(Danger ? t.DangerBorder : (f ? t.FieldBorderFocus : (over && IsDropdown ? t.Muted : t.FieldBorder)), Danger ? Math.Max(bw, 1.5f * S) : bw))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            Color muted = Enabled ? t.Muted : t.DisabledText;
            Icons.Draw(g, Icon, new RectangleF(14 * S, (Height - 20 * S) / 2f, 20 * S, 20 * S), Danger ? t.DangerBorder : muted, 1.8f);
            float tx = (14 + 20 + 12) * S;
            using (var fCap = Ui.Font(12, false))
            using (var b = new SolidBrush(muted))
                g.DrawString(Caption, fCap, b, tx - 3 * S, 8 * S);
            if (IsDropdown)
            {
                using (var fVal = Ui.Font(16, false))
                using (var b = new SolidBrush(Danger ? t.DangerText : (Enabled ? t.Text : t.DisabledText)))
                {
                    var fmt = new StringFormat(StringFormatFlags.NoWrap);
                    fmt.Trimming = StringTrimming.EllipsisCharacter;
                    g.DrawString(DisplayValue, fVal, b, new RectangleF(tx - 3 * S, 25 * S, Width - tx - (ShowChevron ? 40 : 14) * S, 26 * S), fmt);
                }
                if (ShowChevron)
                    Icons.Draw(g, Ico.Chevron, new RectangleF(Width - 14 * S - 18 * S, (Height - 18 * S) / 2f, 18 * S, 18 * S), muted, 2f);
            }
        }
    }

    // Prepínač (toggle) s textom.
    class ToggleSwitch : Control
    {
        readonly Theme t;
        bool on = true;
        public event EventHandler CheckedChanged;

        public ToggleSwitch(Theme theme, string text)
        {
            t = theme;
            Text = text;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
            BackColor = t.WindowBg;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.CheckButton;
        }

        public bool Checked
        {
            get { return on; }
            set { if (on != value) { on = value; Invalidate(); if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty); } }
        }

        protected override void OnClick(EventArgs e) { Checked = !Checked; Focus(); base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) { Checked = !Checked; e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            float S = Ui.S;
            using (var bg = new SolidBrush(t.WindowBg)) g.FillRectangle(bg, ClientRectangle);
            var track = new RectangleF(0, (Height - 22 * S) / 2f, 40 * S, 22 * S);
            using (var p = Ui.Round(track, 11 * S))
            using (var b = new SolidBrush(on ? t.Accent : t.ToggleOff))
                g.FillPath(b, p);
            float kx = on ? track.X + 21 * S : track.X + 3 * S;
            using (var b = new SolidBrush(Color.White))
                g.FillEllipse(b, kx, track.Y + 3 * S, 16 * S, 16 * S);
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(t.Accent, 1.5f * S))
                using (var p = Ui.Round(new RectangleF(track.X - 2 * S, track.Y - 2 * S, track.Width + 4 * S, track.Height + 4 * S), 13 * S))
                    g.DrawPath(pen, p);
            using (var f = Ui.Font(14, false))
            using (var b = new SolidBrush(t.Text))
            {
                SizeF sz = g.MeasureString(Text, f);
                g.DrawString(Text, f, b, track.Right + 12 * S - 2 * S, (Height - sz.Height) / 2f);
            }
        }
    }

    enum NoticeKind { Error, Success, Info, Warning, Danger }

    // Hlásenie (chyba / úspech / info / upozornenie / výrazné červené) – zaoblený box s ikonou,
    // voliteľne tučný nadpis a až dva odkazy pod textom. Výška podľa textu.
    class NoticeBox : Control
    {
        readonly Theme t;
        public NoticeKind Kind = NoticeKind.Info;
        public string Title = "";
        public readonly LinkLabel LinkA, LinkB;

        public NoticeBox(Theme theme)
        {
            t = theme;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = t.WindowBg;
            AccessibleRole = AccessibleRole.StaticText;
            LinkA = MakeLink();
            LinkB = MakeLink();
            Controls.Add(LinkA);
            Controls.Add(LinkB);
        }

        LinkLabel MakeLink()
        {
            var l = new LinkLabel();
            l.AutoSize = true;
            l.Font = Ui.Font(13, true);
            l.Visible = false;
            l.LinkBehavior = LinkBehavior.AlwaysUnderline;
            return l;
        }

        public void Show(NoticeKind kind, string text) { Show(kind, "", text, null, null); }

        // linkA / linkB: text odkazu alebo null (kliknutie: LinkA.LinkClicked / LinkB.LinkClicked)
        public void Show(NoticeKind kind, string title, string text, string linkA, string linkB)
        {
            Kind = kind;
            Title = title ?? "";
            Text = text ?? "";
            AccessibleName = (Title.Length > 0 ? Title + ". " : "") + Text;
            Color lc;
            Color bg = Colors(out lc);
            foreach (var pair in new[] { new KeyValuePair<LinkLabel, string>(LinkA, linkA), new KeyValuePair<LinkLabel, string>(LinkB, linkB) })
            {
                pair.Key.Text = pair.Value ?? "";
                pair.Key.Visible = !string.IsNullOrEmpty(pair.Value);
                pair.Key.LinkColor = lc; pair.Key.ActiveLinkColor = lc; pair.Key.VisitedLinkColor = lc;
                pair.Key.BackColor = bg;
            }
            Height = Measure(Width);
            PlaceLinks();
            Visible = true;
            Invalidate();
        }

        Color Colors(out Color textColor)
        {
            switch (Kind)
            {
                case NoticeKind.Error: textColor = t.ErrText; return t.ErrBg;
                case NoticeKind.Success: textColor = t.OkText; return t.OkBg;
                case NoticeKind.Warning: textColor = t.WarnText; return t.WarnBg;
                case NoticeKind.Danger: textColor = t.DangerText; return t.DangerBg;
                default: textColor = t.InfoText; return t.InfoBg;
            }
        }

        float TextLeft { get { return (12 + 18 + 10) * Ui.S; } }

        void Heights(Graphics g, int width, out float titleH, out float textH)
        {
            float w = width - TextLeft - 12 * Ui.S;
            titleH = 0; textH = 0;
            using (var ft = Ui.Font(14, true))
                if (Title.Length > 0) titleH = g.MeasureString(Title, ft, (int)w).Height;
            using (var f = Ui.Font(13, false))
                if ((Text ?? "").Length > 0) textH = g.MeasureString(Text, f, (int)w).Height;
        }

        bool HasLinks { get { return (LinkA.Text.Length > 0) || (LinkB.Text.Length > 0); } }

        public int Measure(int width)
        {
            float S = Ui.S;
            using (var g = CreateGraphics())
            {
                float th, xh;
                Heights(g, width, out th, out xh);
                float h = th + xh + (th > 0 && xh > 0 ? 2 * S : 0);
                if (HasLinks) h += 6 * S + LinkA.PreferredHeight;
                return (int)Math.Ceiling(Math.Max(h, 18 * S) + 20 * S);
            }
        }

        void PlaceLinks()
        {
            float S = Ui.S;
            int y = Height - (int)(10 * S) - LinkA.PreferredHeight;
            int x = (int)(TextLeft - 3 * S);
            if (LinkA.Visible) { LinkA.Location = new Point(x, y); x = LinkA.Right + (int)(14 * S); }
            if (LinkB.Visible) LinkB.Location = new Point(x, y);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceLinks(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            float S = Ui.S;
            Color bg, border, text, icon; Ico ic; float bw = 1;
            switch (Kind)
            {
                case NoticeKind.Error: bg = t.ErrBg; border = t.ErrBorder; text = t.ErrText; icon = t.ErrIcon; ic = Ico.Alert; break;
                case NoticeKind.Success: bg = t.OkBg; border = t.OkBorder; text = t.OkText; icon = t.OkIcon; ic = Ico.Check; break;
                case NoticeKind.Warning: bg = t.WarnBg; border = t.WarnBorder; text = t.WarnText; icon = t.WarnIcon; ic = Ico.Alert; break;
                case NoticeKind.Danger: bg = t.DangerBg; border = t.DangerBorder; text = t.DangerText; icon = t.DangerBorder; ic = Ico.Warning; bw = 1.5f * S; break;
                default: bg = t.InfoBg; border = t.InfoBorder; text = t.InfoText; icon = t.InfoIcon; ic = Ico.Info; break;
            }
            using (var wb = new SolidBrush(t.WindowBg)) g.FillRectangle(wb, ClientRectangle);
            using (var p = Ui.Round(new RectangleF(bw / 2f, bw / 2f, Width - bw - 1, Height - bw - 1), 8 * S))
            using (var b = new SolidBrush(bg))
            using (var pen = new Pen(border, bw))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }
            Icons.Draw(g, ic, new RectangleF(12 * S, 11 * S, 18 * S, 18 * S), icon, 2f);
            float th, xh;
            Heights(g, Width, out th, out xh);
            float x = TextLeft - 2 * S, w = Width - TextLeft - 12 * S, y = 10 * S;
            using (var ft = Ui.Font(14, true))
            using (var f = Ui.Font(13, false))
            using (var b = new SolidBrush(text))
            {
                if (th > 0) { g.DrawString(Title, ft, b, new RectangleF(x, y, w, th + 2)); y += th + 2 * S; }
                if (xh > 0) g.DrawString(Text ?? "", f, b, new RectangleF(x, y, w, xh + 2));
            }
        }
    }

    // Tlačidlo: plné (akcent) alebo sekundárne (obrys), zaoblené, voliteľne s ikonou a točiacim sa kruhom.
    class FlatButton : Control, IButtonControl
    {
        readonly Theme t;
        public bool Primary = true;
        public Ico? LeadIcon;
        bool busy, over, pressed;
        float angle;
        readonly System.Windows.Forms.Timer spin;

        public FlatButton(Theme theme, string text, bool primary)
        {
            t = theme;
            Text = text;
            Primary = primary;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            BackColor = t.WindowBg;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            spin = new System.Windows.Forms.Timer();
            spin.Interval = 40;
            spin.Tick += delegate { angle = (angle + 24) % 360; Invalidate(); };
        }

        public bool Busy
        {
            get { return busy; }
            set { busy = value; if (busy) spin.Start(); else spin.Stop(); Invalidate(); }
        }

        public DialogResult DialogResult { get { return DialogResult.None; } set { } }
        public void NotifyDefault(bool value) { }
        public void PerformClick() { if (Enabled && Visible) OnClick(EventArgs.Empty); }

        protected override void OnTextChanged(EventArgs e) { AccessibleName = Text; Invalidate(); base.OnTextChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { over = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { PerformClick(); e.Handled = true; }
            base.OnKeyDown(e);
        }

        static Color Shade(Color c, float f)
        {
            return Color.FromArgb(c.A, (int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            float S = Ui.S;
            using (var wb = new SolidBrush(t.WindowBg)) g.FillRectangle(wb, ClientRectangle);
            bool active = Enabled || busy;
            Color bg, fg, border;
            if (Primary)
            {
                bg = active ? t.Accent : t.DisabledBg;
                if (active && (over || pressed)) bg = Shade(bg, pressed ? 0.8f : 0.9f);
                fg = active ? t.AccentText : t.DisabledText;
                border = bg;
            }
            else
            {
                bg = over && Enabled ? t.FieldBg : t.SecondaryBg;
                fg = Enabled ? t.Text : t.DisabledText;
                border = t.SecondaryBorder;
            }
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Ui.Round(r, 8 * S))
            using (var b = new SolidBrush(bg))
            using (var pen = new Pen(border, 1))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }
            if (Focused && ShowFocusCues)
                using (var pen = new Pen(Primary ? t.AccentText : t.Accent, 1.5f * S))
                using (var p = Ui.Round(new RectangleF(3 * S, 3 * S, Width - 6 * S - 1, Height - 6 * S - 1), 6 * S))
                    g.DrawPath(pen, p);

            using (var f = Ui.Font(16, true))
            using (var b = new SolidBrush(fg))
            {
                SizeF sz = g.MeasureString(Text, f);
                float iconW = (busy || LeadIcon.HasValue) ? 18 * S + 10 * S : 0;
                float x = (Width - sz.Width - iconW) / 2f;
                float cy = Height / 2f;
                if (busy)
                {
                    using (var pen = new Pen(fg, 2.5f * S))
                    {
                        pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                        g.DrawArc(pen, x + 1 * S, cy - 8 * S, 16 * S, 16 * S, angle, 270);
                    }
                }
                else if (LeadIcon.HasValue)
                    Icons.Draw(g, LeadIcon.Value, new RectangleF(x, cy - 9 * S, 18 * S, 18 * S), fg, 2f);
                g.DrawString(Text, f, b, x + iconW, cy - sz.Height / 2f);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) spin.Dispose();
            base.Dispose(disposing);
        }
    }

    // Zelený kruh s fajkou (obrazovka Pripojené); pri obnovovaní spojenia oranžový s točiacim sa kruhom.
    class CheckCircle : Control
    {
        readonly Theme t;
        bool reconnecting;
        float angle;
        readonly System.Windows.Forms.Timer spin;

        public CheckCircle(Theme theme)
        {
            t = theme;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            BackColor = t.WindowBg;
            spin = new System.Windows.Forms.Timer();
            spin.Interval = 40;
            spin.Tick += delegate { angle = (angle + 20) % 360; Invalidate(); };
        }

        public bool Reconnecting
        {
            get { return reconnecting; }
            set
            {
                reconnecting = value;
                if (value) spin.Start(); else spin.Stop();
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            float S = Ui.S;
            using (var wb = new SolidBrush(t.WindowBg)) g.FillRectangle(wb, ClientRectangle);
            var r = new RectangleF(S, S, Width - 2 * S - 1, Height - 2 * S - 1);
            using (var b = new SolidBrush(reconnecting ? t.WarnBg : t.OkBg)) g.FillEllipse(b, r);
            using (var pen = new Pen(reconnecting ? t.WarnBorder : t.OkBorder, 2 * S)) g.DrawEllipse(pen, r);
            float s = 36 * S;
            if (reconnecting)
            {
                using (var pen = new Pen(t.WarnIcon, 4 * S))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, (Width - s) / 2f, (Height - s) / 2f, s, s, angle, 270);
                }
            }
            else
                Icons.Draw(g, Ico.Check, new RectangleF((Width - s) / 2f, (Height - s) / 2f, s, s), t.OkIcon, 2.2f);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) spin.Dispose();
            base.Dispose(disposing);
        }
    }

    // Tabuľka v boxe (Pripojenie, Server, Používateľ, Pridelená IP, Pripojené).
    class DetailsTable : Control
    {
        readonly Theme t;
        public readonly List<string[]> Rows = new List<string[]>();
        public int DangerRow = -1;     // riadok s červenou hodnotou (certifikát čoskoro vyprší)

        public DetailsTable(Theme theme)
        {
            t = theme;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = t.WindowBg;
        }

        public void Set(int row, string value)
        {
            if (row < Rows.Count && Rows[row][1] != value) { Rows[row][1] = value; Invalidate(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            float S = Ui.S;
            using (var wb = new SolidBrush(t.WindowBg)) g.FillRectangle(wb, ClientRectangle);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var p = Ui.Round(r, 8 * S))
            using (var b = new SolidBrush(t.FieldBg))
            using (var pen = new Pen(t.FieldBorder, 1))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }
            float rh = 44 * S;
            using (var f = Ui.Font(14, false))
            using (var fv = Ui.Font(14, true))
            using (var muted = new SolidBrush(t.Muted))
            using (var text = new SolidBrush(t.Text))
            using (var danger = new SolidBrush(t.DangerText))
            using (var div = new Pen(t.TableDivider, 1))
            {
                var right = new StringFormat(StringFormatFlags.NoWrap);
                right.Alignment = StringAlignment.Far;
                right.LineAlignment = StringAlignment.Center;
                right.Trimming = StringTrimming.EllipsisCharacter;
                var left = new StringFormat(StringFormatFlags.NoWrap);
                left.LineAlignment = StringAlignment.Center;
                for (int i = 0; i < Rows.Count; i++)
                {
                    float y = i * rh;
                    if (i > 0) g.DrawLine(div, 1, y, Width - 2, y);
                    g.DrawString(Rows[i][0], f, muted, new RectangleF(14 * S, y, 130 * S, rh), left);
                    g.DrawString(Rows[i][1], fv, i == DangerRow ? danger : text, new RectangleF(140 * S, y, Width - 154 * S, rh), right);
                }
            }
        }
    }

    // ================================================================== certifikáty (v7)

    // Jeden certifikát z úložiska Windows.
    class CertInfo
    {
        public X509Certificate2 Cert;
        public string Subject = "", Issuer = "", IssuerFull = "", Thumbprint = "";
        public DateTime NotAfter;
        public bool HasKey, IsRoot;
        public StoreLocation Location;
        public StoreName Store;
        public string Account = "";     // nástroj správcu: účet, v ktorého úložisku certifikát je (v8)

        public bool Expired { get { return NotAfter < DateTime.Now; } }
        public int DaysLeft { get { return (int)Math.Floor((NotAfter.Date - DateTime.Today).TotalDays); } }
        public string ValidTo { get { return NotAfter.ToString("d. M. yyyy"); } }
        public string StoreLabel { get { return Location == StoreLocation.LocalMachine ? "všetci (počítač)" : "len ja"; } }
        public string KindLabel { get { return IsRoot ? "koreňová" : "sprostredkujúca"; } }

        public string ValidToLong
        {
            get
            {
                if (Expired) return ValidTo + " · vypršal";
                int d = DaysLeft;
                return ValidTo + (d <= 60 ? " · o " + d + (d == 1 ? " deň" : (d >= 2 && d <= 4 ? " dni" : " dní")) : "");
            }
        }
    }

    // Práca s úložiskom certifikátov Windows. Cisco číta certifikáty priamo odtiaľ
    // (osobný: CurrentUser\My, CA: Root / CA pre používateľa alebo počítač).
    static class CertStore
    {
        const string RegKey = @"Software\FiremnaVPN\Certifikaty";   // CA pridané touto aplikáciou (odtlačky)
        const string ClientAuthOid = "1.3.6.1.5.5.7.3.2";

        public static string Cn(string dn, X509Certificate2 c, bool issuer)
        {
            try
            {
                string n = c.GetNameInfo(X509NameType.SimpleName, issuer);
                if (!string.IsNullOrEmpty(n)) return n;
            }
            catch { }
            return dn ?? "";
        }

        static CertInfo Info(X509Certificate2 c, StoreLocation loc, StoreName sn)
        {
            var i = new CertInfo();
            i.Cert = c;
            i.Subject = Cn(c.Subject, c, false);
            i.Issuer = Cn(c.Issuer, c, true);
            i.IssuerFull = c.Issuer ?? "";
            i.Thumbprint = c.Thumbprint ?? "";
            i.NotAfter = c.NotAfter;
            try { i.HasKey = c.HasPrivateKey; } catch { i.HasKey = false; }
            i.IsRoot = string.Equals(c.Subject, c.Issuer, StringComparison.OrdinalIgnoreCase);
            i.Location = loc;
            i.Store = sn;
            return i;
        }

        static bool IsClientAuth(X509Certificate2 c)
        {
            foreach (X509Extension ext in c.Extensions)
            {
                var eku = ext as X509EnhancedKeyUsageExtension;
                if (eku == null) continue;
                foreach (Oid o in eku.EnhancedKeyUsages)
                    if (o.Value == ClientAuthOid) return true;
                return false;   // EKU je, ale bez prihlásenia klienta
            }
            return true;        // bez EKU = na čokoľvek
        }

        static List<CertInfo> ListStore(StoreLocation loc, StoreName sn, bool personalOnly)
        {
            var list = new List<CertInfo>();
            var st = new X509Store(sn, loc);
            try
            {
                st.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                foreach (var c in st.Certificates)
                {
                    try
                    {
                        var i = Info(c, loc, sn);
                        if (personalOnly && (!i.HasKey || !IsClientAuth(c))) continue;
                        list.Add(i);
                    }
                    catch { }
                }
            }
            catch { }
            finally { st.Close(); }
            return list;
        }

        // Osobné certifikáty používateľa s kľúčom, použiteľné na prihlásenie (to, čo vidí Cisco).
        public static List<CertInfo> ListPersonal()
        {
            var l = ListStore(StoreLocation.CurrentUser, StoreName.My, true);
            l.Sort(delegate(CertInfo a, CertInfo b) { return b.NotAfter.CompareTo(a.NotAfter); });
            return l;
        }

        // Osobné certifikáty používateľa aj počítača (nástroj správcu: vydavatelia na tomto PC).
        public static List<CertInfo> ListPersonalAll()
        {
            var l = ListStore(StoreLocation.CurrentUser, StoreName.My, true);
            l.AddRange(ListStore(StoreLocation.LocalMachine, StoreName.My, true));
            return l;
        }

        // Nástroj správcu (v8): osobné certifikáty VŠETKÝCH používateľov PC + certifikáty počítača.
        // Nástroj beží cez UAC ako správca, takže CurrentUser je účet správcu – preto sa čítajú priamo
        // súborové úložiská profilov (AppData\Roaming\Microsoft\SystemCertificates\My\Certificates)
        // a registre prihlásených používateľov (HKEY_USERS\<SID>\Software\Microsoft\SystemCertificates\My).
        public static List<CertInfo> ListPersonalAllUsers()
        {
            var result = new List<CertInfo>();
            var seen = new List<string>();
            Action<CertInfo> add = delegate(CertInfo ci)
            {
                string key = ci.Thumbprint.ToUpperInvariant() + "|" + ci.Account.ToLowerInvariant();
                if (seen.Contains(key)) return;
                seen.Add(key);
                result.Add(ci);
            };
            foreach (var c in ListStore(StoreLocation.LocalMachine, StoreName.My, true)) { c.Account = "počítač"; add(c); }

            var profiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // SID -> priečinok profilu
            try
            {
                using (var pl = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))
                    if (pl != null)
                        foreach (var sid in pl.GetSubKeyNames())
                        {
                            if (!sid.StartsWith("S-1-5-21-") && !sid.StartsWith("S-1-12-1-")) continue;   // lokálne/doménové a Entra ID účty
                            using (var k = pl.OpenSubKey(sid))
                            {
                                string dir = k != null ? Environment.ExpandEnvironmentVariables(Convert.ToString(k.GetValue("ProfileImagePath"))) : "";
                                if (dir.Length > 0) profiles[sid] = dir;
                            }
                        }
            }
            catch { }

            foreach (var kv in profiles)
            {
                string acc = Path.GetFileName(kv.Value.TrimEnd('\\'));
                string certDir = Path.Combine(kv.Value, @"AppData\Roaming\Microsoft\SystemCertificates\My\Certificates");
                string[] files;
                try { files = Directory.Exists(certDir) ? Directory.GetFiles(certDir) : new string[0]; } catch { files = new string[0]; }
                foreach (var f in files)
                {
                    try { var ci = FromSerialized(File.ReadAllBytes(f), acc); if (ci != null) add(ci); } catch { }
                }
            }
            try
            {
                foreach (var sid in Registry.Users.GetSubKeyNames())
                {
                    if (sid.EndsWith("_Classes")) continue;
                    string acc;
                    if (!profiles.TryGetValue(sid, out acc)) continue;
                    acc = Path.GetFileName(acc.TrimEnd('\\'));
                    using (var k = Registry.Users.OpenSubKey(sid + @"\Software\Microsoft\SystemCertificates\My\Certificates"))
                    {
                        if (k == null) continue;
                        foreach (var th in k.GetSubKeyNames())
                        {
                            try
                            {
                                using (var ck = k.OpenSubKey(th))
                                {
                                    var blob = ck != null ? ck.GetValue("Blob") as byte[] : null;
                                    var ci = blob != null ? FromSerialized(blob, acc) : null;
                                    if (ci != null) add(ci);
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }
            return result;
        }

        // Serializovaný certifikát Windows: záznamy [id vlastnosti 4 B][1 4 B][dĺžka 4 B][dáta];
        // 32 = certifikát (DER), 2 = údaje o súkromnom kľúči. Vráti len certifikát na prihlásenie s kľúčom.
        static CertInfo FromSerialized(byte[] b, string account)
        {
            byte[] der = null;
            bool hasKey = false;
            int pos = 0;
            while (pos + 12 <= b.Length)
            {
                int id = BitConverter.ToInt32(b, pos);
                int len = BitConverter.ToInt32(b, pos + 8);
                if (len < 0 || pos + 12 + len > b.Length) break;
                if (id == 32) { der = new byte[len]; Buffer.BlockCopy(b, pos + 12, der, 0, len); }
                else if (id == 2) hasKey = true;
                pos += 12 + len;
            }
            if (der == null || !hasKey) return null;
            var c = new X509Certificate2(der);
            if (!IsClientAuth(c)) return null;
            var ci = Info(c, StoreLocation.CurrentUser, StoreName.My);
            ci.HasKey = true;
            ci.Account = account ?? "";
            return ci;
        }

        static List<string> Recorded()
        {
            var l = new List<string>();
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RegKey))
                    if (k != null) foreach (var n in k.GetValueNames()) l.Add(n.ToUpperInvariant());
            }
            catch { }
            return l;
        }

        static void Record(string thumb)
        {
            try { using (var k = Registry.CurrentUser.CreateSubKey(RegKey)) k.SetValue(thumb.ToUpperInvariant(), DateTime.Now.ToString("yyyy-MM-dd")); }
            catch { }
        }

        static void Unrecord(string thumb)
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(RegKey, true)) if (k != null) k.DeleteValue(thumb.ToUpperInvariant(), false); }
            catch { }
        }

        // CA, ktoré súvisia s VPN: reťaz osobných certifikátov + CA pridané touto aplikáciou.
        public static List<CertInfo> ListCa(List<CertInfo> personal)
        {
            var want = Recorded();
            foreach (var p in personal)
            {
                var ch = new X509Chain();
                try
                {
                    ch.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                    ch.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority | X509VerificationFlags.IgnoreNotTimeValid;
                    ch.Build(p.Cert);
                    for (int i = 1; i < ch.ChainElements.Count; i++)
                    {
                        string th = (ch.ChainElements[i].Certificate.Thumbprint ?? "").ToUpperInvariant();
                        if (th.Length > 0 && !want.Contains(th)) want.Add(th);
                    }
                }
                catch { }
                finally { ch.Reset(); }
            }
            var result = new List<CertInfo>();
            var seen = new List<string>();
            foreach (var loc in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
                foreach (var sn in new[] { StoreName.Root, StoreName.CertificateAuthority })
                    foreach (var c in ListStore(loc, sn, false))
                    {
                        string th = c.Thumbprint.ToUpperInvariant();
                        if (!want.Contains(th)) continue;
                        string key = th + "|" + loc;
                        if (seen.Contains(key)) continue;   // ten istý v Root aj CA rovnakého miesta
                        seen.Add(key);
                        result.Add(c);
                    }
            return result;
        }

        // Import .p12/.pfx: certifikát s kľúčom do My, koreňové CA do Root (Windows sa opýta), ostatné CA do CA.
        public static string ImportPfx(string path, string password, out CertInfo personal)
        {
            personal = null;
            var col = new X509Certificate2Collection();
            try { col.Import(path, password, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.PersistKeySet); }
            catch (CryptographicException) { throw new InvalidOperationException("Nesprávne heslo k certifikátu alebo poškodený súbor."); }
            int ca = 0, rootSkipped = 0;
            foreach (var c in col)
            {
                bool hasKey;
                try { hasKey = c.HasPrivateKey; } catch { hasKey = false; }
                if (hasKey)
                {
                    Add(c, StoreLocation.CurrentUser, StoreName.My);
                    var i = Info(c, StoreLocation.CurrentUser, StoreName.My);
                    if (personal == null || i.NotAfter > personal.NotAfter) personal = i;
                }
                else
                {
                    bool root = string.Equals(c.Subject, c.Issuer, StringComparison.OrdinalIgnoreCase);
                    try
                    {
                        Add(c, StoreLocation.CurrentUser, root ? StoreName.Root : StoreName.CertificateAuthority);
                        Record(c.Thumbprint);
                        ca++;
                    }
                    catch (CryptographicException) { rootSkipped++; }   // používateľ odmietol koreňovú CA v okne Windows
                }
            }
            if (personal == null) throw new InvalidOperationException("V súbore nie je osobný certifikát so súkromným kľúčom.");
            string msg = "Osobný certifikát " + personal.Subject + " je importovaný (platný do " + personal.ValidTo + ").";
            if (ca > 0) msg += " Pribudl" + (ca == 1 ? "a 1 CA" : (ca < 5 ? "i " + ca + " CA" : "o " + ca + " CA")) + " z balíka.";
            if (rootSkipped > 0) msg += " Koreňová CA nebola pridaná (zrušené).";
            return msg;
        }

        static void Add(X509Certificate2 c, StoreLocation loc, StoreName sn)
        {
            var st = new X509Store(sn, loc);
            try { st.Open(OpenFlags.ReadWrite); st.Add(c); }
            finally { st.Close(); }
        }

        // Import CA (.crt/.cer/.pem, PEM aj DER). machine = pre všetkých používateľov (len správca).
        public static string ImportCa(string path, bool machine)
        {
            X509Certificate2 c;
            try { c = new X509Certificate2(path); }
            catch (CryptographicException) { throw new InvalidOperationException("Súbor nie je certifikát (PEM ani DER)."); }
            bool root = string.Equals(c.Subject, c.Issuer, StringComparison.OrdinalIgnoreCase);
            var loc = machine ? StoreLocation.LocalMachine : StoreLocation.CurrentUser;
            try { Add(c, loc, root ? StoreName.Root : StoreName.CertificateAuthority); }
            catch (CryptographicException)
            {
                throw new InvalidOperationException(machine ? "Certifikát sa nepodarilo uložiť do úložiska počítača."
                                                            : "Pridanie bolo zrušené alebo ho zakazuje politika počítača.");
            }
            if (!machine) Record(c.Thumbprint);
            return (root ? "Koreňová" : "Sprostredkujúca") + " CA " + Cn(c.Subject, c, false) + " je pridaná " +
                   (machine ? "pre všetkých používateľov." : "pre vás.") + " Platí do " + c.NotAfter.ToString("d. M. yyyy") + ".";
        }

        // Odstráni certifikát z jeho úložiska (osobnému sa zmaže aj kľúč, ak to ide).
        public static void Remove(CertInfo ci)
        {
            var st = new X509Store(ci.Store, ci.Location);
            try
            {
                st.Open(OpenFlags.ReadWrite);
                foreach (var c in st.Certificates.Find(X509FindType.FindByThumbprint, ci.Thumbprint, false))
                {
                    if (ci.Store == StoreName.My)
                    {
                        try
                        {
                            var rsa = c.PrivateKey as RSACryptoServiceProvider;
                            if (rsa != null) { rsa.PersistKeyInCsp = false; rsa.Clear(); }
                        }
                        catch { }
                    }
                    st.Remove(c);
                }
            }
            finally { st.Close(); }
            Unrecord(ci.Thumbprint);
        }

        public static void Show(CertInfo ci, IntPtr owner)
        {
            X509Certificate2UI.DisplayCertificate(ci.Cert, owner);
        }

        // Pravidlo vydavateľa sedí, ak celé meno vydavateľa (DN) obsahuje text.
        public static bool Matches(CertInfo c, IssuerRule r)
        {
            return r != null && !string.IsNullOrEmpty(r.Text) &&
                   c.IssuerFull.IndexOf(r.Text, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    // Stav osobného certifikátu pre upozornenia v hlavnom okne.
    class CertStatus
    {
        public bool Relevant;       // aspoň jedno viditeľné pripojenie sa prihlasuje certifikátom
        public bool Watched;        // Best je od sledovaného vydavateľa
        public CertInfo Best;       // najneskôr platný (sledovaný, inak akýkoľvek osobný)
        public bool Missing { get { return Best == null; } }
        public bool Expired { get { return Best != null && Best.Expired; } }
        public int Days { get { return Best != null ? Best.DaysLeft : 0; } }
        public bool Warn;           // vyprší do CertWarnDays alebo vypršal (len sledované)

        public static CertStatus Evaluate(Config cfg, List<VpnProfile> visible)
        {
            var st = new CertStatus();
            foreach (var p in visible) if (p.Auth == AuthMode.Certifikat) st.Relevant = true;
            List<CertInfo> all;
            try { all = CertStore.ListPersonal(); } catch { all = new List<CertInfo>(); }
            CertInfo watched = null;
            foreach (var c in all)
            {
                bool m = cfg.CertIssuers.Count == 0;   // bez vydavateľov sa sledujú všetky
                foreach (var r in cfg.CertIssuers) if (r.Watch && CertStore.Matches(c, r)) m = true;
                if (m && (watched == null || c.NotAfter > watched.NotAfter)) watched = c;
            }
            st.Watched = watched != null;
            st.Best = watched ?? (all.Count > 0 ? all[0] : null);
            st.Warn = st.Relevant && st.Watched && cfg.CertWarnDays > 0 && (st.Expired || st.Days <= cfg.CertWarnDays);
            return st;
        }

        public string DaysText
        {
            get
            {
                int d = Days;
                if (d <= 0) return "dnes";
                return "o " + d + (d == 1 ? " deň" : (d <= 4 ? " dni" : " dní"));
            }
        }
    }

    // ================================================================== spoločné pomôcky (log, skratky)

    static class SetupLog
    {
        public static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "FiremnaVPN");
        public static readonly string FilePath = Path.Combine(Dir, "install.log");

        public static void Write(string line)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + "\r\n", Encoding.UTF8);
            }
            catch { }
        }
    }

    static class Shortcut
    {
        // .lnk cez WScript.Shell (bez ďalších knižníc)
        public static void Create(string lnkPath, string target, string args, string workDir, string description)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            try
            {
                object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type lt = lnk.GetType();
                lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { target });
                lt.InvokeMember("Arguments", BindingFlags.SetProperty, null, lnk, new object[] { args ?? "" });
                lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { workDir });
                lt.InvokeMember("Description", BindingFlags.SetProperty, null, lnk, new object[] { description });
                lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, lnk, new object[] { target + ",0" });
                lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
                Marshal.FinalReleaseComObject(lnk);
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }

        public static string Target(string lnkPath)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                try
                {
                    object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                    string target = (string)lnk.GetType().InvokeMember("TargetPath", BindingFlags.GetProperty, null, lnk, null);
                    Marshal.FinalReleaseComObject(lnk);
                    return target ?? "";
                }
                finally { Marshal.FinalReleaseComObject(shell); }
            }
            catch { return ""; }
        }
    }

    // ================================================================== odstavenie pôvodného Cisco okna

    // Vypne automatický štart okna Cisca (csc_ui.exe / vpnui.exe) cez StartupApproved (ako prepínač
    // v „Aplikácie pri spustení“ – vratné), presunie jeho skratky do zálohy a ukončí bežiace okno.
    // Služba Cisca (vpnagent) ostáva. Čo sa zmenilo, sa zapíše do HKLM\SOFTWARE\FiremnaVPN\CiscoGui kvôli obnove.
    static class CiscoGui
    {
        const string StateKey = @"SOFTWARE\FiremnaVPN\CiscoGui";
        static readonly string BackupDir = Path.Combine(SetupLog.Dir, "backup");
        static readonly byte[] Disabled = { 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        static readonly byte[] Enabled = { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        static readonly string[] ShortcutNames = {
            "Cisco Secure Client.lnk", "Cisco AnyConnect Secure Mobility Client.lnk", "Cisco Secure Client - AnyConnect VPN.lnk" };

        class RunPlace
        {
            public RegistryHive Hive; public RegistryView View; public string RunKey, ApprovedKey, Id;
            public RunPlace(RegistryHive h, RegistryView v, string run, string approved, string id)
            { Hive = h; View = v; RunKey = run; ApprovedKey = approved; Id = id; }
        }

        static List<RunPlace> Places()
        {
            const string run = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
            const string appr = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
            var l = new List<RunPlace>();
            l.Add(new RunPlace(RegistryHive.LocalMachine, RegistryView.Registry64, run, appr + "Run", "HKLM64"));
            l.Add(new RunPlace(RegistryHive.LocalMachine, RegistryView.Registry32, run, appr + "Run32", "HKLM32"));
            l.Add(new RunPlace(RegistryHive.CurrentUser, RegistryView.Default, run, appr + "Run", "HKCU"));
            return l;
        }

        static bool IsCiscoUi(string s)
        {
            s = (s ?? "").ToLowerInvariant();
            return s.Contains("csc_ui.exe") || s.Contains("vpnui.exe");
        }

        static bool IsCiscoLnk(string path)
        {
            string name = Path.GetFileName(path);
            foreach (var n in ShortcutNames) if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
            return IsCiscoUi(Shortcut.Target(path));
        }

        static IEnumerable<string> ShortcutDirs()
        {
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
            yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
        }

        static List<string> FindShortcuts()
        {
            var list = new List<string>();
            foreach (var dir in ShortcutDirs())
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                bool deep = string.Equals(dir, Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), StringComparison.OrdinalIgnoreCase);
                string[] files;
                try { files = Directory.GetFiles(dir, "*.lnk", deep ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly); }
                catch { continue; }
                foreach (var f in files) if (IsCiscoLnk(f)) list.Add(f);
            }
            return list;
        }

        public class Status
        {
            public int AutostartEnabled, AutostartDisabled, Shortcuts;
            public bool Running, PreviouslyDisabled;
            public bool NeedsAction { get { return AutostartEnabled > 0 || Shortcuts > 0 || Running; } }
            public string Describe()
            {
                if (!NeedsAction)
                    return PreviouslyDisabled ? "Už je odstavené (autoštart vypnutý, ikony v zálohe)." : "Autoštart ani ikony Cisca sa nenašli.";
                var parts = new List<string>();
                if (AutostartEnabled > 0) parts.Add("vypne sa autoštart");
                if (Shortcuts > 0) parts.Add("skryje sa " + Shortcuts + (Shortcuts == 1 ? " ikona" : " ikony"));
                if (Running) parts.Add("ukončí sa bežiace okno");
                string s = string.Join(", ", parts.ToArray());
                return char.ToUpper(s[0]) + s.Substring(1) + ". VPN služba Cisca beží ďalej.";
            }
        }

        public static Status Detect()
        {
            var st = new Status();
            foreach (var pl in Places())
            {
                try
                {
                    using (var bk = RegistryKey.OpenBaseKey(pl.Hive, pl.View))
                    using (var rk = bk.OpenSubKey(pl.RunKey))
                    using (var ak = bk.OpenSubKey(pl.ApprovedKey))
                    {
                        if (rk == null) continue;
                        foreach (var name in rk.GetValueNames())
                        {
                            if (!IsCiscoUi(Convert.ToString(rk.GetValue(name)))) continue;
                            var cur = ak != null ? ak.GetValue(name) as byte[] : null;
                            if (cur != null && cur.Length > 0 && (cur[0] & 1) == 1) st.AutostartDisabled++;
                            else st.AutostartEnabled++;
                        }
                    }
                }
                catch { }
            }
            try { st.Shortcuts = FindShortcuts().Count; } catch { }
            st.Running = Process.GetProcessesByName("csc_ui").Length > 0 || Process.GetProcessesByName("vpnui").Length > 0;
            try { using (var k = Registry.LocalMachine.OpenSubKey(StateKey)) st.PreviouslyDisabled = k != null; } catch { }
            return st;
        }

        // Vyžaduje práva správcu. Vráti popis toho, čo urobil.
        public static string Disable()
        {
            var done = new List<string>();
            using (var state = Registry.LocalMachine.CreateSubKey(StateKey))
            {
                foreach (var pl in Places())
                {
                    try
                    {
                        using (var bk = RegistryKey.OpenBaseKey(pl.Hive, pl.View))
                        using (var rk = bk.OpenSubKey(pl.RunKey))
                        {
                            if (rk == null) continue;
                            foreach (var name in rk.GetValueNames())
                            {
                                if (!IsCiscoUi(Convert.ToString(rk.GetValue(name)))) continue;
                                using (var ak = bk.CreateSubKey(pl.ApprovedKey))
                                {
                                    var prev = ak.GetValue(name) as byte[];
                                    if (prev != null && prev.Length > 0 && (prev[0] & 1) == 1) continue;   // už vypnuté
                                    string mark = "Run|" + pl.Id + "|" + name;
                                    if (state.GetValue(mark) == null)
                                        state.SetValue(mark, prev ?? new byte[0], RegistryValueKind.Binary);
                                    ak.SetValue(name, Disabled, RegistryValueKind.Binary);
                                    done.Add("autoštart vypnutý: " + name + " (" + pl.Id + ")");
                                }
                            }
                        }
                    }
                    catch (Exception ex) { SetupLog.Write("Cisco autoštart " + pl.Id + ": " + ex.Message); }
                }

                Directory.CreateDirectory(BackupDir);
                foreach (var lnk in FindShortcuts())
                {
                    try
                    {
                        string dest = Path.Combine(BackupDir, Guid.NewGuid().ToString("N").Substring(0, 8) + "_" + Path.GetFileName(lnk));
                        File.Move(lnk, dest);
                        state.SetValue("Lnk|" + dest, lnk, RegistryValueKind.String);
                        done.Add("ikona presunutá do zálohy: " + lnk);
                    }
                    catch (Exception ex) { SetupLog.Write("Cisco ikona " + lnk + ": " + ex.Message); }
                }
            }
            foreach (var name in new[] { "csc_ui", "vpnui" })
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try { p.Kill(); done.Add("ukončené okno " + name + ".exe"); } catch { }
                    finally { p.Dispose(); }
                }
            foreach (var d in done) SetupLog.Write("Cisco okno: " + d);
            if (done.Count == 0) SetupLog.Write("Cisco okno: nič na odstavenie.");
            return done.Count == 0 ? "Nebolo čo odstaviť." : string.Join("\r\n", done.ToArray());
        }

        // Vráti všetko do pôvodného stavu (pri odinštalovaní).
        public static void Restore()
        {
            RegistryKey state;
            try { state = Registry.LocalMachine.OpenSubKey(StateKey); } catch { return; }
            if (state == null) return;
            using (state)
            {
                foreach (var mark in state.GetValueNames())
                {
                    try
                    {
                        string[] parts = mark.Split(new[] { '|' }, 3);
                        if (parts[0] == "Run" && parts.Length == 3)
                        {
                            foreach (var pl in Places())
                            {
                                if (pl.Id != parts[1]) continue;
                                using (var bk = RegistryKey.OpenBaseKey(pl.Hive, pl.View))
                                using (var ak = bk.CreateSubKey(pl.ApprovedKey))
                                {
                                    var prev = state.GetValue(mark) as byte[];
                                    if (prev == null || prev.Length == 0) ak.SetValue(parts[2], Enabled, RegistryValueKind.Binary);
                                    else ak.SetValue(parts[2], prev, RegistryValueKind.Binary);
                                }
                                SetupLog.Write("Cisco okno: autoštart obnovený: " + parts[2]);
                            }
                        }
                        else if (parts[0] == "Lnk")
                        {
                            string backup = mark.Substring(4);
                            string orig = Convert.ToString(state.GetValue(mark));
                            if (File.Exists(backup) && !File.Exists(orig))
                            {
                                Directory.CreateDirectory(Path.GetDirectoryName(orig));
                                File.Move(backup, orig);
                                SetupLog.Write("Cisco okno: ikona obnovená: " + orig);
                            }
                        }
                    }
                    catch (Exception ex) { SetupLog.Write("Cisco okno obnova: " + ex.Message); }
                }
            }
            try { Registry.LocalMachine.DeleteSubKeyTree(StateKey, false); } catch { }
        }
    }

    // ================================================================== lokálna politika a služba Cisca (v8)

    // AnyConnectLocalPolicy.xml – BypassDownloader=true: Cisco nesťahuje zo servera aktualizácie ani profily.
    static class LocalPolicy
    {
        const string Ns = "http://schemas.xmlsoap.org/encoding/";

        public static string FilePath
        {
            get
            {
                string pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                string sc = Path.Combine(pd, @"Cisco\Cisco Secure Client\AnyConnectLocalPolicy.xml");
                string ac = Path.Combine(pd, @"Cisco\Cisco AnyConnect Secure Mobility Client\AnyConnectLocalPolicy.xml");
                if (File.Exists(sc)) return sc;
                if (File.Exists(ac)) return ac;
                if (!Directory.Exists(Path.GetDirectoryName(sc)) && Directory.Exists(Path.GetDirectoryName(ac))) return ac;
                return sc;
            }
        }

        // true / false podľa súboru; null = súbor alebo prvok chýba (Cisco berie predvolené false)
        public static bool? ReadBypass()
        {
            try
            {
                string path = FilePath;
                if (!File.Exists(path)) return null;
                var doc = new XmlDocument();
                doc.Load(path);
                if (doc.DocumentElement == null) return null;
                foreach (XmlNode n in doc.DocumentElement.ChildNodes)
                    if (n.NodeType == XmlNodeType.Element && n.LocalName == "BypassDownloader")
                        return string.Equals(n.InnerText.Trim(), "true", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            return null;
        }

        public static bool Bypass { get { bool? v = ReadBypass(); return v.HasValue && v.Value; } }

        public static string StateText
        {
            get
            {
                bool? v = ReadBypass();
                if (!File.Exists(FilePath)) return "súbor chýba (Cisco: predvolene nie)";
                return v.HasValue ? (v.Value ? "áno" : "nie") : "nie je nastavené (Cisco: predvolene nie)";
            }
        }

        // Nastaví BypassDownloader (len správca). Záloha pôvodného súboru, ostatné nastavenia ostávajú.
        public static string SetBypass(bool on, out bool changed)
        {
            changed = false;
            InstallInfo.WriteValue("BypassDownloader", on ? 1 : 0);   // želaný stav pre kontrolu inštalácie (v9)
            string path = FilePath;
            string val = on ? "true" : "false";
            var doc = new XmlDocument();
            doc.PreserveWhitespace = true;
            if (File.Exists(path))
            {
                doc.Load(path);
                string bdir = Path.Combine(SetupLog.Dir, "backup");
                Directory.CreateDirectory(bdir);
                File.Copy(path, Path.Combine(bdir, "AnyConnectLocalPolicy_" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".xml"), true);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                doc.LoadXml("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
                    "<AnyConnectLocalPolicy xmlns=\"" + Ns + "\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\" " +
                    "xsi:schemaLocation=\"" + Ns + " AnyConnectLocalPolicy.xsd\">\r\n</AnyConnectLocalPolicy>\r\n");
            }
            var root = doc.DocumentElement;
            if (root == null || root.LocalName != "AnyConnectLocalPolicy")
                throw new InvalidOperationException("Súbor " + path + " nie je lokálna politika Cisca.");
            XmlElement el = null;
            foreach (XmlNode n in root.ChildNodes)
                if (n.NodeType == XmlNodeType.Element && n.LocalName == "BypassDownloader") el = (XmlElement)n;
            if (el != null && string.Equals(el.InnerText.Trim(), val, StringComparison.OrdinalIgnoreCase))
                return "BypassDownloader už je nastavené na " + (on ? "áno" : "nie") + ".";
            if (el == null)
            {
                el = doc.CreateElement("BypassDownloader", root.NamespaceURI);   // v mennom priestore koreňa
                root.PrependChild(el);
                root.PrependChild(doc.CreateWhitespace("\r\n    "));
            }
            el.InnerText = val;
            string tmp = path + ".tmp";
            using (var w = new XmlTextWriter(tmp, new UTF8Encoding(false))) doc.Save(w);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
            changed = true;
            SetupLog.Write("Lokálna politika Cisca: BypassDownloader=" + val + " (" + path + ")");
            return "BypassDownloader je " + (on ? "zapnuté – Cisco nebude zo servera sťahovať aktualizácie ani profily." : "vypnuté.");
        }
    }

    // Služba Cisca (VPN Agent): csc_vpnagent (Secure Client 5) alebo vpnagent (AnyConnect 4).
    static class CiscoService
    {
        // Vráti null pri úspechu, inak text chyby. Preruší bežiace VPN spojenia.
        public static string Restart()
        {
            try
            {
                ServiceController sc = null;
                foreach (var s in ServiceController.GetServices())
                {
                    if (sc == null && (string.Equals(s.ServiceName, "csc_vpnagent", StringComparison.OrdinalIgnoreCase) ||
                                       string.Equals(s.ServiceName, "vpnagent", StringComparison.OrdinalIgnoreCase))) sc = s;
                    else s.Dispose();
                }
                if (sc == null) return "služba Cisco VPN Agent sa nenašla";
                using (sc)
                {
                    if (sc.Status != ServiceControllerStatus.Stopped)
                    {
                        sc.Stop();
                        sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                    }
                    sc.Start();
                    sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
                }
                SetupLog.Write("Služba Cisca reštartovaná.");
                return null;
            }
            catch (Exception ex)
            {
                SetupLog.Write("Reštart služby Cisca: " + ex);
                return ex.Message;
            }
        }
    }

    // ================================================================== režim počítača: VPN Pripojenie / pôvodné Cisco

    // Poistka pri testovaní: jedným krokom vrátiť pôvodné okno Cisca (aj jeho autoštart po prihlásení)
    // a vypnúť autoštart VPN Pripojenia – a späť. Vyžaduje práva správcu.
    static class ModeSwitch
    {
        const string AppKey = @"SOFTWARE\FiremnaVPN";
        const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
        public const string RunValue = "VPN Pripojenie";

        public static bool IsCiscoMode
        {
            get
            {
                try
                {
                    using (var k = Registry.LocalMachine.OpenSubKey(AppKey))
                        return k != null && string.Equals(Convert.ToString(k.GetValue("Rezim")), "Cisco", StringComparison.OrdinalIgnoreCase);
                }
                catch { return false; }
            }
        }

        static void SetMode(string mode)
        {
            using (var k = Registry.LocalMachine.CreateSubKey(AppKey)) k.SetValue("Rezim", mode);
        }

        public static void SetModeValue(string mode) { SetMode(mode); }

        // Príkaz pre autoštart: v lište (/lista) alebo s oknom (v8).
        public static string AutostartCommand(string exe, bool tray)
        {
            return "\"" + exe + "\"" + (tray ? " /lista" : "");
        }

        // Autoštart po prihlásení: "lista" | "okno" | "nie" (podľa HKLM\…\Run).
        public static string AutostartMode
        {
            get
            {
                try
                {
                    using (var run = Registry.LocalMachine.OpenSubKey(RunKey))
                    {
                        string v = run != null ? Convert.ToString(run.GetValue(RunValue)) : "";
                        if (string.IsNullOrEmpty(v)) return "nie";
                        return v.IndexOf("/lista", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               v.IndexOf("/tray", StringComparison.OrdinalIgnoreCase) >= 0 ? "lista" : "okno";
                    }
                }
                catch { return "nie"; }
            }
        }

        public static void SetAutostart(string mode)
        {
            string exe = AppExePath();
            using (var run = Registry.LocalMachine.CreateSubKey(RunKey))
            {
                if (mode == "nie" || exe == null) run.DeleteValue(RunValue, false);
                else run.SetValue(RunValue, AutostartCommand(exe, mode == "lista"));
            }
            InstallInfo.WriteValue("Autostart", mode);     // želaný stav pre kontrolu inštalácie (v9)
            SetupLog.Write("Autoštart po prihlásení: " + mode);
        }

        // cesta k FiremnaVPN.exe: nainštalovaná, inak vedľa tohto programu
        public static string AppExePath()
        {
            if (File.Exists(InstallInfo.AppExe)) return InstallInfo.AppExe;
            string here = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FiremnaVPN.exe");
            return File.Exists(here) ? here : null;
        }

        static void StopOurApp()
        {
            int self = Process.GetCurrentProcess().Id;
            foreach (var name in new[] { "FiremnaVPN" })
                foreach (var p in Process.GetProcessesByName(name))
                {
                    try { if (p.Id != self) { p.Kill(); p.WaitForExit(5000); } }
                    catch { }
                    finally { p.Dispose(); }
                }
        }

        // spustiť program ako bežný používateľ (nie s právami správcu) – cez Prieskumníka
        public static void StartAsUser(string exe)
        {
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) return;
            try { Process.Start("explorer.exe", "\"" + exe + "\""); } catch { }
        }

        public static string CiscoUiPath()
        {
            var vpn = new VpnClient(new Config());
            if (vpn.CliPath == null) return null;
            string dir = Path.GetDirectoryName(vpn.CliPath);
            foreach (var ui in new[] { Path.Combine(dir, @"UI\csc_ui.exe"), Path.Combine(dir, "csc_ui.exe"), Path.Combine(dir, "vpnui.exe") })
                if (File.Exists(ui)) return ui;
            return null;
        }

        // Obnoviť pôvodné Cisco: autoštart a ikony Cisca späť, autoštart VPN Pripojenia vypnúť, otvoriť okno Cisca.
        public static string ToCisco()
        {
            SetupLog.Write("Režim: obnovujem pôvodné Cisco");
            CiscoGui.Restore();
            using (var run = Registry.LocalMachine.CreateSubKey(RunKey)) run.DeleteValue(RunValue, false);
            SetMode("Cisco");
            StopOurApp();
            StartAsUser(CiscoUiPath());
            SetupLog.Write("Režim: pôvodné Cisco (autoštart VPN Pripojenia vypnutý)");
            return "Pôvodné okno Cisco Secure Client je obnovené vrátane spúšťania po prihlásení.\r\n" +
                   "VPN Pripojenie ostáva nainštalované, po prihlásení sa už nespúšťa.";
        }

        // Prepnúť späť na VPN Pripojenie: okno Cisca odstaviť, autoštart VPN Pripojenia zapnúť a spustiť ho.
        public static string ToVpnPripojenie()
        {
            SetupLog.Write("Režim: prepínam na VPN Pripojenie");
            CiscoGui.Disable();
            string exe = AppExePath();
            if (exe != null)
                using (var run = Registry.LocalMachine.CreateSubKey(RunKey)) run.SetValue(RunValue, AutostartCommand(exe, true));
            SetMode("VPNPripojenie");
            StartAsUser(exe);
            SetupLog.Write("Režim: VPN Pripojenie");
            return "VPN Pripojenie je znova hlavná aplikácia: spúšťa sa po prihlásení, pôvodné okno Cisca je odstavené.";
        }

        // Spustenie z príkazového riadka (/obnovitcisco, /vpnpripojenie). Vráti návratový kód.
        public static int RunFromArgs(bool toCisco, bool quiet)
        {
            if (!Program.IsAdmin())
            {
                if (!quiet) MessageBox.Show("Prepnúť režim môže len správca počítača.", "VPN Pripojenie",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 5;
            }
            try
            {
                string r = toCisco ? ToCisco() : ToVpnPripojenie();
                if (!quiet) MessageBox.Show(r, "VPN Pripojenie", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }
            catch (Exception ex)
            {
                SetupLog.Write("Prepnutie režimu zlyhalo: " + ex);
                if (!quiet) MessageBox.Show("Prepnutie zlyhalo:\r\n" + ex.Message, "VPN Pripojenie", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 3;
            }
        }
    }

    // ================================================================== priebeh pripájania (kroky s fajkami)

    class ProgressSteps : Control
    {
        public static readonly string[] Labels = { "Kontaktujem server", "Overujem prihlásenie", "Nastavujem pripojenie", "Pripojené" };
        readonly Theme t;
        public int Current;          // 0–3 = práve prebieha, 4 = všetko hotové
        public bool Failed;
        public string Message = "";
        float angle;
        readonly System.Windows.Forms.Timer spin;

        // odpočet po pripojení („Okno sa o 3 s skryje do lišty…“)
        public int CountdownSeconds;      // > 0 = odpočet beží
        public float CountdownFraction;   // 1 → 0
        public readonly LinkLabel KeepLink;
        // Či sa má zobrazovať. Nepoužívať Visible: keď je okno skryté v lište, Visible vracia false (v6 oprava).
        public bool Shown;

        public ProgressSteps(Theme theme)
        {
            t = theme;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = t.WindowBg;
            AccessibleRole = AccessibleRole.ProgressBar;
            spin = new System.Windows.Forms.Timer();
            spin.Interval = 40;
            spin.Tick += delegate { angle = (angle + 24) % 360; Invalidate(); };

            KeepLink = new LinkLabel();
            KeepLink.Text = "Nechať otvorené";
            KeepLink.Font = Ui.Font(12, false);
            KeepLink.LinkColor = t.Accent;
            KeepLink.ActiveLinkColor = t.Accent;
            KeepLink.BackColor = t.OkBg;
            KeepLink.AutoSize = true;
            KeepLink.Visible = false;
            Controls.Add(KeepLink);
        }

        bool Countdown { get { return Current >= 4 && CountdownSeconds > 0 && !Failed; } }

        public void SetCountdown(int seconds, float fraction)
        {
            CountdownSeconds = seconds;
            CountdownFraction = fraction;
            KeepLink.Visible = Countdown;
            PlaceLink();
            AccessibleName = seconds > 0 ? "Pripojené. Okno sa o " + seconds + " s skryje do lišty." : AccessibleName;
            Invalidate();
        }

        void PlaceLink()
        {
            float S = Ui.S;
            int rowY = (int)((12 + 22 + 6 + 30 + 8) * S);
            KeepLink.Location = new Point(Width - (int)(12 * S) - KeepLink.PreferredSize.Width, rowY + (int)(4 * S));
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceLink(); }

        public void Start()
        {
            Current = 0; Failed = false; Message = "";
            CountdownSeconds = 0; KeepLink.Visible = false;
            Shown = true;
            Visible = true;
            spin.Start();
            UpdateAccessible();
            Invalidate();
        }

        public void Set(int step, string msg)
        {
            if (step > Current) Current = step;
            if (!string.IsNullOrEmpty(msg)) Message = msg;
            if (Current >= 4) spin.Stop();
            UpdateAccessible();
            Invalidate();
        }

        public void Fail(string msg)
        {
            Failed = true;
            Message = msg;
            spin.Stop();
            Shown = true;
            Visible = true;
            UpdateAccessible();
            Invalidate();
        }

        public void Stop() { spin.Stop(); CountdownSeconds = 0; KeepLink.Visible = false; Shown = false; Visible = false; }

        void UpdateAccessible()
        {
            int c = Math.Min(Current, 3);
            AccessibleName = Failed ? "Zlyhalo: " + Labels[c] + ". " + Message
                                    : (Current >= 4 ? "Pripojené" : Labels[c] + "…");
        }

        public int PreferredHeightFor(int width)
        {
            float S = Ui.S;
            float h = (12 + 22 + 6 + 30 + 8) * S;
            if (Countdown) return (int)Math.Ceiling(h + (28 + 10 + 10) * S);
            using (var g = CreateGraphics())
            using (var f = Failed ? Ui.Font(13, false) : Ui.Mono(11))
            {
                string m = Failed ? Message : (Message.Length > 0 ? "Cisco: " + Message : "");
                if (m.Length > 0)
                    h += Failed ? g.MeasureString(m, f, (int)(width - 24 * S)).Height : 16 * S;
            }
            return (int)Math.Ceiling(h + 10 * S);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            float S = Ui.S;
            using (var wb = new SolidBrush(t.WindowBg)) g.FillRectangle(wb, ClientRectangle);
            bool ok = Current >= 4 && !Failed;
            using (var p = Ui.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 8 * S))
            using (var b = new SolidBrush(Failed ? t.ErrBg : (ok ? t.OkBg : t.FieldBg)))
            using (var pen = new Pen(Failed ? t.ErrBorder : (ok ? t.OkBorder : t.FieldBorder), 1))
            {
                g.FillPath(b, p);
                g.DrawPath(pen, p);
            }

            float colW = (Width - 24 * S) / 4f;
            float cy = (12 + 11) * S;
            Func<int, float> cx = delegate(int i) { return 12 * S + colW * (i + 0.5f); };
            int cur = Math.Min(Current, 3);
            float doneTo = Current >= 4 ? cx(3) : cx(cur);

            using (var pen = new Pen(t.FieldBorder, 2 * S)) g.DrawLine(pen, cx(0), cy, cx(3), cy);
            if (doneTo > cx(0))
                using (var pen = new Pen(t.OkIcon, 2 * S)) g.DrawLine(pen, cx(0), cy, doneTo, cy);

            float r = 11 * S;
            using (var fLbl = Ui.Font(11, false))
            using (var fCur = Ui.Font(11, true))
            {
                for (int i = 0; i < 4; i++)
                {
                    var circle = new RectangleF(cx(i) - r, cy - r, 2 * r, 2 * r);
                    bool done = Current >= 4 || i < cur;
                    bool active = !done && i == cur;
                    Color lblColor;
                    Font lblFont = fLbl;
                    if (done)
                    {
                        using (var b = new SolidBrush(t.OkIcon)) g.FillEllipse(b, circle);
                        Icons.Draw(g, Ico.Check, new RectangleF(circle.X + 5 * S, circle.Y + 5 * S, 12 * S, 12 * S), t.OnOk, 3.5f);
                        lblColor = t.OkText;
                    }
                    else if (active && Failed)
                    {
                        using (var b = new SolidBrush(t.ErrIcon)) g.FillEllipse(b, circle);
                        using (var pen = new Pen(Color.White, 2.2f * S))
                        {
                            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                            float d = 4.5f * S;
                            g.DrawLine(pen, cx(i) - d, cy - d, cx(i) + d, cy + d);
                            g.DrawLine(pen, cx(i) + d, cy - d, cx(i) - d, cy + d);
                        }
                        lblColor = t.ErrText; lblFont = fCur;
                    }
                    else if (active)
                    {
                        using (var b = new SolidBrush(t.WindowBg)) g.FillEllipse(b, circle);
                        using (var pen = new Pen(t.Accent, 2 * S)) g.DrawEllipse(pen, circle);
                        using (var pen = new Pen(t.Accent, 2.4f * S))
                        {
                            pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                            g.DrawArc(pen, cx(i) - 5.5f * S, cy - 5.5f * S, 11 * S, 11 * S, angle, 270);
                        }
                        lblColor = t.Text; lblFont = fCur;
                    }
                    else
                    {
                        using (var b = new SolidBrush(t.WindowBg)) g.FillEllipse(b, circle);
                        using (var pen = new Pen(t.FieldBorder, 2 * S)) g.DrawEllipse(pen, circle);
                        lblColor = t.Muted;
                    }
                    var fmt = new StringFormat();
                    fmt.Alignment = StringAlignment.Center;
                    using (var b = new SolidBrush(lblColor))
                        g.DrawString(Labels[i], lblFont, b, new RectangleF(cx(i) - colW / 2f + 2 * S, cy + r + 5 * S, colW - 4 * S, 32 * S), fmt);
                }
            }

            float my = (12 + 22 + 6 + 30 + 6) * S;
            if (Countdown)
            {
                float ry = (12 + 22 + 6 + 30 + 8) * S;
                using (var pen = new Pen(t.OkBorder, 1)) g.DrawLine(pen, 10 * S, ry, Width - 10 * S, ry);
                Icons.Draw(g, Ico.ArrowDownBar, new RectangleF(12 * S, ry + 6 * S, 18 * S, 18 * S), t.OkIcon, 2f);
                using (var f = Ui.Font(13, false))
                using (var b = new SolidBrush(t.OkText))
                {
                    var fmt = new StringFormat(StringFormatFlags.NoWrap);
                    fmt.Trimming = StringTrimming.EllipsisCharacter;
                    float right = KeepLink.Visible ? KeepLink.Left - 8 * S : Width - 12 * S;
                    g.DrawString("Pripojené. Okno sa o " + CountdownSeconds + " s skryje do lišty pri hodinách.", f, b,
                        new RectangleF(38 * S, ry + 5 * S, right - 38 * S, 20 * S), fmt);
                }
                var bar = new RectangleF(12 * S, ry + 30 * S, Width - 24 * S, 3 * S);
                using (var b = new SolidBrush(t.OkBorder)) g.FillRectangle(b, bar);
                using (var b = new SolidBrush(t.OkIcon)) g.FillRectangle(b, bar.X, bar.Y, bar.Width * Math.Max(0, Math.Min(1, CountdownFraction)), bar.Height);
            }
            else if (Failed)
            {
                using (var f = Ui.Font(13, false))
                using (var b = new SolidBrush(t.ErrText))
                    g.DrawString(Message ?? "", f, b, new RectangleF(10 * S, my, Width - 20 * S, Height - my - 6 * S));
            }
            else if (!string.IsNullOrEmpty(Message))
            {
                var fmt = new StringFormat(StringFormatFlags.NoWrap);
                fmt.Trimming = StringTrimming.EllipsisCharacter;
                using (var f = Ui.Mono(11))
                using (var b = new SolidBrush(t.Muted))
                    g.DrawString("Cisco: " + Message, f, b, new RectangleF(10 * S, my, Width - 20 * S, 16 * S), fmt);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) spin.Dispose();
            base.Dispose(disposing);
        }
    }

    // ================================================================== spoločné prvky okien nastavení (v7)

    // Záložky hore (Pripojenia · Profily · Certifikáty · Všeobecné) – aktívna tučná s modrou čiarou.
    class TabStrip : Control
    {
        readonly Theme t;
        public readonly string[] Tabs;
        int selected;
        public event EventHandler SelectedChanged;
        RectangleF[] hit = new RectangleF[0];

        public TabStrip(Theme theme, string[] tabs)
        {
            t = theme; Tabs = tabs;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
                     ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = t.WindowBg;
            TabStop = true;
            AccessibleRole = AccessibleRole.PageTabList;
            Cursor = Cursors.Hand;
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value < 0 || value >= Tabs.Length || value == selected) return;
                selected = value;
                AccessibleName = Tabs[selected];
                Invalidate();
                if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            for (int i = 0; i < hit.Length; i++) if (hit[i].Contains(e.Location)) SelectedIndex = i;
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Right) { SelectedIndex = Math.Min(Tabs.Length - 1, selected + 1); e.Handled = true; }
            if (e.KeyCode == Keys.Left) { SelectedIndex = Math.Max(0, selected - 1); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            float S = Ui.S;
            using (var b = new SolidBrush(t.WindowBg)) g.FillRectangle(b, ClientRectangle);
            using (var pen = new Pen(t.TableDivider, 1)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
            hit = new RectangleF[Tabs.Length];
            float x = 20 * S;
            using (var fN = Ui.Font(15, false))
            using (var fB = Ui.Font(15, true))
            {
                for (int i = 0; i < Tabs.Length; i++)
                {
                    bool on = i == selected;
                    var f = on ? fB : fN;
                    SizeF sz = g.MeasureString(Tabs[i], f);
                    var r = new RectangleF(x, 0, sz.Width + 8 * S, Height);
                    hit[i] = r;
                    using (var b = new SolidBrush(on ? t.Text : t.Muted))
                        g.DrawString(Tabs[i], f, b, x + 2 * S, (Height - sz.Height) / 2f);
                    if (on)
                        using (var b = new SolidBrush(t.Accent))
                            g.FillRectangle(b, x, Height - 3 * S, r.Width, 3 * S);
                    if (on && Focused && ShowFocusCues)
                        using (var pen = new Pen(t.Accent, 1))
                        {
                            pen.DashStyle = DashStyle.Dot;
                            g.DrawRectangle(pen, x, 6 * S, r.Width, Height - 14 * S);
                        }
                    x += r.Width + 28 * S;
                }
            }
        }
    }

    // Jednotný vzhľad tabuliek (DataGridView) podľa dizajnu v2: svetlosivá hlavička, jemne modrý vybraný riadok,
    // zaškrtávacie políčka modré so zaobleným rohom.
    static class GridStyle
    {
        public static DataGridView Make(Theme t)
        {
            var grid = new DataGridView();
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.RowHeadersVisible = false;
            grid.BackgroundColor = t.WindowBg;
            grid.BorderStyle = BorderStyle.FixedSingle;
            grid.GridColor = t.TableDivider;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            grid.ColumnHeadersDefaultCellStyle.BackColor = t.FieldBg;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = t.Muted;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = t.FieldBg;
            grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = t.Muted;
            grid.ColumnHeadersDefaultCellStyle.Font = Ui.Font(12, true);
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(Ui.Px(6), 0, 0, 0);
            grid.ColumnHeadersHeight = Ui.Px(36);
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.DefaultCellStyle.BackColor = t.WindowBg;
            grid.DefaultCellStyle.ForeColor = t.Text;
            grid.DefaultCellStyle.SelectionBackColor = t.MenuHover;
            grid.DefaultCellStyle.SelectionForeColor = t.Text;
            grid.DefaultCellStyle.Font = Ui.Font(13, false);
            grid.DefaultCellStyle.Padding = new Padding(Ui.Px(4), 0, Ui.Px(4), 0);
            grid.RowTemplate.Height = Ui.Px(38);
            grid.MultiSelect = false;
            grid.CellPainting += delegate(object s, DataGridViewCellPaintingEventArgs e) { PaintCheck(t, grid, e); };
            grid.DataError += delegate(object s, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            return grid;
        }

        static void PaintCheck(Theme t, DataGridView grid, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (!(grid.Columns[e.ColumnIndex] is DataGridViewCheckBoxColumn)) return;
            e.PaintBackground(e.CellBounds, true);
            var g = e.Graphics;
            var st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float S = Ui.S, sz = 16 * S;
            var r = new RectangleF(e.CellBounds.X + (e.CellBounds.Width - sz) / 2f, e.CellBounds.Y + (e.CellBounds.Height - sz) / 2f, sz, sz);
            bool on = true.Equals(e.Value);
            bool ro = grid.Rows[e.RowIndex].Cells[e.ColumnIndex].ReadOnly;
            using (var p = Ui.Round(r, 4 * S))
            {
                if (on)
                {
                    using (var b = new SolidBrush(ro ? t.DisabledText : t.Accent)) g.FillPath(b, p);
                    Icons.Draw(g, Ico.Check, new RectangleF(r.X + 2 * S, r.Y + 2 * S, 12 * S, 12 * S), t.AccentText, 3.6f);
                }
                else
                {
                    using (var b = new SolidBrush(ro ? t.FieldBg : t.WindowBg)) g.FillPath(b, p);
                    using (var pen = new Pen(ro ? t.FieldBorder : t.Muted, 1)) g.DrawPath(pen, p);
                }
            }
            g.Restore(st);
            e.Handled = true;
        }

        public static Label Text(Theme t, string text, bool muted, float px, bool bold)
        {
            var l = new Label();
            l.Text = text;
            l.ForeColor = muted ? t.Muted : t.Text;
            l.BackColor = t.WindowBg;
            l.Font = Ui.Font(px, bold);
            return l;
        }

        public static Panel Page(Theme t)
        {
            var p = new Panel();
            p.BackColor = t.WindowBg;
            return p;
        }
    }

    // Malý dialóg: heslo k súboru .p12 / .pfx.
    class PasswordPrompt : Form
    {
        readonly TextBox box;
        public string Password { get { return box.Text; } }

        public PasswordPrompt(Theme t, string fileName)
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "Heslo k certifikátu";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            BackColor = t.WindowBg;
            Font = Ui.Font(14, false);
            ClientSize = new Size(Ui.Px(440), Ui.Px(210));

            var lbl = GridStyle.Text(t, "Zadajte heslo k súboru " + fileName + ".\r\nHeslo sa nikam neukladá.", false, 14, false);
            lbl.Bounds = new Rectangle(Ui.Px(24), Ui.Px(18), Ui.Px(392), Ui.Px(48));
            box = new TextBox();
            box.UseSystemPasswordChar = true;
            box.Font = Ui.Font(16, false);
            box.Bounds = new Rectangle(Ui.Px(24), Ui.Px(74), Ui.Px(392), Ui.Px(32));
            var chk = new CheckBox();
            chk.Text = "Zobraziť heslo";
            chk.ForeColor = t.Text; chk.BackColor = t.WindowBg;
            chk.AutoSize = true;
            chk.Location = new Point(Ui.Px(24), Ui.Px(114));
            chk.CheckedChanged += delegate { box.UseSystemPasswordChar = !chk.Checked; };
            var ok = new FlatButton(t, "Importovať", true);
            ok.Bounds = new Rectangle(Ui.Px(440 - 24 - 140), Ui.Px(210 - 18 - 44), Ui.Px(140), Ui.Px(44));
            ok.Click += delegate { DialogResult = DialogResult.OK; Close(); };
            var cancel = new FlatButton(t, "Zrušiť", false);
            cancel.Bounds = new Rectangle(ok.Left - Ui.Px(12 + 110), ok.Top, Ui.Px(110), Ui.Px(44));
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { lbl, box, chk, cancel, ok });
            Shown += delegate { box.Focus(); };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (BackColor.GetBrightness() < 0.5f) Ui.DarkTitle(Handle); }
    }

    // Výber vydavateľa z certifikátov, ktoré sú na počítači (nástroj správcu).
    class IssuerPicker : Form
    {
        readonly ListBox list;
        public string Selected { get { return list.SelectedItem as string; } }

        public IssuerPicker(Theme t, List<string> issuers)
        {
            AutoScaleMode = AutoScaleMode.None;
            Text = "Vybrať vydavateľa";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            BackColor = t.WindowBg;
            Font = Ui.Font(14, false);
            ClientSize = new Size(Ui.Px(480), Ui.Px(400));
            var lbl = GridStyle.Text(t, issuers.Count > 0
                ? "Vydavatelia osobných certifikátov na tomto počítači (všetci používatelia a počítač):"
                : "Na tomto počítači sa nenašli osobné certifikáty. Vydavateľa pridajte ručne.", false, 13, false);
            lbl.Bounds = new Rectangle(Ui.Px(20), Ui.Px(14), Ui.Px(440), Ui.Px(40));
            list = new ListBox();
            list.Font = Ui.Font(14, false);
            list.IntegralHeight = false;
            list.Bounds = new Rectangle(Ui.Px(20), Ui.Px(58), Ui.Px(440), Ui.Px(260));
            foreach (var i in issuers) list.Items.Add(i);
            if (list.Items.Count > 0) list.SelectedIndex = 0;
            var ok = new FlatButton(t, "Pridať", true);
            ok.Bounds = new Rectangle(Ui.Px(480 - 20 - 120), Ui.Px(400 - 16 - 44), Ui.Px(120), Ui.Px(44));
            ok.Click += delegate { if (Selected != null) { DialogResult = DialogResult.OK; Close(); } };
            var cancel = new FlatButton(t, "Zrušiť", false);
            cancel.Bounds = new Rectangle(ok.Left - Ui.Px(12 + 110), ok.Top, Ui.Px(110), Ui.Px(44));
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            list.DoubleClick += delegate { if (Selected != null) { DialogResult = DialogResult.OK; Close(); } };
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { lbl, list, cancel, ok });
        }
    }

    // ================================================================== okno Certifikáty (hlavná aplikácia, bežný používateľ)

    class CertsForm : Form
    {
        readonly Theme t;
        readonly Config cfg;
        readonly DataGridView gPersonal, gCa;
        readonly CheckBox chkAll;
        readonly Label lblStatus;
        readonly FlatButton btnRemoveP, btnShowP, btnRemoveCa;
        List<CertInfo> personal = new List<CertInfo>(), cas = new List<CertInfo>();
        const int FW = 880, FH = 660;

        static int Px(float v) { return Ui.Px(v); }

        public CertsForm(Theme theme, Config config)
        {
            t = theme; cfg = config;
            AutoScaleMode = AutoScaleMode.None;
            Text = "Certifikáty – " + cfg.AppTitle;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            BackColor = t.WindowBg;
            Font = Ui.Font(13, false);
            ClientSize = new Size(Px(FW), Px(FH));

            var h1 = GridStyle.Text(t, "Osobný certifikát – prihlásenie certifikátom", true, 14, true);
            h1.Bounds = new Rectangle(Px(24), Px(16), Px(FW - 48), Px(24));
            gPersonal = GridStyle.Make(t);
            gPersonal.Bounds = new Rectangle(Px(24), Px(44), Px(FW - 48), Px(150));
            gPersonal.ReadOnly = true;
            gPersonal.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            AddCols(gPersonal, new[] { "Komu je vydaný", "Vydal", "Platný do", "Kľúč" }, new[] { 30, 28, 26, 16 });
            gPersonal.SelectionChanged += delegate { UpdateButtons(); };
            gPersonal.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) ShowCert(gPersonal, personal); };

            int by = Px(44 + 150 + 10);
            var btnImport = new FlatButton(t, "+ Importovať .p12 / .pfx…", true);
            btnImport.Bounds = new Rectangle(Px(24), by, Px(250), Px(40));
            btnImport.Click += delegate { ImportPfx(); };
            btnRemoveP = new FlatButton(t, "Odstrániť", false);
            btnRemoveP.Bounds = new Rectangle(btnImport.Right + Px(10), by, Px(120), Px(40));
            btnRemoveP.Click += delegate { RemovePersonal(); };
            btnShowP = new FlatButton(t, "Zobraziť", false);
            btnShowP.Bounds = new Rectangle(btnRemoveP.Right + Px(10), by, Px(110), Px(40));
            btnShowP.Click += delegate { ShowCert(gPersonal, personal); };
            var btnMgr = new FlatButton(t, "Správca certifikátov Windows", false);
            btnMgr.Bounds = new Rectangle(Px(FW - 24 - 270), by, Px(270), Px(40));
            btnMgr.Click += delegate { try { Process.Start("certmgr.msc"); } catch { } };

            int cy = by + Px(40 + 22);
            var h2 = GridStyle.Text(t, "Certifikačné autority (CA) – overenie servera", true, 14, true);
            h2.Bounds = new Rectangle(Px(24), cy, Px(FW - 48), Px(24));
            gCa = GridStyle.Make(t);
            gCa.Bounds = new Rectangle(Px(24), cy + Px(28), Px(FW - 48), Px(150));
            gCa.ReadOnly = true;
            gCa.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            AddCols(gCa, new[] { "Názov", "Typ", "Platný do", "Pre koho" }, new[] { 30, 22, 26, 22 });
            gCa.SelectionChanged += delegate { UpdateButtons(); };
            gCa.CellDoubleClick += delegate(object s, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) ShowCert(gCa, cas); };

            int by2 = cy + Px(28 + 150 + 10);
            var btnImportCa = new FlatButton(t, "+ Importovať CA (.crt / .cer / .pem)…", true);
            btnImportCa.Bounds = new Rectangle(Px(24), by2, Px(330), Px(40));
            btnImportCa.Click += delegate { ImportCa(); };
            chkAll = new CheckBox();
            chkAll.Text = "pre všetkých používateľov počítača";
            chkAll.ForeColor = t.Text; chkAll.BackColor = t.WindowBg;
            chkAll.AutoSize = true;
            chkAll.Location = new Point(btnImportCa.Right + Px(16), by2 + Px(10));
            var shield = new PictureBox();
            shield.SizeMode = PictureBoxSizeMode.Zoom;
            shield.BackColor = t.WindowBg;
            try { shield.Image = SystemIcons.Shield.ToBitmap(); } catch { }
            shield.Size = new Size(Px(16), Px(16));
            btnRemoveCa = new FlatButton(t, "Odstrániť", false);
            btnRemoveCa.Bounds = new Rectangle(Px(FW - 24 - 120), by2, Px(120), Px(40));
            btnRemoveCa.Click += delegate { RemoveCa(); };

            var info = GridStyle.Text(t, "Cisco číta certifikáty z úložiska Windows. Pri importe koreňovej CA sa Windows opýta na potvrdenie – " +
                "potvrďte Áno. Akcie so štítom vyžadujú heslo správcu (UAC).", true, 12, false);
            info.Bounds = new Rectangle(Px(24), by2 + Px(52), Px(FW - 48), Px(40));

            var line = new Panel();
            line.BackColor = t.TableDivider;
            line.Bounds = new Rectangle(0, Px(FH - 66), Px(FW), Math.Max(1, Px(1)));
            lblStatus = GridStyle.Text(t, "", false, 13, false);
            lblStatus.AutoEllipsis = true;
            lblStatus.Bounds = new Rectangle(Px(24), Px(FH - 52), Px(FW - 24 - 24 - 140 - 16), Px(36));
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            var btnClose = new FlatButton(t, "Zavrieť", false);
            btnClose.Bounds = new Rectangle(Px(FW - 24 - 140), Px(FH - 56), Px(140), Px(44));
            btnClose.Click += delegate { Close(); };
            CancelButton = btnClose;

            Controls.AddRange(new Control[] { h1, gPersonal, btnImport, btnRemoveP, btnShowP, btnMgr, h2, gCa, btnImportCa, chkAll, shield, btnRemoveCa, info, line, lblStatus, btnClose });
            Shown += delegate
            {
                shield.Location = new Point(chkAll.Right + Px(4), chkAll.Top + (chkAll.Height - shield.Height) / 2);
                Reload();
            };
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); if (t.IsDark) Ui.DarkTitle(Handle); }

        static void AddCols(DataGridView g, string[] names, int[] pct)
        {
            for (int i = 0; i < names.Length; i++)
            {
                var c = new DataGridViewTextBoxColumn();
                c.HeaderText = names[i];
                c.SortMode = DataGridViewColumnSortMode.NotSortable;
                c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                c.FillWeight = pct[i];
                g.Columns.Add(c);
            }
        }

        void Status(string text, bool ok)
        {
            lblStatus.Text = text;
            lblStatus.ForeColor = ok ? t.OkText : t.ErrText;
        }

        void Reload()
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                personal = CertStore.ListPersonal();
                cas = CertStore.ListCa(personal);
            }
            catch (Exception ex) { Status("Certifikáty sa nepodarilo načítať: " + ex.Message, false); }
            finally { Cursor = Cursors.Default; }

            gPersonal.Rows.Clear();
            foreach (var c in personal)
            {
                int r = gPersonal.Rows.Add(c.Subject, c.Issuer, c.ValidToLong, c.HasKey ? "áno" : "nie");
                bool watched = cfg.CertIssuers.Count == 0;
                foreach (var rule in cfg.CertIssuers) if (rule.Watch && CertStore.Matches(c, rule)) watched = true;
                if (c.Expired || (watched && cfg.CertWarnDays > 0 && c.DaysLeft <= cfg.CertWarnDays))
                {
                    gPersonal.Rows[r].Cells[2].Style.ForeColor = t.DangerText;
                    gPersonal.Rows[r].Cells[2].Style.Font = Ui.Font(13, true);
                }
                gPersonal.Rows[r].Cells[3].Style.ForeColor = c.HasKey ? t.OkText : t.ErrText;
            }
            if (personal.Count == 0)
            {
                int r = gPersonal.Rows.Add("Žiadny osobný certifikát – importujte .p12 / .pfx", "", "", "");
                gPersonal.Rows[r].DefaultCellStyle.ForeColor = t.Muted;
                gPersonal.Rows[r].Tag = "empty";
            }
            gCa.Rows.Clear();
            foreach (var c in cas)
            {
                int r = gCa.Rows.Add(c.Subject, c.KindLabel, c.ValidToLong, c.StoreLabel);
                if (c.Expired || c.DaysLeft <= 60)
                    gCa.Rows[r].Cells[2].Style.ForeColor = c.Expired ? t.DangerText : t.WarnText;
            }
            if (cas.Count == 0)
            {
                int r = gCa.Rows.Add("Žiadna CA súvisiaca s VPN sa nenašla", "", "", "");
                gCa.Rows[r].DefaultCellStyle.ForeColor = t.Muted;
                gCa.Rows[r].Tag = "empty";
            }
            UpdateButtons();
        }

        static CertInfo Current(DataGridView g, List<CertInfo> list)
        {
            if (g.CurrentRow == null || g.CurrentRow.Tag as string == "empty") return null;
            int i = g.CurrentRow.Index;
            return i >= 0 && i < list.Count ? list[i] : null;
        }

        void UpdateButtons()
        {
            btnRemoveP.Enabled = Current(gPersonal, personal) != null;
            btnShowP.Enabled = btnRemoveP.Enabled;
            btnRemoveCa.Enabled = Current(gCa, cas) != null;
        }

        void ShowCert(DataGridView g, List<CertInfo> list)
        {
            var c = Current(g, list);
            if (c == null) return;
            try { CertStore.Show(c, Handle); } catch (Exception ex) { Status("Certifikát sa nedá zobraziť: " + ex.Message, false); }
        }

        void ImportPfx()
        {
            string path;
            using (var d = new OpenFileDialog())
            {
                d.Title = "Osobný certifikát (.p12 / .pfx)";
                d.Filter = "Certifikát s kľúčom (*.p12;*.pfx)|*.p12;*.pfx|Všetky súbory (*.*)|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                path = d.FileName;
            }
            string pw;
            using (var p = new PasswordPrompt(t, Path.GetFileName(path)))
            {
                if (p.ShowDialog(this) != DialogResult.OK) return;
                pw = p.Password;
            }
            try
            {
                CertInfo imported;
                string msg = CertStore.ImportPfx(path, pw, out imported);
                Reload();
                Status(msg, true);
            }
            catch (Exception ex) { Reload(); Status(ex.Message, false); }
        }

        void RemovePersonal()
        {
            var c = Current(gPersonal, personal);
            if (c == null) return;
            if (MessageBox.Show(this, "Odstrániť osobný certifikát " + c.Subject + " (platný do " + c.ValidTo + ")?\r\n\r\n" +
                    "Pripojenia, ktoré sa ním prihlasujú, prestanú fungovať, kým neimportujete iný.", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try { CertStore.Remove(c); Reload(); Status("Certifikát " + c.Subject + " je odstránený.", true); }
            catch (Exception ex) { Status("Odstránenie zlyhalo: " + ex.Message, false); }
        }

        void ImportCa()
        {
            string path;
            using (var d = new OpenFileDialog())
            {
                d.Title = "Certifikát certifikačnej autority (CA)";
                d.Filter = "Certifikát (*.crt;*.cer;*.pem;*.der)|*.crt;*.cer;*.pem;*.der|Všetky súbory (*.*)|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                path = d.FileName;
            }
            if (!chkAll.Checked)
            {
                try { string msg = CertStore.ImportCa(path, false); Reload(); Status(msg, true); }
                catch (Exception ex) { Status(ex.Message, false); }
                return;
            }
            // pre všetkých: nástroj nastavení s právami správcu (UAC), počkať na koniec a obnoviť zoznam
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string tool = Path.Combine(dir, "FiremnaVPN-Nastavenia.exe");
            var psi = new ProcessStartInfo(File.Exists(tool) ? tool : Application.ExecutablePath, "/importca \"" + path + "\"");
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            psi.WorkingDirectory = dir;
            Process proc;
            try { proc = Process.Start(psi); }
            catch (System.ComponentModel.Win32Exception) { Status("Pridanie CA pre všetkých bolo zrušené (vyžaduje heslo správcu).", false); return; }
            Status("Pridávam CA pre všetkých používateľov…", true);
            if (proc == null) return;
            var th = new Thread(delegate()
            {
                try { proc.WaitForExit(); } catch { }
                try { if (!IsDisposed) BeginInvoke((MethodInvoker)delegate { Reload(); Status("Hotovo – zoznam CA je obnovený.", true); }); }
                catch (InvalidOperationException) { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void RemoveCa()
        {
            var c = Current(gCa, cas);
            if (c == null) return;
            if (c.Location == StoreLocation.LocalMachine)
            {
                MessageBox.Show(this, "CA " + c.Subject + " je nainštalovaná pre všetkých používateľov. Odstráni ju správca v konzole " +
                    "„Správa certifikátov počítača“ (certlm.msc).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, "Odstrániť CA " + c.Subject + "?\r\n\r\nBez nej sa server VPN nemusí dať overiť.", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try { CertStore.Remove(c); Reload(); Status("CA " + c.Subject + " je odstránená.", true); }
            catch (Exception ex) { Status("Odstránenie zlyhalo: " + ex.Message, false); }
        }
    }

    // ================================================================== nástroj nastavení (len správca) – záložky (v7)

    // Pripojenia: jeden riadok = jedna položka v roletke (klonovať, posúvať, skryť).
    // Profily: XML profily Cisca. Certifikáty: upozornenie na koniec platnosti. Všeobecné: vzhľad, Cisco, režim.
    class SettingsForm : Form
    {
        static readonly string[] BaseNames = { "Meno a heslo", "Len heslo", "Osobný certifikát", "Meno a dve heslá" };

        static void Split(AuthMode m, out int baseIx, out bool twoFa)
        {
            switch (m)
            {
                case AuthMode.MenoHesloKod: baseIx = 0; twoFa = true; break;
                case AuthMode.MenoHeslo: baseIx = 0; twoFa = false; break;
                case AuthMode.HesloKod: baseIx = 1; twoFa = true; break;
                case AuthMode.Heslo: baseIx = 1; twoFa = false; break;
                case AuthMode.Certifikat: baseIx = 2; twoFa = false; break;
                default: baseIx = 3; twoFa = false; break;
            }
        }

        static AuthMode Join(int baseIx, bool twoFa)
        {
            switch (baseIx)
            {
                case 0: return twoFa ? AuthMode.MenoHesloKod : AuthMode.MenoHeslo;
                case 1: return twoFa ? AuthMode.HesloKod : AuthMode.Heslo;
                case 2: return AuthMode.Certifikat;
                default: return AuthMode.DveHesla;
            }
        }

        const int C_DEF = 0, C_NAME = 1, C_CISCO = 2, C_XML = 3, C_AUTH = 4, C_2FA = 5, C_USER = 6, C_HIDE = 7, C_STATE = 8;
        const int FW = 1120, FH = 660, TAB_H = 52, BOTTOM_H = 68;
        static readonly Color Warn = Color.FromArgb(0x8A, 0x5A, 0x00);

        readonly Theme t;
        readonly Config cfg;
        readonly VpnClient vpn;
        List<CiscoHost> hosts;
        readonly TabStrip tabs;
        readonly Panel[] pages;
        readonly Label lblStatus;
        public bool ProfilesChanged;
        bool loading;

        // Pripojenia
        readonly DataGridView grid;
        readonly DataGridViewComboBoxColumn colCisco;
        readonly FlatButton btnClone, btnDelete, btnUp, btnDown;
        // Profily
        readonly DataGridView gProf;
        List<XmlProfileEntry> xmlEntries = new List<XmlProfileEntry>();
        readonly FlatButton btnProfRemove, btnProfView, btnRestart;
        // Certifikáty
        readonly ComboBox cmbDays;
        readonly TextBox txtContact;
        readonly DataGridView gIss;
        List<CertInfo> pcCerts;
        static readonly int[] DayValues = { 0, 7, 14, 30, 45, 60, 90 };
        // Všeobecné
        readonly TextBox txtTitle, txtCli;
        readonly ComboBox cmbHide, cmbTheme, cmbTimeout, cmbAutostart;
        readonly CheckBox chkDrop, chkBypass;
        bool bypassInitial;
        string autostartInitial;
        static readonly string[] AutostartValues = { "lista", "okno", "nie" };
        static readonly string[] AutostartNames = { "spustiť v lište (odporúčané)", "otvoriť okno", "nespúšťať" };
        readonly Label lblMode, lblModeSub, lblCliFound;
        readonly FlatButton btnMode;
        static readonly string[] ThemeValues = { "Svetly", "Tmavy", "Systemovy" };
        static readonly string[] ThemeNames = { "Svetlý", "Tmavý", "Podľa Windows" };
        static readonly int[] HideValues = { 0, 3, 5, -1 };
        static readonly string[] HideNames = { "hneď", "o 3 s", "o 5 s", "neskrývať" };
        static readonly int[] TimeoutValues = { 30, 60, 90, 120, 180 };

        static int Px(float v) { return Ui.Px(v); }

        CiscoHost HostOf(string name)
        {
            foreach (var h in hosts) if (string.Equals(h.HostName, name, StringComparison.OrdinalIgnoreCase)) return h;
            return null;
        }

        public SettingsForm(Theme theme, Config config, List<VpnProfile> items, List<CiscoHost> ciscoHosts, VpnClient client)
        {
            t = theme; cfg = config; hosts = ciscoHosts; vpn = client;
            AutoScaleMode = AutoScaleMode.None;
            Text = "Nastavenia (správca) – " + cfg.AppTitle;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false; MaximizeBox = false;
            BackColor = t.WindowBg;
            Font = Ui.Font(13, false);
            ClientSize = new Size(Px(FW), Px(FH));

            tabs = new TabStrip(t, new[] { "Pripojenia", "Profily", "Certifikáty", "Všeobecné" });
            tabs.Bounds = new Rectangle(0, 0, Px(FW), Px(TAB_H));
            pages = new Panel[4];
            for (int i = 0; i < 4; i++)
            {
                pages[i] = GridStyle.Page(t);
                pages[i].Bounds = new Rectangle(0, Px(TAB_H), Px(FW), Px(FH - TAB_H - BOTTOM_H));
                pages[i].Visible = i == 0;
            }
            tabs.SelectedChanged += delegate
            {
                for (int i = 0; i < 4; i++) pages[i].Visible = i == tabs.SelectedIndex;
                if (tabs.SelectedIndex == 1) LoadProfilesTab();
                if (tabs.SelectedIndex == 2) RefreshIssuerFound();
            };
            int pw = FW - 40;

            // ---------- Pripojenia
            var p0 = pages[0];
            var intro = GridStyle.Text(t, "Každý riadok je jedna voľba v roletke aplikácie. Pri každom nastavte spôsob prihlásenia a či sa pridáva " +
                         "kód z aplikácie Authenticator (2FA). „Klonovať“ vytvorí ďalšiu voľbu nad tým istým pripojením – napr. bez 2FA " +
                         "alebo pre iné meno.", false, 13, false);
            intro.Bounds = new Rectangle(Px(20), Px(14), Px(pw), Px(44));

            grid = GridStyle.Make(t);
            grid.Bounds = new Rectangle(Px(20), Px(64), Px(pw), Px(340));
            grid.EditMode = DataGridViewEditMode.EditOnEnter;
            grid.SelectionMode = DataGridViewSelectionMode.CellSelect;

            var colDef = new DataGridViewCheckBoxColumn(); colDef.HeaderText = "Predvolené"; colDef.Width = Px(90);
            var colName = new DataGridViewTextBoxColumn(); colName.HeaderText = "Názov v aplikácii"; colName.Width = Px(170);
            colCisco = new DataGridViewComboBoxColumn(); colCisco.HeaderText = "Pripojenie v Cisco"; colCisco.Width = Px(160);
            colCisco.FlatStyle = FlatStyle.Flat;
            colCisco.DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton;
            foreach (var h in hosts) colCisco.Items.Add(h.HostName);
            foreach (var p in items) if (p.Missing && !colCisco.Items.Contains(p.HostName)) colCisco.Items.Add(p.HostName);
            var colXml = new DataGridViewTextBoxColumn(); colXml.HeaderText = "XML profil"; colXml.Width = Px(130); colXml.ReadOnly = true;
            colXml.DefaultCellStyle.ForeColor = t.Muted;
            var colAuth = new DataGridViewComboBoxColumn(); colAuth.HeaderText = "Prihlásenie"; colAuth.Width = Px(150);
            colAuth.Items.AddRange(BaseNames);
            colAuth.FlatStyle = FlatStyle.Flat;
            colAuth.DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton;
            var col2fa = new DataGridViewCheckBoxColumn(); col2fa.HeaderText = "2FA kód"; col2fa.Width = Px(70);
            col2fa.ToolTipText = "Zaškrtnite, ak sa k heslu pridáva 6-miestny kód z aplikácie Authenticator.";
            var colUser = new DataGridViewTextBoxColumn(); colUser.HeaderText = "Meno (voliteľné)"; colUser.Width = Px(130);
            colUser.ToolTipText = "Predvyplní sa v okne, používateľ ho môže prepísať.";
            var colHide = new DataGridViewCheckBoxColumn(); colHide.HeaderText = "Skryť"; colHide.Width = Px(56);
            var colState = new DataGridViewTextBoxColumn(); colState.HeaderText = "Stav"; colState.ReadOnly = true;
            colState.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            grid.Columns.AddRange(new DataGridViewColumn[] { colDef, colName, colCisco, colXml, colAuth, col2fa, colUser, colHide, colState });
            foreach (DataGridViewColumn c in grid.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;

            loading = true;
            foreach (var p in items)
            {
                int bi; bool fa;
                Split(p.Auth, out bi, out fa);
                int row = grid.Rows.Add(p.IsDefault, p.Name, p.HostName, p.XmlFile ?? "", BaseNames[bi], fa,
                    p.PresetUser ?? "", p.Hidden, "");
                SetState(row, p.Missing ? "missing" : (p.Configured ? "ok" : "new"));
                Lock2fa(row);
            }
            loading = false;

            grid.CurrentCellDirtyStateChanged += delegate
            {
                if (grid.IsCurrentCellDirty && (grid.CurrentCell is DataGridViewCheckBoxCell || grid.CurrentCell is DataGridViewComboBoxCell))
                    grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged += delegate(object s, DataGridViewCellEventArgs e)
            {
                if (loading || e.RowIndex < 0) return;
                var r = grid.Rows[e.RowIndex];
                if (e.ColumnIndex == C_DEF && true.Equals(r.Cells[C_DEF].Value))
                    for (int i = 0; i < grid.Rows.Count; i++)
                        if (i != e.RowIndex) grid.Rows[i].Cells[C_DEF].Value = false;
                if (e.ColumnIndex == C_AUTH) Lock2fa(e.RowIndex);
                if (e.ColumnIndex == C_CISCO)
                {
                    var h = HostOf(Convert.ToString(r.Cells[C_CISCO].Value));
                    r.Cells[C_XML].Value = h != null ? (h.File ?? "") : "";
                }
                if (e.ColumnIndex != C_STATE) SetState(e.RowIndex, "changed");
            };
            grid.SelectionChanged += delegate { UpdateButtons(); };

            int by = Px(64 + 340 + 12);
            btnClone = new FlatButton(t, "Klonovať riadok", false);
            btnClone.Bounds = new Rectangle(Px(20), by, Px(170), Px(40));
            btnClone.Click += delegate { CloneRow(); };
            btnDelete = new FlatButton(t, "Odstrániť", false);
            btnDelete.Bounds = new Rectangle(btnClone.Right + Px(10), by, Px(120), Px(40));
            btnDelete.Click += delegate { DeleteRow(); };
            btnUp = new FlatButton(t, "Hore", false);
            btnUp.Bounds = new Rectangle(btnDelete.Right + Px(24), by, Px(90), Px(40));
            btnUp.Click += delegate { MoveRow(-1); };
            btnDown = new FlatButton(t, "Dole", false);
            btnDown.Bounds = new Rectangle(btnUp.Right + Px(10), by, Px(90), Px(40));
            btnDown.Click += delegate { MoveRow(1); };

            var hint = GridStyle.Text(t, "„Nové – skontrolujte“: spôsob prihlásenia je len odhad z XML, či sa používa 2FA, z profilu zistiť nedá. " +
                        "„Chýba v Cisco“: XML profil už nie je nainštalovaný – položka sa v aplikácii nezobrazí. " +
                        "Pôvodné pripojenia sa dajú len skryť, odstrániť sa dajú klony a chýbajúce. Nové XML profily pridáte na karte Profily.", true, 12, false);
            hint.Bounds = new Rectangle(Px(20), by + Px(52), Px(pw), Px(40));
            p0.Controls.AddRange(new Control[] { intro, grid, btnClone, btnDelete, btnUp, btnDown, hint });

            // ---------- Profily
            var p1 = pages[1];
            var pIntro = GridStyle.Text(t, "XML profily Cisca v " + ProfileCatalog.ProfileDir + ". Každý profil môže obsahovať viac pripojení (HostEntry). " +
                "Pripája sa cez názov pripojenia (HostName).", true, 13, false);
            pIntro.Bounds = new Rectangle(Px(20), Px(14), Px(pw), Px(40));
            gProf = GridStyle.Make(t);
            gProf.Bounds = new Rectangle(Px(20), Px(60), Px(pw), Px(330));
            gProf.ReadOnly = true;
            gProf.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            foreach (var hdr in new[] { new KeyValuePair<string, int>("Súbor", 20), new KeyValuePair<string, int>("Pripojenie (HostName)", 26),
                                         new KeyValuePair<string, int>("Server (HostAddress)", 26), new KeyValuePair<string, int>("Protokol", 12),
                                         new KeyValuePair<string, int>("Stav", 16) })
            {
                var c = new DataGridViewTextBoxColumn();
                c.HeaderText = hdr.Key; c.FillWeight = hdr.Value;
                c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
                c.SortMode = DataGridViewColumnSortMode.NotSortable;
                gProf.Columns.Add(c);
            }
            gProf.SelectionChanged += delegate { UpdateProfButtons(); };
            int pby = Px(60 + 330 + 12);
            var btnProfAdd = new FlatButton(t, "+ Pridať XML profil…", true);
            btnProfAdd.Bounds = new Rectangle(Px(20), pby, Px(220), Px(40));
            btnProfAdd.Click += delegate { AddProfile(); };
            btnProfRemove = new FlatButton(t, "Odstrániť", false);
            btnProfRemove.Bounds = new Rectangle(btnProfAdd.Right + Px(10), pby, Px(120), Px(40));
            btnProfRemove.Click += delegate { RemoveProfile(); };
            btnProfView = new FlatButton(t, "Zobraziť XML", false);
            btnProfView.Bounds = new Rectangle(btnProfRemove.Right + Px(10), pby, Px(150), Px(40));
            btnProfView.Click += delegate { ViewProfile(); };
            btnRestart = new FlatButton(t, "Reštartovať službu Cisca", false);
            btnRestart.Bounds = new Rectangle(Px(FW - 20 - 250), pby, Px(250), Px(40));
            btnRestart.Click += delegate { RestartCiscoService(); };
            var pHint = GridStyle.Text(t, "Nový profil sa objaví na karte Pripojenia. Ak ho Cisco nevidí, reštartujte službu Cisca " +
                "(preruší bežiace VPN spojenia). Odstránený profil sa odloží do zálohy v " + Path.Combine(SetupLog.Dir, @"backup\profiles") + ".", true, 12, false);
            pHint.Bounds = new Rectangle(Px(20), pby + Px(52), Px(pw), Px(40));
            p1.Controls.AddRange(new Control[] { pIntro, gProf, btnProfAdd, btnProfRemove, btnProfView, btnRestart, pHint });

            // ---------- Certifikáty
            var p2 = pages[2];
            var lDays = GridStyle.Text(t, "Upozorniť na koniec platnosti", false, 14, false);
            lDays.Bounds = new Rectangle(Px(20), Px(22), Px(250), Px(26));
            cmbDays = new ComboBox();
            cmbDays.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (var d in DayValues) cmbDays.Items.Add(d == 0 ? "neupozorňovať" : d.ToString());
            int dix = Array.IndexOf(DayValues, cfg.CertWarnDays);
            if (dix < 0) { cmbDays.Items.Add(cfg.CertWarnDays.ToString()); dix = cmbDays.Items.Count - 1; }
            cmbDays.SelectedIndex = dix;
            cmbDays.Bounds = new Rectangle(Px(280), Px(20), Px(150), Px(28));
            var lDays2 = GridStyle.Text(t, "dní vopred   (predvolene 30)", true, 13, false);
            lDays2.Bounds = new Rectangle(Px(440), Px(23), Px(300), Px(24));
            var lContact = GridStyle.Text(t, "Kontakt v upozornení", false, 14, false);
            lContact.Bounds = new Rectangle(Px(20), Px(66), Px(250), Px(26));
            txtContact = new TextBox();
            txtContact.Text = cfg.CertContact ?? "";
            txtContact.Bounds = new Rectangle(Px(280), Px(64), Px(420), Px(28));
            var lContact2 = GridStyle.Text(t, "napr. Helpdesk (kl. 1234); prázdne = „IT oddelenie“", true, 12, false);
            lContact2.Bounds = new Rectangle(Px(710), Px(68), Px(380), Px(24));
            var hIss = GridStyle.Text(t, "Sledovať certifikáty od vydavateľov", true, 14, true);
            hIss.Bounds = new Rectangle(Px(20), Px(112), Px(pw), Px(24));
            gIss = GridStyle.Make(t);
            gIss.Bounds = new Rectangle(Px(20), Px(140), Px(pw), Px(230));
            gIss.EditMode = DataGridViewEditMode.EditOnEnter;
            gIss.SelectionMode = DataGridViewSelectionMode.CellSelect;
            var ciW = new DataGridViewCheckBoxColumn(); ciW.HeaderText = "Sledovať"; ciW.Width = Px(90);
            var ciT = new DataGridViewTextBoxColumn(); ciT.HeaderText = "Vydavateľ (názov obsahuje)"; ciT.Width = Px(380);
            var ciF = new DataGridViewTextBoxColumn(); ciF.HeaderText = "Našlo sa na tomto PC (všetci používatelia)"; ciF.ReadOnly = true;
            ciF.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            ciF.DefaultCellStyle.ForeColor = t.Muted;
            gIss.Columns.AddRange(new DataGridViewColumn[] { ciW, ciT, ciF });
            foreach (DataGridViewColumn c in gIss.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;
            foreach (var r in cfg.CertIssuers) gIss.Rows.Add(r.Watch, r.Text, "");
            gIss.CurrentCellDirtyStateChanged += delegate
            {
                if (gIss.IsCurrentCellDirty && gIss.CurrentCell is DataGridViewCheckBoxCell) gIss.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            gIss.CellEndEdit += delegate(object s, DataGridViewCellEventArgs e) { if (e.ColumnIndex == 1) RefreshIssuerFound(); };
            int iby = Px(140 + 230 + 12);
            var btnIssAdd = new FlatButton(t, "+ Pridať vydavateľa…", false);
            btnIssAdd.Bounds = new Rectangle(Px(20), iby, Px(210), Px(40));
            btnIssAdd.Click += delegate { AddIssuer(null); };
            var btnIssPick = new FlatButton(t, "Vybrať z certifikátov na PC…", false);
            btnIssPick.Bounds = new Rectangle(btnIssAdd.Right + Px(10), iby, Px(270), Px(40));
            btnIssPick.Click += delegate { PickIssuer(); };
            var btnIssDel = new FlatButton(t, "Odstrániť", false);
            btnIssDel.Bounds = new Rectangle(btnIssPick.Right + Px(10), iby, Px(120), Px(40));
            btnIssDel.Click += delegate
            {
                if (gIss.CurrentCell == null) return;
                gIss.EndEdit();
                gIss.Rows.RemoveAt(gIss.CurrentCell.RowIndex);
            };
            var iHint = GridStyle.Text(t, "Aplikácia kontroluje osobný certifikát každého používateľa sama (pri štarte, každých 6 h a po prebudení). " +
                "Upozorní len vtedy, ak sa niektoré pripojenie prihlasuje certifikátom a vydavateľ je zaškrtnutý. Bez vydavateľov sa sledujú všetky certifikáty.", true, 12, false);
            iHint.Bounds = new Rectangle(Px(20), iby + Px(52), Px(pw), Px(40));
            p2.Controls.AddRange(new Control[] { lDays, cmbDays, lDays2, lContact, txtContact, lContact2, hIss, gIss, btnIssAdd, btnIssPick, btnIssDel, iHint });

            // ---------- Všeobecné
            var p3 = pages[3];
            var hApp = GridStyle.Text(t, "Aplikácia", true, 14, true);
            hApp.Bounds = new Rectangle(Px(20), Px(16), Px(300), Px(24));
            txtTitle = new TextBox();
            txtTitle.Text = cfg.AppTitle;
            cmbTheme = new ComboBox();
            cmbTheme.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbTheme.Items.AddRange(ThemeNames);
            int tix = 0;
            for (int i = 0; i < ThemeValues.Length; i++)
                if (string.Equals(ThemeValues[i], cfg.Appearance, StringComparison.OrdinalIgnoreCase)) tix = i;
            cmbTheme.SelectedIndex = tix;
            cmbHide = new ComboBox();
            cmbHide.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbHide.Items.AddRange(HideNames);
            int hix = Array.IndexOf(HideValues, cfg.HideAfterSeconds);
            cmbHide.SelectedIndex = hix >= 0 ? hix : 1;
            chkDrop = new CheckBox();
            chkDrop.Text = "otvoriť okno na prihlásenie";
            chkDrop.Checked = cfg.OpenWindowOnDrop;
            chkDrop.ForeColor = t.Text; chkDrop.BackColor = t.WindowBg;
            cmbAutostart = new ComboBox();
            cmbAutostart.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbAutostart.Items.AddRange(AutostartNames);
            autostartInitial = ModeSwitch.AutostartMode;
            cmbAutostart.SelectedIndex = Math.Max(0, Array.IndexOf(AutostartValues, autostartInitial));
            chkBypass = new CheckBox();
            chkBypass.Text = "nesťahovať aktualizácie a profily zo servera";
            bypassInitial = LocalPolicy.Bypass;
            chkBypass.Checked = bypassInitial;
            chkBypass.ForeColor = t.Text; chkBypass.BackColor = t.WindowBg;
            var hCisco = GridStyle.Text(t, "Cisco", true, 14, true);
            hCisco.Bounds = new Rectangle(Px(20), Px(244), Px(300), Px(24));
            txtCli = new TextBox();
            txtCli.Text = cfg.VpncliPath ?? "";
            var btnCli = new FlatButton(t, "Vybrať…", false);
            lblCliFound = GridStyle.Text(t, "", true, 12, false);
            lblCliFound.AutoEllipsis = true;
            cmbTimeout = new ComboBox();
            cmbTimeout.DropDownStyle = ComboBoxStyle.DropDownList;
            foreach (var v in TimeoutValues) cmbTimeout.Items.Add(v + " s");
            int toix = Array.IndexOf(TimeoutValues, cfg.ConnectTimeoutSeconds);
            if (toix < 0) { cmbTimeout.Items.Add(cfg.ConnectTimeoutSeconds + " s"); toix = cmbTimeout.Items.Count - 1; }
            cmbTimeout.SelectedIndex = toix;

            var rows = new[] {
                new object[] { "Nadpis aplikácie", txtTitle, "", 44 },
                new object[] { "Vzhľad aplikácie", cmbTheme, "Svetlý · Tmavý · Podľa Windows (prejaví sa po reštarte aplikácie)", 82 },
                new object[] { "Po pripojení skryť okno", cmbHide, "hneď · o 3 s · o 5 s · neskrývať", 120 },
                new object[] { "Pri prerušení spojenia", chkDrop, "inak len upozornenie v lište", 158 },
                new object[] { "Po prihlásení do Windows", cmbAutostart, "v lište = len ikona pri hodinách, okno po kliknutí", 196 },
                new object[] { "Cisco CLI (vpncli.exe)", txtCli, null, 274 },
                new object[] { "Časový limit pripojenia", cmbTimeout, "", 338 },
                new object[] { "BypassDownloader", chkBypass, "v súbore teraz: " + LocalPolicy.StateText, 376 } };
            var gen = new List<Control> { hApp, hCisco };
            foreach (var r in rows)
            {
                int y = (int)r[3];
                var l = GridStyle.Text(t, (string)r[0], false, 14, false);
                l.Bounds = new Rectangle(Px(20), Px(y + 3), Px(250), Px(26));
                var c = (Control)r[1];
                c.Bounds = new Rectangle(Px(280), Px(y), Px(300), Px(28));
                gen.Add(l); gen.Add(c);
                if (!string.IsNullOrEmpty((string)r[2]))
                {
                    var h = GridStyle.Text(t, (string)r[2], true, 12, false);
                    h.Bounds = new Rectangle(Px(600), Px(y + 5), Px(FW - 620), Px(24));
                    gen.Add(h);
                }
            }
            chkBypass.Width = Px(312);
            btnCli.Bounds = new Rectangle(Px(590), Px(272), Px(110), Px(32));
            btnCli.Click += delegate
            {
                using (var d = new OpenFileDialog())
                {
                    d.Title = "Cisco vpncli.exe";
                    d.Filter = "vpncli.exe|vpncli.exe|Programy (*.exe)|*.exe";
                    if (d.ShowDialog(this) == DialogResult.OK) txtCli.Text = d.FileName;
                }
            };
            lblCliFound.Bounds = new Rectangle(Px(280), Px(306), Px(FW - 300), Px(24));
            lblCliFound.Text = "Prázdne = zistiť automaticky. Teraz sa používa: " + (vpn != null && vpn.CliPath != null ? vpn.CliPath : "nenájdené");
            gen.Add(btnCli); gen.Add(lblCliFound);

            var modeBox = new Panel();
            modeBox.BackColor = t.WindowBg;
            modeBox.Bounds = new Rectangle(Px(20), Px(424), Px(pw), Px(78));
            modeBox.Paint += delegate(object s, PaintEventArgs e)
            {
                Ui.Quality(e.Graphics);
                using (var path = Ui.Round(new RectangleF(0.5f, 0.5f, modeBox.Width - 1.5f, modeBox.Height - 1.5f), 8 * Ui.S))
                using (var pen = new Pen(t.FieldBorder, 1))
                    e.Graphics.DrawPath(pen, path);
            };
            // v9.1: vpravo dve tlačidlá vedľa seba – Kontrola inštalácie a Obnoviť pôvodné Cisco / Prepnúť (karta má len 540 px)
            lblMode = GridStyle.Text(t, "", false, 14, true);
            lblMode.Bounds = new Rectangle(Px(16), Px(12), Px(pw - 16 - 270 - 10 - 210 - 16 - 16), Px(24));
            lblModeSub = GridStyle.Text(t, "", true, 12, false);
            lblModeSub.Bounds = new Rectangle(Px(16), Px(38), Px(pw - 16 - 270 - 10 - 210 - 16 - 16), Px(34));
            btnMode = new FlatButton(t, "", false);
            btnMode.Bounds = new Rectangle(Px(pw - 16 - 270), Px(17), Px(270), Px(44));
            btnMode.Click += delegate { SwitchMode(); };
            var btnCheck = new FlatButton(t, "Kontrola inštalácie…", false);
            btnCheck.Bounds = new Rectangle(Px(pw - 16 - 270 - 10 - 210), Px(17), Px(210), Px(44));
            btnCheck.Click += delegate { RunInstallCheck(); };
            var tipCheck = new ToolTip();
            tipCheck.SetToolTip(btnCheck, "Cisco, profily, okno Cisca, BypassDownloader, autoštart, skratky, certifikáty – zistí a opraví.");
            modeBox.Controls.AddRange(new Control[] { lblMode, lblModeSub, btnCheck, btnMode });
            gen.Add(modeBox);
            UpdateModeUi();

            // v9.1: FiremnaVPN.ini otvára len správca (z ponuky aplikácie vypadlo)
            var lnkIni = new LinkLabel();
            lnkIni.Text = "Otvoriť FiremnaVPN.ini (pre pokročilých – bežne všetko nastavíte v tomto nástroji)";
            lnkIni.LinkArea = new LinkArea(0, "Otvoriť FiremnaVPN.ini".Length);
            lnkIni.Font = Ui.Font(12, false);
            lnkIni.LinkColor = t.Accent;
            lnkIni.ActiveLinkColor = t.Accent;
            lnkIni.ForeColor = t.Muted;
            lnkIni.BackColor = t.WindowBg;
            lnkIni.Bounds = new Rectangle(Px(20), Px(510), Px(pw), Px(22));
            lnkIni.LinkClicked += delegate
            {
                try
                {
                    if (File.Exists(Config.AppIniPath)) Process.Start("notepad.exe", "\"" + Config.AppIniPath + "\"");
                    else MessageBox.Show(this, "Súbor zatiaľ neexistuje – vytvorí sa pri prvom uložení:\r\n" + Config.AppIniPath,
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            gen.Add(lnkIni);
            p3.Controls.AddRange(gen.ToArray());

            // ---------- spodok
            var line = new Panel();
            line.BackColor = t.TableDivider;
            line.Bounds = new Rectangle(0, Px(FH - BOTTOM_H), Px(FW), Math.Max(1, Px(1)));
            lblStatus = GridStyle.Text(t, "", false, 13, false);
            lblStatus.AutoEllipsis = true;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.Bounds = new Rectangle(Px(20), Px(FH - 54), Px(FW - 20 - 20 - 140 - 12 - 120 - 20), Px(40));
            var btnSave = new FlatButton(t, "Uložiť", true);
            btnSave.Bounds = new Rectangle(Px(FW - 20 - 140), Px(FH - 56), Px(140), Px(44));
            btnSave.Click += delegate { DoSave(); };
            var btnCancel = new FlatButton(t, "Zrušiť", false);
            btnCancel.Bounds = new Rectangle(btnSave.Left - Px(12 + 120), btnSave.Top, Px(120), Px(44));
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            CancelButton = btnCancel;

            Controls.Add(tabs);
            foreach (var pg in pages) Controls.Add(pg);
            Controls.AddRange(new Control[] { line, lblStatus, btnCancel, btnSave });
            UpdateButtons();
        }

        void Status(string text, bool ok)
        {
            lblStatus.Text = text;
            lblStatus.ForeColor = ok ? t.OkText : t.ErrText;
        }

        // ---------- režim počítača (karta Všeobecné)

        void UpdateModeUi()
        {
            bool cisco = ModeSwitch.IsCiscoMode;
            lblMode.Text = cisco ? "Na tomto počítači: pôvodné Cisco" : "Na tomto počítači: VPN Pripojenie";
            lblModeSub.Text = cisco
                ? "Spúšťa sa pôvodné okno Cisca. Prepnutím sa znova odstaví a VPN Pripojenie sa spustí po prihlásení."
                : "Okno Cisca je odstavené. Obnovením sa vráti aj jeho autoštart a vypne autoštart VPN Pripojenia.";
            btnMode.Text = cisco ? "Prepnúť na VPN Pripojenie" : "Obnoviť pôvodné Cisco";
        }

        // Kontrola inštalácie z karty Všeobecné; po zatvorení obnoviť, čo mohla zmeniť.
        void RunInstallCheck()
        {
            using (var f = new CheckForm("z nastavení správcu", true)) f.ShowDialog(this);
            UpdateModeUi();
            autostartInitial = ModeSwitch.AutostartMode;
            cmbAutostart.SelectedIndex = Math.Max(0, Array.IndexOf(AutostartValues, autostartInitial));
            bypassInitial = LocalPolicy.Bypass;
            chkBypass.Checked = bypassInitial;
        }

        void SwitchMode()
        {
            bool cisco = ModeSwitch.IsCiscoMode;
            string q = cisco
                ? "Odstaviť pôvodné okno Cisca a znova používať VPN Pripojenie (aj po prihlásení)?"
                : "Obnoviť pôvodné okno Cisco Secure Client (aj jeho spúšťanie po prihlásení) a vypnúť autoštart VPN Pripojenia?\r\n\r\nBežiace VPN Pripojenie sa ukončí, VPN spojenie ostáva.";
            if (MessageBox.Show(this, q, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string r;
            try { r = cisco ? ModeSwitch.ToVpnPripojenie() : ModeSwitch.ToCisco(); }
            catch (Exception ex) { r = "Prepnutie zlyhalo: " + ex.Message; }
            UpdateModeUi();
            MessageBox.Show(this, r, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ---------- Pripojenia

        void SetState(int row, string state)
        {
            var cell = grid.Rows[row].Cells[C_STATE];
            string prev = cell.Tag as string;
            if (state == "changed" && (prev == "missing" || prev == "clone")) return;
            cell.Tag = state;
            switch (state)
            {
                case "ok": cell.Value = "nastavené"; cell.Style.ForeColor = t.OkText; break;
                case "new": cell.Value = "nové – skontrolujte"; cell.Style.ForeColor = Warn; break;
                case "missing": cell.Value = "chýba v Cisco"; cell.Style.ForeColor = t.DisabledText; break;
                case "clone": cell.Value = "nový klon – uložte"; cell.Style.ForeColor = t.Accent; break;
                default: cell.Value = "zmenené – uložte"; cell.Style.ForeColor = t.Accent; break;
            }
            foreach (DataGridViewCell c in grid.Rows[row].Cells)
                if (c.ColumnIndex != C_STATE && c.ColumnIndex != C_XML)
                    c.Style.ForeColor = state == "missing" ? t.DisabledText : Color.Empty;
        }

        // 2FA má zmysel len pri prihlásení heslom.
        void Lock2fa(int row)
        {
            int bi = Array.IndexOf(BaseNames, Convert.ToString(grid.Rows[row].Cells[C_AUTH].Value));
            var cell = grid.Rows[row].Cells[C_2FA];
            bool allowed = bi == 0 || bi == 1;
            if (!allowed && true.Equals(cell.Value)) cell.Value = false;
            cell.ReadOnly = !allowed;
            grid.InvalidateCell(cell);
        }

        int CurrentRow { get { return grid.CurrentCell != null ? grid.CurrentCell.RowIndex : -1; } }

        bool CanDelete(int row)
        {
            if (row < 0) return false;
            if ((string)grid.Rows[row].Cells[C_STATE].Tag == "missing") return true;
            string host = Convert.ToString(grid.Rows[row].Cells[C_CISCO].Value);
            int same = 0;
            for (int i = 0; i < grid.Rows.Count; i++)
                if (string.Equals(Convert.ToString(grid.Rows[i].Cells[C_CISCO].Value), host, StringComparison.OrdinalIgnoreCase)) same++;
            return same > 1;   // posledná položka pripojenia z Cisca sa dá len skryť
        }

        void UpdateButtons()
        {
            int r = CurrentRow;
            btnClone.Enabled = r >= 0;
            btnDelete.Enabled = CanDelete(r);
            btnUp.Enabled = r > 0;
            btnDown.Enabled = r >= 0 && r < grid.Rows.Count - 1;
        }

        string UniqueName(string baseName)
        {
            var m = Regex.Match(baseName, @"^(.*?)\s*\((\d+)\)$");
            string stem = m.Success ? m.Groups[1].Value : baseName;
            for (int n = 2; ; n++)
            {
                string cand = stem + " (" + n + ")";
                bool exists = false;
                foreach (DataGridViewRow r in grid.Rows) if (Convert.ToString(r.Cells[C_NAME].Value) == cand) exists = true;
                if (!exists) return cand;
            }
        }

        void CloneRow()
        {
            int r = CurrentRow;
            if (r < 0) return;
            grid.EndEdit();
            var src = grid.Rows[r];
            var vals = new object[grid.Columns.Count];
            for (int i = 0; i < vals.Length; i++) vals[i] = src.Cells[i].Value;
            vals[C_DEF] = false;
            vals[C_NAME] = UniqueName(Convert.ToString(src.Cells[C_NAME].Value));
            loading = true;
            grid.Rows.Insert(r + 1, vals);
            loading = false;
            SetState(r + 1, "clone");
            Lock2fa(r + 1);
            grid.CurrentCell = grid.Rows[r + 1].Cells[C_NAME];
            grid.BeginEdit(true);
            UpdateButtons();
        }

        void DeleteRow()
        {
            int r = CurrentRow;
            if (!CanDelete(r)) return;
            grid.EndEdit();
            grid.Rows.RemoveAt(r);
            UpdateButtons();
        }

        void MoveRow(int dir)
        {
            int r = CurrentRow;
            int to = r + dir;
            if (r < 0 || to < 0 || to >= grid.Rows.Count) return;
            grid.EndEdit();
            var row = grid.Rows[r];
            var vals = new object[grid.Columns.Count];
            var tags = new object[grid.Columns.Count];
            for (int i = 0; i < vals.Length; i++) { vals[i] = row.Cells[i].Value; tags[i] = row.Cells[i].Tag; }
            loading = true;
            grid.Rows.RemoveAt(r);
            grid.Rows.Insert(to, vals);
            loading = false;
            string st = tags[C_STATE] as string;
            SetState(to, st == "missing" || st == "new" || st == "clone" ? st : "changed");
            Lock2fa(to);
            grid.CurrentCell = grid.Rows[to].Cells[C_NAME];
            UpdateButtons();
        }

        // Po zmene XML profilov: nové pripojenia pribudnú ako „nové“, zmiznuté sa označia „chýba v Cisco“.
        void RefreshHosts()
        {
            try { hosts = ProfileCatalog.LoadHosts(vpn); } catch { return; }
            grid.EndEdit();
            foreach (var h in hosts) if (!colCisco.Items.Contains(h.HostName)) colCisco.Items.Add(h.HostName);
            loading = true;
            for (int i = 0; i < grid.Rows.Count; i++)
            {
                var r = grid.Rows[i];
                var h = HostOf(Convert.ToString(r.Cells[C_CISCO].Value));
                r.Cells[C_XML].Value = h != null ? (h.File ?? "") : "";
                string st = r.Cells[C_STATE].Tag as string;
                if (h == null && st != "missing") SetState(i, "missing");
                else if (h != null && st == "missing") SetState(i, "new");
            }
            int n = 0;
            foreach (var h in hosts)
            {
                n++;
                bool present = false;
                foreach (DataGridViewRow r in grid.Rows)
                    if (string.Equals(Convert.ToString(r.Cells[C_CISCO].Value), h.HostName, StringComparison.OrdinalIgnoreCase)) present = true;
                if (present) continue;
                var auth = h.Guess.HasValue ? h.Guess.Value : cfg.DefaultAuth;
                int bi; bool fa;
                Split(auth, out bi, out fa);
                string name = "Pripojenie " + n;
                foreach (DataGridViewRow r in grid.Rows) if (Convert.ToString(r.Cells[C_NAME].Value) == name) name = UniqueName(name);
                int row = grid.Rows.Add(false, name, h.HostName, h.File ?? "", BaseNames[bi], fa, "", false, "");
                SetState(row, "new");
                Lock2fa(row);
            }
            loading = false;
            UpdateButtons();
        }

        // ---------- Profily

        void LoadProfilesTab()
        {
            try { xmlEntries = ProfileCatalog.ListXml(); } catch { xmlEntries = new List<XmlProfileEntry>(); }
            gProf.Rows.Clear();
            foreach (var e in xmlEntries)
            {
                int r = gProf.Rows.Add(e.File, e.HostName, e.Address ?? "", e.Protocol ?? "", e.State);
                gProf.Rows[r].Cells[4].Style.ForeColor = e.Ok ? t.OkText : t.ErrText;
                gProf.Rows[r].Cells[4].Style.Font = Ui.Font(13, true);
            }
            if (xmlEntries.Count == 0)
            {
                int r = gProf.Rows.Add("Žiadny XML profil – pridajte ho tlačidlom nižšie", "", "", "", "");
                gProf.Rows[r].DefaultCellStyle.ForeColor = t.Muted;
            }
            UpdateProfButtons();
        }

        XmlProfileEntry CurrentProfile
        {
            get
            {
                if (gProf.CurrentRow == null) return null;
                int i = gProf.CurrentRow.Index;
                return i >= 0 && i < xmlEntries.Count ? xmlEntries[i] : null;
            }
        }

        void UpdateProfButtons()
        {
            if (btnProfRemove == null) return;
            btnProfRemove.Enabled = btnProfView.Enabled = CurrentProfile != null;
        }

        static string ProfileBackupDir { get { return Path.Combine(SetupLog.Dir, @"backup\profiles"); } }

        void AddProfile()
        {
            string src;
            using (var d = new OpenFileDialog())
            {
                d.Title = "XML profil Cisco Secure Client";
                d.Filter = "XML profil (*.xml)|*.xml";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                src = d.FileName;
            }
            int hostsIn = 0;
            try
            {
                var doc = new XmlDocument();
                doc.Load(src);
                if (doc.DocumentElement == null || doc.DocumentElement.LocalName != "AnyConnectProfile")
                    throw new InvalidOperationException("Súbor nie je VPN profil Cisca (chýba AnyConnectProfile).");
                hostsIn = doc.GetElementsByTagName("HostEntry").Count;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Profil sa nedá pridať:\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string dir = ProfileCatalog.ProfileDir;
            string dest = Path.Combine(dir, Path.GetFileName(src));
            if (string.Equals(Path.GetFullPath(src), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
            {
                Status("Tento profil už je v priečinku Cisca.", true);
                return;
            }
            try
            {
                Directory.CreateDirectory(dir);
                if (File.Exists(dest))
                {
                    if (MessageBox.Show(this, "Profil " + Path.GetFileName(dest) + " už existuje. Nahradiť ho? Pôvodný sa odloží do zálohy.",
                            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    Backup(dest);
                }
                File.Copy(src, dest, true);
                SetupLog.Write("Profily: pridaný " + dest);
                ProfilesChanged = true;
                LoadProfilesTab();
                RefreshHosts();
                Status("Profil " + Path.GetFileName(dest) + " je pridaný (" + hostsIn + (hostsIn == 1 ? " pripojenie" : (hostsIn >= 2 && hostsIn <= 4 ? " pripojenia" : " pripojení")) +
                       "). Skontrolujte kartu Pripojenia a uložte.", true);
            }
            catch (Exception ex) { Status("Profil sa nepodarilo pridať: " + ex.Message, false); }
        }

        static void Backup(string file)
        {
            Directory.CreateDirectory(ProfileBackupDir);
            string b = Path.Combine(ProfileBackupDir, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "_" + Path.GetFileName(file));
            File.Copy(file, b, true);
        }

        void RemoveProfile()
        {
            var e = CurrentProfile;
            if (e == null) return;
            if (MessageBox.Show(this, "Odstrániť XML profil " + e.File + "?\r\n\r\nPripojenia z neho zmiznú z aplikácie aj z Cisca. " +
                    "Súbor sa odloží do zálohy:\r\n" + ProfileBackupDir, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try
            {
                Backup(e.FullPath);
                File.Delete(e.FullPath);
                SetupLog.Write("Profily: odstránený " + e.FullPath);
                ProfilesChanged = true;
                LoadProfilesTab();
                RefreshHosts();
                Status("Profil " + e.File + " je odstránený (záloha v " + ProfileBackupDir + ").", true);
            }
            catch (Exception ex) { Status("Profil sa nepodarilo odstrániť: " + ex.Message, false); }
        }

        void ViewProfile()
        {
            var e = CurrentProfile;
            if (e == null) return;
            try
            {
                string tmp = Path.Combine(Path.GetTempPath(), "VPN-profil-" + e.File);
                if (File.Exists(tmp)) File.SetAttributes(tmp, FileAttributes.Normal);
                File.Copy(e.FullPath, tmp, true);
                File.SetAttributes(tmp, FileAttributes.ReadOnly);
                Process.Start("notepad.exe", "\"" + tmp + "\"");
            }
            catch (Exception ex) { Status("Profil sa nedá zobraziť: " + ex.Message, false); }
        }

        void RestartCiscoService()
        {
            if (MessageBox.Show(this, "Reštartovať službu Cisca (VPN Agent)?\r\n\r\nBežiace VPN spojenia na tomto počítači sa prerušia.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            btnRestart.Enabled = false;
            btnRestart.Busy = true;
            Status("Reštartujem službu Cisca…", true);
            var th = new Thread(delegate()
            {
                string err = CiscoService.Restart();
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        btnRestart.Busy = false;
                        btnRestart.Enabled = true;
                        if (err == null) { RefreshHosts(); LoadProfilesTab(); Status("Služba Cisca je reštartovaná.", true); }
                        else Status("Reštart služby zlyhal: " + err, false);
                    });
                }
                catch (InvalidOperationException) { }
            });
            th.IsBackground = true;
            th.Start();
        }

        // ---------- Certifikáty

        void RefreshIssuerFound()
        {
            if (pcCerts == null)
            {
                try { pcCerts = CertStore.ListPersonalAllUsers(); } catch { pcCerts = new List<CertInfo>(); }
            }
            foreach (DataGridViewRow r in gIss.Rows)
            {
                var rule = new IssuerRule(Convert.ToString(r.Cells[1].Value ?? "").Trim(), true);
                var found = new List<CertInfo>();
                foreach (var c in pcCerts) if (CertStore.Matches(c, rule)) found.Add(c);
                string v;
                if (rule.Text.Length == 0) v = "";
                else if (found.Count == 0) v = "nič";
                else if (found.Count == 1) v = found[0].Subject + " · do " + found[0].ValidTo + " · účet " + found[0].Account;
                else
                {
                    var latest = found[0];
                    var accs = new List<string>();
                    foreach (var c in found)
                    {
                        if (c.NotAfter > latest.NotAfter) latest = c;
                        if (!accs.Contains(c.Account)) accs.Add(c.Account);
                    }
                    v = found.Count + (found.Count < 5 ? " certifikáty" : " certifikátov") + " (účty: " + string.Join(", ", accs.ToArray()) +
                        "), najneskôr do " + latest.ValidTo;
                }
                r.Cells[2].Value = v;
            }
        }

        void AddIssuer(string text)
        {
            gIss.EndEdit();
            int r = gIss.Rows.Add(true, text ?? "", "");
            gIss.CurrentCell = gIss.Rows[r].Cells[1];
            if (text == null) gIss.BeginEdit(true);
            else RefreshIssuerFound();
        }

        void PickIssuer()
        {
            if (pcCerts == null) RefreshIssuerFound();
            var names = new List<string>();
            foreach (var c in pcCerts) if (c.Issuer.Length > 0 && !names.Contains(c.Issuer)) names.Add(c.Issuer);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            using (var d = new IssuerPicker(t, names))
                if (d.ShowDialog(this) == DialogResult.OK && d.Selected != null) AddIssuer(d.Selected);
        }

        // ---------- uloženie

        void DoSave()
        {
            grid.EndEdit();
            gIss.EndEdit();
            var list = new List<VpnProfile>();
            bool anyDefault = false;
            for (int i = 0; i < grid.Rows.Count; i++)
            {
                var r = grid.Rows[i];
                var p = new VpnProfile();
                p.HostName = Convert.ToString(r.Cells[C_CISCO].Value ?? "").Trim();
                if (p.HostName.Length == 0) continue;
                string name = Convert.ToString(r.Cells[C_NAME].Value ?? "").Trim();
                p.Name = name.Length > 0 ? name : p.HostName;
                int bi = Array.IndexOf(BaseNames, Convert.ToString(r.Cells[C_AUTH].Value));
                p.Auth = Join(bi < 0 ? 0 : bi, true.Equals(r.Cells[C_2FA].Value));
                p.PresetUser = Convert.ToString(r.Cells[C_USER].Value ?? "").Trim();
                p.Hidden = true.Equals(r.Cells[C_HIDE].Value);
                p.IsDefault = !anyDefault && true.Equals(r.Cells[C_DEF].Value);
                if (p.IsDefault) anyDefault = true;
                list.Add(p);
            }
            // rovnaké názvy by sa v roletke nedali rozlíšiť
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                    if (string.Equals(list[i].Name, list[j].Name, StringComparison.OrdinalIgnoreCase))
                    {
                        tabs.SelectedIndex = 0;
                        MessageBox.Show(this, "Dve položky majú rovnaký názov „" + list[i].Name + "“. Premenujte jednu z nich.",
                            Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
            string cli = txtCli.Text.Trim();
            if (cli.Length > 0 && !File.Exists(Environment.ExpandEnvironmentVariables(cli)))
            {
                tabs.SelectedIndex = 3;
                MessageBox.Show(this, "Súbor vpncli.exe sa na zadanej ceste nenašiel:\r\n" + cli + "\r\n\r\nNechajte pole prázdne, aby sa zistil automaticky.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (txtTitle.Text.Trim().Length > 0) cfg.AppTitle = txtTitle.Text.Trim();
            if (cmbHide.SelectedIndex >= 0) cfg.HideAfterSeconds = HideValues[cmbHide.SelectedIndex];
            if (cmbTheme.SelectedIndex >= 0) cfg.Appearance = ThemeValues[cmbTheme.SelectedIndex];
            cfg.OpenWindowOnDrop = chkDrop.Checked;
            cfg.VpncliPath = cli;
            int to;
            if (int.TryParse(Convert.ToString(cmbTimeout.SelectedItem ?? "").Replace(" s", ""), out to) && to >= 10) cfg.ConnectTimeoutSeconds = to;
            int dd;
            string ds = Convert.ToString(cmbDays.SelectedItem ?? "");
            cfg.CertWarnDays = int.TryParse(ds, out dd) ? dd : 0;
            cfg.CertContact = txtContact.Text.Trim();
            var iss = new List<IssuerRule>();
            foreach (DataGridViewRow r in gIss.Rows)
            {
                string txt = Convert.ToString(r.Cells[1].Value ?? "").Trim();
                if (txt.Length > 0) iss.Add(new IssuerRule(txt, true.Equals(r.Cells[0].Value)));
            }
            cfg.CertIssuers = iss;
            try
            {
                cfg.Save(list);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Nastavenia sa nepodarilo uložiť:\r\n" + ex.Message, Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            ApplySystemSettings();
            DialogResult = DialogResult.OK;
            Close();
        }

        // Autoštart a lokálna politika Cisca – mení sa len pri zmene (v8).
        void ApplySystemSettings()
        {
            string auto = cmbAutostart.SelectedIndex >= 0 ? AutostartValues[cmbAutostart.SelectedIndex] : autostartInitial;
            if (auto != autostartInitial && !ModeSwitch.IsCiscoMode)
            {
                try { ModeSwitch.SetAutostart(auto); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Autoštart sa nepodarilo zmeniť:\r\n" + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            if (chkBypass.Checked == bypassInitial) return;
            bool changed;
            try { LocalPolicy.SetBypass(chkBypass.Checked, out changed); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Lokálnu politiku Cisca (BypassDownloader) sa nepodarilo zmeniť:\r\n" + ex.Message, Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!changed) return;
            if (MessageBox.Show(this, "BypassDownloader je " + (chkBypass.Checked ? "zapnuté" : "vypnuté") + ". Zmena sa prejaví po reštarte služby Cisca.\r\n\r\n" +
                    "Reštartovať službu teraz? Bežiace VPN spojenia na tomto počítači sa prerušia.\r\n(Inak sa zmena prejaví po reštarte PC.)",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor;
            string err = CiscoService.Restart();
            Cursor = Cursors.Default;
            if (err != null)
                MessageBox.Show(this, "Reštart služby Cisca zlyhal: " + err + "\r\nZmena sa prejaví po reštarte PC.", Text,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ================================================================== zoznam riadkov so štítkom (kontrola inštalácie)

    enum RowKind { Pending, Keep, Install, Change, Error, Info }

    class SetupRow
    {
        public string Title, Detail, Tag;
        public RowKind Kind = RowKind.Pending;
        public SetupRow(string title) { Title = title; Detail = "Zisťujem…"; Tag = "…"; }
    }

    // Zoznam „Čo sa urobí“ – riadky s názvom, popisom a štítkom vpravo.
    class SetupRows : Control
    {
        readonly Theme t;
        public readonly List<SetupRow> Rows = new List<SetupRow>();
        public int RowH = 58;

        public SetupRows(Theme theme)
        {
            t = theme;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = t.WindowBg;
            AccessibleRole = AccessibleRole.List;
        }

        public int PreferredHeight { get { return Ui.Px(RowH * Rows.Count) + 2; } }

        public void Changed()
        {
            var sb = new StringBuilder();
            foreach (var r in Rows) sb.Append(r.Title + ": " + r.Tag + ". ");
            AccessibleName = sb.ToString();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.Quality(g);
            float S = Ui.S;
            using (var wb = new SolidBrush(t.WindowBg)) g.FillRectangle(wb, ClientRectangle);
            using (var p = Ui.Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), 8 * S))
            using (var pen = new Pen(t.FieldBorder, 1))
                g.DrawPath(pen, p);
            float rh = RowH * S;
            using (var fT = Ui.Font(14, true))
            using (var fD = Ui.Font(12, false))
            using (var fTag = Ui.Font(11, true))
            using (var div = new Pen(t.TableDivider, 1))
            using (var cT = new SolidBrush(t.Text))
            using (var cD = new SolidBrush(t.Muted))
            {
                for (int i = 0; i < Rows.Count; i++)
                {
                    var r = Rows[i];
                    float y = i * rh;
                    if (i > 0) g.DrawLine(div, 1, y, Width - 2, y);
                    if (r.Kind == RowKind.Change)
                        using (var hb = new SolidBrush(Color.FromArgb(0xFF, 0xFB, 0xF0))) g.FillRectangle(hb, 1, y + 1, Width - 2, rh - 1);

                    Color bg, fg;
                    switch (r.Kind)
                    {
                        case RowKind.Install: bg = Color.FromArgb(0xEB, 0xF3, 0xFC); fg = Color.FromArgb(0x0C, 0x3B, 0x5E); break;
                        case RowKind.Change: bg = Color.FromArgb(0xFC, 0xEB, 0xC4); fg = Color.FromArgb(0x6B, 0x47, 0x00); break;
                        case RowKind.Error: bg = t.ErrBg; fg = t.ErrText; break;
                        case RowKind.Info: bg = t.OkBg; fg = t.OkText; break;
                        default: bg = Color.FromArgb(0xED, 0xED, 0xED); fg = Color.FromArgb(0x3D, 0x3D, 0x3D); break;
                    }
                    SizeF ts = g.MeasureString(r.Tag ?? "", fTag);
                    var tagR = new RectangleF(Width - 14 * S - ts.Width - 16 * S, y + (rh - 22 * S) / 2f, ts.Width + 16 * S, 22 * S);
                    using (var tp = Ui.Round(tagR, 11 * S))
                    using (var tb = new SolidBrush(bg))
                        g.FillPath(tb, tp);
                    using (var tf = new SolidBrush(fg))
                        g.DrawString(r.Tag ?? "", fTag, tf, tagR.X + 8 * S, tagR.Y + (tagR.Height - ts.Height) / 2f);

                    float textW = tagR.X - 14 * S - 10 * S;
                    var fmt = new StringFormat(StringFormatFlags.NoWrap);
                    fmt.Trimming = StringTrimming.EllipsisCharacter;
                    float ty = y + (RowH - 42) / 2f * S;
                    g.DrawString(r.Title, fT, cT, new RectangleF(12 * S, ty, textW, 22 * S), fmt);
                    using (var eb = new SolidBrush(t.ErrText))
                        g.DrawString(r.Detail ?? "", fD, r.Kind == RowKind.Error ? eb : cD,
                            new RectangleF(12 * S, ty + 21 * S, textW, 20 * S), fmt);
                }
            }
        }
    }

    // ================================================================== inštalácia a kontrola inštalácie (v9)

    // Cesty a údaje inštalácie. Inštaluje len Inno Setup (vlastný VPN-Pripojenie-Setup.exe sa vo v9 zrušil).
    static class InstallInfo
    {
        public const string OldUninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\VPNPripojenie";   // starý vlastný inštalátor
        public const string InnoUninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6F2C1E0B-5D3A-4C8E-9B47-1A2F3C4D5E60}_is1";
        public const string AppKey = @"SOFTWARE\FiremnaVPN";
        public static string Version { get { var v = Assembly.GetExecutingAssembly().GetName().Version; return v.Major + "." + v.Minor; } }
        public static string InstallDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VPN Pripojenie"); }
        }
        public static string AppExe { get { return Path.Combine(InstallDir, "FiremnaVPN.exe"); } }
        public static string SettingsExe { get { return Path.Combine(InstallDir, "FiremnaVPN-Nastavenia.exe"); } }
        public static string IniPath { get { return Path.Combine(InstallDir, "FiremnaVPN.ini"); } }
        public static string OldSetupCopy { get { return Path.Combine(InstallDir, "VPN-Pripojenie-Setup.exe"); } }
        public static string StartMenuDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "VPN Pripojenie"); } }

        // Želaný stav, ktorý zapisuje inštalátor a nástroj správcu (HKLM\SOFTWARE\FiremnaVPN).
        public static string ReadValue(string name)
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = b.OpenSubKey(AppKey))
                    return k != null ? Convert.ToString(k.GetValue(name)) : null;
            }
            catch { return null; }
        }

        public static void WriteValue(string name, object value)
        {
            try
            {
                using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = b.CreateSubKey(AppKey))
                    k.SetValue(name, value);
            }
            catch (Exception ex) { SetupLog.Write("Zápis " + name + ": " + ex.Message); }
        }

        // Želané BypassDownloader: predvolene áno (rozhodnutie v8), správca ho môže vypnúť.
        public static bool WantBypass
        {
            get { string v = ReadValue("BypassDownloader"); return string.IsNullOrEmpty(v) || v != "0"; }
        }

        // Želaný autoštart: lista | okno | nie, predvolene lista.
        public static string WantAutostart
        {
            get
            {
                string v = (ReadValue("Autostart") ?? "").Trim().ToLowerInvariant();
                return v == "okno" || v == "nie" ? v : "lista";
            }
        }

        public static bool UninstallKeyExists(string key)
        {
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var k = b.OpenSubKey(key))
                        if (k != null) return true;
                }
                catch { }
            }
            return false;
        }

        public static string FileVersion(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var v = FileVersionInfo.GetVersionInfo(path);
                return v.FileMajorPart + "." + v.FileMinorPart;
            }
            catch { return "?"; }
        }

        public static string CiscoServiceName;   // nájdená služba (csc_vpnagent / vpnagent)

        // Stav služby Cisca: null = služba sa nenašla.
        public static ServiceControllerStatus? CiscoServiceStatus()
        {
            try
            {
                foreach (var s in ServiceController.GetServices())
                {
                    using (s)
                    {
                        if (string.Equals(s.ServiceName, "csc_vpnagent", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(s.ServiceName, "vpnagent", StringComparison.OrdinalIgnoreCase))
                        {
                            CiscoServiceName = s.ServiceName;
                            return s.Status;
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        public static string StartCiscoService()
        {
            try
            {
                if (CiscoServiceStatus() == null) return "služba Cisco VPN Agent sa nenašla";
                using (var sc = new ServiceController(CiscoServiceName))
                {
                    if (sc.Status != ServiceControllerStatus.Running)
                    {
                        sc.Start();
                        sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
                    }
                }
                SetupLog.Write("Služba Cisca spustená.");
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }
    }

    // v9.2: Balík nasadenia – čo inštalátor priniesol (kópia v C:\ProgramData\FiremnaVPN\balik):
    //   balik.ini (Verzia, CiscoVerzia), profily\*.xml, ca\*.cer|*.crt|*.pem.
    // Apply() doplní profily do priečinka Cisca (iný súbor s rovnakým menom zálohuje) a CA do úložiska počítača.
    // Kontrola inštalácie z toho vie, či na PC všetko z balíka ostalo, a vie to aj opraviť.
    static class DeployPackage
    {
        public static readonly string Dir = Path.Combine(SetupLog.Dir, "balik");
        public static string IniPath { get { return Path.Combine(Dir, "balik.ini"); } }

        public static bool Exists { get { return File.Exists(IniPath); } }

        public static string Value(string key)
        {
            try
            {
                foreach (var raw in File.ReadAllLines(IniPath, Encoding.UTF8))
                {
                    string l = raw.Trim();
                    int i = l.IndexOf('=');
                    if (i > 0 && string.Equals(l.Substring(0, i).Trim(), key, StringComparison.OrdinalIgnoreCase))
                        return l.Substring(i + 1).Trim();
                }
            }
            catch { }
            return "";
        }

        public static string Version { get { return Value("Verzia"); } }
        public static string CiscoVersion { get { return Value("CiscoVerzia"); } }

        public static string[] Profiles()
        {
            string d = Path.Combine(Dir, "profily");
            try { if (Directory.Exists(d)) { var f = Directory.GetFiles(d, "*.xml"); Array.Sort(f, StringComparer.OrdinalIgnoreCase); return f; } } catch { }
            return new string[0];
        }

        public static string[] Cas()
        {
            var l = new List<string>();
            string d = Path.Combine(Dir, "ca");
            try
            {
                if (Directory.Exists(d))
                    foreach (var f in Directory.GetFiles(d))
                    {
                        string e = Path.GetExtension(f).ToLowerInvariant();
                        if (e == ".cer" || e == ".crt" || e == ".pem" || e == ".der") l.Add(f);
                    }
            }
            catch { }
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l.ToArray();
        }

        static bool SameFile(string a, string b)
        {
            try
            {
                if (!File.Exists(a) || !File.Exists(b)) return false;
                var x = File.ReadAllBytes(a); var y = File.ReadAllBytes(b);
                if (x.Length != y.Length) return false;
                for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
                return true;
            }
            catch { return false; }
        }

        // Profily z balíka, ktoré v priečinku Cisca chýbajú alebo sa líšia.
        public static List<string> MissingProfiles()
        {
            var l = new List<string>();
            foreach (var f in Profiles())
                if (!SameFile(f, Path.Combine(ProfileCatalog.ProfileDir, Path.GetFileName(f)))) l.Add(Path.GetFileName(f));
            return l;
        }

        static bool IsRoot(X509Certificate2 c) { return string.Equals(c.Subject, c.Issuer, StringComparison.OrdinalIgnoreCase); }

        static bool InMachineStore(X509Certificate2 c)
        {
            var st = new X509Store(IsRoot(c) ? StoreName.Root : StoreName.CertificateAuthority, StoreLocation.LocalMachine);
            try { st.Open(OpenFlags.ReadOnly); return st.Certificates.Find(X509FindType.FindByThumbprint, c.Thumbprint, false).Count > 0; }
            catch { return false; }
            finally { st.Close(); }
        }

        static string CaName(X509Certificate2 c)
        {
            string n = c.GetNameInfo(X509NameType.SimpleName, false);
            return string.IsNullOrEmpty(n) ? c.Subject : n;
        }

        // CA z balíka, ktoré v úložisku počítača chýbajú (názvy). Nečitateľný súbor sa ohlási tiež.
        public static List<string> MissingCas()
        {
            var l = new List<string>();
            foreach (var f in Cas())
            {
                try
                {
                    var c = new X509Certificate2(f);
                    if (!InMachineStore(c)) l.Add(CaName(c));
                }
                catch { l.Add(Path.GetFileName(f) + " (nečitateľný)"); }
            }
            return l;
        }

        // 1 = a novšia, 0 = rovnaká, -1 = a staršia; null = nedá sa porovnať
        public static int? CompareVersions(string a, string b)
        {
            System.Version va, vb;
            try { va = new System.Version(a.Trim()); vb = new System.Version(b.Trim()); } catch { return null; }
            return va.CompareTo(vb) > 0 ? 1 : (va.CompareTo(vb) < 0 ? -1 : 0);
        }

        public class Result { public List<string> Lines = new List<string>(); public int Errors; public bool ProfilesChanged; }

        public static Result Apply(bool restartIfChanged)
        {
            var r = new Result();
            if (!Exists) { r.Lines.Add("Balík nasadenia sa na tomto PC nenašiel (" + Dir + ")."); return r; }
            r.Lines.Add("Balík nasadenia " + Version);

            // 1. XML profily
            string target = ProfileCatalog.ProfileDir;
            string backup = Path.Combine(SetupLog.Dir, @"backup\profily-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            int added = 0, updated = 0, same = 0;
            foreach (var f in Profiles())
            {
                string name = Path.GetFileName(f), dst = Path.Combine(target, name);
                try
                {
                    if (SameFile(f, dst)) { same++; continue; }
                    Directory.CreateDirectory(target);
                    if (File.Exists(dst))
                    {
                        Directory.CreateDirectory(backup);
                        File.Copy(dst, Path.Combine(backup, name), true);
                        updated++;
                    }
                    else added++;
                    File.Copy(f, dst, true);
                    r.ProfilesChanged = true;
                    SetupLog.Write("Balík: profil " + name + " → " + target);
                }
                catch (Exception ex) { r.Errors++; r.Lines.Add("Profil " + name + ": " + ex.Message); SetupLog.Write("Balík: profil " + name + ": " + ex); }
            }
            if (Profiles().Length > 0)
                r.Lines.Add("XML profily: pridané " + added + ", aktualizované " + updated + ", bez zmeny " + same +
                            (updated > 0 ? " (pôvodné v " + backup + ")" : ""));

            // 2. Firemné CA – pre všetkých používateľov
            int caAdded = 0, caSame = 0;
            foreach (var f in Cas())
            {
                try
                {
                    var c = new X509Certificate2(f);
                    if (InMachineStore(c)) { caSame++; continue; }
                    var st = new X509Store(IsRoot(c) ? StoreName.Root : StoreName.CertificateAuthority, StoreLocation.LocalMachine);
                    try { st.Open(OpenFlags.ReadWrite); st.Add(c); } finally { st.Close(); }
                    caAdded++;
                    SetupLog.Write("Balík: CA " + CaName(c) + " (" + c.Thumbprint + ") → LocalMachine\\" + (IsRoot(c) ? "Root" : "CA"));
                }
                catch (Exception ex) { r.Errors++; r.Lines.Add("CA " + Path.GetFileName(f) + ": " + ex.Message); SetupLog.Write("Balík: CA " + f + ": " + ex); }
            }
            if (Cas().Length > 0) r.Lines.Add("Firemné CA: pridané " + caAdded + ", už boli " + caSame);

            // 3. Nový alebo zmenený profil Cisco načíta spoľahlivo až po reštarte služby
            if (r.ProfilesChanged && restartIfChanged)
            {
                string e = CiscoService.Restart();
                r.Lines.Add(e == null ? "Služba Cisca je reštartovaná (načíta nové profily)." : "Reštart služby Cisca zlyhal: " + e);
            }
            SetupLog.Write("Balík nasadenia " + Version + ": " + string.Join(" · ", r.Lines.ToArray()));
            return r;
        }

        // Riadok kontroly inštalácie (len ak bol nainštalovaný balík s Ciscom, profilmi alebo CA).
        public static CheckItem Check(VpnClient vpn)
        {
            var c = new CheckItem("Balík nasadenia");
            var parts = new List<string>();
            string want = CiscoVersion, have = vpn.CliPath != null ? vpn.CiscoVersion : "";
            bool ciscoOld = false;
            if (want.Length > 0 && have.Length > 0)
            {
                var cmp = CompareVersions(have, want);
                if (cmp.HasValue && cmp.Value < 0) { ciscoOld = true; parts.Add("Cisco " + have + " je staršie ako v balíku (" + want + ")"); }
            }
            var mp = MissingProfiles();
            var mc = MissingCas();
            if (mp.Count > 0) parts.Add((mp.Count == 1 ? "chýba alebo sa líši profil " : "chýbajú alebo sa líšia profily ") + string.Join(", ", mp.ToArray()));
            if (mc.Count > 0) parts.Add((mc.Count == 1 ? "chýba CA " : "chýbajú CA ") + string.Join(", ", mc.ToArray()));

            if (parts.Count == 0)
            {
                c.State = CheckState.Ok; c.Tag = "V poriadku";
                c.Detail = Version + ": " + (want.Length > 0 ? "Cisco " + want + ", " : "") + Profiles().Length + " XML, " + Cas().Length + " CA – všetko na mieste";
                return c;
            }
            c.Detail = string.Join("; ", parts.ToArray());
            if (mp.Count + mc.Count > 0)
            {
                c.State = CheckState.Error; c.Tag = "Doplní sa";
                c.RestartsService = mp.Count > 0;
                c.Fix = delegate
                {
                    var r = Apply(true);
                    return string.Join(" ", r.Lines.ToArray()) + (ciscoOld ? " Cisco aktualizuje len inštalátor balíka." : "");
                };
                if (ciscoOld) c.Detail += " – Cisco: spustite inštalátor balíka znova";
            }
            else { c.State = CheckState.Warn; c.Tag = "Inštalátor"; c.Detail += " – spustite inštalátor balíka znova"; }
            return c;
        }
    }

    enum CheckState { Ok, Warn, Error, Info }

    class CheckItem
    {
        public string Title, Detail = "", Tag;
        public CheckState State = CheckState.Ok;
        public Func<string> Fix;            // oprava (len správca); vráti text pre protokol
        public bool RestartsService;        // oprava reštartuje službu Cisca (preruší VPN)
        public bool OpenSettings;           // vyriešiť treba v nastaveniach správcu
        public CheckItem(string title) { Title = title; }

        public string StateWord
        {
            get
            {
                switch (State)
                {
                    case CheckState.Warn: return "UPOZORNENIE";
                    case CheckState.Error: return "CHYBA";
                    case CheckState.Info: return "INFO";
                    default: return "OK";
                }
            }
        }
    }

    // Kontrola inštalácie: plná (správca, s opravami) a zbežná (aplikácia bez práv správcu).
    static class InstallCheck
    {
        public static readonly string LogPath = Path.Combine(SetupLog.Dir, "kontrola.log");

        static CheckItem Ok(CheckItem c, string detail) { c.State = CheckState.Ok; c.Detail = detail; c.Tag = "V poriadku"; return c; }

        public static List<CheckItem> Run(bool quick)
        {
            var list = new List<CheckItem>();
            bool ciscoMode = ModeSwitch.IsCiscoMode;

            // 1. Cisco Secure Client + služba
            var vpn = new VpnClient(new Config());
            var cCisco = new CheckItem("Cisco Secure Client");
            var svc = InstallInfo.CiscoServiceStatus();
            if (vpn.CliPath == null)
            {
                cCisco.State = CheckState.Error; cCisco.Tag = "Chýba";
                cCisco.Detail = "Nenašiel sa (vpncli.exe). Nainštalujte Cisco Secure Client – VPN modul.";
            }
            else if (svc == null)
            {
                cCisco.State = CheckState.Error; cCisco.Tag = "Chýba služba";
                cCisco.Detail = vpn.CiscoVersion + " – služba Cisco VPN Agent sa nenašla. Preinštalujte Cisco.";
            }
            else if (svc.Value != ServiceControllerStatus.Running)
            {
                cCisco.State = CheckState.Error; cCisco.Tag = "Spustí sa";
                cCisco.Detail = vpn.CiscoVersion + " – služba " + InstallInfo.CiscoServiceName + " nebeží";
                cCisco.Fix = delegate
                {
                    string e = InstallInfo.StartCiscoService();
                    return e == null ? "Služba Cisca je spustená." : "Službu Cisca sa nepodarilo spustiť: " + e;
                };
            }
            else Ok(cCisco, vpn.CiscoVersion + ", služba " + InstallInfo.CiscoServiceName + " beží");
            list.Add(cCisco);

            // 1b. Balík nasadenia (v9.2) – Cisco verzia, profily a CA, ktoré priniesol inštalátor
            if (!quick && DeployPackage.Exists) list.Add(DeployPackage.Check(vpn));

            if (!quick)
            {
                // 2. VPN profily
                var cProf = new CheckItem("VPN profily");
                List<CiscoHost> hosts = new List<CiscoHost>();
                if (vpn.CliPath != null)
                {
                    try { hosts = ProfileCatalog.LoadHosts(vpn); } catch { }
                }
                if (vpn.CliPath == null) { cProf.State = CheckState.Info; cProf.Tag = "–"; cProf.Detail = "bez Cisca sa nedajú načítať"; }
                else if (hosts.Count == 0)
                {
                    cProf.State = CheckState.Error; cProf.Tag = "Žiadne"; cProf.OpenSettings = true;
                    cProf.Detail = "Žiadne pripojenie – pridajte XML profil (nastavenia → Profily)";
                }
                else
                {
                    var names = new List<string>();
                    foreach (var h in hosts) names.Add(h.HostName);
                    Ok(cProf, hosts.Count + (hosts.Count == 1 ? " pripojenie: " : (hosts.Count < 5 ? " pripojenia: " : " pripojení: ")) + string.Join(", ", names.ToArray()));
                }
                list.Add(cProf);

                // 3. Aplikácia
                list.Add(CheckApp(InstallInfo.InstallDir));

                // 4. Nastavenia pripojení
                var cIni = new CheckItem("Nastavenia pripojení");
                if (!File.Exists(InstallInfo.IniPath))
                {
                    cIni.State = CheckState.Warn; cIni.Tag = "Otvoriť"; cIni.OpenSettings = true;
                    cIni.Detail = "FiremnaVPN.ini chýba – použijú sa predvolené; nastavte a uložte pripojenia";
                }
                else
                {
                    Config cfg;
                    try { cfg = new Config(); cfg.ParseFile(InstallInfo.IniPath); } catch { cfg = null; }
                    if (cfg == null) { cIni.State = CheckState.Error; cIni.Tag = "Chyba"; cIni.Detail = "FiremnaVPN.ini sa nedá prečítať"; cIni.OpenSettings = true; }
                    else if (cfg.Items.Count == 0)
                    {
                        cIni.State = CheckState.Info; cIni.Tag = "Info";
                        cIni.Detail = "Pripojenia nie sú nastavené – ponúknu sa všetky z Cisca ako „Pripojenie 1, 2…“";
                    }
                    else
                    {
                        int unassigned = 0, missing = 0;
                        foreach (var h in hosts)
                        {
                            bool found = false;
                            foreach (var it in cfg.Items) if (string.Equals(it.Cisco, h.HostName, StringComparison.OrdinalIgnoreCase)) found = true;
                            if (!found) unassigned++;
                        }
                        if (hosts.Count > 0)
                            foreach (var it in cfg.Items)
                            {
                                bool found = false;
                                foreach (var h in hosts) if (string.Equals(it.Cisco, h.HostName, StringComparison.OrdinalIgnoreCase)) found = true;
                                if (!found) missing++;
                            }
                        if (unassigned + missing == 0) Ok(cIni, cfg.Items.Count + " nastavených pripojení");
                        else
                        {
                            var parts = new List<string>();
                            if (unassigned > 0) parts.Add(unassigned + (unassigned == 1 ? " nové pripojenie z Cisca nie je zaradené" : " nové pripojenia z Cisca nie sú zaradené"));
                            if (missing > 0) parts.Add(missing + (missing == 1 ? " nastavené pripojenie chýba v Cisco" : " nastavené pripojenia chýbajú v Cisco"));
                            cIni.State = CheckState.Warn; cIni.Tag = "Otvoriť"; cIni.OpenSettings = true;
                            cIni.Detail = string.Join(", ", parts.ToArray());
                        }
                    }
                }
                list.Add(cIni);
            }
            else list.Add(CheckApp(AppDomain.CurrentDomain.BaseDirectory));

            // 5. Pôvodné okno Cisca
            var cGui = new CheckItem("Pôvodné okno Cisca");
            CiscoGui.Status gs;
            try { gs = CiscoGui.Detect(); } catch { gs = new CiscoGui.Status(); }
            if (ciscoMode) { cGui.State = CheckState.Info; cGui.Tag = "Info"; cGui.Detail = "Zámerne obnovené (režim pôvodné Cisco)"; }
            else if (gs.AutostartEnabled > 0 || gs.Shortcuts > 0 || (!quick && gs.Running))
            {
                cGui.State = CheckState.Error; cGui.Tag = "Odstaví sa";
                var parts = new List<string>();
                if (gs.AutostartEnabled > 0) parts.Add("spúšťa sa po prihlásení");
                if (gs.Shortcuts > 0) parts.Add(gs.Shortcuts + (gs.Shortcuts == 1 ? " ikona Cisca" : " ikony Cisca"));
                if (!quick && gs.Running) parts.Add("okno beží");
                cGui.Detail = "Znova aktívne (" + string.Join(", ", parts.ToArray()) + ") – typicky po aktualizácii Cisca";
                cGui.Fix = delegate { CiscoGui.Disable(); ModeSwitch.SetModeValue("VPNPripojenie"); return "Pôvodné okno Cisca je znova odstavené."; };
            }
            else Ok(cGui, gs.PreviouslyDisabled ? "odstavené (autoštart vypnutý, ikony v zálohe)" : "autoštart ani ikony Cisca sa nenašli");
            list.Add(cGui);

            // 6. BypassDownloader
            var cBy = new CheckItem("BypassDownloader");
            bool want = InstallInfo.WantBypass;
            bool? have = LocalPolicy.ReadBypass();
            bool now = have.HasValue && have.Value;
            if (vpn.CliPath == null) { cBy.State = CheckState.Info; cBy.Tag = "–"; cBy.Detail = "v súbore: " + LocalPolicy.StateText; }
            else if (now == want) Ok(cBy, (now ? "zapnuté" : "vypnuté (podľa nastavenia správcu)") + " v AnyConnectLocalPolicy.xml");
            else
            {
                cBy.State = want ? CheckState.Error : CheckState.Warn; cBy.Tag = want ? "Zapne sa" : "Vypne sa";
                cBy.Detail = "v súbore: " + LocalPolicy.StateText + ", má byť: " + (want ? "áno" : "nie") + " – zmena reštartuje službu Cisca";
                cBy.RestartsService = true;
                cBy.Fix = delegate
                {
                    bool changed;
                    string r = LocalPolicy.SetBypass(want, out changed);
                    if (changed)
                    {
                        string e = CiscoService.Restart();
                        r += e == null ? " Služba Cisca je reštartovaná." : " Reštart služby zlyhal (" + e + ") – prejaví sa po reštarte PC.";
                    }
                    return r;
                };
            }
            list.Add(cBy);

            if (!quick)
            {
                // 7. Štart po prihlásení
                var cAuto = new CheckItem("Štart po prihlásení");
                string wantA = InstallInfo.WantAutostart, haveA = ModeSwitch.AutostartMode;
                string runVal = "";
                try
                {
                    using (var run = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run"))
                        runVal = run != null ? Convert.ToString(run.GetValue(ModeSwitch.RunValue)) : "";
                }
                catch { }
                bool pathOk = haveA == "nie" || runVal.IndexOf(InstallInfo.AppExe, StringComparison.OrdinalIgnoreCase) >= 0;
                if (ciscoMode) { cAuto.State = CheckState.Info; cAuto.Tag = "Info"; cAuto.Detail = "Vypnutý zámerne (režim pôvodné Cisco)"; }
                else if (haveA == wantA && pathOk) Ok(cAuto, AutostartText(haveA));
                else
                {
                    cAuto.State = CheckState.Error; cAuto.Tag = "Opraví sa";
                    cAuto.Detail = (haveA == wantA ? "nesprávna cesta k programu" : "je: " + AutostartText(haveA)) + " – má byť: " + AutostartText(wantA);
                    cAuto.Fix = delegate { ModeSwitch.SetAutostart(wantA); return "Štart po prihlásení: " + AutostartText(wantA) + "."; };
                }
                list.Add(cAuto);

                // 8. Skratky v ponuke Štart
                var cLnk = new CheckItem("Skratky");
                var missingLnk = new List<string[]>();
                foreach (var l in Shortcuts())
                    if (!File.Exists(Path.Combine(InstallInfo.StartMenuDir, l[0]))) missingLnk.Add(l);
                bool desktop = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "VPN Pripojenie.lnk"));
                if (!File.Exists(InstallInfo.AppExe)) { cLnk.State = CheckState.Info; cLnk.Tag = "–"; cLnk.Detail = "aplikácia nie je nainštalovaná"; }
                else if (missingLnk.Count == 0) Ok(cLnk, "ponuka Štart" + (desktop ? ", plocha" : ""));
                else
                {
                    var names = new List<string>();
                    foreach (var l in missingLnk) names.Add(Path.GetFileNameWithoutExtension(l[0]));
                    cLnk.State = CheckState.Warn; cLnk.Tag = "Obnovia sa";
                    cLnk.Detail = "v ponuke Štart chýba: " + string.Join(", ", names.ToArray());
                    cLnk.Fix = delegate
                    {
                        Directory.CreateDirectory(InstallInfo.StartMenuDir);
                        foreach (var l in missingLnk)
                            Shortcut.Create(Path.Combine(InstallInfo.StartMenuDir, l[0]), l[1], l[2], InstallInfo.InstallDir, l[3]);
                        return "Skratky v ponuke Štart sú obnovené (" + missingLnk.Count + ").";
                    };
                }
                list.Add(cLnk);

                // 9. Certifikáty (len informácia)
                list.Add(CheckCerts());

                // 10. Aplikácie a funkcie
                var cUn = new CheckItem("Aplikácie a funkcie");
                bool inno = InstallInfo.UninstallKeyExists(InstallInfo.InnoUninstallKey);
                bool old = InstallInfo.UninstallKeyExists(InstallInfo.OldUninstallKey) || File.Exists(InstallInfo.OldSetupCopy);
                if (inno && old)
                {
                    cUn.State = CheckState.Warn; cUn.Tag = "Odstráni sa";
                    cUn.Detail = "zostal záznam starého inštalátora (VPN-Pripojenie-Setup.exe)";
                    cUn.Fix = delegate
                    {
                        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                            try { using (var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view)) b.DeleteSubKeyTree(InstallInfo.OldUninstallKey, false); } catch { }
                        try { if (File.Exists(InstallInfo.OldSetupCopy)) File.Delete(InstallInfo.OldSetupCopy); } catch { }
                        return "Záznam starého inštalátora je odstránený.";
                    };
                }
                else if (inno) Ok(cUn, "jeden záznam, bez duplicít");
                else if (old)
                {
                    cUn.State = CheckState.Warn; cUn.Tag = "Preinštalovať";
                    cUn.Detail = "nainštalované starým inštalátorom – nainštalujte novú verziu (Inno Setup)";
                }
                else { cUn.State = CheckState.Info; cUn.Tag = "Info"; cUn.Detail = "inštalácia nie je zaregistrovaná (spustené mimo inštalátora?)"; }
                list.Add(cUn);
            }
            return list;
        }

        static CheckItem CheckApp(string dir)
        {
            var c = new CheckItem("Aplikácia");
            string me = InstallInfo.Version;
            string va = InstallInfo.FileVersion(Path.Combine(dir, "FiremnaVPN.exe"));
            string vs = InstallInfo.FileVersion(Path.Combine(dir, "FiremnaVPN-Nastavenia.exe"));
            if (va == null)
            {
                c.State = CheckState.Error; c.Tag = "Chýba";
                c.Detail = "FiremnaVPN.exe nie je v " + dir.TrimEnd('\\') + " – spustite inštalátor";
            }
            else if (vs == null)
            {
                c.State = CheckState.Error; c.Tag = "Chýba";
                c.Detail = "Chýba FiremnaVPN-Nastavenia.exe – spustite inštalátor (oprava)";
            }
            else if (va != vs || va != me)
            {
                c.State = CheckState.Warn; c.Tag = "Nezhoda";
                c.Detail = "verzie sa líšia: aplikácia " + va + ", nástroj " + vs + ", táto kontrola " + me + " – spustite inštalátor";
            }
            else Ok(c, va + " – aplikácia aj nástroj, súbory kompletné");
            return c;
        }

        static CheckItem CheckCerts()
        {
            var c = new CheckItem("Certifikáty");
            c.State = CheckState.Info; c.Tag = "Info";
            Config cfg;
            try { cfg = new Config(); if (File.Exists(InstallInfo.IniPath)) cfg.ParseFile(InstallInfo.IniPath); } catch { cfg = new Config(); }
            List<CertInfo> all;
            try { all = CertStore.ListPersonalAllUsers(); } catch { all = new List<CertInfo>(); }
            int watched = 0;
            var soon = new List<string>();
            foreach (var ci in all)
            {
                bool m = cfg.CertIssuers.Count == 0;
                foreach (var r in cfg.CertIssuers) if (r.Watch && CertStore.Matches(ci, r)) m = true;
                if (!m) continue;
                watched++;
                if (cfg.CertWarnDays > 0 && (ci.Expired || ci.DaysLeft <= cfg.CertWarnDays))
                    soon.Add((string.IsNullOrEmpty(ci.Account) ? ci.Subject : ci.Account) + (ci.Expired ? " vypršal" : " o " + ci.DaysLeft + " d"));
            }
            if (watched == 0) c.Detail = "žiadny sledovaný osobný certifikát na tomto PC";
            else if (soon.Count == 0) c.Detail = watched + " sledovaných osobných certifikátov, žiadny nekončí do " + cfg.CertWarnDays + " dní";
            else c.Detail = "končí alebo vypršal: " + string.Join(", ", soon.ToArray());
            return c;
        }

        static string AutostartText(string mode)
        {
            return mode == "lista" ? "ikona v lište" : (mode == "okno" ? "otvoriť okno" : "nespúšťať");
        }

        // { súbor .lnk, cieľ, argumenty, popis } – rovnaké ako v Inno Setup
        static List<string[]> Shortcuts()
        {
            var l = new List<string[]>();
            l.Add(new[] { "VPN Pripojenie.lnk", InstallInfo.AppExe, "", "Pripojenie k firemnej VPN" });
            l.Add(new[] { "VPN Pripojenie – nastavenia (správca).lnk", InstallInfo.SettingsExe, "", "Pripojenia, profily, certifikáty – len správca" });
            l.Add(new[] { "VPN Pripojenie – kontrola (správca).lnk", InstallInfo.SettingsExe, "/kontrola", "Kontrola inštalácie VPN Pripojenia – len správca" });
            l.Add(new[] { "Obnoviť pôvodné Cisco (správca).lnk", InstallInfo.SettingsExe, "/obnovitcisco", "Vráti pôvodné okno Cisco Secure Client a vypne autoštart VPN Pripojenia" });
            return l;
        }

        // 0 = v poriadku, 1 = upozornenia, 2 = chyby
        public static int ExitCode(List<CheckItem> items)
        {
            int code = 0;
            foreach (var c in items)
            {
                if (c.State == CheckState.Error) return 2;
                if (c.State == CheckState.Warn) code = 1;
            }
            return code;
        }

        public static int CountProblems(List<CheckItem> items)
        {
            int n = 0;
            foreach (var c in items) if (c.State == CheckState.Error || c.State == CheckState.Warn) n++;
            return n;
        }

        // Opraví všetko, čo sa dá; vráti zoznam výsledkov.
        public static List<string> FixAll(List<CheckItem> items)
        {
            var done = new List<string>();
            foreach (var c in items)
            {
                if (c.Fix == null || (c.State != CheckState.Error && c.State != CheckState.Warn)) continue;
                try { string r = c.Fix(); done.Add(c.Title + ": " + r); SetupLog.Write("Kontrola – oprava " + c.Title + ": " + r); }
                catch (Exception ex) { done.Add(c.Title + ": oprava zlyhala – " + ex.Message); SetupLog.Write("Kontrola – oprava " + c.Title + " zlyhala: " + ex); }
            }
            return done;
        }

        public static string Report(List<CheckItem> items, List<string> fixes, string origin)
        {
            var sb = new StringBuilder();
            sb.AppendLine("VPN Pripojenie " + InstallInfo.Version + " – kontrola inštalácie");
            sb.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " · " + origin + " · " + Environment.MachineName);
            sb.AppendLine();
            foreach (var c in items) sb.AppendLine(("[" + c.StateWord + "]").PadRight(15) + c.Title + " – " + c.Detail);
            if (fixes != null && fixes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Opravy:");
                foreach (var f in fixes) sb.AppendLine("  " + f);
            }
            int p = CountProblems(items);
            sb.AppendLine();
            sb.AppendLine(p == 0 ? "Výsledok: všetko je v poriadku." : "Výsledok: " + p + (p == 1 ? " vec treba vyriešiť." : (p < 5 ? " veci treba vyriešiť." : " vecí treba vyriešiť.")));
            return sb.ToString();
        }

        public static void WriteReport(string text)
        {
            try { Directory.CreateDirectory(SetupLog.Dir); File.WriteAllText(LogPath, text, new UTF8Encoding(true)); } catch { }
        }

        // /kontrola [/opravit] /quiet – bez okna (tichá inštalácia). Vráti návratový kód 0/1/2 (5 = nie správca).
        public static int RunQuiet(bool fix, string origin)
        {
            if (!Program.IsAdmin()) return 5;
            try
            {
                var items = Run(false);
                List<string> fixes = null;
                if (fix && CountProblems(items) > 0)
                {
                    fixes = FixAll(items);
                    items = Run(false);
                }
                WriteReport(Report(items, fixes, origin));
                SetupLog.Write("Kontrola inštalácie (" + origin + "): " + CountProblems(items) + " problémov, opravy: " + (fixes != null ? fixes.Count : 0));
                return ExitCode(items);
            }
            catch (Exception ex) { SetupLog.Write("Kontrola inštalácie zlyhala: " + ex); return 3; }
        }
    }

    // Okno „Kontrola inštalácie“ (nástroj správcu). Riadky so stavom, Opraviť všetko.
    class CheckForm : Form
    {
        readonly Theme T = Theme.Light();
        readonly HeaderBar header;
        readonly NoticeBox notice;
        readonly SetupRows rows;
        readonly Label lblLog;
        readonly FlatButton btnFix, btnClose, btnSettings, btnLog;
        readonly string origin;
        List<CheckItem> items;
        List<string> lastFixes;
        bool working;
        public bool OpenSettingsRequested;

        static int Px(float v) { return Ui.Px(v); }
        const int W = 680, H = 780;
        static readonly int ROW_H = DeployPackage.Exists ? 44 : 48;   // v9.2: 11 riadkov s balíkom

        public CheckForm(string origin, bool fromSettings)
        {
            this.origin = origin;
            AutoScaleMode = AutoScaleMode.None;
            Text = "VPN Pripojenie – kontrola inštalácie (správca)";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = fromSettings ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
            BackColor = T.WindowBg;
            Font = Ui.Font(14, false);
            ClientSize = new Size(Px(W), Px(H));
            Icon = Ui.ExeIcon();

            header = new HeaderBar(T);
            header.Title = "VPN Pripojenie";
            header.Caption = "Kontrola inštalácie";
            header.ProfileName = "verzia " + InstallInfo.Version + " · " + origin;
            header.Gear.Visible = false;
            header.Bounds = new Rectangle(0, 0, Px(W), Px(88));

            notice = new NoticeBox(T);
            notice.Bounds = new Rectangle(Px(28), Px(102), Px(W - 56), Px(44));
            notice.Visible = false;

            rows = new SetupRows(T);
            rows.RowH = ROW_H;
            rows.Bounds = new Rectangle(Px(28), Px(160), Px(W - 56), Px(ROW_H * (DeployPackage.Exists ? 11 : 10)) + 2);

            lblLog = GridStyle.Text(T, "Protokol: " + InstallCheck.LogPath, true, 12, false);
            lblLog.AutoEllipsis = true;
            lblLog.Bounds = new Rectangle(Px(28), Px(H - 20 - 44 - 30), Px(W - 56), Px(22));

            int by = Px(H - 20 - 44);
            btnFix = new FlatButton(T, "Opraviť všetko", true);
            btnFix.Bounds = new Rectangle(Px(W - 28 - 170), by, Px(170), Px(44));
            btnFix.Click += delegate { DoFix(); };
            btnClose = new FlatButton(T, "Zavrieť", false);
            btnClose.Bounds = new Rectangle(btnFix.Left - Px(10 + 100), by, Px(100), Px(44));
            btnClose.Click += delegate { if (!working) Close(); };
            btnSettings = new FlatButton(T, "Otvoriť nastavenia", false);
            btnSettings.Bounds = new Rectangle(btnClose.Left - Px(10 + 170), by, Px(170), Px(44));
            btnSettings.Click += delegate { if (!working) { OpenSettingsRequested = true; Close(); } };
            btnSettings.Visible = !fromSettings;
            btnLog = new FlatButton(T, "Otvoriť protokol", false);
            btnLog.Bounds = new Rectangle(Px(28), by, Px(150), Px(44));
            btnLog.Click += delegate
            {
                try { if (File.Exists(InstallCheck.LogPath)) Process.Start("notepad.exe", "\"" + InstallCheck.LogPath + "\""); } catch { }
            };
            CancelButton = btnClose;

            Controls.AddRange(new Control[] { header, notice, rows, lblLog, btnLog, btnSettings, btnClose, btnFix });
            Shown += delegate { StartCheck(null); };
            FormClosing += delegate(object s, FormClosingEventArgs e) { if (working) e.Cancel = true; };
        }

        void Ui2(MethodInvoker a) { if (!IsDisposed) try { BeginInvoke(a); } catch (InvalidOperationException) { } }

        void SetWorking(bool on, string text)
        {
            working = on;
            UseWaitCursor = on;
            btnFix.Enabled = !on && items != null && HasFixes();
            btnFix.Busy = on;
            btnClose.Enabled = btnSettings.Enabled = !on;
            if (text != null) ShowNotice(NoticeKind.Info, text);
        }

        void ShowNotice(NoticeKind k, string text)
        {
            notice.Width = Px(W - 56);
            notice.Show(k, text);
            int maxH = rows.Top - notice.Top - Px(8);
            if (notice.Height > maxH) notice.Height = maxH;
        }

        bool HasFixes()
        {
            foreach (var c in items) if (c.Fix != null && (c.State == CheckState.Error || c.State == CheckState.Warn)) return true;
            return false;
        }

        void StartCheck(List<string> fixes)
        {
            SetWorking(true, fixes == null ? "Kontrolujem…" : null);
            var th = new Thread(delegate()
            {
                List<CheckItem> res;
                try { res = InstallCheck.Run(false); }
                catch (Exception ex) { SetupLog.Write("Kontrola: " + ex); res = new List<CheckItem>(); var c = new CheckItem("Kontrola"); c.State = CheckState.Error; c.Tag = "Chyba"; c.Detail = ex.Message; res.Add(c); }
                InstallCheck.WriteReport(InstallCheck.Report(res, fixes, origin));
                Ui2(delegate { items = res; lastFixes = fixes; SetWorking(false, null); Fill(); });
            });
            th.IsBackground = true;
            th.Start();
        }

        void Fill()
        {
            rows.Rows.Clear();
            foreach (var c in items)
            {
                var r = new SetupRow(c.Title);
                r.Detail = c.Detail;
                r.Tag = c.Tag ?? "";
                switch (c.State)
                {
                    case CheckState.Ok: r.Kind = RowKind.Info; break;        // zelená
                    case CheckState.Warn: r.Kind = RowKind.Change; break;    // oranžová
                    case CheckState.Error: r.Kind = RowKind.Error; break;    // červená
                    default: r.Kind = RowKind.Keep; break;                   // sivá
                }
                rows.Rows.Add(r);
            }
            rows.Height = Px(ROW_H * Math.Max(1, rows.Rows.Count)) + 2;
            rows.Changed();

            int problems = InstallCheck.CountProblems(items);
            bool fixable = HasFixes();
            btnFix.Enabled = fixable;
            string fixesText = lastFixes != null && lastFixes.Count > 0 ? "Opravené: " + lastFixes.Count + ". " : "";
            if (problems == 0)
                ShowNotice(NoticeKind.Success, fixesText + "Všetko je v poriadku.");
            else if (fixable)
                ShowNotice(NoticeKind.Warning, fixesText + problems + (problems == 1 ? " vec treba vyriešiť" : (problems < 5 ? " veci treba vyriešiť" : " vecí treba vyriešiť")) +
                    ". Stlačte „Opraviť všetko“" + (NeedsRestart() ? " – reštart služby Cisca preruší VPN." : "."));
            else
                ShowNotice(NoticeKind.Warning, fixesText + problems + (problems == 1 ? " vec treba vyriešiť" : " veci treba vyriešiť") +
                    " ručne – pozrite riadky označené oranžovo alebo červeno" + (NeedsSettings() ? " (Otvoriť nastavenia)." : "."));
        }

        bool NeedsRestart()
        {
            foreach (var c in items) if (c.RestartsService && c.Fix != null && (c.State == CheckState.Error || c.State == CheckState.Warn)) return true;
            return false;
        }

        bool NeedsSettings()
        {
            foreach (var c in items) if (c.OpenSettings && (c.State == CheckState.Error || c.State == CheckState.Warn)) return true;
            return false;
        }

        void DoFix()
        {
            if (working || items == null || !HasFixes()) return;
            if (NeedsRestart() && MessageBox.Show(this,
                    "Oprava reštartuje službu Cisca. Bežiace VPN spojenia na tomto počítači sa prerušia.\r\n\r\nPokračovať?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var current = items;
            SetWorking(true, "Opravujem…");
            var th = new Thread(delegate()
            {
                List<string> fixes;
                try { fixes = InstallCheck.FixAll(current); }
                catch (Exception ex) { fixes = new List<string>(); fixes.Add("Oprava zlyhala: " + ex.Message); }
                Ui2(delegate { StartCheck(fixes); });
            });
            th.IsBackground = true;
            th.Start();
        }
    }

    // ================================================================== hlavné okno

    class MainForm : Form
    {
        readonly Config cfg;
        readonly VpnClient vpn;
        readonly Theme T;

        HeaderBar header;
        Panel loginPanel, connPanel, footerLine;
        FieldBox fProfile, fUser, fPw, fCode, fCert;
        Label lblCodeHint, lblFooter;
        LinkLabel lnkHelp, lnkSettings;
        ToggleSwitch tglRemember;
        NoticeBox notice;
        ProgressSteps steps;
        bool pendingReload;
        EventWaitHandle reloadEvent;
        FileSystemWatcher iniWatcher;
        System.Windows.Forms.Timer reloadTimer;
        PictureBox picShield;
        FlatButton btnConnect, btnHide, btnDisconnect;
        Label lblConnTitle, lblConnText;
        DetailsTable details;
        ContextMenuStrip profileMenu, gearMenu;

        NotifyIcon tray;
        ContextMenuStrip trayMenu;
        ToolStripMenuItem miStatus, miCert, miOpen, miDisconnect, miExit;

        // hlásenie v oblasti krokov (v6/v7): noticeOn namiesto notice.Visible (to je false pri skrytom okne)
        bool noticeOn, certNoticeShown;
        MethodInvoker noticeActA, noticeActB;
        // certifikáty (v7)
        CertStatus certStatus;
        bool certChecking, expiredBalloonShown, balloonOpensCerts;
        System.Windows.Forms.Timer certTimer, checkTimer;
        ToolStripMenuItem miCheck;
        Icon iconOn, iconOff, iconReconnect;
        CheckCircle badge;
        bool reconnecting;     // služba Cisca obnovuje spojenie (auto-reconnect)

        System.Windows.Forms.Timer secTimer, pollTimer;

        List<VpnProfile> profiles = new List<VpnProfile>();
        VpnProfile selected;
        VpnProfile connectedProfile;
        bool busy, connecting, connected, exiting, polling, balloonShown;
        bool countdownActive;
        DateTime countdownEnd;
        int countdownTotal;
        System.Windows.Forms.Timer cdTimer;
        DateTime connectedSince;

        const int W = 440, H_FULL = 678, H_SHORT = 608, HEADER_H = 88, FOOTER_H = 36;

        bool openSettingsOnStart;   // spustené s /nastavenia

        // štart do lišty (/lista, v8): okno sa pri prvom zobrazení nezobrazí, ostane len ikona pri hodinách
        bool startHidden, started;
        EventWaitHandle showEvent;

        public MainForm(Config cfg, bool openSettings) : this(cfg, openSettings, false) { }

        public MainForm(Config cfg, bool openSettings, bool startInTray)
        {
            startHidden = startInTray;
            this.cfg = cfg;
            T = Theme.For(cfg.Appearance);
            openSettingsOnStart = openSettings;
            vpn = new VpnClient(cfg);
            iconOn = Ui.MakeIcon(true, T);
            iconReconnect = Ui.MakeIcon(2);
            iconOff = Ui.MakeIcon(false, T);
            BuildUi();
            BuildTray();
            LoadRemembered();

            secTimer = new System.Windows.Forms.Timer();
            secTimer.Interval = 1000;
            secTimer.Tick += delegate { UpdateDuration(); };
            pollTimer = new System.Windows.Forms.Timer();
            pollTimer.Interval = 15000;
            pollTimer.Tick += delegate { PollState(); };
            checkTimer = new System.Windows.Forms.Timer();
            checkTimer.Interval = 24 * 60 * 60 * 1000;   // zbežná kontrola počítača raz denne (v9)
            checkTimer.Tick += delegate { QuickCheck(); };
            certTimer = new System.Windows.Forms.Timer();
            certTimer.Interval = 6 * 60 * 60 * 1000;   // platnosť certifikátu: každých 6 h (bubliny majú vlastný limit)
            certTimer.Tick += delegate { CheckCerts(true); };
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            Shown += delegate { StartOnce(); };
        }

        static int Px(float v) { return Ui.Px(v); }

        // Štart (načítanie pripojení, stav VPN, certifikát) – raz, či už sa okno zobrazí, alebo ostane v lište.
        void StartOnce()
        {
            if (started) return;
            started = true;
            Startup();
            StartReloadListener();
            StartShowListener();
            var promote = new System.Windows.Forms.Timer();
            promote.Interval = 15000;   // záznam ikony v registri vytvorí Prieskumník až po jej zobrazení
            promote.Tick += delegate { promote.Stop(); promote.Dispose(); RunInBackground(PromoteTrayIcon); QuickCheck(); checkTimer.Start(); };
            promote.Start();
        }

        // ---------- zbežná kontrola počítača (v9): bez práv správcu, bez bubliny

        List<CheckItem> quickIssues = new List<CheckItem>();
        bool quickChecking;

        void QuickCheck()
        {
            if (quickChecking) return;
            quickChecking = true;
            RunInBackground(delegate
            {
                var found = new List<CheckItem>();
                try
                {
                    foreach (var c in InstallCheck.Run(true))
                    {
                        if (c.State != CheckState.Error && c.State != CheckState.Warn) continue;
                        if (c.Title == "Cisco Secure Client" && c.Fix == null) continue;   // chýbajúce Cisco hlási okno samo
                        found.Add(c);
                    }
                }
                catch (Exception ex) { SetupLog.Write("Zbežná kontrola: " + ex.Message); }
                UI(delegate
                {
                    quickChecking = false;
                    quickIssues = found;
                    miCheck.Visible = found.Count > 0;
                    miCheck.Text = "⚠ Kontrola počítača: " + found.Count + (found.Count == 1 ? " vec" : (found.Count < 5 ? " veci" : " vecí")) +
                                   " – spustiť (správca)…";
                });
            });
        }

        void LaunchInstallCheck()
        {
            if (!Program.LaunchElevated("/kontrola"))
                MessageBox.Show(this, "Kontrolu počítača môže spustiť len správca počítača (Windows administrátor).",
                    cfg.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        protected override void SetVisibleCore(bool value)
        {
            if (value && startHidden && !IsHandleCreated)
            {
                startHidden = false;            // ďalšie Show() (klik na ikonu) už okno zobrazí
                CreateHandle();
                base.SetVisibleCore(false);
                BeginInvoke((MethodInvoker)delegate { StartOnce(); });
                return;
            }
            base.SetVisibleCore(value);
        }

        // Druhé spustenie (ikona na ploche / ponuka Štart) pošle udalosť → otvoriť okno.
        void StartShowListener()
        {
            try
            {
                bool created;
                showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName, out created);
                var ev = showEvent;
                var th = new Thread(delegate()
                {
                    try { while (ev.WaitOne()) UI(delegate { ShowFromTray(); }); }
                    catch { }
                });
                th.IsBackground = true;
                th.Start();
            }
            catch { }
        }

        // Windows 11 skrýva ikony nových programov pod „^“. Raz na používateľa ikonu pripne
        // (HKCU\Control Panel\NotifyIconSettings\…\IsPromoted = 1); neskoršiu voľbu používateľa už nemení.
        static void PromoteTrayIcon()
        {
            try
            {
                if (RegGet("IkonaPripnuta") == "1") return;
                using (var root = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings"))
                {
                    if (root == null) return;   // Windows 10 – nie je čo nastaviť
                    string exe = Path.GetFileName(Application.ExecutablePath);
                    foreach (var id in root.GetSubKeyNames())
                    {
                        using (var k = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings\" + id, true))
                        {
                            if (k == null) continue;
                            string path = Convert.ToString(k.GetValue("ExecutablePath"));
                            if (!path.EndsWith("\\" + exe, StringComparison.OrdinalIgnoreCase)) continue;
                            k.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                            RegSet("IkonaPripnuta", "1");
                        }
                    }
                }
            }
            catch { }
        }

        // ---------- stavba okna

        void BuildUi()
        {
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;
            Text = cfg.AppTitle;
            Icon = iconOff;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = T.WindowBg;
            Font = Ui.Font(14, false);
            ClientSize = new Size(Px(W), Px(H_SHORT));

            header = new HeaderBar(T);
            header.Title = cfg.AppTitle;
            header.Bounds = new Rectangle(0, 0, Px(W), Px(HEADER_H));
            header.Gear.Click += delegate { gearMenu.Show(header.Gear, new Point(header.Gear.Width - gearMenu.PreferredSize.Width, header.Gear.Height)); };

            // --- prihlásenie
            loginPanel = new Panel();
            loginPanel.BackColor = T.WindowBg;

            fProfile = new FieldBox(T, Ico.Globe, "Pripojenie (profil)", true, false, false);
            fProfile.DisplayValue = "Načítavam pripojenia…";
            fProfile.AccessibleName = "Pripojenie (profil)";
            fProfile.Click += delegate { ShowProfileMenu(); };

            fUser = new FieldBox(T, Ico.Person, "Používateľ", false, false, false);
            fUser.Box.AccessibleName = "Používateľ";
            fUser.Box.TextChanged += delegate { UpdateConnectEnabled(); };

            fPw = new FieldBox(T, Ico.Lock, "Heslo", false, false, true);
            fPw.Box.AccessibleName = "Heslo";
            fPw.Box.TextChanged += delegate { HideFailedSteps(); UpdateConnectEnabled(); };

            fCode = new FieldBox(T, Ico.ShieldCheck, "Kód z autentifikátora", false, true, false);
            fCode.Box.AccessibleName = "Kód z autentifikátora";
            fCode.Box.KeyPress += delegate(object s, KeyPressEventArgs e)
            {
                if (selected != null && selected.NeedsCode && !char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
            };
            fCode.Box.TextChanged += delegate { SanitizeCode(); HideFailedSteps(); UpdateConnectEnabled(); };

            lblCodeHint = new Label();
            lblCodeHint.Text = "6 číslic z aplikácie Authenticator, mení sa každých 30 s.";
            lblCodeHint.Font = Ui.Font(12, false);
            lblCodeHint.ForeColor = T.Muted;
            lblCodeHint.BackColor = T.WindowBg;
            lblCodeHint.AutoSize = false;

            fCert = new FieldBox(T, Ico.Certificate, "Osobný certifikát", true, false, false);
            fCert.ShowChevron = false;
            fCert.DisplayValue = "Zisťujem…";
            fCert.AccessibleName = "Osobný certifikát – otvoriť Certifikáty";
            fCert.Click += delegate { OpenCerts(); };

            tglRemember = new ToggleSwitch(T, "Zapamätať si meno");
            tglRemember.AccessibleName = "Zapamätať si meno";

            steps = new ProgressSteps(T);
            steps.Visible = false;
            steps.KeepLink.LinkClicked += delegate { FinishCountdown(false); };
            cdTimer = new System.Windows.Forms.Timer();
            cdTimer.Interval = 100;
            cdTimer.Tick += delegate { CountdownTick(); };

            notice = new NoticeBox(T);
            notice.Visible = false;
            notice.LinkA.LinkClicked += delegate { if (noticeActA != null) noticeActA(); };
            notice.LinkB.LinkClicked += delegate { if (noticeActB != null) noticeActB(); };

            btnConnect = new FlatButton(T, "Pripojiť", true);
            btnConnect.Click += delegate
            {
                if (countdownActive) FinishCountdown(true);
                else if (connecting) CancelConnect();
                else DoConnect();
            };

            loginPanel.Controls.AddRange(new Control[] { fProfile, fUser, fPw, fCode, fCert, lblCodeHint, tglRemember, steps, notice, btnConnect });
            AcceptButton = btnConnect;

            // --- pripojené
            connPanel = new Panel();
            connPanel.BackColor = T.WindowBg;
            connPanel.Visible = false;

            badge = new CheckCircle(T);
            badge.Bounds = new Rectangle(Px((W - 76) / 2f), Px(24), Px(76), Px(76));

            lblConnTitle = new Label();
            lblConnTitle.Text = "Pripojené";
            lblConnTitle.Font = Ui.Font(24, true);
            lblConnTitle.ForeColor = T.Text;
            lblConnTitle.BackColor = T.WindowBg;
            lblConnTitle.TextAlign = ContentAlignment.MiddleCenter;
            lblConnTitle.Bounds = new Rectangle(0, Px(108), Px(W), Px(38));

            lblConnText = new Label();
            lblConnText.Font = Ui.Font(14, false);
            lblConnText.ForeColor = T.Muted;
            lblConnText.BackColor = T.WindowBg;
            lblConnText.TextAlign = ContentAlignment.TopCenter;
            lblConnText.Bounds = new Rectangle(Px(28), Px(150), Px(W - 56), Px(46));

            details = new DetailsTable(T);
            details.Rows.Add(new[] { "Pripojenie", "" });
            details.Rows.Add(new[] { "Server", "" });
            details.Rows.Add(new[] { "Používateľ", "" });
            details.Rows.Add(new[] { "Pridelená IP", "–" });
            details.Rows.Add(new[] { "Pripojené", "00:00:00" });
            details.Rows.Add(new[] { "Prenesené", "–" });
            details.Bounds = new Rectangle(Px(28), Px(206), Px(W - 56), Px(44 * 6));

            btnHide = new FlatButton(T, "Skryť do lišty", true);
            btnHide.LeadIcon = Ico.ArrowDownBar;
            btnHide.Click += delegate { HideToTray(); };
            btnDisconnect = new FlatButton(T, "Odpojiť", false);
            btnDisconnect.Click += delegate { DoDisconnect(); };

            connPanel.Controls.AddRange(new Control[] { badge, lblConnTitle, lblConnText, details, btnHide, btnDisconnect });

            // --- päta
            footerLine = new Panel();
            footerLine.BackColor = T.FooterLine;

            string ver = vpn.CliPath != null ? vpn.CiscoVersion : "";
            lblFooter = new Label();
            lblFooter.Text = vpn.CliPath != null ? "Cisco Secure Client " + ver : "Cisco Secure Client nenájdený";
            lblFooter.Font = Ui.Font(11, false);
            lblFooter.ForeColor = T.FooterText;
            lblFooter.BackColor = T.WindowBg;
            lblFooter.AutoSize = true;

            lnkHelp = new LinkLabel();
            lnkHelp.Text = "Pomoc";
            lnkHelp.Font = Ui.Font(11, false);
            lnkHelp.LinkColor = T.Accent;
            lnkHelp.ActiveLinkColor = T.Accent;
            lnkHelp.BackColor = T.WindowBg;
            lnkHelp.AutoSize = true;
            lnkHelp.LinkClicked += delegate { ShowHelp(); };

            lnkSettings = new LinkLabel();
            lnkSettings.Text = "Nastavenia";
            lnkSettings.Font = Ui.Font(11, false);
            lnkSettings.LinkColor = T.Accent;
            lnkSettings.ActiveLinkColor = T.Accent;
            lnkSettings.BackColor = T.WindowBg;
            lnkSettings.AutoSize = true;
            lnkSettings.LinkClicked += delegate { OpenSettings(); };

            picShield = new PictureBox();
            picShield.SizeMode = PictureBoxSizeMode.Zoom;
            picShield.BackColor = T.WindowBg;
            try { picShield.Image = SystemIcons.Shield.ToBitmap(); } catch { }
            picShield.Size = new Size(Px(14), Px(14));

            Controls.AddRange(new Control[] { header, loginPanel, connPanel, footerLine, lblFooter, lnkHelp, lnkSettings, picShield });

            BuildMenus();

            Resize += delegate
            {
                if (WindowState == FormWindowState.Minimized) HideToTray();   // ako pôvodné Cisco: minimalizovať = do lišty
            };
            ResumeLayout(false);
            LayoutAll();
        }

        void BuildMenus()
        {
            profileMenu = new ContextMenuStrip();
            profileMenu.ShowImageMargin = false;
            profileMenu.ShowCheckMargin = true;
            profileMenu.Font = Ui.Font(14, false);

            gearMenu = new ContextMenuStrip();
            gearMenu.Font = Ui.Font(13, false);
            var miDetails = new ToolStripMenuItem("Podrobnosti…");
            miDetails.Click += delegate { ShowDetails(); };
            var miLog = new ToolStripMenuItem("Otvoriť log");
            miLog.Click += delegate { OpenPath(VpnClient.LogPath); };
            var miSettings = new ToolStripMenuItem("Nastavenia (správca)…");
            miSettings.Font = new Font(gearMenu.Font, FontStyle.Bold);
            miSettings.Click += delegate { OpenSettings(); };
            var miCerts = new ToolStripMenuItem("Certifikáty…");
            miCerts.Click += delegate { OpenCerts(); };
            var miCiscoOpen = new ToolStripMenuItem("Otvoriť pôvodné Cisco okno");
            miCiscoOpen.Click += delegate
            {
                string ui = ModeSwitch.CiscoUiPath();
                if (ui != null) { try { Process.Start(ui); } catch { } }
                else MessageBox.Show(this, "Okno Cisco Secure Client sa nenašlo.", cfg.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            var miCiscoRestore = new ToolStripMenuItem("Vrátiť pôvodné Cisco (správca)…");
            miCiscoRestore.Click += delegate
            {
                if (MessageBox.Show(this, "Vrátiť pôvodné okno Cisco Secure Client aj jeho spúšťanie po prihlásení?\r\n\r\n" +
                        "VPN Pripojenie sa ukončí a po prihlásení sa už nebude spúšťať (VPN spojenie ostáva). " +
                        "Vyžaduje heslo správcu.", cfg.AppTitle, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                if (!Program.LaunchElevated("/obnovitcisco"))
                    MessageBox.Show(this, "Vrátiť pôvodné Cisco môže len správca počítača.", cfg.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
            miCheck = new ToolStripMenuItem("Kontrola počítača (správca)…");
            miCheck.ForeColor = Color.FromArgb(0x8A, 0x53, 0x00);
            miCheck.Visible = false;
            miCheck.Click += delegate { LaunchInstallCheck(); };
            // v9.1: bez „Otvoriť nastavenia (FiremnaVPN.ini)“ a „Znova načítať pripojenia“ – ini mení len správca
            // v nástroji; aplikácia sa po uložení obnoví sama (FileSystemWatcher + udalosť Reload).
            gearMenu.Items.AddRange(new ToolStripItem[] { miSettings, miCerts, miCheck, new ToolStripSeparator(), miDetails, miLog,
                new ToolStripSeparator(), miCiscoOpen, miCiscoRestore });
        }

        // Rozloženie: polia podľa spôsobu prihlásenia vybraného pripojenia.
        void LayoutAll()
        {
            bool showProfile = VisibleProfiles().Count > 1;
            int h = (showProfile || connected) ? H_FULL : H_SHORT;
            // pripojené: tabuľka podrobností (6 – 7 riadkov) + tlačidlá musia mať miesto (v9)
            if (connected) h = Math.Max(h, HEADER_H + FOOTER_H + 1 + 206 + 44 * details.Rows.Count + 16 + 48 + 20);
            if (ClientSize.Height != Px(h)) ClientSize = new Size(Px(W), Px(h));

            int bodyH = h - HEADER_H - FOOTER_H - 1;
            loginPanel.Bounds = new Rectangle(0, Px(HEADER_H), Px(W), Px(bodyH));
            connPanel.Bounds = loginPanel.Bounds;
            footerLine.Bounds = new Rectangle(0, Px(h - FOOTER_H - 1), Px(W), Math.Max(1, Px(1)));
            lblFooter.Location = new Point(Px(28), Px(h - FOOTER_H + 10));
            lnkHelp.Location = new Point(Px(W - 28) - lnkHelp.PreferredSize.Width, Px(h - FOOTER_H + 10));
            lnkSettings.Location = new Point(lnkHelp.Left - Px(16) - lnkSettings.PreferredSize.Width, lnkHelp.Top);
            picShield.Location = new Point(lnkSettings.Left - Px(16), lnkHelp.Top + Px(1));

            int x = Px(28), w = Px(W - 56);
            float y = 24;
            fProfile.Visible = showProfile;
            if (showProfile) { fProfile.Bounds = new Rectangle(x, Px(y), w, Px(58)); y += 58 + 12; }

            bool learned = selected != null && IsUserLearned(selected.HostName);
            bool showUser = selected == null || selected.NeedsUser(learned);
            bool showPw = selected == null || selected.NeedsPassword;
            bool showCode = selected == null || selected.NeedsCode || selected.NeedsSecond;

            fUser.Visible = showUser;
            if (showUser) { fUser.Bounds = new Rectangle(x, Px(y), w, Px(58)); y += 58 + 12; }
            fPw.Visible = showPw;
            if (showPw) { fPw.Bounds = new Rectangle(x, Px(y), w, Px(58)); y += 58 + 12; }

            fCode.Visible = showCode;
            bool second = selected != null && selected.NeedsSecond;
            fCode.Caption = second ? "Druhé heslo / kód" : "Kód z autentifikátora";
            fCode.Box.UseSystemPasswordChar = second;
            fCode.Box.MaxLength = second ? 128 : 6;
            fCode.Box.Font = second ? Ui.Font(16, false) : Ui.Mono(18);
            fCode.Box.AccessibleName = fCode.Caption;
            bool hint = showCode && !second && !steps.Shown;
            lblCodeHint.Visible = hint;
            if (showCode)
            {
                fCode.Bounds = new Rectangle(x, Px(y), w, Px(58));
                y += 58;
                if (hint) { lblCodeHint.Bounds = new Rectangle(x, Px(y + 6), w, Px(18)); y += 6 + 18; }
                y += 12;
                fCode.Invalidate();
            }

            bool showCert = selected != null && selected.Auth == AuthMode.Certifikat;
            fCert.Visible = showCert;
            if (showCert) { fCert.Bounds = new Rectangle(x, Px(y), w, Px(58)); y += 58 + 12; }

            tglRemember.Visible = showUser;
            if (showUser) { tglRemember.Bounds = new Rectangle(x, Px(y), Px(240), Px(44)); y += 44 + 8; }

            // oblasť priebehu: kroky s fajkami, alebo hlásenie na tom istom mieste (v6)
            int btnTop = Px(bodyH - 20 - 48);
            steps.Visible = steps.Shown;
            if (steps.Shown)
            {
                int sh = Math.Min(steps.PreferredHeightFor(w), btnTop - Px(y) - Px(8));
                steps.Bounds = new Rectangle(x, Px(y), w, Math.Max(Px(60), sh));
                y += sh / Ui.S + 8;
            }
            notice.Visible = noticeOn;
            if (noticeOn)
            {
                notice.Width = w;
                int nh = Math.Min(notice.Measure(w), Math.Max(Px(40), btnTop - Px(y) - Px(8)));
                notice.Bounds = new Rectangle(x, Px(y), w, nh);
            }

            btnConnect.Bounds = new Rectangle(x, Px(bodyH - 20 - 48), w, Px(48));

            // pripojené
            btnHide.Bounds = new Rectangle(x, Px(bodyH - 20 - 48), Px((W - 56 - 12) / 2f), Px(48));
            btnDisconnect.Bounds = new Rectangle(btnHide.Right + Px(12), btnHide.Top, x + w - btnHide.Right - Px(12), Px(48));

            header.Caption = connected ? (reconnecting ? "Obnovujem spojenie k" : "Pripojené k") : "Pripojenie k";
            header.ProfileName = connected && connectedProfile != null ? connectedProfile.Name : (selected != null ? selected.Name : "");
            header.Invalidate();
        }

        void BuildTray()
        {
            trayMenu = new ContextMenuStrip();
            miStatus = new ToolStripMenuItem("Nepripojené");
            miStatus.Enabled = false;
            miCert = new ToolStripMenuItem("");
            miCert.ForeColor = Color.FromArgb(0xB4, 0x23, 0x18);
            miCert.Visible = false;
            miCert.Click += delegate { OpenCerts(); };
            miOpen = new ToolStripMenuItem("Otvoriť okno");
            miOpen.Font = new Font(trayMenu.Font, FontStyle.Bold);
            miOpen.Click += delegate { ShowFromTray(); };
            miDisconnect = new ToolStripMenuItem("Odpojiť");
            miDisconnect.Enabled = false;
            miDisconnect.Click += delegate { DoDisconnect(); };
            miExit = new ToolStripMenuItem("Ukončiť");
            miExit.Click += delegate { DoExit(); };
            trayMenu.Items.AddRange(new ToolStripItem[] {
                miStatus, miCert, new ToolStripSeparator(), miOpen, miDisconnect, new ToolStripSeparator(), miExit });

            tray = new NotifyIcon();
            tray.Icon = iconOff;
            tray.Text = TrayText(cfg.AppTitle + " – nepripojené (kliknite pre pripojenie)");
            tray.ContextMenuStrip = trayMenu;
            tray.Visible = true;
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ShowFromTray();
            };
            tray.BalloonTipClicked += delegate
            {
                bool certs = balloonOpensCerts;
                balloonOpensCerts = false;
                if (certs) OpenCerts(); else ShowFromTray();
            };
            tray.BalloonTipClosed += delegate { balloonOpensCerts = false; };
        }

        static string TrayText(string s) { return s.Length > 63 ? s.Substring(0, 62) + "…" : s; }

        // ---------- profily

        List<VpnProfile> VisibleProfiles()
        {
            var l = new List<VpnProfile>();
            foreach (var p in profiles) if (!p.Hidden && !p.Missing) l.Add(p);
            return l;
        }

        void LoadProfiles(bool thenCheckState)
        {
            SetBusy(true, "Načítavam…");
            RunInBackground(delegate
            {
                List<VpnProfile> list;
                try { list = ProfileCatalog.Load(cfg, vpn); }
                catch { list = new List<VpnProfile>(); }
                UI(delegate
                {
                    profiles = list;
                    string lastItem = RegGet("LastItem");
                    string lastHost = RegGet("LastConnection");
                    selected = null;
                    foreach (var p in VisibleProfiles())
                        if (selected == null && string.Equals(p.Key, lastItem, StringComparison.OrdinalIgnoreCase)) selected = p;
                    if (selected == null)
                        foreach (var p in VisibleProfiles())
                            if (selected == null && string.Equals(p.HostName, lastHost, StringComparison.OrdinalIgnoreCase)) selected = p;
                    if (selected == null)
                        foreach (var p in VisibleProfiles()) if (selected == null && p.IsDefault) selected = p;
                    if (selected == null && VisibleProfiles().Count > 0) selected = VisibleProfiles()[0];
                    ApplyPresetUser();
                    SetBusy(false, null);
                    if (selected == null)
                    {
                        ShowNotice(NoticeKind.Error, "Nenašlo sa žiadne VPN pripojenie. Skontrolujte, či sú v Cisco Secure Client nainštalované profily.");
                        if (!Visible) tray.ShowBalloonTip(8000, cfg.AppTitle, "Nenašlo sa žiadne VPN pripojenie. Kliknutím otvoríte okno.", ToolTipIcon.Warning);
                    }
                    ApplySelection();
                    CheckCerts(thenCheckState);
                    if (thenCheckState) CheckInitialState();
                });
            });
        }

        // Položka s prednastaveným menom ho vyplní (dá sa prepísať).
        void ApplyPresetUser()
        {
            if (selected != null && !string.IsNullOrEmpty(selected.PresetUser)) fUser.Box.Text = selected.PresetUser;
            else
            {
                string u = RegGet("User");
                if (tglRemember.Checked && !string.IsNullOrEmpty(u)) fUser.Box.Text = u;
            }
        }

        void HideFailedSteps()
        {
            if (!connecting && steps.Shown && steps.Failed) { steps.Stop(); LayoutAll(); }
        }

        void ApplySelection()
        {
            fProfile.DisplayValue = selected != null ? selected.Name : "–";
            fProfile.Invalidate();
            UpdateCertField();
            UpdateCertNotice();
            LayoutAll();
            UpdateConnectEnabled();
        }

        void ShowProfileMenu()
        {
            if (busy || connecting) return;
            profileMenu.Items.Clear();
            foreach (var p in VisibleProfiles())
            {
                var prof = p;
                var item = new ToolStripMenuItem(p.Name);
                item.ShortcutKeyDisplayString = p.HostName == p.Name ? p.AuthLabel : p.HostName + " · " + p.AuthLabel;
                item.Checked = p == selected;
                item.Click += delegate
                {
                    selected = prof;
                    RegSet("LastItem", prof.Key);
                    HideNotice();
                    steps.Stop();
                    ApplyPresetUser();
                    fPw.Box.Text = "";
                    fCode.Box.Text = "";
                    ApplySelection();
                    FocusFirstEmpty();
                };
                profileMenu.Items.Add(item);
            }
            profileMenu.MinimumSize = new Size(fProfile.Width, 0);
            profileMenu.Show(fProfile, new Point(0, fProfile.Height + Px(4)));
        }

        // ---------- registre (HKCU)

        static string RegGet(string name)
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\FiremnaVPN"))
                    return k != null ? k.GetValue(name) as string : null;
            }
            catch { return null; }
        }

        static void RegSet(string name, string value)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\FiremnaVPN"))
                {
                    if (value == null) k.DeleteValue(name, false); else k.SetValue(name, value);
                }
            }
            catch { }
        }

        static bool IsUserLearned(string host) { return RegGet("NeedUser:" + host) == "1"; }

        void LoadRemembered()
        {
            string u = RegGet("User");
            if (!string.IsNullOrEmpty(u)) fUser.Box.Text = u;
            tglRemember.Checked = RegGet("Remember") != "0";
        }

        void SaveRemembered()
        {
            RegSet("Remember", tglRemember.Checked ? "1" : "0");
            if (tglRemember.Checked && fUser.Visible) RegSet("User", fUser.Box.Text.Trim());
            else if (!tglRemember.Checked) RegSet("User", null);
        }

        // ---------- logika formulára

        void SanitizeCode()
        {
            if (selected == null || !selected.NeedsCode) return;
            var sb = new StringBuilder();
            foreach (char c in fCode.Box.Text) if (char.IsDigit(c) && sb.Length < 6) sb.Append(c);
            string clean = sb.ToString();
            if (clean != fCode.Box.Text)
            {
                fCode.Box.Text = clean;
                fCode.Box.SelectionStart = clean.Length;
            }
        }

        bool InputsValid()
        {
            if (selected == null) return false;
            if (fUser.Visible && fUser.Box.Text.Trim().Length == 0) return false;
            if (fPw.Visible && fPw.Box.Text.Length == 0) return false;
            if (selected.NeedsCode && fCode.Box.Text.Length != 6) return false;
            if (selected.NeedsSecond && fCode.Box.Text.Length == 0) return false;
            return true;
        }

        void UpdateConnectEnabled()
        {
            if (countdownActive) { btnConnect.Enabled = true; return; }
            if (connecting)
            {
                btnConnect.Enabled = !vpn.CancelRequested;
                return;
            }
            btnConnect.Enabled = !busy && vpn.CliPath != null && InputsValid();
        }

        void SetBusy(bool value, string buttonText)
        {
            busy = value;
            fUser.Enabled = fPw.Enabled = fCode.Enabled = fProfile.Enabled = !value;
            tglRemember.Enabled = !value;
            btnConnect.Text = buttonText ?? "Pripojiť";
            UpdateConnectEnabled();
        }

        void ShowNotice(NoticeKind kind, string text) { ShowNotice(kind, "", text, null, null, null, null); }

        // Hlásenie v oblasti krokov (pod „Zapamätať si meno“, nad Pripojiť) – v6.
        void ShowNotice(NoticeKind kind, string title, string text, string linkA, MethodInvoker actA, string linkB, MethodInvoker actB)
        {
            if (!connecting) steps.Stop();
            noticeOn = true;
            certNoticeShown = false;
            noticeActA = actA;
            noticeActB = actB;
            notice.Width = Px(W - 56);
            notice.Show(kind, title, text, linkA, linkB);
            LayoutAll();
        }

        void HideNotice()
        {
            noticeOn = false;
            certNoticeShown = false;
            notice.Visible = false;
        }

        void CancelConnect()
        {
            vpn.CancelRequested = true;
            btnConnect.Text = "Ruším…";
            UpdateConnectEnabled();
        }

        void RunInBackground(ThreadStart work)
        {
            var t = new Thread(work);
            t.IsBackground = true;
            t.Start();
        }

        void UI(MethodInvoker action)
        {
            if (IsDisposed) return;
            try { BeginInvoke(action); } catch (InvalidOperationException) { }
        }

        // ---------- štart: načítať profily, zistiť stav

        void Startup()
        {
            if (vpn.CliPath == null)
            {
                ShowNotice(NoticeKind.Error, "Nenašiel sa Cisco Secure Client (vpncli.exe). Nainštalujte ho alebo nastavte VpncliPath v súbore FiremnaVPN.ini.");
                if (!Visible) tray.ShowBalloonTip(8000, cfg.AppTitle, "Nenašiel sa Cisco Secure Client. Kliknutím otvoríte okno.", ToolTipIcon.Error);
                UpdateConnectEnabled();
                return;
            }
            LoadProfiles(true);
        }

        void CheckInitialState()
        {
            SetBusy(true, "Zisťujem stav…");
            RunInBackground(delegate
            {
                string state = "Unknown";
                string ip = null, server = null;
                TimeSpan? dur = null;
                try
                {
                    state = vpn.GetState();
                    if (state == "Connected" || state == "Reconnecting") vpn.GetStats(out ip, out dur, out server);
                }
                catch { }
                UI(delegate
                {
                    SetBusy(false, null);
                    if (state == "Connected") OnConnected(selected, fUser.Box.Text.Trim(), ip, server, dur, false);
                    else if (state == "Reconnecting") { OnConnected(selected, fUser.Box.Text.Trim(), ip, server, dur, false); SetReconnecting(true); }
                    else FocusFirstEmpty();
                    if (openSettingsOnStart) { openSettingsOnStart = false; OpenSettings(); }
                });
            });
        }

        void FocusFirstEmpty()
        {
            if (fUser.Visible && fUser.Box.Text.Trim().Length == 0) fUser.Box.Focus();
            else if (fPw.Visible && fPw.Box.Text.Length == 0) fPw.Box.Focus();
            else if (fCode.Visible) fCode.Box.Focus();
            else btnConnect.Focus();
        }

        // ---------- pripojenie

        void DoConnect()
        {
            if (busy || !InputsValid() || vpn.CliPath == null || selected == null) return;
            var prof = selected;
            string user = fUser.Visible ? fUser.Box.Text.Trim() : "";
            string password = "", second = "";
            if (prof.NeedsPassword) password = fPw.Box.Text + (prof.NeedsCode ? fCode.Box.Text : ""); // heslo + kód spolu
            if (prof.NeedsSecond) second = fCode.Box.Text;
            SaveRemembered();
            RegSet("LastItem", prof.Key);
            HideNotice();
            SetBusy(true, "Pripájam…  (kliknutím zrušíte)");
            connecting = true;
            btnConnect.Busy = true;
            AcceptButton = null;
            UpdateConnectEnabled();
            steps.Start();
            LayoutAll();

            RunInBackground(delegate
            {
                ConnectResult result;
                string err = "";
                string ip = null, server = null;
                TimeSpan? dur = null;
                try
                {
                    result = vpn.Connect(prof, user, password, second, delegate(int st, string m)
                    {
                        UI(delegate { if (connecting) { steps.Set(st, m); LayoutAll(); } });
                    });
                    err = vpn.LastError;
                    if (result == ConnectResult.Connected) vpn.GetStats(out ip, out dur, out server);
                }
                catch (Exception ex)
                {
                    result = ConnectResult.Failed;
                    err = ex.Message;
                }
                password = null; second = null;

                UI(delegate
                {
                    btnConnect.Busy = false;
                    AcceptButton = btnConnect;
                    SetBusy(false, null);
                    fCode.Box.Text = "";          // kód je jednorazový
                    connecting = false;
                    UpdateConnectEnabled();
                    switch (result)
                    {
                        case ConnectResult.Connected:
                            steps.Set(4, null);
                            fPw.Box.Text = "";
                            OnConnected(prof, user, ip, server, dur, false, false);
                            if (cfg.HideAfterSeconds == 0) { steps.Stop(); SwitchToConnectedView(); HideAfterConnect(); }
                            else if (cfg.HideAfterSeconds < 0) { steps.Stop(); SwitchToConnectedView(); }
                            else StartCountdown(cfg.HideAfterSeconds);
                            break;
                        case ConnectResult.LoginFailed:
                            if (steps.Current < 1) steps.Current = 1;
                            steps.Fail(prof.NeedsCode
                                ? "Prihlásenie zlyhalo. Skontrolujte heslo a zadajte nový kód z aplikácie."
                                : "Prihlásenie zlyhalo. Skontrolujte prihlasovacie údaje.");
                            LayoutAll();
                            if (fPw.Visible) { fPw.Box.Focus(); fPw.Box.SelectAll(); }
                            break;
                        case ConnectResult.NeedUser:
                            steps.Stop();
                            RegSet("NeedUser:" + prof.HostName, "1");
                            ShowNotice(NoticeKind.Info, "Toto pripojenie si pýta aj používateľské meno. Doplňte ho a pripojte sa znova – nabudúce už bude pole zobrazené.");
                            LayoutAll();
                            fUser.Box.Focus();
                            break;
                        case ConnectResult.Cancelled:
                            steps.Stop();
                            ShowNotice(NoticeKind.Info, "Pripájanie bolo zrušené.");
                            FocusFirstEmpty();
                            break;
                        case ConnectResult.OtherClientRunning:
                            steps.Fail("Pripojenie si drží iná Cisco aplikácia. Ukončte Cisco Secure Client (pravý klik na jeho ikonu v lište → Ukončiť) a skúste znova.");
                            LayoutAll();
                            break;
                        default:
                            if (prof.Auth == AuthMode.Certifikat && certStatus != null && (certStatus.Missing || certStatus.Expired))
                                err = (certStatus.Missing ? "Na počítači chýba osobný certifikát. "
                                                          : "Váš osobný certifikát vypršal " + certStatus.Best.ValidTo + ". ") + err;
                            steps.Fail("Pripojenie sa nepodarilo. " + err);
                            LayoutAll();
                            FocusFirstEmpty();
                            break;
                    }
                    if (pendingReload && !connected) ReloadSettings();
                });
            });
        }

        void OnConnected(VpnProfile prof, string user, string ip, string server, TimeSpan? duration, bool hideToTray, bool switchView = true)
        {
            connected = true;
            connectedProfile = prof;
            reconnecting = false;
            badge.Reconnecting = false;
            lblConnTitle.Text = "Pripojené";
            pollTimer.Interval = 15000;
            connectedSince = DateTime.Now - (duration.HasValue ? duration.Value : TimeSpan.Zero);
            string name = prof != null ? prof.Name : "–";
            details.Set(0, name);
            details.Set(1, !string.IsNullOrEmpty(prof != null ? prof.Address : null) ? prof.Address : (server ?? (prof != null ? prof.HostName : "–")));
            details.Set(2, user.Length > 0 ? user : "–");
            details.Set(3, string.IsNullOrEmpty(ip) ? "–" : ip);
            UpdateTransfer();
            lblConnText.Text = "Ste pripojený/á cez " + name + ". Okno môžete zavrieť, VPN beží ďalej v pozadí.";
            UpdateDuration();
            UpdateCertDetails();

            if (switchView) SwitchToConnectedView();
            else LayoutAll();

            Icon = iconOn;
            tray.Icon = iconOn;
            tray.Text = TrayText(cfg.AppTitle + " – pripojené: " + name);
            miDisconnect.Enabled = true;
            miExit.Text = "Ukončiť (odpojí VPN)";

            secTimer.Start();
            pollTimer.Start();

            if (hideToTray) HideAfterConnect();
        }

        void SwitchToConnectedView()
        {
            HideNotice();
            loginPanel.Visible = false;
            connPanel.Visible = true;
            AcceptButton = null;
            LayoutAll();
        }

        void HideAfterConnect()
        {
            Hide();
            string name = connectedProfile != null ? connectedProfile.Name : cfg.AppTitle;
            tray.ShowBalloonTip(5000, "Pripojené: " + name,
                "Okno sa skrylo do lišty pri hodinách. Kliknutím na ikonu ho znova otvoríte.", ToolTipIcon.Info);
            balloonShown = true;
        }

        // ---------- odpočet do skrytia (v4)

        void StartCountdown(int seconds)
        {
            countdownActive = true;
            countdownTotal = seconds;
            countdownEnd = DateTime.Now.AddSeconds(seconds);
            fProfile.Enabled = fUser.Enabled = fPw.Enabled = fCode.Enabled = false;
            tglRemember.Enabled = false;
            btnConnect.Text = "Skryť do lišty teraz";
            btnConnect.LeadIcon = Ico.ArrowDownBar;
            btnConnect.Enabled = true;
            AcceptButton = btnConnect;
            steps.SetCountdown(seconds, 1f);
            LayoutAll();
            cdTimer.Start();
        }

        void CountdownTick()
        {
            if (!countdownActive) { cdTimer.Stop(); return; }
            double left = (countdownEnd - DateTime.Now).TotalMilliseconds;
            if (left <= 0) { FinishCountdown(true); return; }
            steps.SetCountdown((int)Math.Ceiling(left / 1000.0), (float)(left / (countdownTotal * 1000.0)));
        }

        // hide = true: skryť do lišty (odpočet dobehol / „Skryť teraz“); false: „Nechať otvorené“
        void FinishCountdown(bool hide)
        {
            if (!countdownActive) return;
            countdownActive = false;
            cdTimer.Stop();
            steps.Stop();
            btnConnect.LeadIcon = null;
            btnConnect.Text = "Pripojiť";
            fProfile.Enabled = fUser.Enabled = fPw.Enabled = fCode.Enabled = true;
            tglRemember.Enabled = true;
            if (connected)
            {
                SwitchToConnectedView();
                if (hide) HideAfterConnect();
            }
            else LayoutAll();
            UpdateConnectEnabled();
        }

        void OnDisconnected(string message)
        {
            if (countdownActive) { countdownActive = false; cdTimer.Stop(); steps.Stop(); btnConnect.LeadIcon = null; btnConnect.Text = "Pripojiť"; fProfile.Enabled = fUser.Enabled = fPw.Enabled = fCode.Enabled = true; tglRemember.Enabled = true; }
            connected = false;
            connectedProfile = null;
            vpn.LastBytesSent = null;
            vpn.LastBytesReceived = null;
            details.Set(TransferRow, "–");
            secTimer.Stop();
            pollTimer.Stop();
            pollTimer.Interval = 15000;
            reconnecting = false;
            badge.Reconnecting = false;
            lblConnTitle.Text = "Pripojené";

            connPanel.Visible = false;
            loginPanel.Visible = true;
            AcceptButton = btnConnect;
            btnDisconnect.Enabled = true;
            btnDisconnect.Text = "Odpojiť";
            miDisconnect.Enabled = false;
            miStatus.Text = "Nepripojené";
            miExit.Text = "Ukončiť";

            Icon = iconOff;
            tray.Icon = iconOff;
            tray.Text = TrayText(cfg.AppTitle + " – nepripojené (kliknite pre pripojenie)");

            LayoutAll();
            if (message != null)
            {
                ShowNotice(NoticeKind.Error, message);
                if (!Visible) tray.ShowBalloonTip(5000, cfg.AppTitle, message, ToolTipIcon.Warning);
            }
            else ApplySelection();
            UpdateConnectEnabled();
            if (pendingReload) ReloadSettings();
        }

        void UpdateDuration()
        {
            TimeSpan ts = DateTime.Now - connectedSince;
            string s = string.Format("{0:00}:{1:00}:{2:00}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
            details.Set(4, s);
            miStatus.Text = reconnecting ? "Obnovujem spojenie…" : "Pripojené · " + s;
        }

        const int TransferRow = 5;      // riadok „Prenesené“ v tabuľke podrobností (v9)

        void UpdateTransfer()
        {
            details.Set(TransferRow, VpnClient.FormatTransfer(vpn.LastBytesSent, vpn.LastBytesReceived));
        }

        // Stav sa kontroluje každých 15 s, počas obnovovania spojenia každé 3 s.
        // Prenesené dáta (stats) sa zisťujú len pri zobrazenom okne – v lište ich nikto nevidí.
        void PollState()
        {
            if (polling || !connected || busy || connecting) return;
            polling = true;
            bool wantStats = Visible && WindowState != FormWindowState.Minimized;
            RunInBackground(delegate
            {
                string state = "Unknown";
                bool gotStats = false;
                try
                {
                    state = vpn.GetState();
                    if (wantStats && state == "Connected")
                    {
                        string ip, server; TimeSpan? dur;
                        vpn.GetStats(out ip, out dur, out server);
                        gotStats = true;
                    }
                }
                catch { }
                UI(delegate
                {
                    polling = false;
                    if (!connected) return;
                    if (state == "Disconnected") { DroppedConnection(); return; }
                    bool rec = state == "Reconnecting" || state == "Connecting";
                    if (rec && !reconnecting) SetReconnecting(true);
                    else if (state == "Connected" && reconnecting) SetReconnecting(false);
                    if (gotStats) UpdateTransfer();     // pri obnovovaní ostáva posledná hodnota
                });
            });
        }

        // auto-reconnect: Cisco (služba vpnagent) obnovuje spojenie – len to ukázať
        void SetReconnecting(bool on)
        {
            reconnecting = on;
            badge.Reconnecting = on;
            string name = connectedProfile != null ? connectedProfile.Name : cfg.AppTitle;
            lblConnTitle.Text = on ? "Obnovujem spojenie…" : "Pripojené";
            lblConnText.Text = on
                ? "Spojenie sa prerušilo, Cisco ho obnovuje. Nič netreba robiť."
                : "Ste pripojený/á cez " + name + ". Okno môžete zavrieť, VPN beží ďalej v pozadí.";
            Icon = on ? iconReconnect : iconOn;
            tray.Icon = on ? iconReconnect : iconOn;
            tray.Text = TrayText(cfg.AppTitle + (on ? " – obnovujem spojenie…" : " – pripojené: " + name));
            pollTimer.Interval = on ? 3000 : 15000;
            UpdateDuration();
            LayoutAll();
            if (!on) tray.ShowBalloonTip(3000, cfg.AppTitle, "Spojenie obnovené: " + name, ToolTipIcon.Info);
        }

        // obnoviť sa nepodarilo – treba nové prihlásenie
        void DroppedConnection()
        {
            bool wasHidden = !Visible;
            OnDisconnected(null);
            string what = selected == null ? "Kliknite Pripojiť."
                : selected.NeedsCode ? "Zadajte heslo a nový kód z autentifikátora a kliknite Pripojiť."
                : selected.NeedsSecond ? "Zadajte heslá a kliknite Pripojiť."
                : selected.NeedsPassword ? "Zadajte heslo a kliknite Pripojiť."
                : "Kliknite Pripojiť.";
            ShowNotice(NoticeKind.Warning, "Spojenie sa prerušilo a treba sa znova prihlásiť.", what, null, null, null, null);
            if (wasHidden)
                tray.ShowBalloonTip(5000, cfg.AppTitle, "Spojenie sa prerušilo a treba sa znova prihlásiť.", ToolTipIcon.Warning);
            if (cfg.OpenWindowOnDrop) ShowFromTray();
        }

        // ---------- certifikáty (v7)

        void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume) UI(delegate { CheckCerts(true); });
        }

        // Zistí stav osobného certifikátu (na pozadí) a obnoví pole, hlásenie, ponuku a bublinu.
        void CheckCerts(bool balloon)
        {
            if (certChecking) return;
            certChecking = true;
            certTimer.Stop();
            certTimer.Start();
            var visible = VisibleProfiles();
            var config = cfg;
            RunInBackground(delegate
            {
                CertStatus st;
                try { st = CertStatus.Evaluate(config, visible); } catch { st = null; }
                UI(delegate
                {
                    certChecking = false;
                    if (st == null) return;
                    certStatus = st;
                    UpdateCertField();
                    UpdateCertNotice();
                    UpdateCertMenu();
                    UpdateCertDetails();
                    if (balloon) MaybeCertBalloon();
                    LayoutAll();
                });
            });
        }

        string CertProfileNames()
        {
            var names = new List<string>();
            foreach (var p in VisibleProfiles()) if (p.Auth == AuthMode.Certifikat) names.Add(p.Name);
            return names.Count > 0 ? string.Join(", ", names.ToArray()) : "VPN";
        }

        string CertContactText { get { return string.IsNullOrEmpty(cfg.CertContact) ? "IT oddelenie" : cfg.CertContact; } }

        static bool CertPostponed()
        {
            DateTime until = DateTime.MinValue;
            string v = RegGet("CertOdlozene");
            return v != null && DateTime.TryParse(v, System.Globalization.CultureInfo.InvariantCulture,
                       System.Globalization.DateTimeStyles.None, out until) && DateTime.Today < until;
        }

        void UpdateCertField()
        {
            var st = certStatus;
            if (st == null) { fCert.DisplayValue = "Zisťujem…"; fCert.Danger = false; }
            else if (st.Missing) { fCert.DisplayValue = "Chýba – kliknite a importujte"; fCert.Danger = true; }
            else if (st.Expired) { fCert.DisplayValue = st.Best.Subject + " · vypršal " + st.Best.ValidTo; fCert.Danger = true; }
            else { fCert.DisplayValue = st.Best.Subject + " · do " + st.Best.ValidTo; fCert.Danger = st.Warn; }
            fCert.Invalidate();
        }

        // Červené upozornenie na mieste krokov – len pri pripojení s certifikátom a keď nie je iné hlásenie.
        void UpdateCertNotice()
        {
            if (connecting || connected || countdownActive) return;
            if (noticeOn && !certNoticeShown) return;            // iné hlásenie má prednosť
            var st = certStatus;
            bool show = selected != null && selected.Auth == AuthMode.Certifikat && st != null &&
                        (st.Missing || (st.Warn && (st.Expired || !CertPostponed())));
            if (!show)
            {
                if (certNoticeShown) { HideNotice(); LayoutAll(); }
                return;
            }
            string title, text, linkA, linkB = null;
            MethodInvoker actB = null;
            if (st.Missing)
            {
                title = "Chýba osobný certifikát";
                text = "Pripojenie " + selected.Name + " sa prihlasuje certifikátom. Importujte ho (.p12 / .pfx) alebo požiadajte " +
                       CertContactText + ".";
                linkA = "Importovať certifikát…";
            }
            else if (st.Expired)
            {
                title = "Váš certifikát vypršal";
                text = "Pripojenie " + selected.Name + " nebude fungovať. Požiadajte " + CertContactText + " o nový certifikát.";
                linkA = "Importovať nový certifikát…";
            }
            else
            {
                title = "Váš certifikát vyprší " + st.DaysText;
                text = "Platí do " + st.Best.ValidTo + ". Požiadajte " + CertContactText + " o nový a importujte ho.";
                linkA = "Certifikáty…";
                linkB = "Pripomenúť zajtra";
                actB = delegate
                {
                    RegSet("CertOdlozene", DateTime.Today.AddDays(1).ToString("yyyy-MM-dd"));
                    HideNotice();
                    LayoutAll();
                };
            }
            ShowNotice(NoticeKind.Danger, title, text, linkA, delegate { OpenCerts(); }, linkB, actB);
            certNoticeShown = true;
        }

        void UpdateCertMenu()
        {
            var st = certStatus;
            bool show = st != null && st.Warn;
            miCert.Visible = show;
            if (show) miCert.Text = st.Expired ? "⚠ Certifikát vypršal…" : "⚠ Certifikát vyprší " + st.DaysText + "…";
        }

        // Pripojené: riadok „Certifikát“ v tabuľke podrobností (len pri pripojení s certifikátom).
        void UpdateCertDetails()
        {
            const int CertRow = TransferRow + 1;
            bool want = connected && connectedProfile != null && connectedProfile.Auth == AuthMode.Certifikat &&
                        certStatus != null && !certStatus.Missing;
            if (want)
            {
                string v = certStatus.Expired ? "vypršal " + certStatus.Best.ValidTo
                                              : "do " + certStatus.Best.ValidTo + " (" + certStatus.Days + " d)";
                if (details.Rows.Count <= CertRow) details.Rows.Add(new[] { "Certifikát", v });
                else details.Rows[CertRow][1] = v;
                details.DangerRow = certStatus.Warn ? CertRow : -1;
            }
            else if (details.Rows.Count > CertRow)
            {
                details.Rows.RemoveAt(CertRow);
                details.DangerRow = -1;
            }
            details.Height = Px(44 * details.Rows.Count);
            details.Invalidate();
        }

        // Bublina v lište: od CertWarnDays raz týždenne, od 14 dní raz denne, po vypršaní pri každom štarte.
        void MaybeCertBalloon()
        {
            var st = certStatus;
            if (st == null || !st.Warn) return;
            string today = DateTime.Today.ToString("yyyy-MM-dd");
            if (st.Expired)
            {
                if (expiredBalloonShown) return;
                expiredBalloonShown = true;
            }
            else
            {
                if (CertPostponed()) return;
                DateTime last = DateTime.MinValue;
                string lastS = RegGet("CertBublina");
                bool hasLast = lastS != null && DateTime.TryParse(lastS, System.Globalization.CultureInfo.InvariantCulture,
                                   System.Globalization.DateTimeStyles.None, out last);
                if (hasLast)
                {
                    double ago = (DateTime.Today - last.Date).TotalDays;
                    if (st.Days <= 14 ? ago < 1 : ago < 7) return;
                }
            }
            RegSet("CertBublina", today);
            string text = st.Expired
                ? "Váš osobný certifikát vypršal " + st.Best.ValidTo + ". Pripojenie " + CertProfileNames() + " nebude fungovať."
                : "Váš osobný certifikát vyprší " + st.DaysText + " (" + st.Best.ValidTo + "). Bez neho sa nepripojíte k " + CertProfileNames() + ".";
            tray.ShowBalloonTip(10000, cfg.AppTitle, text + " Kliknutím otvoríte Certifikáty.", ToolTipIcon.Warning);
            balloonOpensCerts = true;
        }

        void OpenCerts()
        {
            if (!Visible) ShowFromTray();
            using (var f = new CertsForm(T, cfg))
            {
                f.Icon = iconOff;
                f.ShowDialog(this);
            }
            CheckCerts(false);
        }

        // ---------- odpojenie, lišta, ukončenie, pomoc

        void DoDisconnect()
        {
            if (!connected || busy) return;
            busy = true;
            btnDisconnect.Enabled = false;
            btnDisconnect.Text = "Odpájam…";
            miDisconnect.Enabled = false;
            RunInBackground(delegate
            {
                try { vpn.Disconnect(); } catch { }
                UI(delegate
                {
                    busy = false;
                    OnDisconnected(null);
                    if (!Visible)
                        tray.ShowBalloonTip(3000, cfg.AppTitle, "VPN je odpojená.", ToolTipIcon.Info);
                    FocusFirstEmpty();
                });
            });
        }

        void HideToTray()
        {
            if (countdownActive) { FinishCountdown(true); return; }
            Hide();
            if (!balloonShown)
            {
                tray.ShowBalloonTip(4000, cfg.AppTitle + " beží ďalej",
                    "Okno je skryté v lište pri hodinách. Kliknutím na ikonu ho znova otvoríte.", ToolTipIcon.Info);
                balloonShown = true;
            }
        }

        void ShowFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            LayoutAll();
            Activate();
            BringToFront();
            if (!connected) FocusFirstEmpty();
            else PollState();       // hneď aktuálne prenesené dáta (v9)
            if (quickIssues.Count > 0) QuickCheck();   // správca mohol medzitým opraviť
        }

        // Nastavenia mení len správca: spustí sa nástroj FiremnaVPN-Nastavenia.exe cez UAC.
        // Po uložení dá nástroj aplikácii signál a tá si nastavenia načíta sama (ReloadSettings).
        void OpenSettings()
        {
            if (!Program.LaunchSettingsElevated())
                MessageBox.Show(this, "Nastavenia pripojení môže meniť len správca počítača (Windows administrátor).",
                    cfg.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ---------- nové nastavenia bez reštartu

        void StartReloadListener()
        {
            reloadTimer = new System.Windows.Forms.Timer();
            reloadTimer.Interval = 800;
            reloadTimer.Tick += delegate { reloadTimer.Stop(); ReloadSettings(); };
            try
            {
                bool created;
                reloadEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ReloadEventName, out created);
                var ev = reloadEvent;
                var th = new Thread(delegate()
                {
                    try { while (ev.WaitOne()) UI(delegate { reloadTimer.Stop(); reloadTimer.Start(); }); }
                    catch { }
                });
                th.IsBackground = true;
                th.Start();
            }
            catch { }
            try   // poistka: zmena súboru ini
            {
                iniWatcher = new FileSystemWatcher(Path.GetDirectoryName(Config.AppIniPath), Path.GetFileName(Config.AppIniPath));
                iniWatcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
                iniWatcher.Changed += delegate { UI(delegate { reloadTimer.Stop(); reloadTimer.Start(); }); };
                iniWatcher.Created += delegate { UI(delegate { reloadTimer.Stop(); reloadTimer.Start(); }); };
                iniWatcher.Renamed += delegate { UI(delegate { reloadTimer.Stop(); reloadTimer.Start(); }); };
                iniWatcher.EnableRaisingEvents = true;
            }
            catch { }
        }

        void ReloadSettings()
        {
            if (connecting || busy || connected)
            {
                // počas pripájania alebo pripojenia sa nič nemení – prevezme sa po odpojení (VPN sa neodpája)
                pendingReload = true;
                return;
            }
            pendingReload = false;
            cfg.Reload();
            if (Theme.For(cfg.Appearance).IsDark != T.IsDark)
                tray.ShowBalloonTip(5000, cfg.AppTitle, "Nový vzhľad sa prejaví po reštarte aplikácie.", ToolTipIcon.Info);
            Text = cfg.AppTitle;
            header.Title = cfg.AppTitle;
            header.Invalidate();
            LoadProfiles(false);
        }

        void ShowDetails()
        {
            var p = connected ? connectedProfile : selected;
            var sb = new StringBuilder();
            sb.AppendLine("Pripojenie: " + (p != null ? p.Name : "–"));
            if (p != null)
            {
                sb.AppendLine("Názov v Cisco: " + p.HostName);
                if (!string.IsNullOrEmpty(p.Address)) sb.AppendLine("Server: " + p.Address);
                if (!string.IsNullOrEmpty(p.XmlFile)) sb.AppendLine("XML profil: " + p.XmlFile);
                sb.AppendLine("Prihlásenie: " + p.AuthLabel);
            }
            sb.AppendLine("Stav: " + (connected ? "pripojené" : "nepripojené"));
            sb.AppendLine();
            sb.AppendLine("Cisco Secure Client: " + (vpn.CliPath != null ? vpn.CiscoVersion : "nenájdený"));
            sb.AppendLine("vpncli: " + (vpn.CliPath ?? "–"));
            sb.AppendLine("Lokálna politika Cisca – BypassDownloader: " + LocalPolicy.StateText);
            sb.AppendLine("Log: " + VpnClient.LogPath);
            sb.AppendLine("Nastavenia: " + (cfg.LoadedFiles.Count > 0 ? string.Join(", ", cfg.LoadedFiles.ToArray()) : "(žiadny súbor, predvolené)"));
            if (quickIssues.Count == 0)
            {
                MessageBox.Show(this, sb.ToString(), cfg.AppTitle + " – podrobnosti", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            // zbežná kontrola našla problém (v9) – opraviť ho môže len správca
            sb.AppendLine();
            sb.AppendLine("⚠ Kontrola počítača: " + quickIssues.Count + (quickIssues.Count == 1 ? " vec treba opraviť" : " veci treba opraviť"));
            foreach (var c in quickIssues) sb.AppendLine("   • " + c.Title + ": " + c.Detail);
            sb.AppendLine("Opraviť to môže len správca počítača.");
            sb.AppendLine();
            sb.AppendLine("Spustiť kontrolu ako správca teraz?");
            if (MessageBox.Show(this, sb.ToString(), cfg.AppTitle + " – podrobnosti", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                LaunchInstallCheck();
        }

        void ShowHelp()
        {
            MessageBox.Show(this,
                "1. Vyberte pripojenie (profil).\r\n" +
                "2. Vyplňte, čo okno žiada – meno, heslo, prípadne 6-miestny kód z aplikácie Authenticator.\r\n" +
                "3. Kliknite na Pripojiť. Po pripojení sa okno skryje do lišty pri hodinách.\r\n\r\n" +
                "Ak pripojenie zlyhá, podrobnosti sú v logu (koliesko → Otvoriť log). Pošlite ho správcovi.",
                cfg.AppTitle + " – pomoc", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void OpenPath(string path)
        {
            try
            {
                if (File.Exists(path)) Process.Start("notepad.exe", "\"" + path + "\"");
                else MessageBox.Show(this, "Súbor zatiaľ neexistuje:\r\n" + path, cfg.AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch { }
        }

        void DoExit()
        {
            if (connected)
            {
                var r = MessageBox.Show(this, "Ukončením aplikácie sa VPN odpojí. Pokračovať?", cfg.AppTitle,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (r != DialogResult.Yes) return;
                Cursor = Cursors.WaitCursor;
                try { vpn.Disconnect(); } catch { }
            }
            exiting = true;
            Close();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; // krížik len skryje okno do lišty (ako pôvodné Cisco); ukončiť = ponuka v lište
                HideToTray();
                return;
            }
            base.OnFormClosing(e);
        }

        // tmavý titulok okna (Windows 10 20H1+ / 11), na starších sa nič nestane
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (T != null && T.IsDark) Ui.DarkTitle(Handle);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            certTimer.Stop();
            tray.Visible = false;
            tray.Dispose();
            base.OnFormClosed(e);
        }
    }
}
