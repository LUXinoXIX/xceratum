// Falošné vpncli.exe len pre skúšku inštalátora v CI (GitHub Actions) – nie je to Cisco.
// Verzia súboru určuje, či inštalátor balíka Cisco MSI preskočí, alebo „aktualizuje“.
using System;
using System.Reflection;
#if STARA
[assembly: AssemblyFileVersion("5.1.10.1")]
#else
[assembly: AssemblyFileVersion("5.1.13.177")]
#endif
class P
{
    static int Main(string[] a)
    {
        string c = a.Length > 0 ? a[0].TrimStart('-', '/').ToLowerInvariant() : "";
        Console.WriteLine("Cisco Secure Client (version skuska) .");
        if (c == "hosts") { Console.WriteLine("  >> hosts:"); Console.WriteLine("  > Betatech"); }
        else if (c == "state" || c == "status") Console.WriteLine("  >> state: Disconnected");
        else if (c == "stats") Console.WriteLine("    Connection State:            Disconnected");
        else if (c == "s")
        {
            string l;
            while ((l = Console.ReadLine()) != null) { if (l.Trim() == "exit" || l.Trim() == "quit") break; Console.WriteLine("VPN> "); }
        }
        return 0;
    }
}
