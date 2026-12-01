import AppKit
import FiremnaVPNCore
import SwiftUI

@main
struct FiremnaVPNApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) var delegate
    @StateObject private var model = AppModel.shared

    var body: some Scene {
        Window("Firemná VPN", id: "main") {
            MainView().environmentObject(model)
        }
        .windowStyle(.hiddenTitleBar)
        .windowResizability(.contentSize)
        .defaultPosition(.center)

        Window("Nastaviť pripojenia – Firemná VPN", id: "settings") {
            SettingsView().environmentObject(model)
        }
        .windowResizability(.contentSize)

        Window("Certifikáty – Firemná VPN", id: "certs") {
            CertificatesView().environmentObject(model)
        }
        .windowResizability(.contentSize)

        Window("Podrobnosti – Firemná VPN", id: "details") {
            DetailsView().environmentObject(model)
        }
        .windowResizability(.contentSize)

        Window("Firemná VPN – kontrola inštalácie", id: "kontrola") {
            KontrolaView().environmentObject(model)
        }
        .windowResizability(.contentSize)

        MenuBarExtra {
            MenuItems().environmentObject(model)
        } label: {
            MenuBarLabel().environmentObject(model)
        }
    }
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        let args = ProcessInfo.processInfo.arguments
        let atLogin = args.contains("--lista") || args.contains("--pri-prihlaseni")
        // Štart po prihlásení (LaunchAgent): režim pôvodné Cisco alebo „nespúšťať“ → hneď skončiť.
        if atLogin {
            let cfg = AdminConfig.load()
            if UserDefaults.standard.string(forKey: "rezim") == "Cisco" || cfg.poPrihlaseni == "Nespustat" {
                NSApp.terminate(nil)
                return
            }
        }
        NSApp.setActivationPolicy(.accessory)
        Task { @MainActor in
            AppModel.shared.start()
            // po prihlásení len ikona v lište (okno sa otvorí klikom na ikonu)
            if atLogin && AppModel.shared.cfg.poPrihlaseni != "Okno" && AppModel.shared.openRequest == nil {
                for w in NSApp.windows where (w.identifier?.rawValue ?? "").hasPrefix("main") { w.close() }
            }
        }
        if atLogin {
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) {
                Task { @MainActor in
                    if AppModel.shared.cfg.poPrihlaseni != "Okno" {
                        for w in NSApp.windows where (w.identifier?.rawValue ?? "").hasPrefix("main") { w.close() }
                    }
                }
            }
        }
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    /// Otvorenie z Aplikácií / Launchpadu, keď už beží → okno bežiacej kópie.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        Task { @MainActor in AppModel.shared.openRequest = "main" }
        return true
    }

    /// Dvojklik na .p12 / pretiahnutie na ikonu aplikácie → výmena certifikátu.
    func application(_ application: NSApplication, open urls: [URL]) {
        guard let u = urls.first(where: { ["p12", "pfx"].contains($0.pathExtension.lowercased()) }) else { return }
        Task { @MainActor in AppModel.shared.openReplace(u) }
    }
}

/// Ikona v lište – žije stále, preto otvára okná, o ktoré požiada model.
struct MenuBarLabel: View {
    @EnvironmentObject var m: AppModel
    @Environment(\.openWindow) var openWindow

    var body: some View {
        Image(nsImage: StatusIcon.make(filled: m.screen == .connected, dot: dot))
            .onChange(of: m.openRequest) { req in
                guard let req else { return }
                openWindow(id: req)
                NSApp.activate(ignoringOtherApps: true)
                m.openRequest = nil
            }
    }

    /// Sivá = nepripojené, oranžová = treba sa znova prihlásiť / certifikát končí / kontrola našla problém, bez bodky = pripojené.
    var dot: NSColor? {
        switch m.screen {
        case .connected: return m.certWarning != nil ? .systemOrange : nil
        case .connecting, .reconnecting: return .systemBlue
        case .login:
            if m.notice == .outage || m.certWarning != nil { return .systemOrange }
            return .systemGray
        }
    }
}

/// Ikona štítu v hornej lište; farba štítu sa riadi lištou (svetlá/tmavá), bodka ukazuje stav.
enum StatusIcon {
    static func make(filled: Bool, dot: NSColor?) -> NSImage {
        let size = NSSize(width: 20, height: 16)
        let img = NSImage(size: size, flipped: false) { _ in
            let cfg = NSImage.SymbolConfiguration(pointSize: 13, weight: .regular)
            if let sym = NSImage(systemSymbolName: filled ? "lock.shield.fill" : "shield", accessibilityDescription: nil)?
                .withSymbolConfiguration(cfg) {
                let r = NSRect(x: 1, y: (size.height - sym.size.height) / 2, width: sym.size.width, height: sym.size.height)
                sym.draw(in: r)
                if dot != nil {
                    NSColor.labelColor.set()
                    r.fill(using: .sourceAtop)
                }
            }
            if let dot {
                let d = NSRect(x: size.width - 8, y: 0.5, width: 7, height: 7)
                NSColor.windowBackgroundColor.setFill()
                NSBezierPath(ovalIn: d.insetBy(dx: -1, dy: -1)).fill()
                dot.setFill()
                NSBezierPath(ovalIn: d).fill()
            }
            return true
        }
        img.isTemplate = dot == nil
        img.accessibilityDescription = "Firemná VPN"
        return img
    }
}

/// Ponuka v lište aj pod kolieskom v okne.
struct MenuItems: View {
    @EnvironmentObject var m: AppModel
    @Environment(\.openWindow) var openWindow

    var body: some View {
        Text(statusLine)
        if m.screen == .login {
            Text("Firemná VPN – kliknite pre pripojenie")
        }
        if m.screen == .connected {
            Text("\(m.selected?.server ?? "") · \(m.stats.clientIP)")
        }
        if let w = m.certWarning {
            Text("Certifikát \(CertLogic.inDays(CertLogic.daysLeft(w.notAfter))) (\(CertLogic.format(w.notAfter)))")
        }
        Divider()
        if m.screen == .connected || m.screen == .reconnecting {
            Button("Odpojiť") { m.disconnect() }
        } else {
            Button("Pripojiť…") { open("main") }.disabled(m.screen != .login)
        }
        Button("Otvoriť okno") { open("main") }
        Divider()
        if m.certWarning != nil {
            Button("Vymeniť certifikát…") { m.openReplace(); open("main") }
        }
        Button("Certifikáty…") { open("certs") }
        Button("Podrobnosti…") { open("details") }
        if !m.quickProblems.isEmpty {
            Button("Spustiť kontrolu (správca)…") { m.kontrolaPoInstalacii = false; open("kontrola") }
        }
        Button("Nastaviť pripojenia…") { open("settings") }
        Menu("Vzhľad") {
            Button("Podľa systému") { setLook("") }
            Button("Svetlý") { setLook("Svetly") }
            Button("Tmavý") { setLook("Tmavy") }
        }
        Button("Otvoriť log") { NSWorkspace.shared.open(m.cli.logURL) }
        Divider()
        if m.mode == "Cisco" {
            Button("Prepnúť na Firemnú VPN") { m.setMode("FiremnaVPN") }
        } else {
            Button("Obnoviť pôvodné Cisco") { m.setMode("Cisco") }
        }
        Button("Ukončiť Firemnú VPN") { NSApp.terminate(nil) }.keyboardShortcut("q")
    }

    var statusLine: String {
        switch m.screen {
        case .connected: return "Pripojené k \(m.selected?.name ?? "")"
        case .connecting: return "Pripájam…"
        case .reconnecting: return "Obnovujem spojenie…"
        case .login: return m.notice == .outage ? "Spojenie sa prerušilo" : "○  Nepripojené"
        }
    }

    func open(_ id: String) {
        openWindow(id: id)
        NSApp.activate(ignoringOtherApps: true)
    }

    func setLook(_ v: String) {
        m.userState.vzhlad = v
        m.userState.save()
        m.applyAppearance()
    }
}
