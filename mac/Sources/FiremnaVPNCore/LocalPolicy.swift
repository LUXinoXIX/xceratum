import Foundation

/// Lokálna politika Cisca (`AnyConnectLocalPolicy.xml`) – nastavenie BypassDownloader.
/// Zápis mení len element BypassDownloader, ostatný obsah súboru ostáva tak, ako bol.
public enum LocalPolicy {
    public static let paths = [
        "/opt/cisco/secureclient/AnyConnectLocalPolicy.xml",   // Secure Client 5 (overiť na Macu)
        "/opt/cisco/anyconnect/AnyConnectLocalPolicy.xml",     // AnyConnect 4.x
    ]
    static let ns = "http://schemas.xmlsoap.org/encoding/"

    /// Súbor, ktorý platí na tomto Macu: existujúci, inak podľa nainštalovaného Cisca.
    public static func path(fileExists: (String) -> Bool = { FileManager.default.fileExists(atPath: $0) }) -> String {
        if let p = paths.first(where: fileExists) { return p }
        if !fileExists("/opt/cisco/secureclient"), fileExists("/opt/cisco/anyconnect") { return paths[1] }
        return paths[0]
    }

    /// true / false; nil = súbor chýba, element chýba alebo sa nedá prečítať.
    public static func bypass(xml: String) -> Bool? {
        guard xml.contains("AnyConnectLocalPolicy") else { return nil }
        guard let r = xml.range(of: #"<(?:[A-Za-z0-9_]+:)?BypassDownloader\s*>\s*([^<\s]*)\s*</"#, options: .regularExpression) else { return nil }
        let inner = xml[r]
        if inner.range(of: #">\s*true\s*<"#, options: [.regularExpression, .caseInsensitive]) != nil { return true }
        if inner.range(of: #">\s*false\s*<"#, options: [.regularExpression, .caseInsensitive]) != nil { return false }
        return nil
    }

    public static func bypass(file: String) -> Bool? {
        guard let d = FileManager.default.contents(atPath: file) else { return nil }
        return bypass(xml: String(decoding: d, as: UTF8.self))
    }

    public static func minimal(bypass on: Bool) -> String {
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <AnyConnectLocalPolicy xmlns="\(ns)" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:schemaLocation="\(ns) AnyConnectLocalPolicy.xsd">
        \t<BypassDownloader>\(on)</BypassDownloader>
        </AnyConnectLocalPolicy>

        """
    }

    /// Nový obsah súboru s BypassDownloader = `on`. Vráti nil, ak súbor nie je lokálna politika Cisca.
    public static func setting(_ on: Bool, in xml: String?) -> String? {
        guard let xml, !xml.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return minimal(bypass: on) }
        guard xml.contains("AnyConnectLocalPolicy") else { return nil }
        let value = on ? "true" : "false"
        // element už je → zmeniť len hodnotu (aj s predponou menného priestoru)
        if let re = try? NSRegularExpression(pattern: #"(<((?:[A-Za-z0-9_]+:)?)BypassDownloader\s*>)\s*[^<]*\s*(</\2BypassDownloader\s*>)"#),
           let m = re.firstMatch(in: xml, range: NSRange(xml.startIndex..., in: xml)) {
            let ns = xml as NSString
            return ns.replacingCharacters(in: m.range, with: ns.substring(with: m.range(at: 1)) + value + ns.substring(with: m.range(at: 3)))
        }
        // prázdny element <BypassDownloader/>
        if let r = xml.range(of: #"<((?:[A-Za-z0-9_]+:)?)BypassDownloader\s*/>"#, options: .regularExpression) {
            let tag = String(xml[r])
            let prefix = tag.dropFirst().prefix { $0 != "B" }
            return xml.replacingCharacters(in: r, with: "<\(prefix)BypassDownloader>\(value)</\(prefix)BypassDownloader>")
        }
        // vložiť za otvárací koreňový element s tou istou predponou a odsadením ako prvý potomok
        guard let open = xml.range(of: #"<((?:[A-Za-z0-9_]+:)?)AnyConnectLocalPolicy\b[^>]*>"#, options: .regularExpression),
              !xml[open].hasSuffix("/>") else { return nil }
        let openTag = String(xml[open])
        let prefix = openTag.dropFirst().prefix { $0 != "A" }
        let after = xml[open.upperBound...]
        var indent = "\t"
        if let nl = after.firstIndex(of: "\n") {
            let line = after[after.index(after: nl)...]
            let ws = line.prefix { $0 == " " || $0 == "\t" }
            if !ws.isEmpty { indent = String(ws) }
        }
        let newline = xml.contains("\r\n") ? "\r\n" : "\n"
        return String(xml[..<open.upperBound]) + newline + indent + "<\(prefix)BypassDownloader>\(value)</\(prefix)BypassDownloader>" + String(after)
    }
}
