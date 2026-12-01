import AppKit
import FiremnaVPNCore
import SwiftUI

/// Okno „Kontrola inštalácie“ (G1) – podľa Windows v9.
struct KontrolaView: View {
    @EnvironmentObject var m: AppModel
    @State private var rows: [CheckRow] = []
    @State private var busy = false
    @State private var result = ""
    @State private var when = Date()

    var problems: [CheckRow] { rows.filter { $0.status == .err || $0.status == .warn } }
    var fixable: [CheckRow] { rows.filter { ($0.status == .err || $0.status == .warn) && $0.fix != nil && $0.fix != .openSettings } }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 14) {
                RoundedRectangle(cornerRadius: 6).stroke(.white, lineWidth: 2).frame(width: 42, height: 42)
                    .overlay(Image(systemName: "checkmark.shield").font(.system(size: 20)).foregroundStyle(.white))
                VStack(alignment: .leading, spacing: 2) {
                    Text("Kontrola inštalácie").font(.system(size: 16, weight: .bold))
                    Text("verzia \(AppInfo.version) · \(m.kontrolaPoInstalacii ? "spustené po inštalácii balíka" : "spustené ručne") · \(when.formatted(date: .numeric, time: .shortened))")
                        .font(.system(size: 12)).foregroundStyle(Color(hex: 0xD5E0F0))
                }
                Spacer()
            }
            .foregroundStyle(.white)
            .padding(.horizontal, 22)
            .frame(height: 72)
            .background(Color(hex: 0x1F4A86))

            VStack(alignment: .leading, spacing: 10) {
                summary
                VStack(spacing: 0) {
                    header
                    ForEach(rows) { r in
                        Divider()
                        row(r)
                    }
                }
                .overlay(RoundedRectangle(cornerRadius: 8).stroke(Color(hex: 0xE6EBF2)))
                if !result.isEmpty {
                    Text(result).font(.system(size: 12)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 22)
            .padding(.top, 14)

            Divider()
            HStack(spacing: 8) {
                Text("Protokol: \(Kontrola.logURL.path.replacingOccurrences(of: NSHomeDirectory(), with: "~"))")
                    .font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                Spacer()
                Button("Uložiť protokol…") { saveProtocol() }
                Button("Otvoriť nastavenia") { m.openRequest = "settings" }
                Button("Zavrieť") { Windows.close("kontrola") }
                Button("Opraviť všetko") { Task { await fixAll() } }
                    .buttonStyle(.borderedProminent)
                    .disabled(fixable.isEmpty || busy)
            }
            .padding(.horizontal, 22)
            .frame(height: 60)
        }
        .frame(width: 900, height: 720)
        .onAppear { refresh() }
    }

    @ViewBuilder var summary: some View {
        let n = fixable.count
        if busy {
            HStack(spacing: 10) { ProgressView().controlSize(.small); Text("Kontrolujem a opravujem…") }
                .frame(maxWidth: .infinity, alignment: .leading).padding(10)
        } else if problems.isEmpty {
            box(ok: true) {
                Text("Všetko je v poriadku.").bold() + Text(" Firemná VPN je nainštalovaná a nastavená správne.")
            }
        } else {
            box(ok: false) {
                Text("\(problems.count) \(problems.count == 1 ? "vec treba" : (problems.count < 5 ? "veci treba" : "vecí treba")) opraviť.").bold()
                    + Text(n > 0 ? " Stlačte „Opraviť všetko“ a potvrďte Touch ID – reštart služby Cisca preruší VPN." : " Opravte ich v nastaveniach alebo preinštalovaním balíka.")
            }
        }
    }

    func box(ok: Bool, _ t: () -> Text) -> some View {
        HStack(spacing: 10) {
            Image(systemName: ok ? "checkmark.circle.fill" : "exclamationmark.triangle")
                .foregroundStyle(ok ? Color(hex: 0x0E7A0D) : Color(hex: 0xB26A00))
            t().font(.system(size: 14)).foregroundStyle(ok ? Color(hex: 0x0E5C0D) : Color(hex: 0x7A4A00))
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 14).padding(.vertical, 10)
        .background(RoundedRectangle(cornerRadius: 8).fill(ok ? Color(hex: 0xF1FAF1) : Color(hex: 0xFFF4E5)))
        .overlay(RoundedRectangle(cornerRadius: 8).stroke(ok ? Color(hex: 0x9FD89F) : Color(hex: 0xF3C07A)))
    }

    var header: some View {
        HStack(spacing: 10) {
            Text("").frame(width: 22)
            Text("Čo").frame(width: 200, alignment: .leading)
            Text("Zistenie").frame(maxWidth: .infinity, alignment: .leading)
            Text("Stav").frame(width: 110)
        }
        .font(.system(size: 12, weight: .semibold)).foregroundStyle(Color(hex: 0x4F5F75))
        .padding(.horizontal, 14).padding(.vertical, 8)
        .background(Color(hex: 0xF4F7FB))
    }

    func colors(_ s: CheckStatus) -> (String, Color, Color) {
        switch s {
        case .ok: return ("✓", Color(hex: 0x0E7A0D), Color(hex: 0xE9F6E9))
        case .warn: return ("!", Color(hex: 0x8A5300), Color(hex: 0xFFF1DB))
        case .err: return ("✕", Color(hex: 0xB42318), Color(hex: 0xFDECEA))
        case .info: return ("i", Color(hex: 0x1F4A86), Color(hex: 0xEAF2FC))
        }
    }

    func row(_ r: CheckRow) -> some View {
        let c = colors(r.status)
        return HStack(spacing: 10) {
            Text(c.0).font(.system(size: 13, weight: .bold)).foregroundStyle(c.1).frame(width: 22)
            Text(r.title).font(.system(size: 13, weight: .medium)).frame(width: 200, alignment: .leading)
            Text(r.detail).font(.system(size: 13)).foregroundStyle(Color(hex: 0x4F5F75))
                .frame(maxWidth: .infinity, alignment: .leading).fixedSize(horizontal: false, vertical: true)
            Group {
                if r.fix == .openSettings && r.status != .ok {
                    Button(r.tag) { m.openRequest = "settings" }.buttonStyle(.plain)
                } else {
                    Text(r.tag)
                }
            }
            .font(.system(size: 12, weight: .semibold)).foregroundStyle(c.1)
            .padding(.horizontal, 6).padding(.vertical, 3)
            .frame(width: 110)
            .background(RoundedRectangle(cornerRadius: 4).fill(c.2))
        }
        .padding(.horizontal, 14).padding(.vertical, 8)
    }

    func refresh() {
        when = Date()
        rows = Kontrola.run(m)
        Kontrola.appendLog(Kontrola.protocolText(rows))
        m.runQuickCheck()
    }

    func fixAll() async {
        busy = true
        result = await Kontrola.fix(rows, m)
        try? await Task.sleep(nanoseconds: 1_500_000_000)
        busy = false
        refresh()
    }

    func saveProtocol() {
        let p = NSSavePanel()
        p.nameFieldStringValue = "FiremnaVPN-kontrola.txt"
        guard p.runModal() == .OK, let u = p.url else { return }
        try? Kontrola.protocolText(rows).write(to: u, atomically: true, encoding: .utf8)
    }
}

/// Okno „Podrobnosti“ so zbežnou kontrolou (G2).
struct DetailsView: View {
    @EnvironmentObject var m: AppModel
    @State private var bypass: Bool?
    @State private var guiOff = true
    @State private var service = true

    var body: some View {
        VStack(alignment: .leading, spacing: 9) {
            TimelineView(.periodic(from: .now, by: 1)) { ctx in
                kv("Pripojenie", connText(ctx.date))
            }
            kv("Prenesené", m.screen == .connected ? m.transferText : "–")
            kv("Cisco Secure Client", ciscoText)
            kv("Lokálna politika Cisca – BypassDownloader", bypassText)
            kv("Pôvodné okno Cisca", guiText, warn: m.mode != "Cisco" && !guiOff)
            kv("Po prihlásení", loginText)
            kv("Certifikát", certText)
            kv("Verzia", versionText)
            if !m.quickProblems.isEmpty {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Kontrola Macu: \(m.quickProblems.count) \(m.quickProblems.count == 1 ? "vec treba" : "veci treba") opraviť")
                        .fontWeight(.semibold).foregroundStyle(Color(hex: 0x7A4A00))
                    ForEach(m.quickProblems, id: \.self) { Text($0).foregroundStyle(Color(hex: 0x5C4210)) }
                    Text("Opraviť to môže len správca Macu.").foregroundStyle(Color(hex: 0x5C4210))
                    Button("Spustiť kontrolu (správca)…") { m.openRequest = "kontrola" }
                        .buttonStyle(.link).fontWeight(.semibold)
                }
                .padding(10)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(RoundedRectangle(cornerRadius: 8).fill(Color(hex: 0xFFF4E5)))
                .overlay(RoundedRectangle(cornerRadius: 8).stroke(Color(hex: 0xF3C07A)))
                .padding(.top, 6)
            }
            Text("Kontroluje sa pri štarte a raz denne, bez hesla: okno Cisca, BypassDownloader, služba Cisca, zhoda verzií aplikácie a pomocníka. Bez hlásenia v Centre hlásení – rovnaká položka je aj v ponuke ikony v lište.")
                .font(.system(size: 12)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
            Divider()
            HStack {
                Button("Otvoriť log") { NSWorkspace.shared.open(m.cli.logURL) }.buttonStyle(.link)
                Spacer()
                Button("Kopírovať") { copy() }
                Button("Zavrieť") { Windows.close("details") }.keyboardShortcut(.defaultAction)
            }
        }
        .font(.system(size: 13))
        .padding(20)
        .frame(width: 480, height: 540)
        .onAppear {
            bypass = LocalPolicy.bypass(file: LocalPolicy.path())
            guiOff = CiscoSystem.guiDisabled()
            service = CiscoSystem.serviceRunning()
            m.runQuickCheck()
        }
    }

    func connText(_ now: Date) -> String {
        guard m.screen == .connected else { return "nepripojené" }
        let secs = Int(now.timeIntervalSince(m.connectedSince ?? now))
        return (m.selected?.name ?? "") + " · pripojené " + CiscoParse.formatDuration(secs)
    }

    var ciscoText: String {
        let v = m.ciscoVersion.isEmpty ? "?" : m.ciscoVersion
        return v + " · služba " + (service ? "beží" : "nebeží")
    }

    var bypassText: String {
        switch bypass {
        case true?: return "áno"
        case false?: return "nie"
        case nil: return "neznáme"
        }
    }

    var guiText: String {
        if m.mode == "Cisco" { return "používa sa (režim pôvodné Cisco)" }
        return guiOff ? "odstavené" : "spúšťa sa po prihlásení"
    }

    var loginText: String {
        switch m.cfg.poPrihlaseni {
        case "Okno": return "otvorí sa okno"
        case "Nespustat": return "nespúšťa sa"
        default: return "Firemná VPN v lište"
        }
    }

    var certText: String {
        guard let c = m.currentCert else { return "–" }
        return c.subject + " · do " + CertLogic.format(c.notAfter)
    }

    var versionText: String {
        AppInfo.version + " · pomocník " + (CiscoSystem.helperVersion() ?? "chýba")
    }

    func kv(_ k: String, _ v: String, warn: Bool = false) -> some View {
        HStack(alignment: .top) {
            Text(k).foregroundStyle(Color(hex: 0x4F5F75))
            Spacer(minLength: 12)
            Text(v).multilineTextAlignment(.trailing)
                .foregroundStyle(warn ? Color(hex: 0x8A5300) : .primary)
                .fontWeight(warn ? .semibold : .regular)
        }
    }

    func copy() {
        var s = "Firemná VPN \(AppInfo.version)\n"
        s += "Cisco Secure Client: \(m.ciscoVersion), služba \(service ? "beží" : "nebeží")\n"
        s += "BypassDownloader: \(bypassText)\n"
        s += "Pôvodné okno Cisca: \(guiOff ? "odstavené" : "spúšťa sa")\n"
        for p in m.quickProblems { s += "Problém: \(p)\n" }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(s, forType: .string)
    }
}
