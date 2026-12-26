# DoW4Painter.com Integration (DoW4 Painter In-Game)

A BepInEx plugin for **Warhammer 40,000: Dawn of War IV** that adds a **DoW4Painter.com** tab to the Army Painter, next to Basic and Advanced. The tab opens [dow4painter.com](https://dow4painter.com), the community site for Army Painter scheme codes, in a panel over the Painter's left side; its swap button moves it to the right side.

- **Browse:** press **Copy** on any scheme and its code goes straight into the Painter's Redeem box. Press Redeem.
- **Share:** after **Create Scheme Code**, the panel opens the share form with your new code filled in. "Take screenshot from the game" attaches a picture of your model.
- **Log in with Steam:** uses the Steam overlay, which is already signed in. No Steam page ever loads in the panel, so you never type a Steam password into it.
- **My Palette:** a section above **Custom Styles** in the Advanced painter's Styles tab that keeps styles across armies.
  - Drag any style onto it to save it, or select a style and press its **+** (Ctrl+Shift+S). **+** on an edited style with the same name updates the saved one.
  - Select parts and click a saved style to paint them with it (it joins that army's Custom Styles), or drag it onto Custom Styles.
  - Right-click a saved style to rename it; an empty name removes it. Saved in `BepInEx\config\DoW4Painter\palette.json`.
- **Community Palette** (0.6.0): ready-made styles above My Palette, from the site's painting tips: Kobeni's melta heat, Azera's heat glow, frost and power field, helmet rings and stripes, splits, metals, glows. Click one to add it to Custom Styles and paint the selected parts. The list comes from dow4painter.com, so it grows without a mod update.
- **Citadel colours** (0.6.0): the official Citadel paints at the end of the Painter's colour list, after the game's own (which already include some), named on hover. The **Citadel Palette** section above My Palette has one ready-made style per paint (metallics metallic); click one to add it and paint the selected parts.
- **Pattern surface** (0.6.0): the style editor's Surface Type list gets **Pattern**, the type the game's tooltip mentions but leaves out of the list: the game's four (none, leather, metal, painted metal) plus Checks, Small checks, Hazard stripes, Stripes, Dots, Diamonds and Camo, each tile with a picture and its name; two colours with their own metallic, smoothness and emission, and a density slider. Patterns follow each model's texture layout, so they bend around armour plates. Players without the mod see the game's fallback for the mod's patterns; untested whether they see Pattern styles at all.
- **Pattern sizes** (0.7.0): every pattern in four sizes (S, M, L, XL), drawn at 2048 px, and the Studio's **Pattern size** slider for any size in between. The size travels with the scheme and its code.
- **Freehand painting** (0.7.0): paint straight onto the model. **F10** or **Brush off (F10)** on the bar at the bottom middle of the Painter turns the brush on and off; while it's on, the left mouse button paints and the unit stands still, and the right mouse button and the wheel still turn and zoom.
  - **Colour:** click the colour on the bar for the picker (hue and brightness, the Painter's colour list with the Citadel colours, Metal); the last 8 colours sit on keys 1-8; **Pick** or Alt+click takes a colour from the model.
  - **Techniques** from miniature painting: Base coat, Layer, Shade, Contrast, Drybrush, Edge highlight, Glaze, Stipple and Airbrush, plus **Varnish** (0.10.0: click it to step through gloss, satin and matte) for lenses, gems, blood or a dead-flat cloak. Shade, Contrast and Glaze are transparent: they darken and tint what is under them, and Contrast pools in recesses, with Size ([ and ]), Hard, Opacity (- and =) and Flow. **Chipping** (0.10.0) paints worn chips on raised edges only, **Dust** settles on surfaces that face up and sit low on the model.
  - **Finish** (0.10.0): **Metal: on** makes the paint metallic, **Sheen** sets how shiny it is (the paint's own, matte, satin or gloss). **Use Painter style** takes the style picked in the Advanced painter's style slots as the brush paint: its colour, metal and shine.
  - **Shift+click** draws a straight line from where the last stroke ended. **Eraser** (X; E until 0.9.3, now free for the free camera's up key), **Undo** (Ctrl+Z), **Redo** (Ctrl+Y or Ctrl+Shift+Z). **Hide paint** (0.10.0) takes all freehand paint and the primer out of the picture to judge the Painter's styles under it (a stroke shows it again); **Clear unit** (0.10.0) removes the freehand paint of every model of the unit on show, and of the Mark VII helmet, in one click (Undo brings it back).
  - **Detail** (down to 1 px) and **Dot** (one dot per click) for eyes, lenses and rivets. **Steady** (L) smooths the stroke; **Mirror** (M) paints the other side of the model too (it can miss where the pose isn't symmetric). **Paints** lists the paints used with their Citadel names; Copy and save puts the list on the clipboard.
  - **Fill** (F): the next click fills the part under the cursor, or the parts selected in the Painter (Shift+A selects them all), with the current colour and technique; Shift+click fills the whole unit. One undo step.
  - **Stay in part** (on by default; "In part" until 0.9.3) keeps a stroke inside the parts selected in the Painter (select them with the brush off) or, with nothing selected, inside the part where the stroke starts. **Protect other paint** doesn't paint over other colours, like masking fluid. A stroke that starts on a decal (with In part on) keeps to that decal's colour zone where it starts and goes over the decal, so you can paint one part of a decal by hand and leave the rest; a stroke that starts beside a decal paints the part under it, and the decal stays on top.
  - **Primer** steps through grey, black, white, zenithal (white from above, dark below) and slapchop (zenithal plus white edges) to paint on; once more for the scheme's colours. The scheme itself never changes.
  - **Decals: on top of paint** (default) keeps decals over freehand paint and primer; **Decals: under the paint** paints over them. Since 0.10.0 the bar's buttons spell their setting out in full.
  - **Rem-Forge Mark VII** (0.10.0): the brush paints the Mark VII helmet too (its own paint, kept per unit and helmet).
  - The **–** above the bar's right corner folds it to a small **Freehand brush** tab; the tab or F10 opens it again.
  - Paint is kept per scheme and unit and saved after every stroke, in `BepInEx\config\DoW4Painter.Freehand\paint`.
  - **Stencil** (0.16.0, Freehand 0.8.0; K or **Stencil** on the bar): **Mode: Stamp** puts a shape at the click (parametric flames with count, variation, curl and an inner colour, lightning, stripes, chevrons, hazard, teeth, wings, camo, heart, blood drop) or any of the game's 604 decals, picked from a list by army (Chapters and successors, Knight Houses, forge worlds, dynasties, clans) or by purpose, with a search box; decals with two or three colour zones get **Colour 2** and **Colour 3**, and Count can stamp one zone alone (the Fire Lords flame without the fist). **Mode: Fill** lays checks, diagonal checks, stripes, hazard stripes, harlequin or camo over the clicked part, laid on the part's own surface (**Laid: surface**, default: unfolded, cut at sharp creases and joined back, so cells stay square on greaves and pads), or **flat**/**box** from the camera. **Flame band** puts tongues all round a part's lower edge. Stamps and fills are kept as records in `paint.json`, never as pixels of the game's decals: **Mode: Edit** selects one (gold outline) to move, resize, turn, recolour, delete or put in front or behind; every change is one undo step. Stencils keep to the clicked colour zone (Stay in part forces it); `[` `]` size, `,` `.` turn.
  - **Battles:** your paint shows on your units in single-player skirmish battles, in multiplayer only with [Multiplayer] Painter ticked (Settings > Game > Multiplayer & Co-op, at your own risk), and only on your screen. Open each painted unit once in the Painter after installing so Freehand can prepare it (`BepInEx\config\DoW4Painter.Freehand\lods`, about 12 MB per unit type). Setting: [Battle] Paint.
- **Schemes in the lobby** (0.9.3): the release zip includes DoW4 Scheme Picker (`BepInEx\plugins\DoW4Painter\DoW4.SchemePicker.dll`), a Scheme column in the skirmish lobby between Colour and Team. Click your row for every saved scheme of your faction (yours and the game's) and wear one, as the Painter's checkmark does. In a single-player skirmish, click an AI row to give that AI army a scheme ("The game's colours" goes back). Only your screen shows AI schemes. If Scheme Picker is also installed on its own, BepInEx loads one copy (the newer). Until 0.9.2 this was the **AI** box on each scheme tile plus the AI player's colour list.
- **Studio** (0.6.0): photo tools on the right of the Painter, in the spirit of Gundam Breaker's diorama mode. Its sections fold, and the panel scrolls (0.7.0) when they're taller than the screen. Since 0.10.0 every section starts folded (the Studio remembers which you opened), sections alternate light and dark, and **Show sections** at the bottom hides the ones you don't use:
  - **Free camera** (F8): WASD to move, Q/E down and up, hold the right mouse button to look, Shift faster. **Battlefield** puts the camera where a battle's camera sits, high above, so you see the scheme as it looks in a match; it fits the model and the whole parade, and follows the parade as it grows until you move the camera. The Painter's depth of field is off while the free camera is on, so everything stays sharp. Buildings like the Drop Pod stand apart from the units in the Painter: the camera and the parade go with them.
  - **Pose:** the unit's own animations (idles, aiming, kneeling, melee, deaths...; vehicles and buildings too), looping at their own length, their speed, pause, one frame back or forward, and a timeline to drag to the exact moment. **Default** goes back to the Painter's own animation. **Riders** (0.7.0) lifts the riders of mounted units (Outriders, Squighog Boyz, the Beastboss on Squigosaur, the Deffkopta pilot) above their mount, or hides them, so rider and mount can be painted separately; press it again to cycle seated, lifted, alone (the mount hidden, the rider where it sits) and hidden. A rider built into its mount (the Invictor's pilot) skips lifted, which would tear the model. **Doors** (0.8.0, Drop Pod only) closes the pod's doors, as it stands before it opens. Pause the animation for a still picture. **Select all** or **Shift+A** (0.7.0) selects every part of the unit, tiny ones included, so a style or a brush reaches them all; Shift+A again clears the selection.
  - **Light:** Painter, Daylight, Cloudy, Dusk and Night presets, and (0.7.0) **Battle** lights taken from real matches: Cinder's Pit, Glacier's Ridge, Lost Plateau and Shallow Crossing. **Adjust light** sets brightness, colour, warmth and the sun's strength, height and direction. **Scene:** the Painter's backdrop, Highland, Iceland (volcanic black rock and ice) or Wasteland; a new one loads when you leave the Painter (0.7.0; before, at the next game start).
  - **Anime look** (0.9.0): cel shading with outlines, **Comic dots** and **Rim light**, on the models only or the whole picture, kept in F7 pictures. **Painter only:** the anime and comic looks show in the Painter and its pictures, not in battles.
  - **Photo studio** (0.9.0): Green screen, Blue screen, Black, White or Grey behind the models, or **Transparent** (F7 saves "<name> (transparent).png"); up to 4 lights of your own (+ Light, + Spot) with colour, strength, turn, height and distance; **Painter lights: off**.
  - **Parade:** copies of the model in its current pose and scheme, as sharp as the model itself, that keep playing their animation (or stand still if it was paused). Switch unit or scheme and add more; **Every unit** and **Variants** add one of each automatically, infantry in front and vehicles and buildings at the back, in a line, wedge or block, around the model on show. **Repaint** redoes every copy of the army on show in the scheme now open. **Hide model** leaves only the copies. While Every unit, Variants, Repaint or posing a copy runs, **Stop** ends it. Copies use graphics memory (about 25 to 250 MB each); the parade stops at a quarter of the card's memory.
  - **Arrange:** drag copies where you want them (sergeant in front, squad behind), Ctrl+drag or -15°/+15° to turn one. The Pose arrows, -1/+1 and the timeline then pose the picked copy, each copy in its own animation; **Freeze**/**Play** stops or restarts it; **Height** unlocks moving it up and down by dragging (**Ground** puts it back). **Replace** swaps the picked copy for the model in its current pose, **Remove** takes it away.
  - **Effects:** the game's own explosions and impacts (grenades, cannons, lascannons, phosphor, radium...), unit effects and (0.7.0) weapon effects such as muzzle flashes and shots, placed next to the picked copy or the model. Artillery and cluster bombs go off on the ground (0.7.0). They replay in a loop; Arrange moves, raises and turns them, and with one picked the timeline holds it at any moment of its burst. **Freeze all** stops them all for a picture.
  - **Diorama:** **Save as new** keeps the whole scene: every copy with its unit, animation, moment, loop and speed, the effects, where everything stands, the camera, the light and the backdrop. **Load** builds it again with the same units (in the scheme open now); **Fill layout** fills its places with the army open now, heroes, infantry and vehicles each in theirs, and frames the picture. Four layouts ship with the mod: Hero and squad, Parade line, Spearhead and Competition trio. Saved in `BepInEx\config\DoW4Painter\dioramas`.
  - **Studio Room** (0.10.0): **Copy studio setup code** saves everything the Studio has set up (the parade and its poses, effects, camera, light preset and sliders, photo studio background and lights, the model's pose, tilt and lift, the anime look) on dow4painter.com and puts a 5-character code on the clipboard; logged in, the setup also shows in the site's Studio Room with a picture. **Load studio setup code** reads a code from the clipboard and builds the setup again; another army's units are replaced by the army open now. A scheme code you create after copying a setup carries it, and redeeming that code offers the setup.
  - **Decals** (0.7.0, redone in 0.7.1 to 0.8.0; in an advanced user scheme you're editing): **+ New decal**, then click the model where it goes: a knee pad, the backpack, anywhere. Pick a decal with < and > ("Chapter icon (game)" for the game's own, "Your decal 1" for yours); a gold ring marks it on the model. Drag the ring over the model to move the decal, and turn the mouse wheel over it to resize it (0.8.0). **Ring: on/off** next to + New decal hides the ring (it also stays away while the freehand brush is on). **Show all symbols** opens a grid of every icon and image your army can pick: click one to give that decal its own symbol (or "Army's own"). A decal with its own symbol also gets its own slot in the Painter's Army-wide decals tab (Current model decal slots), with the game's symbol grid and colour pickers; picking a slot there picks the decal in the Studio. **Left**, **Up**, **Down**, **Right** move it by a twentieth of its size, **Smaller**/**Bigger** by 5 %, -5°/+5° turn it, **In**/**Out** push it into or off the surface (hold Shift for bigger steps); **Move to click** puts it where you click next. **Hide**/**Show** and **Reset** for the game's decals, **Delete** for yours. **Undo** (0.8.0) takes back the last decal change on the unit on show (a whole drag is one step). **Tiling** (0.8.0): the - + pair left of "1 across, 1 down" repeats the symbol across the decal, the pair right of it down the decal (up to 12 each), to fill a pauldron with small icons. **Other armies' decals** (0.8.0): < and > step through the decal types other army bases of your faction have and yours doesn't (Dark Angels: the knee line, the double arrow, the Caliban icon...), and **Add this army decal type to all units** puts it on every unit that has a place for it in that army (the game's own place), naming those units. Its symbol and colours are set once for all of them in the Painter's Army-wide decals tab (All decal slots). **Copy the picked decal to all units** (0.10.0) puts a decal you placed yourself (a knee pad icon) on the same spot of every other unit of the army, scaled to the unit. Save the scheme to keep changes.
  - **Mods** (bottom of the Studio): switches for other mods, and (0.10.0) the Rem-Forge helmet panel button. With Rem-Forge Mark VII, a click on the Mark VII helmet selects its parts in the Painter (before 0.10.0 only the original helmet could be clicked). With LJC's God Machines (0.1.5), **Warlord Titan: full size / smaller (a quarter)** sets the Titan's size in the Painter: God Machines shows it at a quarter, full size stands it next to parade and diorama copies at its real size. Since 0.10.0 styles stick on the Titan in schemes without Knight Castellan data (Space Marine schemes), and the brush paints it at both sizes.
  - **Picture** (F7): a full-resolution picture without any UI or the Painter's dark band on the left, saved in `Pictures\DoW4 Painter` and copied to the clipboard. **Open the pictures folder** opens it. **UI off** (F6) hides the whole interface and the dark band for your own screenshots; F6 again brings it back.
- **F9** opens and closes the panel. ✕, Esc and a click on Basic or Advanced close it too.

Download: [Nexus Mods](https://www.nexusmods.com/warhammer40000dawnofwariv/mods/37), [ModDB](https://www.moddb.com/mods/dow4paintercom-integration) or [Releases](../../releases). Overview with screenshots: [dow4painter.com/mod](https://dow4painter.com/mod/).

This repository holds the full source of both DLLs, so you can see what they do and build them yourself: DoW4Painter.InGame (the painter mod) and DoW4Painter.Freehand (freehand painting, since 0.7.0). Each release lists the SHA-256 of the zip and the DLLs, and they match the Nexus Mods download.

## My Palette

![My Palette above Custom Styles in the Advanced painter](docs/images/my-palette.jpg)

Drag a style onto My Palette to save it ("Drop to save"), and it stays there in every army:

![Dragging a style onto My Palette](docs/images/my-palette-drop-to-save.jpg) ![Saved](docs/images/my-palette-saved.jpg)

![The same palette in another army](docs/images/my-palette-other-army.jpg)

Drop a saved style on a part of the model, or select parts and click it, to paint them; it joins that army's Custom Styles:

![A part painted from My Palette](docs/images/my-palette-painted.jpg)

## What it does and doesn't do

- It works in the Army Painter and the skirmish lobby. It changes no units, rules, multiplayer or save files (in multiplayer, other players see the decals you moved, as they do without the mod; the game's makers haven't said whether that is allowed, and **Other players see your moved decals** in Settings > Game > Multiplayer & Co-op turns it off. The mod's other looks stay off in multiplayer unless you tick its box there: own risk, only your screen, off for one session after the game closes in such a battle); the only change in a battle is the scheme a skirmish AI army wears, when you picked one for it in the Scheme column. My Palette and the Community Palette only add styles to the scheme open in the Painter, which you save (or discard) like any other change. The Studio's camera, lights and parade copies go back to normal when you leave the Painter.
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

**Updates:** download the new version from Nexus Mods (or this repository's releases) and extract it over the old one; your palette and settings stay. The mod doesn't update itself. 0.4.0 to 0.15.1 had an auto-updater (`BepInEx\patchers\DoW4Painter`); Nexus Mods allows no files that connect to the internet unless the mod needs them to work, and an auto-updater doesn't count, so 0.15.2 removed it. At its first start 0.15.2 switches it off (`AutoUpdate = false` in `BepInEx\config\com.dow4painter.updater.cfg`) and deletes it. The mod's connection to dow4painter.com (the panel, scheme codes, login) stays: that is what the mod is for.

To uninstall, delete `BepInEx\plugins\DoW4Painter` (and `BepInEx\patchers\DoW4Painter`, if an older version left it). To also remove the saved login and your palette, delete `BepInEx\config\DoW4Painter` (copy `palette.json` first to keep the palette).

## Known issues

- **Decals:** the game rebuilds decal places from its army config whenever a scheme loads, so the mod keeps your decal changes itself (`BepInEx\config\DoW4Painter\decals.json`, written when you save the scheme). When you create a scheme code, the mod saves them on dow4painter.com under that code, and anyone with the mod who redeems the code gets them (setting: Studio ShareDecals). Since 0.8.0 the scheme's freehand paint goes with them (the paint masks as a zip of at most 16 MB). Players without the mod see the game's decals. Freehand paint goes under decals (the Freehand bar's "Decals: on top of paint"; "Decals: under the paint" paints over them).
- **Freehand:** paint made on a new scheme before its first save stays with the scheme it was based on (save first, then paint). Mirrored texture areas (some shoulder pads) take paint on both sides. No pen pressure. Turning the brush off restarts an animation the Studio had paused.
- **AI schemes:** single-player skirmish only (the Scheme column leaves AI rows of multiplayer lobbies alone). A pick stays for the session: the next skirmish's AI in the same slot and faction wears it again.
- **Pattern styles in shared codes:** players without the mod see the game's fallback for the mod's patterns; untested whether they see Pattern styles at all.

## Troubleshooting

- **The game crashed:** start it again and send `BepInEx\LogOutput.log`. Since 0.10.1 the start after a crash writes a "Crash note" into it: the last step the game reached (`BepInEx\DoW4Painter-session.txt`, written as it happens), what Windows recorded (the module that crashed and the exception code), and for a crash in .NET code the runtime's last words with the method that failed (`BepInEx\DoW4Painter-fatal.txt`). User names are taken out of paths; nothing is sent anywhere. The last 30 notes stay in `BepInEx\DoW4Painter-crashes.txt`. After a crash in multiplayer, the next session runs with decals off (safe mode, one session; the Studio panel says so).

- **"Part of this app has been blocked" from Windows Security, and the BepInEx console shows "Failed to preload … interop\Dow4….dll":** Windows 11's **Smart App Control** blocks files that aren't digitally signed, and no BepInEx file is. BepInEx itself then fails to load, so no BepInEx mod works on that PC. Check Windows Security → App & browser control → Smart App Control. If it's **On**, BepInEx mods only run with it turned off, and Windows only lets you turn it back on by resetting Windows; that's your call. If it's already off, look in Windows Security → Protection history for files from the game folder in quarantine and restore them. Then delete `BepInEx\interop` and start the game: the first start takes a few minutes while BepInEx rebuilds it.
- **The panel doesn't show:** use Borderless Window; exclusive fullscreen hides it.
- **The panel stays empty (Windows 10):** install the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).
- **No DoW4Painter.com tab:** add your game language's words for "Advanced" and "Basic" under Tab labels in the settings.

## Settings

`BepInEx\config\com.dow4painter.ingame.cfg`, created on first start:

- **Hotkey:** a Windows virtual-key code; 120 is F9.
- **Panel side:** Left (over the Painter's menus) or Right. The panel's swap button sets it.
- **Panel position and size:** fractions of the game window.
- **Screenshot area:** right, top and bottom edges as fractions of the game window; the left edge is the panel.
- **OpenUploadOnNewCode:** open the share form after Create Scheme Code. On by default.
- **AutoRedeem:** press Redeem automatically after Copy. Off by default.
- **Tab labels:** the Painter tab names in your game language, if the tab doesn't appear.
- **Studio:** on or off, its position (right edge, top, width), the keys for the free camera (119 = F8), the picture (118 = F7) and UI off (117 = F6), ParadeMemoryMB (graphics memory for parade copies; 0 = a quarter of the card's), Backdrop (Highland, Iceland or Wasteland), StudioOpenSections and StudioHiddenSections (which sections are open or hidden) and CloseUpDetail (1, the game's texture size; 2 is an experiment that bakes the unit on show at twice the size and currently breaks its textures).
- **Studio features:** Decals, Riders and DropPodDoors switch those parts of the Studio off for good (Decals after a game restart).
- **Diagnostics:** SafeModeAfterCrash (on): after the game closed unexpectedly in multiplayer, the next start runs one session with decals off. Crash notes are written either way.
- **Painter:** CitadelColors (colour list and Citadel Palette), CommunityPalette and PatternSurface, all on by default.
- **Dev:** Bridge, off by default: runs test commands from a text file in `BepInEx\config\DoW4Painter` (see `DevBridge.cs`).
- **Screenshot:** DeleteRedeemedSchemes (a screenshot run removes the schemes it redeemed) and MemoryLimitMB (the run pauses before the game runs out of memory).

## How it works

- **The tab** (`PainterTab.cs`): a copy of the game's own Advanced tab. The copy's original bindings are removed and a click handler is added.
- **The panel** (`BrowserPanel.cs`, `Native.cs`): WebView2, the Edge engine built into Windows, on its own thread, in a borderless always-on-top tool window. It is deliberately not owned by the game window, because a window owned across threads shares the game's input state. The panel hides while another program is in front. The site sees the user-agent token `DoW4PainterInGame` and switches to its compact in-game layout.
- **Messages from the page** (`window.chrome.webview.postMessage`):
  - `{type:'apply', code}` calls the Painter's `ArmyPainterSchemeSharingModuleViewModel`: `SwitchToRedeemCode()` and `CodeToRedeem`, plus `TryRedeemCode()` if AutoRedeem is on (`SharingHooks.cs`).
  - `{type:'close'}`, `{type:'show'}` and `{type:'panel-side'}` (moves the panel to the other side).
  - `{type:'overlay', url}` opens a dow4painter.com page in the Steam overlay (`SteamFriends.ActivateGameOverlayToWebPage`). The site hands the login back to the panel with a one-time token plus a secret cookie, so the panel's login can't be taken over by someone else.
  - `{type:'screenshot'}` answers with a PNG of the game view next to the panel (`GameShot.cs`).
- **My Palette** (`Palette.cs`, `PaletteSection.cs`): postfixes on `ArmyPainterAdvancedSlotModule` event methods give the style module; the open scheme comes from its `_workingScheme`. Save serializes the selected slot's `ArmyPainterMaterial` with the game's own format (`Serialize` into a `BinarySavegameWriter`, with `ArmyPainterSchemeData.CURRENT_VERSION`). Add deserializes it into a new material with a new `style_` identifier in the scheme's `AdvancedStyles`, then `PopulateSlots`, `RefreshBaseValues`, `ApplySelectedMaterial` and the preview refresh. The section is a copy of the game's `MenuModule_AdvancedSlots` with its bindings removed; swatch colors come from the game's own `AdvancedStyleSlotSlotViewModel`. Dragging uses the game's `OnHovered` calls to know which style is under the cursor; the rename box is a `TMP_InputField` built over the swatch label.
- **New codes** (`Driver.cs`): a Harmony postfix on `OnGenerateCodeClicked`, plus a watch on `GeneratedCode`, opens the share form.
- **No auto-update** (`RetireUpdater.cs`, 0.15.2): the old updater (`DoW4Painter.Updater`, 0.4.0 to 0.15.1) was a BepInEx preloader patcher that read this repository's latest release and installed it. It may fetch 0.15.2 one last time; at the plugin's first start 0.15.2 sets `AutoUpdate = false` in its config, deletes its DLL and folder (a DLL BepInEx has loaded is renamed to `.old` and deleted at the next start), its check stamp in `BepInEx\cache` and the `.old`/`.new` files of its last update in `BepInEx\plugins\DoW4Painter`. Don't add an update check or a "new version" notice that goes online.
- **Steam overlay** (`SteamOverlay.cs`): a postfix on the game's `SteamImplementation.OnOverlayChanged` brings the panel back if you close the overlay without signing in.

## Build

Requirements: the .NET SDK (6 or later) and the game with the BepInEx pack installed and started once, so `BepInEx\interop` exists. The game's assemblies are referenced from your install and not included here.

```
cd DoW4Painter.InGame
dotnet build -c Release
```

The build copies `DoW4Painter.InGame.dll`, `Microsoft.Web.WebView2.Core.dll` and `WebView2Loader.dll` into `<game>\BepInEx\plugins\DoW4Painter\`. Close the game first, because the DLL is locked while it runs.

- **Another install folder:** add `-p:GameDir="…\DawnOfWar4\DawnOfWar4"`.
- **Without copying into the game:** add `-p:SkipCopyToGame=true`.

## Releases

The build needs the interop assemblies of an installed game, so release zips are built on a PC with `package.ps1`. It builds without debug info, puts the plugin, Freehand, the Scheme Picker, the WebView2 files, `package\README.txt` and the WebView2 license into `dist\DoW4Painter-InGame-<version>.zip`, and writes `dist\release-notes.md` with the SHA-256 of the zip and the DLLs (installs of 0.4.0 to 0.15.1 fetch 0.15.2 once through that line). It stops if a DLL holds a user folder or a GitHub address, or the zip anything outside `BepInEx\plugins\DoW4Painter`. It builds Freehand from `DoW4Painter.Freehand` the same way (`-Freehand <dll>` ships a prebuilt one; `sync-freehand.ps1` is retired). The Scheme Picker comes prebuilt (`-SchemePicker`): build it with `-p:DebugType=none -p:DebugSymbols=false`.

1. Set the version in `DoW4Painter.InGame.csproj` and `Plugin.cs`, run `.\package.ps1 -Notes changes.md`.
2. Commit, tag `v<version>`, push, and publish a GitHub release with the zip and the notes (`gh release create v<version> dist\DoW4Painter-InGame-<version>.zip -F dist\release-notes.md`).
3. `.github/workflows/distribute.yml` then uploads the zip to Nexus Mods as a new version of the main file (official `Nexus-Mods/upload-action`; setup in the workflow's header) and opens an issue with the zip link and changelog for ModDB, which has no upload API and is updated by hand.

## License and credit

Code is [MIT](LICENSE); text and images made for this project are [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
Use it, change it and ship it in your own mod, and credit **Andreas "Uriel1339" Lopez** (https://dow4painter.com).
[NOTICE.md](NOTICE.md) has the details and what the license doesn't cover.

It uses the Microsoft WebView2 SDK (BSD license, included in the release zips) and BepInEx. The Citadel paint colours (names by Games Workshop) come from citadelcolour.com via [SimoGecko/CitadelColours](https://github.com/SimoGecko/CitadelColours); the weapon-effect styles from a tip by Azera. Written with help from Claude (AI). It's a fan project, not made or endorsed by KING Art Games, Deep Silver or Games Workshop.
