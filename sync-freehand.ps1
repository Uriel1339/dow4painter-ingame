# Copies Freehand's source from the lab repo (dow4-mods\Freehand) into DoW4Painter.Freehand, so this repository holds
# the source of every DLL the release zip ships. Run it before a release; the zip itself takes the build verified in game
# from dow4-mods\Freehand\release (package.ps1).
#   .\sync-freehand.ps1
$ErrorActionPreference = "Stop"
$from = Join-Path $PSScriptRoot "..\..\dow4-mods\Freehand"
$to = Join-Path $PSScriptRoot "DoW4Painter.Freehand"
if (-not (Test-Path $from)) { throw "no lab source at $from" }
New-Item -ItemType Directory -Force $to | Out-Null
# Source files that are gone in the lab go here too.
Get-ChildItem $to -Filter *.cs | Where-Object { -not (Test-Path (Join-Path $from $_.Name)) } | Remove-Item
Get-ChildItem $from -Filter *.cs | Copy-Item -Destination $to
Copy-Item (Join-Path $from "README.md") (Join-Path $to "README.md")
$files = (Get-ChildItem $to -Filter *.cs).Count
$hash = Get-Content (Join-Path $from "release\SHA256.txt") -ErrorAction SilentlyContinue
Write-Host "Freehand source: $files files copied. Verified release build: $hash"
