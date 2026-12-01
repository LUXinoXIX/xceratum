import FiremnaVPNCore
import Foundation

// firemnavpn-tool – pomocný nástroj pre inštalátor a pomocníka správcu (bez okien).
//   firemnavpn-tool cesta-politiky
//   firemnavpn-tool bypass-stav [SÚBOR]                 → áno | nie | neznáme
//   firemnavpn-tool bypass on|off VSTUP VÝSTUP          → zapíše nový obsah do VÝSTUP
//        návratový kód: 0 zmenené, 10 bez zmeny, 2 chyba
//   firemnavpn-tool verzia

func fail(_ s: String) -> Never {
    FileHandle.standardError.write(Data((s + "\n").utf8))
    exit(2)
}

let args = Array(CommandLine.arguments.dropFirst())
switch args.first {
case "cesta-politiky":
    print(LocalPolicy.path())
case "bypass-stav":
    let f = args.count > 1 ? args[1] : LocalPolicy.path()
    switch LocalPolicy.bypass(file: f) {
    case true?: print("áno")
    case false?: print("nie")
    case nil: print("neznáme")
    }
case "bypass":
    guard args.count == 4, ["on", "off"].contains(args[1]) else { fail("použitie: bypass on|off VSTUP VÝSTUP") }
    let on = args[1] == "on"
    let old = FileManager.default.contents(atPath: args[2]).map { String(decoding: $0, as: UTF8.self) }
    guard let new = LocalPolicy.setting(on, in: old) else { fail("\(args[2]) nie je lokálna politika Cisca") }
    if let old, old == new { exit(10) }
    do { try Data(new.utf8).write(to: URL(fileURLWithPath: args[3])) } catch { fail("zápis zlyhal: \(error)") }
    exit(0)
case "verzia":
    print(Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "?")
default:
    fail("použitie: firemnavpn-tool cesta-politiky | bypass-stav [SÚBOR] | bypass on|off VSTUP VÝSTUP | verzia")
}
