@echo off
rem Runs the DoW4 Painter installer (Install-DoW4Painter.ps1, next to this file). Read it first if you like: it is plain text.
rem Uninstall: drag this file onto a command prompt and add -Uninstall, or run: powershell -File Install-DoW4Painter.ps1 -Uninstall
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-DoW4Painter.ps1" %*
