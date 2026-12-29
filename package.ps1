# Builds the release zip: dist\DoW4Painter-InGame-<version>.zip (BepInEx\plugins\DoW4Painter\...), its SHA-256 and
# the DLL's, and dist\release-notes.md for the GitHub release (the distribute workflow sends the same zip to Nexus Mods).
# The build needs the BepInEx interop assemblies of an installed game, so releases are built on a PC, not in CI.
#   .\package.ps1            version from the csproj
#   .\package.ps1 -Notes changes.md   prepend a changelog to the release notes
# Freehand painting (0.7.0) ships as its own DLL. Its source lives in DoW4Painter.Freehand (since Dec 12; the lab copy in
# dow4-mods\Freehand is older): this script builds it the same way as the plugin. -Freehand <dll> ships a prebuilt one.
# DoW4 Scheme Picker (0.9.3, the lobby's Scheme column) ships inside too, from dow4-mods\SchemePicker\release (its own
# Nexus mod for players without DoW4 Painter; BepInEx loads one copy when both are installed).
# 0.15.2: no auto-updater (Nexus Mods allows no files that connect to the internet unless the mod needs them; the
# dow4painter.com connection is what the mod is for and stays). Installs of 0.4.0 to 0.15.1 still have one: it fetches
# the next GitHub release once through the notes' SHA-256 line, then the plugin retires it (RetireUpdater.cs). Keep that
# line. Scheme Picker comes prebuilt: build it with -p:DebugType=none -p:DebugSymbols=false too.
param(
  [string]$Notes = "",
  [string]$Freehand = "",
  [string]$SchemePicker = (Join-Path $PSScriptRoot "..\..\dow4-mods\SchemePicker\release\DoW4.SchemePicker.dll")
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$proj = Join-Path $root "DoW4Painter.InGame\DoW4Painter.InGame.csproj"
$version = ([xml](Get-Content $proj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$plugin = Select-String -Path (Join-Path $root "DoW4Painter.InGame\Plugin.cs") -Pattern 'Version = "([^"]+)"'
if ($plugin.Matches[0].Groups[1].Value -ne $version) {
  throw "Plugin.cs says $($plugin.Matches[0].Groups[1].Value), the csproj says $version"
}

# No debug info: it carries this PC's build folder (the Windows user name) into the public DLLs (found Dec 22).
dotnet build $proj -c Release -p:SkipCopyToGame=true -p:DebugType=none -p:DebugSymbols=false --no-incremental | Out-Host
if ($LASTEXITCODE -ne 0) { throw "build failed" }
$out = Join-Path $root "DoW4Painter.InGame\bin\Release\net6.0"
if (-not $Freehand) {
  dotnet build (Join-Path $root "DoW4Painter.Freehand\DoW4Painter.Freehand.csproj") -c Release -p:SkipCopyToGame=true -p:DebugType=none -p:DebugSymbols=false --no-incremental | Out-Host
  if ($LASTEXITCODE -ne 0) { throw "Freehand build failed" }
  $Freehand = Join-Path $root "DoW4Painter.Freehand\bin\Release\net6.0\DoW4Painter.Freehand.dll"
}

$dist = Join-Path $root "dist"
$stage = Join-Path $dist "stage"
$target = Join-Path $stage "BepInEx\plugins\DoW4Painter"
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $out "DoW4Painter.InGame.dll"), (Join-Path $out "Microsoft.Web.WebView2.Core.dll"), (Join-Path $out "runtimes\win-x64\native\WebView2Loader.dll") $target
if (-not (Test-Path $Freehand)) { throw "no Freehand DLL at $Freehand" }
Write-Host "Freehand DLL: $((Get-Item $Freehand).LastWriteTime)"
Copy-Item $Freehand $target
if (-not (Test-Path $SchemePicker)) { throw "no Scheme Picker DLL at $SchemePicker (copy the verified build to dow4-mods\SchemePicker\release first)" }
Write-Host "Scheme Picker DLL: $((Get-Item $SchemePicker).LastWriteTime)"
Copy-Item $SchemePicker $target
# Nothing of this PC in our DLLs (Freehand and Scheme Picker come prebuilt: build them with -p:DebugType=none too), and no
# update check (a GitHub address).
foreach ($file in Get-ChildItem $target -Filter *.dll | Where-Object Name -notlike "*WebView2*") {
  $bytes = [IO.File]::ReadAllBytes($file.FullName)
  $ascii = [Text.Encoding]::ASCII.GetString($bytes)
  $utf16 = [Text.Encoding]::Unicode.GetString($bytes) + [Text.Encoding]::Unicode.GetString($bytes, 1, $bytes.Length - 1)
  foreach ($s in @("\Users\", "/Users/", "OneDrive", "dow4-mods", $env:USERNAME, ($env:USERNAME -split ' ')[0], "api.github.com", "releases/latest")) {
    if ($s -and ($ascii.Contains($s) -or $utf16.Contains($s))) { throw "$($file.Name) contains '$s' (debug info: rebuild it with -p:DebugType=none -p:DebugSymbols=false)" }
  }
}
# The Studio's shaders (anime look, photo studio backgrounds): the AssetBundle built by shaders\build.sh, loaded from
# next to the DLL (Studio.Anime).
$shaders = Join-Path $root "shaders\bundles\dow4painter-shaders"
if (-not (Test-Path $shaders)) { throw "no shader bundle at $shaders (build it with shaders\build.sh)" }
Copy-Item $shaders $target
# Beam Colours' Necron lightning shader (BeamColours\Lightning.cs loads it from next to the DLL), same build.
$beamShaders = Join-Path $root "shaders\bundles\dow4-beamcolours"
if (-not (Test-Path $beamShaders)) { throw "no Beam Colours shader bundle at $beamShaders (build it with shaders\build.sh)" }
Copy-Item $beamShaders $target
Copy-Item (Join-Path $root "package\LICENSE-WebView2.txt"), (Join-Path $root "package\NOTICE-WebView2.txt") $target
# The Text tool's font credits and licences (OFL): the atlases are inside the Freehand DLL, the credits ship as a file too.
Copy-Item (Join-Path $root "DoW4Painter.Freehand\fonts\FONT-CREDITS.txt") $target
(Get-Content (Join-Path $root "package\README.txt") -Raw).Replace("{{VERSION}}", $version) | Set-Content (Join-Path $target "README.txt") -NoNewline

$zip = Join-Path $dist "DoW4Painter-InGame-$version.zip"
Remove-Item $zip -Force -ErrorAction SilentlyContinue
# Entry by entry: Compress-Archive of Windows PowerShell 5 writes backslashes into the zip, which some unpackers take for file names.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::Open($zip, "Create")
try {
  foreach ($file in Get-ChildItem $stage -Recurse -File) {
    $name = $file.FullName.Substring($stage.Length + 1).Replace("\", "/")
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name, "Optimal")
  }
} finally { $archive.Dispose() }
# The zip holds the plugin's folder only (no patchers: no updater).
Add-Type -AssemblyName System.IO.Compression.FileSystem
$check = [IO.Compression.ZipFile]::OpenRead($zip)
try { $entries = @($check.Entries | ForEach-Object { $_.FullName.Replace('\', '/') } | Where-Object { -not $_.EndsWith("/") }) } finally { $check.Dispose() }
$outside = @($entries | Where-Object { -not $_.StartsWith("BepInEx/plugins/DoW4Painter/") })
if ($outside.Count -gt 0) { throw "the zip holds files outside BepInEx/plugins/DoW4Painter: $($outside -join ', ')" }
$zipHash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
$dllHash = (Get-FileHash (Join-Path $target "DoW4Painter.InGame.dll") -Algorithm SHA256).Hash.ToLower()
$freehandHash = (Get-FileHash (Join-Path $target "DoW4Painter.Freehand.dll") -Algorithm SHA256).Hash.ToLower()
$pickerHash = (Get-FileHash (Join-Path $target "DoW4.SchemePicker.dll") -Algorithm SHA256).Hash.ToLower()
Remove-Item $stage -Recurse -Force

$body = ""
if ($Notes -ne "") { $body = (Get-Content $Notes -Raw).Trim() + "`n`n" }
$body += @"
**Requirements:** the [BepInEx Pack for Dawn of War IV](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2), Borderless Window display mode, and the WebView2 runtime (built into Windows 11).

**Install:** extract the zip into the folder that contains ``DawnOfWar4.exe``. Updating: extract over the old version (your palette and settings stay).

**Updates:** from Nexus Mods or GitHub, by hand. $version has no auto-updater: at its first start it switches off and deletes the one 0.4.0 to 0.15.1 came with (``BepInEx\patchers\DoW4Painter``).

**SHA-256**
- ``DoW4Painter-InGame-$version.zip``: ``$zipHash``
- ``BepInEx/plugins/DoW4Painter/DoW4Painter.InGame.dll``: ``$dllHash``
- ``BepInEx/plugins/DoW4Painter/DoW4Painter.Freehand.dll``: ``$freehandHash``
- ``BepInEx/plugins/DoW4Painter/DoW4.SchemePicker.dll``: ``$pickerHash``

Check a download in PowerShell with ``Get-FileHash <file>``.
"@
$body | Set-Content (Join-Path $dist "release-notes.md")
Write-Host "zip:   $zip"
Write-Host "sha256 zip $zipHash"
Write-Host "sha256 dll $dllHash"
Write-Host "notes: $(Join-Path $dist 'release-notes.md')"
