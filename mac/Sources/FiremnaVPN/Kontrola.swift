import AppKit
import FiremnaVPNCore
import Foundation

/// Kontrola inštalácie (v9): čo je v poriadku, čo treba opraviť a ako.
enum CheckStatus { case ok, warn, err, info }

enum CheckFix { case ciscoGui, bypass, agent, openSettings }

struct CheckRow: Identifiable {
    var id: String { title }
    var title: String
    var detail: String
    var status: CheckStatus
    var tag: String
    var fix: CheckFix?
}

@MainActor
enum Kontrola {
    static var logURL: URL {
        FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Library/Logs/FiremnaVPN/kontrola.log")
    }

    /// Úplná kontrola (okno Kontrola inštalácie). Číta sa bez práv správcu; opravy idú cez Touch ID.
    static func run(_ m: AppModel) -> [CheckRow] {
        var rows: [CheckRow] = []
        func add(_ t: String, _ d: String, _ s: CheckStatus, _ tag: String? = nil, _ fix: CheckFix? = nil) {
            let def: String
            switch s {
            case .ok: def = "V poriadku"
            case .warn: def = "Upozornenie"
            case .err: def = "Chyba"
            case .info: def = "Info"
            }
            rows.append(CheckRow(title: t, detail: d, status: s, tag: tag ?? def, fix: fix))
        }
        let app = AppInfo.version

        // Cisco + služba
        if m.cli.available {
            let v = m.ciscoVersion.isEmpty ? m.cli.version() : m.ciscoVersion
            let running = CiscoSystem.serviceRunning()
            add("Cisco Secure Client", "\(v.isEmpty ? "nainštalované" : v), služba Cisca \(running ? "beží" : "nebeží")",
                running ? .ok : .err, running ? nil : "Reštart Macu")
        } else {
            add("Cisco Secure Client", "nenašlo sa (chýba príkaz vpn) – nainštalujte Cisco Secure Client", .err, "Chýba")
        }

        // profily
        let files = m.profileFiles
        let hosts = files.flatMap(\.hosts)
        let bad = files.filter { !$0.error.isEmpty }
        if files.isEmpty {
            add("VPN profily", "žiadny XML profil v \(Profiles.dir(forCli: m.cli.path))", .err, "Chýba", .openSettings)
        } else if !bad.isEmpty {
            add("VPN profily", "\(bad.count) profil sa nedá prečítať: \(bad.map(\.name).joined(separator: ", "))", .warn, "Otvoriť", .openSettings)
        } else {
            add("VPN profily", "\(files.count) \(files.count == 1 ? "profil" : "profily"), \(hosts.count) pripojenia: " +
                m.visibleItems.map(\.name).joined(separator: ", "), .ok)
        }

        // aplikácia a pomocník
        let helper = CiscoSystem.helperVersion()
        let tool = FileManager.default.isExecutableFile(atPath: Bundle.main.bundlePath + "/Contents/MacOS/firemnavpn-tool")
        if helper == nil {
            add("Aplikácia a pomocník", "\(app) – chýba pomocník pre správcu (preinštalujte balík)", .err, "Preinštalovať")
        } else if helper != app || !tool {
            add("Aplikácia a pomocník", "aplikácia \(app), pomocník \(helper ?? "?")\(tool ? "" : ", chýba firemnavpn-tool") – preinštalujte balík",
                .warn, "Preinštalovať")
        } else {
            add("Aplikácia a pomocník", "\(app) – aplikácia aj pomocník pre správcu, súbory kompletné", .ok)
        }

        // nezaradené pripojenia z Cisca
        let configured = Set(m.cfg.polozky.map { $0.cisco.lowercased() })
        let loose = hosts.map(\.hostName).filter { !configured.contains($0.lowercased()) }
        if loose.isEmpty {
            add("Nastavenia pripojení", "všetky pripojenia z Cisca sú nastavené", .ok)
        } else {
            add("Nastavenia pripojení", "\(loose.count) \(loose.count == 1 ? "pripojenie" : "pripojenia") z Cisca nie je zaradené: \(loose.joined(separator: ", "))",
                .warn, "Otvoriť", .openSettings)
        }

        // pôvodné okno Cisca
        if m.mode == "Cisco" {
            add("Pôvodné okno Cisca", "zámerne zapnuté (režim pôvodné Cisco)", .info)
        } else if CiscoSystem.guiDisabled() {
            add("Pôvodné okno Cisca", "odstavené, VPN služba Cisca beží ďalej", .ok)
        } else {
            add("Pôvodné okno Cisca", "znova sa spúšťa po prihlásení (typicky po aktualizácii Cisca)", .err, "Odstaví sa", .ciscoGui)
        }

        // BypassDownloader
        let pol = LocalPolicy.path()
        switch LocalPolicy.bypass(file: pol) {
        case true?: add("BypassDownloader", "zapnuté v \(pol)", .ok)
        case false?: add("BypassDownloader", "vypnuté v \(pol) – Cisco môže sťahovať profily a aktualizácie zo servera", .err, "Zapne sa", .bypass)
        case nil: add("BypassDownloader", "chýba v \(pol)", .err, "Zapne sa", .bypass)
        }

        // štart po prihlásení
        if m.mode == "Cisco" {
            add("Štart po prihlásení", "vypnutý (režim pôvodné Cisco)", .info)
        } else if m.cfg.poPrihlaseni == "Nespustat" {
            add("Štart po prihlásení", "správca nastavil: nespúšťať", .info)
        } else if CiscoSystem.agentEnabled() {
            add("Štart po prihlásení", m.cfg.poPrihlaseni == "Okno" ? "otvorí sa okno" : "Firemná VPN v lište (len ikona)", .ok)
        } else {
            add("Štart po prihlásení", "chýba – má byť: \(m.cfg.poPrihlaseni == "Okno" ? "okno" : "ikona v lište")", .err, "Opraví sa", .agent)
        }

        // Touch ID pre správcu
        if helper == nil {
            add("Touch ID pre správcu", "bez pomocníka – nastavenia sa odomknú menom a heslom správcu", .warn, "Preinštalovať")
        } else if Admin.helperReady() {
            add("Touch ID pre správcu", "pomocník a pravidlo sudo pre skupinu admin", .ok)
        } else {
            add("Touch ID pre správcu", "tento účet nie je správca Macu – nastavenia odomkne meno a heslo správcu", .info)
        }

        // certifikáty
        let cas = CertStore.packagedCAs()
        var certText = cas.isEmpty ? "CA z balíka: žiadna" : "CA OK (\(cas.count))"
        if let w = m.certWarning {
            certText += " · osobný \(CertLogic.inDays(CertLogic.daysLeft(w.notAfter))) (\(NSUserName()))"
        }
        add("Certifikáty", certText, .info)

        // záznam inštalácie
        if let v = CiscoSystem.pkgVersion() {
            add("Inštalácia", "jeden záznam org.xceratum.firemnavpn.pkg \(v)", v == app ? .ok : .warn, v == app ? nil : "Preinštalovať")
        } else {
            add("Inštalácia", "aplikácia nebola nainštalovaná balíkom .pkg", .warn, "Preinštalovať")
        }
        return rows
    }

    static func protocolText(_ rows: [CheckRow]) -> String {
        let f = DateFormatter()
        f.dateFormat = "yyyy-MM-dd HH:mm:ss"
        var s = "=== Kontrola inštalácie \(f.string(from: Date())) · Firemná VPN \(AppInfo.version) · \(Host.current().localizedName ?? "Mac") ===\n"
        for r in rows {
            let mark: String
            switch r.status {
            case .ok: mark = "OK  "
            case .warn: mark = "UPOZ"
            case .err: mark = "CHYB"
            case .info: mark = "INFO"
            }
            s += "[\(mark)] \(r.title): \(r.detail)\n"
        }
        return s
    }

    static func appendLog(_ text: String) {
        let fm = FileManager.default
        try? fm.createDirectory(at: logURL.deletingLastPathComponent(), withIntermediateDirectories: true)
        var old = ""
        if let d = fm.contents(atPath: logURL.path), d.count < 256 * 1024 { old = String(decoding: d, as: UTF8.self) }
        try? Data((old + text + "\n").utf8).write(to: logURL, options: .atomic)
    }

    /// Opraví, čo sa dá. Akcie s právami správcu idú cez Touch ID (jedno overenie platí 5 minút).
    static func fix(_ rows: [CheckRow], _ m: AppModel) async -> String {
        var done: [String] = []
        var failed: [String] = []
        for r in rows where r.status == .err || r.status == .warn {
            switch r.fix {
            case .ciscoGui?:
                CiscoSystem.disableCiscoGUI()
                done.append("pôvodné okno Cisca odstavené")
            case .agent?:
                if !FileManager.default.fileExists(atPath: CiscoSystem.agentPlist) {
                    let src = Shell.q(Bundle.main.bundlePath + "/Contents/Resources/org.xceratum.firemnavpn.plist")
                    let res = await Admin.perform(["agent"], fallback: "install -m 644 \(src) \(Shell.q(CiscoSystem.agentPlist))", reason: "nastaviť spúšťanie Firemnej VPN po prihlásení")
                    if res.code != 0 { failed.append("štart po prihlásení: \(res.out)"); continue }
                }
                CiscoSystem.enableAgent()
                done.append("štart po prihlásení zapnutý")
            case .bypass?:
                let res = await Admin.perform(["bypassdownloader", "on", "--restart"], fallback: bypassFallback(true), reason: "zapnúť BypassDownloader v Cisco")
                if res.code == 0 { done.append("BypassDownloader zapnutý, služba Cisca reštartovaná") } else if !Shell.cancelled(res) { failed.append("BypassDownloader: \(res.out)") }
            case .openSettings?, nil:
                break
            }
        }
        var parts: [String] = []
        if !done.isEmpty { parts.append("Opravené: " + done.joined(separator: "; ") + ".") }
        if !failed.isEmpty { parts.append("Nepodarilo sa: " + failed.joined(separator: "; ") + ".") }
        let text: String = parts.joined(separator: " ")
        appendLog("--- opravy: " + (text.isEmpty ? "nič" : text))
        return text
    }

    /// Ten istý krok ako pomocník (záloha → zápis → reštart), pre Mac bez pomocníka.
    static func bypassFallback(_ on: Bool) -> String {
        let tool = Shell.q(Bundle.main.bundlePath + "/Contents/MacOS/firemnavpn-tool")
        let labels = CiscoSystem.serviceLabels.map { "launchctl kickstart -k system/\($0) 2>/dev/null" }.joined(separator: " || ")
        let lines: [String] = [
            "P=$(\(tool) cesta-politiky)",
            "T=$(mktemp \"$(dirname \"$P\")/.policy.XXXXXX\")",
            "\(tool) bypass \(on ? "on" : "off") \"$P\" \"$T\"",
            "R=$?",
            "if [ $R = 0 ]; then mkdir -p '/Library/Application Support/FiremnaVPN/zaloha'",
            "[ -f \"$P\" ] && cp -p \"$P\" \"/Library/Application Support/FiremnaVPN/zaloha/AnyConnectLocalPolicy_$(date +%Y%m%d-%H%M%S).xml\"",
            "chmod 644 \"$T\"",
            "mv -f \"$T\" \"$P\"",
            "(\(labels)) || true",
            "else rm -f \"$T\"",
            "[ $R = 10 ]",
            "fi",
        ]
        return lines.joined(separator: "; ")
    }

    /// Zbežná kontrola v aplikácii (pri štarte a raz denne, bez hesla, bez notifikácie).
    static func quick(_ m: AppModel) -> [String] {
        var p: [String] = []
        if m.mode != "Cisco" && !CiscoSystem.guiDisabled() {
            p.append("Po aktualizácii Cisca sa znova spúšťa jeho pôvodné okno.")
        }
        if LocalPolicy.bypass(file: LocalPolicy.path()) != true {
            p.append("BypassDownloader v lokálnej politike Cisca nie je zapnutý.")
        }
        if m.cli.available && !CiscoSystem.serviceRunning() {
            p.append("Služba Cisca nebeží.")
        }
        if let h = CiscoSystem.helperVersion(), h != AppInfo.version {
            p.append("Pomocník pre správcu má inú verziu (\(h)) ako aplikácia (\(AppInfo.version)).")
        }
        return p
    }
}
