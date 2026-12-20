# Builds the release zip: dist\DoW4Painter-InGame-<version>.zip (BepInEx\plugins\DoW4Painter\...), its SHA-256 and
# the DLL's, and dist\release-notes.md for the GitHub release (the distribute workflow sends the same zip to Nexus Mods).
# The build needs the BepInEx interop assemblies of an installed game, so releases are built on a PC, not in CI.
#   .\package.ps1            version from the csproj
#   .\package.ps1 -Notes changes.md   prepend a changelog to the release notes
# Freehand painting (0.7.0) ships as its own DLL, verified in game and copied to dow4-mods\Freehand\release beforehand.
# Run .\sync-freehand.ps1 first, so DoW4Painter.Freehand holds the source of that DLL.
# DoW4 Scheme Picker (0.9.3, the lobby's Scheme column) ships inside too, from dow4-mods\SchemePicker\release (its own
# Nexus mod for players without DoW4 Painter; BepInEx loads one copy when both are installed).
param(
  [string]$Notes = "",
  [string]$Freehand = (Join-Path $PSScriptRoot "..\..\dow4-mods\Freehand\release\DoW4Painter.Freehand.dll"),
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

dotnet build $proj -c Release -p:SkipCopyToGame=true | Out-Host
if ($LASTEXITCODE -ne 0) { throw "build failed" }
$out = Join-Path $root "DoW4Painter.InGame\bin\Release\net6.0"
# The auto-updater (BepInEx preloader patcher) ships with the same version.
$updProj = Join-Path $root "DoW4Painter.Updater\DoW4Painter.Updater.csproj"
$updVersion = ([xml](Get-Content $updProj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($updVersion -ne $version) { throw "the updater csproj says $updVersion, the plugin $version" }
dotnet build $updProj -c Release -p:SkipCopyToGame=true | Out-Host
if ($LASTEXITCODE -ne 0) { throw "updater build failed" }

$dist = Join-Path $root "dist"
$stage = Join-Path $dist "stage"
$target = Join-Path $stage "BepInEx\plugins\DoW4Painter"
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $out "DoW4Painter.InGame.dll"), (Join-Path $out "Microsoft.Web.WebView2.Core.dll"), (Join-Path $out "runtimes\win-x64\native\WebView2Loader.dll") $target
if (-not (Test-Path $Freehand)) { throw "no Freehand DLL at $Freehand (copy the verified build to dow4-mods\Freehand\release first)" }
Write-Host "Freehand DLL: $((Get-Item $Freehand).LastWriteTime)"
Copy-Item $Freehand $target
if (-not (Test-Path $SchemePicker)) { throw "no Scheme Picker DLL at $SchemePicker (copy the verified build to dow4-mods\SchemePicker\release first)" }
Write-Host "Scheme Picker DLL: $((Get-Item $SchemePicker).LastWriteTime)"
Copy-Item $SchemePicker $target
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
$patchers = Join-Path $stage "BepInEx\patchers\DoW4Painter"
New-Item -ItemType Directory -Force $patchers | Out-Null
Copy-Item (Join-Path $root "DoW4Painter.Updater\bin\Release\net6.0\DoW4Painter.Updater.dll") $patchers

$zip = Join-Path $dist "DoW4Painter-InGame-$version.zip"
Remove-Item $zip -Force -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $stage "BepInEx") -DestinationPath $zip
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

**Auto-update (0.4.0 and later):** before the game starts, the mod checks this page at most every 6 hours and installs a newer release, checked against the SHA-256 below. It only replaces its own files in ``BepInEx\plugins\DoW4Painter`` and ``BepInEx\patchers\DoW4Painter``. To turn it off, set ``AutoUpdate = false`` in ``BepInEx\config\com.dow4painter.updater.cfg``.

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
