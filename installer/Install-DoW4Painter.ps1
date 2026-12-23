# DoW4 Painter installer: puts the BepInEx Pack and the DoW4 Painter mod into Dawn of War IV.
# Double-click "Install DoW4 Painter.bat" (it runs this script). Nothing is installed outside the game folder.
#
#   Install-DoW4Painter.ps1                  install or update
#   Install-DoW4Painter.ps1 -Uninstall       remove the mod (BepInEx stays, other mods may need it)
#   Install-DoW4Painter.ps1 -DryRun          check everything, change nothing
#   Install-DoW4Painter.ps1 -GameDir <path>  the folder with DawnOfWar4.exe, when it isn't found by itself
#
# What it does:
# 1. Finds the game through Steam's library list (app 2272360), or asks for the folder.
# 2. Checks Windows' Smart App Control (it blocks every BepInEx mod) and that the game is closed.
# 3. BepInEx: if it isn't installed yet, it uses the "BepInEx Pack for Dawn of War IV" from Nexus Mods (the pack
#    has fixes for this game the plain BepInEx doesn't). It looks for the pack's zip in your Downloads folder; if it
#    isn't there, it opens the pack's Nexus page so you can download it, then carries on.
# 4. The mod: downloads the latest release from GitHub (github.com/Uriel1339/dow4painter-ingame), checks it against
#    the SHA-256 in the release notes, and unpacks it into the game folder.
# 5. Checks the files are in place and writes install-log.txt next to this script (send it along if anything fails).

param(
  [string]$GameDir = '',
  [switch]$Uninstall,
  [switch]$DryRun,
  [switch]$NoPause
)

$ErrorActionPreference = 'Stop'
$Repo = 'Uriel1339/dow4painter-ingame'
$PackPage = 'https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2?tab=files'
$AppId = '2272360'
$Log = Join-Path $PSScriptRoot 'install-log.txt'
"DoW4 Painter installer, $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')" | Set-Content -Path $Log -Encoding UTF8
Add-Type -AssemblyName System.IO.Compression.FileSystem
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

function Say([string]$text, [string]$color = 'Gray') {
  Write-Host $text -ForegroundColor $color
  Add-Content -Path $Log -Value $text -Encoding UTF8
}

function Stop-Installer([string]$text) {
  Say ''
  Say $text 'Red'
  Say "Nothing else was changed. Details: $Log" 'Red'
  if (-not $NoPause) { Read-Host 'Press Enter to close' | Out-Null }
  exit 1
}

# ---------------------------------------------------------------------------------------------------------------------
# 1. The game folder (the one with DawnOfWar4.exe)

function Find-Exe([string]$root) {
  if (-not $root -or -not (Test-Path -LiteralPath $root)) { return $null }
  foreach ($candidate in @((Join-Path $root 'DawnOfWar4.exe'), (Join-Path $root 'DawnOfWar4\DawnOfWar4.exe'))) {
    if (Test-Path -LiteralPath $candidate) { return (Split-Path -Parent $candidate) }
  }
  return $null
}

function Find-Game {
  $steam = @()
  foreach ($key in @('HKCU:\Software\Valve\Steam', 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'HKLM:\SOFTWARE\Valve\Steam')) {
    try {
      $p = Get-ItemProperty -Path $key -ErrorAction Stop
      foreach ($v in @($p.SteamPath, $p.InstallPath)) { if ($v) { $steam += ($v -replace '/', '\') } }
    } catch { }
  }
  $libraries = @()
  foreach ($s in ($steam | Select-Object -Unique)) {
    $libraries += $s
    $vdf = Join-Path $s 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $vdf) {
      foreach ($m in [regex]::Matches((Get-Content -LiteralPath $vdf -Raw), '"path"\s+"([^"]+)"')) {
        $libraries += ($m.Groups[1].Value -replace '\\\\', '\')
      }
    }
  }
  foreach ($lib in ($libraries | Select-Object -Unique)) {
    $manifest = Join-Path $lib "steamapps\appmanifest_$AppId.acf"
    if (-not (Test-Path -LiteralPath $manifest)) { continue }
    $dir = 'DawnOfWar4'
    $m = [regex]::Match((Get-Content -LiteralPath $manifest -Raw), '"installdir"\s+"([^"]+)"')
    if ($m.Success) { $dir = $m.Groups[1].Value }
    $exe = Find-Exe (Join-Path $lib "steamapps\common\$dir")
    if ($exe) { return $exe }
  }
  return $null
}

Say ''
Say 'DoW4 Painter installer' 'Cyan'
Say '======================' 'Cyan'
if ($DryRun) { Say 'Dry run: checking only, nothing is changed.' 'Yellow' }

$game = if ($GameDir) { Find-Exe $GameDir } else { Find-Game }
while (-not $game) {
  Say 'Dawn of War IV was not found through Steam.' 'Yellow'
  $answer = Read-Host 'Paste the folder that contains DawnOfWar4.exe (or press Enter to stop)'
  if (-not $answer) { Stop-Installer 'Stopped: no game folder.' }
  $game = Find-Exe ($answer.Trim('"', ' '))
}
Say "Game folder: $game" 'Green'

# ---------------------------------------------------------------------------------------------------------------------
# 2. Smart App Control and a running game

try {
  $sac = (Get-ItemProperty -Path 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy' -ErrorAction Stop).VerifiedAndReputablePolicyState
} catch { $sac = $null }
if ($sac -eq 1) {
  Stop-Installer ("Windows Smart App Control is ON. It blocks files that aren't digitally signed, and no BepInEx file is, " +
    "so no BepInEx mod can run on this PC. See Windows Security > App & browser control > Smart App Control. " +
    "Turning it off is your call (Windows only lets you turn it back on by resetting Windows).")
}
Say ("Smart App Control: " + $(if ($sac -eq 2) { 'evaluation mode (fine for now; if Windows later blocks BepInEx files, see the mod page)' } elseif ($null -eq $sac) { 'not present (fine)' } else { 'off (fine)' }))

while (Get-Process -Name 'DawnOfWar4' -ErrorAction SilentlyContinue) {
  Say 'Dawn of War IV is running. Close the game first.' 'Yellow'
  if ($NoPause) { Stop-Installer 'Stopped: the game is running.' }
  Read-Host 'Press Enter when the game is closed' | Out-Null
}

$plugins = Join-Path $game 'BepInEx\plugins\DoW4Painter'
$patchers = Join-Path $game 'BepInEx\patchers\DoW4Painter'

# ---------------------------------------------------------------------------------------------------------------------
# Uninstall

if ($Uninstall) {
  foreach ($dir in @($plugins, $patchers)) {
    if (Test-Path -LiteralPath $dir) {
      if (-not $DryRun) { Remove-Item -LiteralPath $dir -Recurse -Force }
      Say "Removed $dir"
    }
  }
  $config = Join-Path $game 'BepInEx\config\DoW4Painter'
  if ((Test-Path -LiteralPath $config) -and -not $NoPause) {
    $a = Read-Host "Also delete your saved login, palette and decal records in $config ? (y/N)"
    if ($a -match '^[yY]') {
      if (-not $DryRun) { Remove-Item -LiteralPath $config -Recurse -Force }
      Say "Removed $config"
    }
  }
  Say ''
  Say 'DoW4 Painter is uninstalled. BepInEx stays (other mods may use it); delete winhttp.dll in the game folder to switch BepInEx off.' 'Green'
  if (-not $NoPause) { Read-Host 'Press Enter to close' | Out-Null }
  exit 0
}

# ---------------------------------------------------------------------------------------------------------------------
# 3. BepInEx

function Test-Pack([string]$path) {
  # A zip or folder with the pack's layout: winhttp.dll at the top and BepInEx\core\BepInEx.Unity.IL2CPP.dll.
  if (Test-Path -LiteralPath $path -PathType Container) {
    return (Test-Path -LiteralPath (Join-Path $path 'winhttp.dll')) -and (Test-Path -LiteralPath (Join-Path $path 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'))
  }
  try {
    $z = [IO.Compression.ZipFile]::OpenRead($path)
    try {
      $names = $z.Entries | ForEach-Object { $_.FullName -replace '\\', '/' }
      return ($names -contains 'winhttp.dll') -and ($names -contains 'BepInEx/core/BepInEx.Unity.IL2CPP.dll')
    } finally { $z.Dispose() }
  } catch { return $false }
}

function Find-Pack {
  $places = @($PSScriptRoot)
  try { $places += (New-Object -ComObject Shell.Application).NameSpace('shell:Downloads').Self.Path } catch { }
  $places += (Join-Path $env:USERPROFILE 'Downloads')
  foreach ($place in ($places | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -Unique)) {
    $items = Get-ChildItem -LiteralPath $place -ErrorAction SilentlyContinue | Where-Object { $_.Name -match 'bepinex' } | Sort-Object LastWriteTime -Descending
    foreach ($item in $items) {
      if (Test-Pack $item.FullName) { return $item.FullName }
    }
  }
  return $null
}

function Copy-Zip([string]$zip, [string]$to, [string]$onlyUnder = '') {
  # Every file of the zip into $to (folders made as needed, files replaced). With $onlyUnder, only entries under it.
  $n = 0
  $z = [IO.Compression.ZipFile]::OpenRead($zip)
  try {
    foreach ($e in $z.Entries) {
      $name = $e.FullName -replace '/', '\'
      if ($name.EndsWith('\') -or ($onlyUnder -and -not $name.StartsWith($onlyUnder, [StringComparison]::OrdinalIgnoreCase))) { continue }
      if ($name -match '(^|\\)\.\.(\\|$)' -or [IO.Path]::IsPathRooted($name)) { throw "unsafe path in the zip: $name" }
      $target = Join-Path $to $name
      if (-not $DryRun) {
        New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $target, $true)
      }
      $n++
    }
  } finally { $z.Dispose() }
  return $n
}

$haveBepInEx = (Test-Path -LiteralPath (Join-Path $game 'winhttp.dll')) -and (Test-Path -LiteralPath (Join-Path $game 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'))
if ($haveBepInEx) {
  Say 'BepInEx: installed already.' 'Green'
} else {
  Say 'BepInEx: not installed yet. Looking for the BepInEx Pack for Dawn of War IV in your Downloads folder...'
  $pack = Find-Pack
  while (-not $pack) {
    Say ''
    Say 'The BepInEx Pack for Dawn of War IV is needed (from Nexus Mods; it has fixes for this game).' 'Yellow'
    Say "Opening its page: $PackPage"
    Say 'Download the main file there ("Manual download"; a free Nexus account works). Keep it in your Downloads folder.'
    if ($NoPause) { Stop-Installer 'Stopped: the BepInEx Pack zip was not found.' }
    if (-not $DryRun) { Start-Process $PackPage }
    $a = Read-Host 'Press Enter when the download has finished (or type a path to the zip, or s to stop)'
    if ($a -match '^[sS]$') { Stop-Installer 'Stopped: no BepInEx Pack.' }
    $pack = if ($a -and (Test-Pack $a.Trim('"', ' '))) { $a.Trim('"', ' ') } else { Find-Pack }
  }
  Say "BepInEx Pack: $pack"
  if (Test-Path -LiteralPath $pack -PathType Container) {
    if (-not $DryRun) { Copy-Item -Path (Join-Path $pack '*') -Destination $game -Recurse -Force }
    Say $(if ($DryRun) { 'BepInEx Pack: would be copied into the game folder.' } else { 'BepInEx Pack copied into the game folder.' }) 'Green'
  } else {
    if (-not $DryRun) { Unblock-File -LiteralPath $pack -ErrorAction SilentlyContinue }
    $n = Copy-Zip $pack $game
    Say $(if ($DryRun) { "BepInEx Pack: $n files would be unpacked." } else { "BepInEx Pack unpacked into the game folder ($n files)." }) 'Green'
  }
}

# ---------------------------------------------------------------------------------------------------------------------
# 4. The mod, from its latest GitHub release

Say ''
Say 'DoW4 Painter: asking GitHub for the latest release...'
$headers = @{ 'User-Agent' = 'DoW4Painter-Installer'; 'Accept' = 'application/vnd.github+json' }
try {
  $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/latest" -Headers $headers -TimeoutSec 30
} catch {
  Stop-Installer "GitHub didn't answer ($($_.Exception.Message)). Check your internet connection and try again."
}
$version = $release.tag_name.TrimStart('v', 'V')
$name = "DoW4Painter-InGame-$version.zip"
$asset = $release.assets | Where-Object { $_.name -eq $name } | Select-Object -First 1
if (-not $asset -or -not $asset.browser_download_url.StartsWith("https://github.com/$Repo/releases/download/")) {
  Stop-Installer "The latest release ($version) has no $name."
}
$m = [regex]::Match([string]$release.body, [regex]::Escape($name) + '`?:\s*`?([0-9a-fA-F]{64})')
$want = if ($m.Success) { $m.Groups[1].Value.ToLower() } elseif ($asset.digest -like 'sha256:*') { $asset.digest.Substring(7).ToLower() } else { $null }
if (-not $want) { Stop-Installer "The release notes of $version have no SHA-256 for $name, so the download can't be checked." }

$installed = Join-Path $plugins 'DoW4Painter.InGame.dll'
if (Test-Path -LiteralPath $installed) {
  Say ("Installed now: " + (Get-Item -LiteralPath $installed).VersionInfo.FileVersion + "; latest: $version")
}
$tmp = Join-Path ([IO.Path]::GetTempPath()) $name
Say "Downloading $name..."
try {
  Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $tmp -Headers @{ 'User-Agent' = 'DoW4Painter-Installer' } -UseBasicParsing -TimeoutSec 120
} catch {
  Stop-Installer "The download failed ($($_.Exception.Message))."
}
$got = (Get-FileHash -LiteralPath $tmp -Algorithm SHA256).Hash.ToLower()
if ($got -ne $want) {
  Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
  Stop-Installer "The download doesn't match the SHA-256 in the release notes (got $got). It was not installed."
}
Say 'Download checked against the SHA-256 in the release notes.' 'Green'
Unblock-File -LiteralPath $tmp -ErrorAction SilentlyContinue
$n = Copy-Zip $tmp $game 'BepInEx\'
Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
Say $(if ($DryRun) { "DoW4 Painter ${version}: $n files would be unpacked." } else { "DoW4 Painter $version unpacked into the game folder ($n files)." }) 'Green'
# 0.15.2 and later have no auto-updater (Nexus Mods rules); the one of 0.4.0 to 0.15.1 goes (the mod also retires it).
if (Test-Path -LiteralPath $patchers) {
  if (-not $DryRun) { Remove-Item -LiteralPath $patchers -Recurse -Force -ErrorAction SilentlyContinue }
  Say "Removed the old auto-updater ($patchers)."
}

# ---------------------------------------------------------------------------------------------------------------------
# 5. Check

$missing = @(
  (Join-Path $game 'winhttp.dll'),
  (Join-Path $game 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'),
  (Join-Path $plugins 'DoW4Painter.InGame.dll')
) | Where-Object { -not (Test-Path -LiteralPath $_) }
if ($missing -and -not $DryRun) {
  Stop-Installer ("These files are missing after the install: " + ($missing -join ', ') +
    ". Windows Security may have removed them: look in Windows Security > Protection history.")
}

Say ''
Say 'Done.' 'Green'
Say 'Next:'
$steps = @('In the game, set the display mode to Borderless Window (the DoW4Painter.com panel cannot show over exclusive fullscreen).')
if (-not $haveBepInEx) { $steps += 'The first start with BepInEx takes several minutes (a console window builds its files once). Let it finish.' }
$steps += 'Open the Painter: next to Basic and Advanced there is a DoW4Painter.com tab, and the Studio panel on the right.'
for ($i = 0; $i -lt $steps.Count; $i++) { Say "  $($i + 1). $($steps[$i])" }
Say '  Updates: run this helper again, or extract the new version from Nexus Mods over the old one.'
Say "Help: https://dow4painter.com/mod/ (send $Log along if something doesn't work)."
if (-not $NoPause) { Read-Host 'Press Enter to close' | Out-Null }
