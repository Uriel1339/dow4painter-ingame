# Builds the release zip: dist\DoW4Painter-InGame-<version>.zip (BepInEx\plugins\DoW4Painter\...), its SHA-256 and
# the DLL's, and dist\release-notes.md for the GitHub release (the distribute workflow sends the same zip to Nexus Mods).
# The build needs the BepInEx interop assemblies of an installed game, so releases are built on a PC, not in CI.
#   .\package.ps1            version from the csproj
#   .\package.ps1 -Notes changes.md   prepend a changelog to the release notes
param(
  [string]$Notes = ""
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

$dist = Join-Path $root "dist"
$stage = Join-Path $dist "stage"
$target = Join-Path $stage "BepInEx\plugins\DoW4Painter"
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item (Join-Path $out "DoW4Painter.InGame.dll"), (Join-Path $out "Microsoft.Web.WebView2.Core.dll"), (Join-Path $out "runtimes\win-x64\native\WebView2Loader.dll") $target
Copy-Item (Join-Path $root "package\LICENSE-WebView2.txt"), (Join-Path $root "package\NOTICE-WebView2.txt") $target
(Get-Content (Join-Path $root "package\README.txt") -Raw).Replace("{{VERSION}}", $version) | Set-Content (Join-Path $target "README.txt") -NoNewline

$zip = Join-Path $dist "DoW4Painter-InGame-$version.zip"
Remove-Item $zip -Force -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $stage "BepInEx") -DestinationPath $zip
$zipHash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()
$dllHash = (Get-FileHash (Join-Path $target "DoW4Painter.InGame.dll") -Algorithm SHA256).Hash.ToLower()
Remove-Item $stage -Recurse -Force

$body = ""
if ($Notes -ne "") { $body = (Get-Content $Notes -Raw).Trim() + "`n`n" }
$body += @"
**Requirements:** the [BepInEx Pack for Dawn of War IV](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2), Borderless Window display mode, and the WebView2 runtime (built into Windows 11).

**Install:** extract the zip into the folder that contains ``DawnOfWar4.exe``. Updating: extract over the old version (your palette and settings stay).

**SHA-256**
- ``DoW4Painter-InGame-$version.zip``: ``$zipHash``
- ``BepInEx/plugins/DoW4Painter/DoW4Painter.InGame.dll``: ``$dllHash``

Check a download in PowerShell with ``Get-FileHash <file>``.
"@
$body | Set-Content (Join-Path $dist "release-notes.md")
Write-Host "zip:   $zip"
Write-Host "sha256 zip $zipHash"
Write-Host "sha256 dll $dllHash"
Write-Host "notes: $(Join-Path $dist 'release-notes.md')"
