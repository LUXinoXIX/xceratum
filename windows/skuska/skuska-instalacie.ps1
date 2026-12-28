# Skúška inštalátora 9.2 v CI (GitHub Actions, Windows): fiktívna sada nasadenia, tichá inštalácia,
# spustenie aplikácie, aktualizácia Cisca s neplatným MSI, odinštalovanie.
# Každé spustenie má časový limit – ak sa objaví okno (chybové hlásenie), proces čaká a skúška
# to zachytí: zoznam okien + snímka obrazovky do out-skuska\. Mená sú fiktívne.
$ErrorActionPreference = "Stop"
Set-Location (Split-Path -Parent $PSScriptRoot)          # windows\
$Out = Join-Path (Get-Location) "out-skuska"
New-Item -ItemType Directory -Force $Out | Out-Null
$chyby = New-Object System.Collections.Generic.List[string]
function Chyba($t) { Write-Output "::error::$t"; $script:chyby.Add($t) }
function Krok($t) { Write-Output ""; Write-Output "==== $t" }

Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Text; using System.Collections.Generic; using System.Runtime.InteropServices;
public static class Okna {
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public static List<string> Zoznam() {
    var r = new List<string>();
    EnumWindows((h, l) => {
      if (!IsWindowVisible(h)) return true;
      var sb = new StringBuilder(512); GetWindowText(h, sb, 512);
      if (sb.Length == 0) return true;
      uint pid; GetWindowThreadProcessId(h, out pid);
      string pn = "?"; try { pn = System.Diagnostics.Process.GetProcessById((int)pid).ProcessName; } catch { }
      r.Add(pn + " (" + pid + "): " + sb); return true; }, IntPtr.Zero);
    return r;
  }
}
'@

function Snimka($meno) {
  try {
    $b = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Left, $b.Top, 0, 0, $bmp.Size)
    $bmp.Save((Join-Path $Out "$meno.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
  } catch { Write-Output "snímka sa nepodarila: $($_.Exception.Message)" }
  $z = [Okna]::Zoznam()
  $z | Set-Content (Join-Path $Out "$meno-okna.txt")
  Write-Output "Viditeľné okná ($($z.Count)):"; $z | ForEach-Object { Write-Output "   $_" }
}

# Spustí program a počká najviac $sek s; pri prekročení zachytí okná, ukončí ho a vráti $null.
function Spusti($exe, [string[]]$argumenty, $sek, $meno) {
  Write-Output "> $exe $($argumenty -join ' ')"
  $p = Start-Process -FilePath $exe -ArgumentList $argumenty -PassThru
  if (-not $p.WaitForExit($sek * 1000)) {
    Chyba "$meno – po $sek s stále beží (pravdepodobne čaká chybové okno)"
    Snimka $meno
    Get-Process | Where-Object { $_.ProcessName -match 'FiremnaVPN|msiexec|VPN-Pripojenie|is-' } | ForEach-Object { Write-Output "   proces $($_.ProcessName) $($_.Id)" }
    try { $p.Kill() } catch { }
    Get-Process FiremnaVPN*, msiexec -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    return $null
  }
  Write-Output "  kód $($p.ExitCode)"
  return $p.ExitCode
}

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$ciscoDir = "${env:ProgramFiles(x86)}\Cisco\Cisco Secure Client"
$pd = "$env:ProgramData\FiremnaVPN"
$app = "$env:ProgramFiles\VPN Pripojenie"

Krok "1. Fiktívna sada a inštalátor s balíkom"
$s = Join-Path $env:RUNNER_TEMP "sada"
foreach ($d in "cisco\windows-x64", "cisco\windows-arm64", "profily", "ca") { New-Item -ItemType Directory -Force (Join-Path $s $d) | Out-Null }
"2026.12.0-test" | Set-Content "$s\verzia.txt"
"nie je msi" | Set-Content "$s\cisco\windows-x64\cisco-secure-client-win-5.1.13.177-core-vpn-predeploy-k9.msi"
"nie je msi" | Set-Content "$s\cisco\windows-arm64\cisco-secure-client-win-arm64-5.1.13.177-core-vpn-predeploy-k9.msi"
'<?xml version="1.0" encoding="UTF-8"?><AnyConnectProfile xmlns="http://schemas.xmlsoap.org/encoding/"><ServerList><HostEntry><HostName>Betatech</HostName><HostAddress>vpn.firma.sk</HostAddress></HostEntry></ServerList></AnyConnectProfile>' |
  Set-Content -Encoding UTF8 "$s\profily\betatech.xml"
$cert = New-SelfSignedCertificate -Subject "CN=Betatech Skusobna CA" -CertStoreLocation Cert:\CurrentUser\My -KeyUsage CertSign -NotAfter (Get-Date).AddYears(2)
Export-Certificate -Cert $cert -FilePath "$s\ca\betatech-skusobna.cer" | Out-Null
Copy-Item FiremnaVPN.ini "$s\FiremnaVPN.ini"
$env:VPN_SADA = $s; $env:VPN_NOPAUSE = "1"
cmd /c build.cmd
$rc = $LASTEXITCODE
Remove-Item Env:VPN_SADA, Env:VPN_NOPAUSE
if ($rc -ne 0) { Chyba "build.cmd so sadou skončil s kódom $rc"; exit 1 }
Get-Content out\balik-info.txt
$setup = (Get-ChildItem out\VPN-Pripojenie-*-balik-2026.12.0-test.exe | Select-Object -First 1).FullName
if (-not $setup) { Chyba "chýba inštalátor s balíkom"; exit 1 }
Copy-Item $setup $Out

Krok "2. Fiktívne vpncli.exe 5.1.13.177 (Cisco je nainštalované, MSI sa preskočí)"
New-Item -ItemType Directory -Force $ciscoDir | Out-Null
& $csc /nologo /out:"$ciscoDir\vpncli.exe" skuska\falosne-vpncli.cs | Out-Null
& $csc /nologo /define:STARA /out:"$Out\vpncli-stara.exe" skuska\falosne-vpncli.cs | Out-Null
Write-Output ("vpncli.exe verzia " + (Get-Item "$ciscoDir\vpncli.exe").VersionInfo.FileVersion)

Krok "3. Tichá inštalácia balíka"
$rc = Spusti $setup @("/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG=`"$Out\inno-instalacia.log`"") 300 "instalacia"
if ($rc -ne 0) { Chyba "inštalácia skončila s kódom $rc" }
foreach ($f in "$app\FiremnaVPN.exe", "$app\FiremnaVPN-Nastavenia.exe", "$app\FiremnaVPN.ini", "$pd\balik\balik.ini",
               "$pd\balik\profily\betatech.xml", "$env:ProgramData\Cisco\Cisco Secure Client\VPN\Profile\betatech.xml") {
  if (Test-Path $f) { Write-Output "  ✓ $f" } else { Chyba "po inštalácii chýba $f" }
}
if (Get-ChildItem Cert:\LocalMachine\Root | Where-Object Thumbprint -eq $cert.Thumbprint) { Write-Output "  ✓ CA v LocalMachine\Root" } else { Chyba "CA nie je v LocalMachine\Root" }
if (Test-Path "$pd\kontrola.log") {
  Get-Content "$pd\kontrola.log" | Select-Object -Last 20
  if (-not (Select-String -Path "$pd\kontrola.log" -Pattern "\[OK\]\s+Balík nasadenia" -Quiet)) { Chyba "kontrola nehlási [OK] Balík nasadenia" }
} else { Chyba "chýba kontrola.log" }

Krok "4. Kontrola inštalácie /kontrola /quiet (bez okna)"
$rc = Spusti "$app\FiremnaVPN-Nastavenia.exe" @("/kontrola", "/quiet") 120 "kontrola"

Krok "5. Aplikácia /lista – 25 s, nesmie ukázať žiadne chybové okno"
$p = Start-Process "$app\FiremnaVPN.exe" -ArgumentList "/lista" -PassThru
Start-Sleep 25
$okna = [Okna]::Zoznam() | Where-Object { $_ -match "^FiremnaVPN" }
Write-Output "okná aplikácie: $(@($okna).Count)"; $okna | ForEach-Object { Write-Output "   $_" }
if ($p.HasExited) { Chyba "aplikácia sa ukončila (kód $($p.ExitCode))" }
if (@($okna).Count -gt 0) { Chyba "aplikácia v lište ukázala okno: $($okna -join ' | ')"; Snimka "aplikacia-lista" }
Get-Process FiremnaVPN -ErrorAction SilentlyContinue | Stop-Process -Force

Krok "6. Okno aplikácie (bez /lista) – 20 s"
$p = Start-Process "$app\FiremnaVPN.exe" -PassThru
Start-Sleep 20
$okna = @([Okna]::Zoznam() | Where-Object { $_ -match "^FiremnaVPN" })
Write-Output "okná aplikácie: $($okna.Count)"; $okna | ForEach-Object { Write-Output "   $_" }
Snimka "aplikacia-okno"
if ($okna.Count -gt 2) { Chyba "aplikácia otvorila $($okna.Count) okien (zahltenie?)" }
Get-Process FiremnaVPN -ErrorAction SilentlyContinue | Stop-Process -Force

Krok "7. Staršie Cisco (5.1.10.1) → inštalátor skúsi MSI; neplatné MSI musí skončiť chybou, nie visieť"
Copy-Item "$Out\vpncli-stara.exe" "$ciscoDir\vpncli.exe" -Force
$rc = Spusti $setup @("/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG=`"$Out\inno-aktualizacia.log`"") 300 "aktualizacia"
if ($rc -eq 0) { Chyba "s neplatným MSI mala inštalácia zlyhať" }
if (Test-Path "$pd\cisco-msi.log") { Write-Output "cisco-msi.log existuje" }
Select-String -Path "$Out\inno-aktualizacia.log" -Pattern "Cisco MSI" | ForEach-Object { Write-Output "   $($_.Line)" }

Krok "8. Odinštalovanie"
$un = Get-ChildItem "$app\unins*.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
if ($un) {
  $rc = Spusti $un.FullName @("/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART") 180 "odinstalovanie"
  Start-Sleep 3
  if (Test-Path "$app\FiremnaVPN.exe") { Chyba "po odinštalovaní ostala aplikácia" }
  if (Test-Path "$pd\balik") { Chyba "po odinštalovaní ostal priečinok balik" }
} else { Chyba "chýba odinštalátor" }

Copy-Item "$pd\*.log" $Out -ErrorAction SilentlyContinue
Remove-Item $setup, out\balik-info.txt -Force -ErrorAction SilentlyContinue
Write-Output ""
if ($chyby.Count -gt 0) { Write-Output "SKÚŠKA: $($chyby.Count) chýb"; $chyby | ForEach-Object { Write-Output " - $_" }; exit 1 }
Write-Output "SKÚŠKA: v poriadku"
