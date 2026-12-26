# VPN Pripojenie 9.2 – zistí a skontroluje sadu nasadenia (balik\ alebo VPN_SADA) pre build.cmd.
# Windows berie: cisco\windows-x64\*.msi, cisco\windows-arm64\*.msi, profily\*.xml, ca\*, FiremnaVPN.ini, verzia.txt.
# Výstup: riadky KLUC=hodnota do súboru (parameter -Out), prehľad na obrazovku.
# Kód 0 = v poriadku (alebo balik\ neexistuje), 1 = chyba v balíku (inštalátor sa nezostaví).
param([string]$Dir = "balik", [string]$Out = "out\balik-info.txt")
$ErrorActionPreference = "Stop"
if (-not [IO.Path]::IsPathRooted($Out)) { $Out = Join-Path (Get-Location).Path $Out }
$utf8 = New-Object System.Text.UTF8Encoding $false
$lines = New-Object System.Collections.Generic.List[string]
$errors = 0
function Say($t) { Write-Host "    $t" }
function Bad($t) { Write-Host "    [CHYBA] $t" -ForegroundColor Red; $script:errors++ }
function Warn($t) { Write-Host "    [!] $t" -ForegroundColor Yellow }
function PasStr($t) { return ($t -replace "'", "''" -replace '"', '') }   # do Pascal reťazca a /D"…"

if (-not (Test-Path $Dir)) { New-Item -ItemType Directory -Force -Path (Split-Path $Out) | Out-Null; [IO.File]::WriteAllLines($Out, [string[]]@("BALIK=0"), $utf8); exit 0 }
$lines.Add("BALIK=1")

# verzia balíka: balik\verzia.txt, inak dnešný dátum
$ver = (Get-Date).ToString("yyyy.MM.dd")
$vf = Join-Path $Dir "verzia.txt"
if (Test-Path $vf) { $v = "$(Get-Content $vf -TotalCount 1)".Trim(); if ($v) { $ver = $v } }
$ver = ($ver -replace '[^0-9A-Za-z._-]', '-')
$lines.Add("VERZIA=$ver")
Write-Host "[i] Balík nasadenia $ver"

function MsiVersion($path) {
  try {
    $i = New-Object -ComObject WindowsInstaller.Installer
    $db = $i.GetType().InvokeMember("OpenDatabase", "InvokeMethod", $null, $i, @($path, 0))
    $q = "SELECT ``Value`` FROM ``Property`` WHERE ``Property``='ProductVersion'"
    $vw = $db.GetType().InvokeMember("OpenView", "InvokeMethod", $null, $db, @($q))
    $vw.GetType().InvokeMember("Execute", "InvokeMethod", $null, $vw, $null) | Out-Null
    $r = $vw.GetType().InvokeMember("Fetch", "InvokeMethod", $null, $vw, $null)
    $v = $r.GetType().InvokeMember("StringData", "GetProperty", $null, $r, 1)
    $vw.GetType().InvokeMember("Close", "InvokeMethod", $null, $vw, $null) | Out-Null
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($db)
    if ($v) { return $v }
  } catch { }
  $m = [regex]::Match([IO.Path]::GetFileName($path), '(\d+\.\d+\.\d+\.\d+)')
  if ($m.Success) { return $m.Groups[1].Value }
  return ""
}

# Cisco MSI – x64 a ARM64
$cv = @{}
foreach ($a in @("x64", "arm64")) {
  $d = Join-Path $Dir "cisco\windows-$a"
  $msis = @(if (Test-Path $d) { Get-ChildItem $d -Filter *.msi | Sort-Object Name })
  if ($msis.Count -eq 0) { Warn "Cisco MSI pre $a v balíku nie je – PC $a bez Cisca sa nenainštaluje"; continue }
  if ($msis.Count -gt 1) { Bad "v $d je viac MSI ($($msis.Name -join ', ')) – nechajte jedno"; continue }
  $f = $msis[0]
  $isArm = $f.Name -match 'arm64'
  if ($a -eq "x64" -and $isArm) { Bad "$($f.Name) je pre ARM64, patrí do cisco\windows-arm64" }
  if ($a -eq "arm64" -and -not $isArm) { Bad "$($f.Name) nie je pre ARM64 (chýba 'arm64' v názve)" }
  if ($f.Name -notmatch 'core-vpn') { Warn "$($f.Name): v názve nie je 'core-vpn' – má ísť o VPN modul (…-core-vpn-predeploy-k9.msi)" }
  $v = MsiVersion $f.FullName
  $cv[$a] = $v
  Say "Cisco $a : $($f.Name)  verzia $v  ($([math]::Round($f.Length / 1MB)) MB)"
  if ($a -eq "x64") { $lines.Add("CISCO_X64=$($f.Name)") } else { $lines.Add("CISCO_ARM64=$($f.Name)") }
}
if ($cv.ContainsKey("x64") -and $cv.ContainsKey("arm64") -and $cv["x64"] -ne $cv["arm64"]) {
  Bad "verzie Cisca sa líšia: x64 $($cv['x64']), arm64 $($cv['arm64']) – dajte rovnakú verziu"
}
$civ = if ($cv.ContainsKey("x64")) { $cv["x64"] } elseif ($cv.ContainsKey("arm64")) { $cv["arm64"] } else { "" }
$lines.Add("CISCO_VER=$civ")

# XML profily
$names = @()
$pd = Join-Path $Dir "profily"
$xmls = @(if (Test-Path $pd) { Get-ChildItem $pd -Filter *.xml | Sort-Object Name })
$hostsSeen = @{}
foreach ($f in $xmls) {
  try {
    [xml]$x = Get-Content -LiteralPath $f.FullName -Raw -Encoding UTF8
    if ($x.DocumentElement.LocalName -ne "AnyConnectProfile") { Bad "$($f.Name) nie je profil Cisca (koreň $($x.DocumentElement.LocalName))"; continue }
    $he = @($x.GetElementsByTagName("HostEntry"))
    $hn = @($he | ForEach-Object { $_.HostName })
    foreach ($h in $hn) { if ($hostsSeen.ContainsKey($h)) { Warn "pripojenie '$h' je v $($f.Name) aj v $($hostsSeen[$h])" } else { $hostsSeen[$h] = $f.Name } }
    Say "Profil $($f.Name): $($hn -join ', ')"
    if ($hn.Count -eq 0) { Warn "$($f.Name) nemá žiadny HostEntry" }
    $names += $f.Name
  } catch { Bad "$($f.Name): neplatné XML – $($_.Exception.Message)" }
}
if ($xmls.Count -eq 0) { Warn "profily\ v sade sú prázdne – profily sa nenahrajú" }
$lines.Add("PROFILY=$($names.Count)")
$lines.Add("PROFILY_NAZVY=" + (PasStr ($names -join ', ')))

# firemné CA
$cas = @()
$cd = Join-Path $Dir "ca"
$cfs = @(if (Test-Path $cd) { Get-ChildItem $cd | Where-Object { $_.Extension -match '^\.(cer|crt|pem)$' } | Sort-Object Name })
foreach ($f in $cfs) {
  try {
    $c = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 $f.FullName
    $cn = $c.GetNameInfo([System.Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
    $typ = if ($c.Subject -eq $c.Issuer) { "koreňová" } else { "sprostredkujúca" }
    Say "CA $($f.Name): $cn ($typ, do $($c.NotAfter.ToString('d. M. yyyy')))"
    if ($c.NotAfter -lt (Get-Date)) { Bad "$($f.Name): CA vypršala $($c.NotAfter.ToString('d. M. yyyy'))" }
    elseif ($c.NotAfter -lt (Get-Date).AddDays(90)) { Warn "$($f.Name): CA vyprší o menej ako 90 dní" }
    if ($c.HasPrivateKey) { Bad "$($f.Name) obsahuje súkromný kľúč – do balíka patrí len verejná CA" }
    $cas += $cn
  } catch { Bad "$($f.Name): nie je certifikát (PEM ani DER)" }
}
$lines.Add("CA=$($cas.Count)")
$lines.Add("CA_NAZVY=" + (PasStr ($cas -join ', ')))

if (Test-Path (Join-Path $Dir "FiremnaVPN.ini")) { Say "Nastavenia: FiremnaVPN.ini z balíka" } else { Warn "FiremnaVPN.ini v sade nie je – použije sa predvolený (existujúci na PC sa ponechá)" }
foreach ($p in @(Get-ChildItem $Dir -Recurse -Include *.p12, *.pfx, *.vpnid -ErrorAction SilentlyContinue)) {
  Bad "$($p.Name): osobný certifikát nepatrí do spoločného balíka (doručuje sa zvlášť ako .vpnid)"
}

New-Item -ItemType Directory -Force -Path (Split-Path $Out) | Out-Null
[IO.File]::WriteAllLines($Out, $lines.ToArray(), $utf8)
if ($errors -gt 0) { Write-Host "[CHYBA] V balíku je $errors chýb – inštalátor sa nezostaví." -ForegroundColor Red; exit 1 }
exit 0
