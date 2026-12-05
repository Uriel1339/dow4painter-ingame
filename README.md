# DoW4Painter.com Integration (DoW4 Painter In-Game)

A BepInEx plugin for **Warhammer 40,000: Dawn of War IV** that adds a **DoW4Painter.com** tab to the Army Painter, next to Basic and Advanced. The tab opens [dow4painter.com](https://dow4painter.com), the community site for Army Painter scheme codes, in a panel over the Painter's left side.

- **Browse:** press **Copy** on any scheme and its code goes straight into the Painter's Redeem box. Press Redeem.
- **Share:** after **Create Scheme Code**, the panel opens the share form with your new code filled in. "Take screenshot from the game" attaches a picture of your model.
- **Log in with Steam:** uses the Steam overlay, which is already signed in. No Steam page ever loads in the panel, so you never type a Steam password into it.
- **F9** opens and closes the panel. ✕, Esc and a click on Basic or Advanced close it too.

Download: [Nexus Mods](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/37), [ModDB](https://www.moddb.com/mods/dow4paintercom-integration) or [Releases](../../releases). Overview with screenshots: [dow4painter.com/in-game](https://dow4painter.com/in-game/).

This repository holds the plugin's full source, so you can see what the DLL does and build it yourself. Each release lists the SHA-256 of the zip and the DLL, and they match the Nexus Mods download.

## What it does and doesn't do

- It runs only while the Army Painter is open. It changes nothing in battles, multiplayer, units or save files.
- It doesn't contact the game's servers. In the game it calls only the Painter's own sharing screen (Redeem box, Create Scheme Code) and the Steam overlay.
- The panel shows dow4painter.com and nothing else. Links to other sites open in your normal browser.
- Screenshots are taken only when you press the button. They leave your PC only when you submit the share form.
- The site login is stored on your PC in `BepInEx\config\DoW4Painter\WebView2`.

Like every BepInEx mod, it isn't allowed by the game's EULA, so use it at your own risk. A game update can break it until a new version is out.

## Install

1. Install the [BepInEx Pack for Dawn of War IV](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2) and start the game once.
2. Extract the release zip into the folder that contains `DawnOfWar4.exe`, usually `C:\Program Files (x86)\Steam\steamapps\common\DawnOfWar4\DawnOfWar4\`.
3. Set the game's display mode to **Borderless Window**. The panel can't show over exclusive fullscreen.

The panel uses Microsoft's WebView2 runtime, which Windows 11 already has. On Windows 10, if the panel stays empty, install the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).

To uninstall, delete `BepInEx\plugins\DoW4Painter`. To also remove the saved login, delete `BepInEx\config\DoW4Painter`.

## Settings

`BepInEx\config\com.dow4painter.ingame.cfg`, created on first start:

- **Hotkey:** a Windows virtual-key code; 120 is F9.
- **Panel position and size:** fractions of the game window.
- **Screenshot area:** right, top and bottom edges as fractions of the game window; the left edge is the panel.
- **OpenUploadOnNewCode:** open the share form after Create Scheme Code. On by default.
- **AutoRedeem:** press Redeem automatically after Copy. Off by default.
- **Tab labels:** the Painter tab names in your game language, if the tab doesn't appear.

## How it works

- **The tab** (`PainterTab.cs`): a copy of the game's own Advanced tab. The copy's original bindings are removed and a click handler is added.
- **The panel** (`BrowserPanel.cs`, `Native.cs`): WebView2, the Edge engine built into Windows, on its own thread, in a borderless always-on-top tool window. It is deliberately not owned by the game window, because a window owned across threads shares the game's input state. The panel hides while another program is in front. The site sees the user-agent token `DoW4PainterInGame` and switches to its compact in-game layout.
- **Messages from the page** (`window.chrome.webview.postMessage`):
  - `{type:'apply', code}` calls the Painter's `ArmyPainterSchemeSharingModuleViewModel`: `SwitchToRedeemCode()` and `CodeToRedeem`, plus `TryRedeemCode()` if AutoRedeem is on (`SharingHooks.cs`).
  - `{type:'close'}` and `{type:'show'}`.
  - `{type:'overlay', url}` opens a dow4painter.com page in the Steam overlay (`SteamFriends.ActivateGameOverlayToWebPage`). The site hands the login back to the panel with a one-time token plus a secret cookie, so the panel's login can't be taken over by someone else.
  - `{type:'screenshot'}` answers with a PNG of the game view next to the panel (`GameShot.cs`).
- **New codes** (`Driver.cs`): a Harmony postfix on `OnGenerateCodeClicked`, plus a watch on `GeneratedCode`, opens the share form.
- **Steam overlay** (`SteamOverlay.cs`): a postfix on the game's `SteamImplementation.OnOverlayChanged` brings the panel back if you close the overlay without signing in.

## Build

Requirements: the .NET SDK (6 or later) and the game with the BepInEx pack installed and started once, so `BepInEx\interop` exists. The game's assemblies are referenced from your install and not included here.

```
cd DoW4Painter.InGame
dotnet build -c Release
```

The build copies `DoW4Painter.InGame.dll`, `Microsoft.Web.WebView2.Core.dll` and `WebView2Loader.dll` into `<game>\BepInEx\plugins\DoW4Painter\`. Close the game first, because the DLL is locked while it runs.

- **Another install folder:** add `-p:GameDir="…\DawnOfWar4\DawnOfWar4"`.
- **Another output folder:** add `-p:PluginDir="…"`. Release zips are built this way.

## Permissions

The source is published so players can check what the mod does and build it themselves. Please ask before reusing the code or uploading the mod elsewhere: admin@dow4painter.com.

It uses the Microsoft WebView2 SDK (BSD license, included in the release zips) and BepInEx. Written with help from Claude (AI). It's a fan project, not made or endorsed by KING Art Games, Deep Silver or Games Workshop.
