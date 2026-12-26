# VPN Pripojenie – výroba inštalačných balíkov pre technika z jednej sady nasadenia (Windows).
#
#   powershell -ExecutionPolicy Bypass -File nasadenie\zostav-baliky.ps1 -Sada C:\VPN\sada [-Vystup C:\VPN\vystup]
#
# Výstup (priečinok -Vystup, predvolene vystup\ vedľa sady):
#   VPN-Pripojenie-9.2-balik-<verzia>.exe   Windows x64 + ARM64 (Cisco MSI, profily, CA, nastavenia, aplikácia)
#   VPN-<verzia>-macOS.zip                  Instalovat.command + Cisco .dmg + FiremnaVPN.pkg + firma\
#   VPN-<verzia>-Linux.zip                  instalovat.sh + Cisco .deb/.rpm + naše .deb/.rpm + firma\
#   SHA256SUMS.txt, technik-navod.txt
# Zip sa robí s unixovými právami (spustiteľný Instalovat.command / instalovat.sh), preto nie cez Prieskumníka.
# Sada aj výstup sú len lokálne – NIKDY nie na GitHub. Popis sady: nasadenie\README.md
param(
  [Parameter(Mandatory = $true)][string]$Sada,
  [string]$Vystup = "",
  [switch]$BezWindows,
  [switch]$BezMac,
  [switch]$BezLinux
)
$ErrorActionPreference = "Stop"
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$Repo = Split-Path -Parent $Here
$Sada = (Resolve-Path $Sada).Path
if (-not $Vystup) { $Vystup = Join-Path (Split-Path -Parent $Sada) "vystup" }
New-Item -ItemType Directory -Force -Path $Vystup | Out-Null
$Vystup = (Resolve-Path $Vystup).Path
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

$Verzia = (Get-Date).ToString("yyyy.MM.dd")
$vf = Join-Path $Sada "verzia.txt"
if (Test-Path $vf) { $v = "$(Get-Content $vf -TotalCount 1)".Trim(); if ($v) { $Verzia = $v } }
$Verzia = $Verzia -replace '[^0-9A-Za-z._-]', '-'
Write-Host "Sada nasadenia $Verzia : $Sada" -ForegroundColor Cyan
Write-Host "Výstup: $Vystup"
$vyrobene = New-Object System.Collections.Generic.List[string]
$chyby = 0

function Files($dir, [string[]]$patterns) {
  if (-not (Test-Path $dir)) { return @() }
  return @(Get-ChildItem -Path $dir -File | Where-Object { $n = $_.Name; ($patterns | Where-Object { $n -like $_ }).Count -gt 0 } | Sort-Object Name)
}
function CopyTo($files, $dest) {
  if ($files.Count -eq 0) { return }
  New-Item -ItemType Directory -Force -Path $dest | Out-Null
  foreach ($f in $files) { Copy-Item -LiteralPath $f.FullName -Destination $dest -Force }
}
function Firma($stage, [switch]$Linux) {
  CopyTo (Files (Join-Path $Sada "profily") @("*.xml")) (Join-Path $stage "firma\profily")
  CopyTo (Files (Join-Path $Sada "ca") @("*.cer", "*.crt", "*.pem")) (Join-Path $stage "firma\ca")
  CopyTo (Files $Sada @("FiremnaVPN.ini")) (Join-Path $stage "firma")
  if ($Linux) { CopyTo (Files (Join-Path $Sada "linux") @("config.json")) (Join-Path $stage "firma") }
  [IO.File]::WriteAllText((Join-Path $stage "verzia.txt"), "$Verzia`n")
}

# Zip s unixovými právami: .NET ZipArchive, potom v centrálnom adresári „made by Unix“ a režim súborov
# (macOS Archive Utility aj unzip potom zachovajú spustiteľnosť skriptov).
function UnixZip($srcDir, $zipPath, [string[]]$executables) {
  if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
  $base = Split-Path -Leaf $srcDir
  $root = (Resolve-Path $srcDir).Path.TrimEnd('\')
  $fs = [IO.File]::Open($zipPath, [IO.FileMode]::CreateNew)
  $za = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create)
  try {
    foreach ($f in Get-ChildItem -Path $root -Recurse -File | Sort-Object FullName) {
      $rel = $base + "/" + $f.FullName.Substring($root.Length + 1).Replace('\', '/')
      $lvl = if ($f.Extension -match '^\.(dmg|pkg|deb|rpm|gz|zip|msi)$') { [System.IO.Compression.CompressionLevel]::NoCompression } else { [System.IO.Compression.CompressionLevel]::Optimal }
      [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($za, $f.FullName, $rel, $lvl) | Out-Null
    }
  } finally { $za.Dispose(); $fs.Dispose() }

  # len centrálny adresár na konci súboru (balíky majú stovky MB)
  $fs = [IO.File]::Open($zipPath, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite)
  try {
    $tail = [int][Math]::Min($fs.Length, 65557)
    $t = New-Object byte[] $tail
    $fs.Seek($fs.Length - $tail, [IO.SeekOrigin]::Begin) | Out-Null
    [void]$fs.Read($t, 0, $tail)
    $eocd = -1
    for ($i = $tail - 22; $i -ge 0; $i--) {
      if ($t[$i] -eq 0x50 -and $t[$i + 1] -eq 0x4b -and $t[$i + 2] -eq 0x05 -and $t[$i + 3] -eq 0x06) { $eocd = $i; break }
    }
    if ($eocd -lt 0) { throw "Zip: koniec centrálneho adresára sa nenašiel" }
    $count = [BitConverter]::ToUInt16($t, $eocd + 10)
    $size = [BitConverter]::ToUInt32($t, $eocd + 12)
    $off = [BitConverter]::ToUInt32($t, $eocd + 16)
    if ($off -eq 0xFFFFFFFF -or $count -eq 0xFFFF) { throw "Zip64 nie je podporovaný (balík > 4 GB)" }
    $b = New-Object byte[] $size
    $fs.Seek($off, [IO.SeekOrigin]::Begin) | Out-Null
    [void]$fs.Read($b, 0, $size)
    $p = 0
    for ($n = 0; $n -lt $count; $n++) {
      if ([BitConverter]::ToUInt32($b, $p) -ne 0x02014b50) { throw "Zip: poškodený centrálny adresár" }
      $nl = [BitConverter]::ToUInt16($b, $p + 28); $el = [BitConverter]::ToUInt16($b, $p + 30); $cl = [BitConverter]::ToUInt16($b, $p + 32)
      $name = [Text.Encoding]::UTF8.GetString($b, $p + 46, $nl)
      $exec = $false
      foreach ($e in $executables) { if ($name.EndsWith("/" + $e)) { $exec = $true } }
      $mode = if ($exec) { 0x81ED } else { 0x81A4 }   # 100755 / 100644
      $b[$p + 4] = 20; $b[$p + 5] = 3                   # version made by: 2.0, Unix
      $attr = [BitConverter]::GetBytes([uint32]($mode * 65536))
      [Array]::Copy($attr, 0, $b, $p + 38, 4)
      $p += 46 + $nl + $el + $cl
    }
    $fs.Seek($off, [IO.SeekOrigin]::Begin) | Out-Null
    $fs.Write($b, 0, $size)
  } finally { $fs.Dispose() }
}

# ---------------------------------------------------------------- Windows
if (-not $BezWindows) {
  Write-Host "`n[Windows]" -ForegroundColor Cyan
  $build = Join-Path $Repo "windows\build.cmd"
  if (-not (Test-Path $build)) { Write-Host "  [!] windows\build.cmd sa nenašiel – Windows sa preskočí" -ForegroundColor Yellow }
  else {
    $env:VPN_SADA = $Sada; $env:VPN_NOPAUSE = "1"
    & cmd.exe /c "`"$build`""
    $rc = $LASTEXITCODE
    Remove-Item Env:VPN_SADA, Env:VPN_NOPAUSE -ErrorAction SilentlyContinue
    $exe = Get-ChildItem (Join-Path $Repo "windows\out") -Filter "VPN-Pripojenie-*-balik-$Verzia.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($rc -ne 0 -or -not $exe) { Write-Host "  [CHYBA] Windows inštalátor sa nezostavil (Inno Setup 6.3+ / 7?)" -ForegroundColor Red; $chyby++ }
    else { Copy-Item $exe.FullName $Vystup -Force; $vyrobene.Add($exe.Name); Write-Host "  ✓ $($exe.Name)" -ForegroundColor Green }
  }
}

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("vpn-balik-" + [Guid]::NewGuid().ToString("N").Substring(0, 8))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null
try {
  # -------------------------------------------------------------- macOS
  if (-not $BezMac) {
    Write-Host "`n[macOS]" -ForegroundColor Cyan
    $app = @(Files (Join-Path $Sada "aplikacia") @("FiremnaVPN-*.pkg"))
    $cis = @(Files (Join-Path $Sada "cisco\macos") @("*.dmg", "*.pkg", "install_choices.xml"))
    if ($app.Count -eq 0) { Write-Host "  [!] v sade chýba aplikacia\FiremnaVPN-*.pkg – macOS sa preskočí" -ForegroundColor Yellow }
    else {
      if (@($cis | Where-Object { $_.Extension -ne ".xml" }).Count -eq 0) { Write-Host "  [!] cisco\macos je prázdny – Mac bez Cisca sa nenainštaluje" -ForegroundColor Yellow }
      $st = Join-Path $tmp "VPN-$Verzia-macOS"
      New-Item -ItemType Directory -Force -Path $st | Out-Null
      Copy-Item (Join-Path $Here "mac\Instalovat.command") $st
      CopyTo $cis (Join-Path $st "cisco")
      CopyTo @($app | Select-Object -Last 1) (Join-Path $st "aplikacia")
      Firma $st
      $zip = Join-Path $Vystup "VPN-$Verzia-macOS.zip"
      UnixZip $st $zip @("Instalovat.command")
      $vyrobene.Add((Split-Path -Leaf $zip)); Write-Host "  ✓ $(Split-Path -Leaf $zip)" -ForegroundColor Green
    }
  }
  # -------------------------------------------------------------- Linux
  if (-not $BezLinux) {
    Write-Host "`n[Linux]" -ForegroundColor Cyan
    $app = @(Files (Join-Path $Sada "aplikacia") @("vpn-pripojenie_*_all.deb", "vpn-pripojenie-*.noarch.rpm"))
    $cis = @(Files (Join-Path $Sada "cisco\linux") @("*.deb", "*.rpm", "*.tar.gz"))
    if ($app.Count -eq 0) { Write-Host "  [!] v sade chýba aplikacia\vpn-pripojenie_*_all.deb / *.noarch.rpm – Linux sa preskočí" -ForegroundColor Yellow }
    else {
      if ($cis.Count -eq 0) { Write-Host "  [!] cisco\linux je prázdny – PC bez Cisca sa nenainštaluje" -ForegroundColor Yellow }
      $st = Join-Path $tmp "VPN-$Verzia-Linux"
      New-Item -ItemType Directory -Force -Path $st | Out-Null
      Copy-Item (Join-Path $Here "linux\instalovat.sh") $st
      CopyTo $cis (Join-Path $st "cisco")
      CopyTo $app (Join-Path $st "aplikacia")
      Firma $st -Linux
      $zip = Join-Path $Vystup "VPN-$Verzia-Linux.zip"
      UnixZip $st $zip @("instalovat.sh")
      $vyrobene.Add((Split-Path -Leaf $zip)); Write-Host "  ✓ $(Split-Path -Leaf $zip)" -ForegroundColor Green
    }
  }
} finally { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }

# ---------------------------------------------------------------- súčty a návod
$sums = foreach ($n in $vyrobene) { "{0}  {1}" -f (Get-FileHash -Algorithm SHA256 (Join-Path $Vystup $n)).Hash.ToLower(), $n }
[IO.File]::WriteAllLines((Join-Path $Vystup "SHA256SUMS.txt"), [string[]]$sums)
Copy-Item (Join-Path $Here "technik-navod.txt") $Vystup -Force -ErrorAction SilentlyContinue
Write-Host "`nHotovo: $($vyrobene.Count) balíkov v $Vystup" -ForegroundColor Cyan
if ($chyby -gt 0) { exit 1 }
