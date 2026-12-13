DoW4 Painter installer
https://dow4painter.com/mod/

1. Unzip this folder anywhere (for example your Desktop).
2. Double-click "Install DoW4 Painter.bat". Close Dawn of War IV first.

What it does, step by step (it's a plain-text PowerShell script: open Install-DoW4Painter.ps1 to read it):
- Finds Dawn of War IV through Steam (or asks you for the folder with DawnOfWar4.exe).
- Checks Windows Smart App Control, which blocks every BepInEx mod.
- BepInEx: if it isn't installed, it uses the "BepInEx Pack for Dawn of War IV" from Nexus Mods
  (the pack has fixes for this game). It finds the pack's zip in your Downloads folder; if it isn't
  there, it opens the pack's Nexus page so you can download it, then continues.
- Downloads the latest DoW4 Painter release from GitHub, checks it against the SHA-256 in the
  release notes and unpacks it into the game folder. Nothing goes anywhere else.
- Writes install-log.txt next to the script. Send it along if something doesn't work.

Windows may warn about running a downloaded script ("Windows protected your PC"): press
"More info", then "Run anyway". The script only touches the game folder.

Uninstall: open PowerShell in this folder and run
  powershell -ExecutionPolicy Bypass -File Install-DoW4Painter.ps1 -Uninstall
