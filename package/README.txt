DoW4 Painter In-Game {{VERSION}}
https://dow4painter.com

Adds a DoW4Painter.com tab to the Army Painter in Dawn of War IV, next to Basic and Advanced.
The tab opens dow4painter.com in a panel over the left side of the Painter (the swap button in
its top bar moves it to the right side).

- Browse: press Copy on any scheme. The code goes straight into the Painter's Redeem box. Press Redeem.
- Upload: after Create Scheme Code, the panel opens the upload form with your new code filled in.
  "Take screenshot from the game" grabs the model view next to the panel and attaches it.
- Sign in: "Log in with Steam" opens the Steam overlay, which is already signed in to Steam.
  You never type a Steam password into the panel. Close the overlay afterwards (Shift+Tab).
- Close the panel with its X, Esc, F9, or by clicking Basic or Advanced. F9 also opens it.


MY PALETTE

A section above Custom Styles in the Advanced painter's Styles tab. It keeps styles across all armies.
- Save: drag any style (Custom Styles, Current Model Styles, All Army Styles) onto My Palette.
  Or select a style and press My Palette's + (shortcut Ctrl+Shift+S); under a name that's already
  in your palette, + updates that style, so edit a style and press + again to change it.
- Use: select parts of the model and click a My Palette style. The parts get it and the style joins
  that army's Custom Styles. Or drag it onto Custom Styles to add it without painting anything.
- Rename: right-click a My Palette style and type. Enter keeps it, Esc cancels.
  An empty name removes the style from your palette.
Changes to the army are saved like any other Painter change (or undone with Discard Changes).
Your palette is stored in BepInEx\config\DoW4Painter\palette.json.


MORE FOR THE PAINTER (0.6.0)

- Community Palette and Citadel Palette above My Palette: ready-made styles, click to paint.
- Citadel colours at the end of the Painter's colour list.
- Pattern surface type in the style editor: the game's patterns plus checks, hazard stripes, stripes,
  dots, diamonds and camo, each tile with a picture and its name.
- Schemes in the lobby (0.9.3, DoW4 Scheme Picker included): a Scheme column in the skirmish lobby. Click
  your row to wear any saved scheme of your faction; click an AI row (single-player skirmish) to give that
  AI army a scheme. Settings: BepInEx\config\com.dow4painter.schemepicker.cfg.


NEW IN 0.18.2

- Freehand paint on DoW4 Armoury pieces (pauldrons, helmets) now shows in battle too. Needs Armoury 0.5.1.


NEW IN 0.18.1

- Button text gets smaller when it doesn't fit, so nothing is cut off.
- Menu size (bottom of the Studio panel, 60 to 100 %): smaller text, rows and buttons in all of the mod's panels.
  Setting: Studio MenuSize.
- Placing a decal: a click beside the model no longer ends it, so you can try again right away. Right-click cancels;
  dragging beside the model or with the right button still turns the view.
- Clicks land where the mouse is when the game runs at a lower resolution than its window.


NEW IN 0.18.0

- One undo for everything: Ctrl+Z steps back and Ctrl+Y (or Ctrl+Shift+Z) forward over styles, decals, freehand paint,
  text, stencils and DoW4 Armoury pieces (Armoury 0.4.9), in the order you did them. Setting: Studio SharedUndo.
- No blur in the Painter, with or without the free camera. Setting: Studio NoBlur.
- "Fit gradient to the selected parts" (Studio, Patterns and gradients): a copy of the gradient that runs over the
  selected parts instead of the whole model.
- The Warboss's squig can be clicked and painted, its crosshair included.
- Fixed: + New decal on an army without a chapter icon placed a decal nobody could see. It now starts with a symbol,
  and the line under the button says what the last click did.


NEW IN 0.17.0

- Multiplayer: other players see the decals you moved, resized or added, the same as without the mod. On by default;
  Settings > Game > Multiplayer & Co-op turns it off (see WHAT IT DOESN'T TOUCH below). Not tested with two players yet.
- God Machines 0.2.0: the new Ork Gargant with its own parts and decal places. All God Machines units are at the
  bottom of the unit list.
- Alpha Squig (Orks) in the Painter.
- Squad looks: each look can be for the whole unit, only its troopers or only its sergeants.
- Poster shots: every unit of your army as a picture with a transparent background, ready for the poster maker on
  dow4painter.com.
- Freehand 0.9.0: works on the Gargant, and stencils on very large units are laid flat across the plates ("Laid" button:
  auto, surface, flat). The stylus and mouse side button functions are gone; the slider and [ ] - = still work.
- Beam Colours: flamers have a colour of their own.
- Scheme Picker 0.4.0: Random army (faction, hero and scheme) in single-player skirmishes; the "Invite friend" box
  on the home menu is no longer squeezed.


NEW IN 0.16.0

- Freehand 0.8.0, Stencil (K, or Stencil on the brush bar): stamp flames, lightning, wings, teeth, a heart and more
  onto a unit, or any of the game's 604 decals. Fill lays checks, stripes, hazard stripes, harlequin and camo that
  stay square on curved armour, also across the folds of greaves and knee pads. Every stamp and fill stays editable
  (Mode: Edit: move, resize, turn, recolour, delete, put in front or behind) and goes with Save and Discard Changes
  like other paint.
- Game decals as stamps: a list by army (Chapters with their successors, Knight Houses, forge worlds, dynasties,
  clans) and by purpose (flames, skulls, numbers, squad markings...), with pictures and a search box. Decals with
  two or three colour zones get Colour 2 and Colour 3 buttons. The Fire Lords flame can be stamped without the fist.
- Mods in multiplayer, at your own risk: tick boxes in Settings > Game > Multiplayer & Co-op turn the Painter's looks
  (Freehand paint, scheme extras, squad looks) and Beam Colours on in multiplayer battles. Only you see them; other
  players see the game's own. Off until you tick them; the first tick asks. Moved decals have their own box, see
  WHAT IT DOESN'T TOUCH below. After the game closes in a multiplayer battle
  with a box ticked, that mod stays off for the next session.
- God Machines 0.1.95: the Painter knows all eight of its units, and scheme codes made before 0.1.95 no longer say
  "Your paint changed too" because of the colours God Machines adds.
- With DoW4 Armoury: every model of a squad look keeps its own Armoury pieces in the Studio's parade and Preview squad.
- Astra Field HQ: the Field Ordnance Battery in the Painter (setting GuardVehicles).
- Fixed: deleting a scheme while editing it could bring its decal places and Armoury pieces back on the next
  scheme; a code that failed to redeem could stop the next copy from being looked up.


NEW IN 0.11.0

- Freehand 0.6.0, Text: type words onto a unit in 13 fonts (plain, 40k scripts, Aurebesh, Mando'a and more).
  Keep the letters to the whole unit, the part you click, or its colour zone; letters that would run over
  the edge show red in the preview.
- Freehand: Basic and Advanced brush bar (Mode button); the brush only paints in Edit scheme; Discard
  Changes takes Freehand paint back too.
- God Machines 0.1.9: Reaver and Warhound Titans in the Painter (parts, decals, Freehand).
- Decals: no more decals linking themselves; Copy / Paste (and "Paste on all decals like it"); Chaplains
  and Librarians take decals; the Drop Pod icon no longer drifts; "Symbols of" picks other armies' symbols.
- "Update dow4painter.com scheme": update a scheme you shared; the site keeps earlier versions.
- Scheme Picker 0.2.2: the skirmish lobby keeps its layout when you remove an AI player.


NEW IN 0.10.1

- Fixed: since 0.9.5, campaign missions and multiplayer matches could close the game as the battle started.
- Crash notes: after the game closes without a normal exit, the next start writes a crash note into
  BepInEx\LogOutput.log: the last step the game reached and what Windows recorded (which part crashed;
  for .NET code, the method that failed). Nothing is sent anywhere. If you report a crash, send LogOutput.log.
- Safe mode: after a crash in a multiplayer game, the next start runs one session with decals off
  ([Diagnostics] SafeModeAfterCrash).
- Freehand 0.5.1: painting the Warlord Titan no longer lags.


NEW IN 0.10.0

- Freehand: Eraser is X now (E is the free camera's up key). The bar spells its settings out:
  Stay in part, Protect other paint, Primer, Decals: on top of paint / under the paint.
  Varnish steps through gloss, satin and matte; Chipping (worn edges) and Dust (settles low and on top);
  Metal: on/off and Sheen for the paint itself; Use Painter style takes the style picked in the
  Advanced painter as the brush paint.
  Hide paint takes all freehand paint and the primer out of the picture (a stroke brings it back);
  Clear unit removes the freehand paint of the unit on show in one click (Undo brings it back).
- Rem-Forge Mark VII: the brush paints the Mark VII helmet, and clicking the helmet selects its parts.
- God Machines' Warlord Titan: the Studio's Mods section switches it between full size and a quarter
  (God Machines shows it at a quarter). Styles stick on the Titan in Space Marine schemes too, and the
  brush paints it at both sizes.
- Studio: sections start folded and alternate light and dark; Show sections hides the ones you don't use;
  Studio features in the settings switch Decals, Riders and Drop Pod doors off for good.
- Studio Room: Copy studio setup code saves the parade, poses, effects, camera, lights, photo studio and
  look on dow4painter.com under a 5-character code; Load studio setup code builds it again.
- Decals: Copy the picked decal to all units puts a decal you placed on every unit of the army.


NEW IN 0.8.0

- Freehand paint travels with the scheme codes you create: players with the mod who redeem the code
  get it (through dow4painter.com, with your decals; setting: Studio ShareDecals).
- Drop Pod: Doors in the Studio's Pose section closes the pod's doors.
- Decals: drag the gold ring over the model to move a decal, the mouse wheel over it resizes it.
  Ring: on/off next to + New decal hides the ring. Undo takes back decal changes. Tiling (- + across,
  - + down) repeats the symbol to fill a pauldron. Other armies' decals: add a decal type another army of your faction
  has (Dark Angels: knee line, double arrow...) to every unit that has a place for it.
- Riders: a new step, alone: the mount is hidden and the rider stays where it sits (Invictor pilot).
- Freehand: a stroke that starts on a decal (In part on) paints that decal's colour zone, over it.
  Big models (God Machines' Warlord Titan) paint much faster.
- Mod models: Select all works on them, and their part masks are cleaned as they load.


NEW IN 0.7.0

- Freehand painting: F10 (or "Brush off (F10)" on the bar at the bottom middle of the Painter) turns
  the brush on. Left mouse paints; right mouse and the wheel still turn and zoom.
  Colour picker, keys 1-8 for recent colours, Alt+click to pick a colour from the model.
  Techniques: Base coat, Layer, Shade, Contrast, Drybrush, Edge highlight, Glaze, Stipple, Airbrush, Gloss.
  Shade, Contrast and Glaze tint what is under them. F fills a part or the unit; Ctrl+Y redoes.
  Detail and Dot for eyes and rivets, L steadies the stroke, M mirrors it, Paints lists the paints used.
  Size [ ], Opacity - =, Eraser X (E until 0.9.3), Undo Ctrl+Z, Shift+click for a straight line.
  In part keeps paint inside the selected parts; Protect never paints over other colours.
  Primer: grey, black, white, zenithal or slapchop to paint on. Paint is saved per scheme and unit.
- Patterns in four sizes (S, M, L, XL) and a Pattern size slider in the Studio.
- Decals (Studio, in an advanced scheme you're editing): + New decal and click the model to place one
  anywhere; Show all symbols gives each decal its own symbol (also in the Painter's own decal slots,
  with colours); a gold ring marks the picked decal; move, resize, turn, In/Out, hide, delete in fine
  steps (Shift: bigger). Scheme codes you create carry your decals for players with the mod.
  Freehand paint goes under decals (brush bar: Decals: top / under).
- Select all parts (Shift+A): every part of the unit selected at once.
- Riders (Studio, Pose): lift or hide the riders of mounted units to paint rider and mount separately.
- Battle lights from real maps and light sliders; backdrops change when you leave the Painter.
- Weapon effects in the Effects list; artillery goes off on the ground.


STUDIO (right side of the Painter; each section folds)

- Camera: free camera (F8: WASD, Q/E, right mouse to look, Shift faster), Battlefield view.
- Pose: the unit's own animations (vehicles and buildings too), speed, pause, frame by frame, timeline.
- Light: Painter, Daylight, Cloudy, Dusk, Night. Battle lights. Scene: Highland, Iceland or Wasteland (loads when you leave the Painter).
  Anime look, Comic dots, Rim light: Painter only (in the Painter and your pictures, not in battles).
- Photo studio: green/blue screen, black, white or grey background, or Transparent (F7 saves a PNG); up to 4 lights.
- Parade: animated copies of the model; Every unit, Variants, formations, Repaint, Hide model.
  Arrange: drag, turn (Ctrl+drag), raise (Height), pose, freeze or replace each copy.
- Effects: the game's explosions and impacts, looping or held at any moment.
- Diorama: save the whole scene and load it again, or fill a saved layout with another army.
  Four layouts included. Saved in BepInEx\config\DoW4Painter\dioramas.
- Picture (F7): a full-size picture without the UI in Pictures\DoW4 Painter, also copied to the
  clipboard. UI off (F6) hides the whole interface for your own screenshots.


REQUIREMENTS

- Dawn of War IV on Steam (Windows).
- BepInEx pack for Dawn of War IV:
  https://www.nexusmods.com/warhammer40000dawnofwariv/mods/2
  Start the game once after installing it.
- Display mode: Borderless Window. The panel can't show over exclusive fullscreen.
- Microsoft Edge WebView2 Runtime. Windows 11 already has it. On Windows 10, if the panel stays empty:
  https://developer.microsoft.com/microsoft-edge/webview2/


INSTALL

Extract the archive into the folder that contains DawnOfWar4.exe, usually:
  C:\Program Files (x86)\Steam\steamapps\common\DawnOfWar4\DawnOfWar4\
You should end up with:
  ...\DawnOfWar4\BepInEx\plugins\DoW4Painter\DoW4Painter.InGame.dll


UPDATES

The mod doesn't update itself. New versions are on Nexus Mods:
  https://www.nexusmods.com/warhammer40000dawnofwariv/mods/37
Extract a new version over the old one; your palette and settings stay.
0.4.0 to 0.15.1 had an auto-updater. 0.15.2 switches it off and deletes it at its first start
(BepInEx\patchers\DoW4Painter; AutoUpdate = false in BepInEx\config\com.dow4painter.updater.cfg).


TROUBLESHOOTING

"Part of this app has been blocked" (Windows Security) and "Failed to preload ... interop" in the
BepInEx console: Windows 11's Smart App Control blocks unsigned files, and no BepInEx file is signed,
so no BepInEx mod can load. Check Windows Security > App & browser control > Smart App Control.
If it's On, mods only run with it turned off (Windows only lets you turn it back on by resetting Windows).
If it's off, restore any game files from Windows Security > Protection history, delete BepInEx\interop
and start the game again (the first start takes a few minutes).

Lower frame rate or stutter with the mod: send BepInEx\DoW4Painter-performance.txt together with
BepInEx\LogOutput.log (Discord or dow4painter.com). The mod writes that file by itself: frame times
per game screen (campaign battle, skirmish, menus, Painter) and what the mod's own work costs there,
updated once a minute and after each battle. After a battle, LogOutput.log also has a line starting with
"Performance:". To have it also name any plugin that searches the whole scene on a timer (a common cause
of a rhythmic stutter), set TraceSearches = true under [Performance] in
BepInEx\config\com.dow4painter.ingame.cfg, play a battle, then set it back to false.


UNINSTALL

Delete BepInEx\plugins\DoW4Painter (and BepInEx\patchers\DoW4Painter, if an older version left it).
To also remove the panel's saved login and cookies and your palette, delete BepInEx\config\DoW4Painter
(copy palette.json first to keep your palette).
To remove the settings, delete BepInEx\config\com.dow4painter.ingame.cfg.


SETTINGS

BepInEx\config\com.dow4painter.ingame.cfg (created on first start; edit with the game closed).

[Panel] HotkeyVirtualKey   Windows key code for the open/close key. 120 = F9.
[Panel] Side   Left or Right: which side the panel opens on (the panel's swap button sets it).
[Panel] Left/Top/Width/Height   Panel position and size as fractions of the game window.
[Screenshot] Right/Top/Bottom   Area captured by "Take screenshot from the game".
[Sharing] OpenUploadOnNewCode   Open the upload form after Create Scheme Code (default true).
[Sharing] AutoRedeem   Press Redeem automatically after Copy (default false).
[Tab] AnchorLabels/SiblingLabels   Painter tab names in your game language, if the tab doesn't appear.
[Site] Url   Site address.


PRIVACY

The panel is a browser window that shows dow4painter.com and nothing else.
Links to other sites open in your normal browser.
Your site login is stored on your PC in BepInEx\config\DoW4Painter\WebView2.
Screenshots are taken only when you press the button, and leave your PC only when you submit the form.
Steam sign-in shares your Steam ID with dow4painter.com, as Steam's sign-in page explains.


WHAT IT DOESN'T TOUCH

The mod works in the Army Painter and the skirmish lobby. It changes no units, rules, multiplayer
or save files, and doesn't talk to the game's servers. The only change in a battle is the scheme a
skirmish AI army wears, when you picked one for it. My Palette only adds styles to the scheme open
in the Painter.
In multiplayer, other players see the decals you moved, resized or added, as they do without the mod.
The game's makers haven't said whether that is allowed. To turn it off, untick "Other players see your
moved decals" in Settings > Game > Multiplayer & Co-op before you join a lobby; then nobody sees them in
multiplayer, you included. The mod's other looks stay off in multiplayer until you tick the Painter's box
there, and then only you see them.
Modding is not allowed by the game's EULA. That applies to every BepInEx mod. Use at your own risk.
A game update can break the mod until a new version is out.


CREDITS

By dow4painter.com, built with help from Claude (AI).
Uses the Microsoft WebView2 SDK (BSD license, see LICENSE-WebView2.txt and NOTICE-WebView2.txt) and BepInEx.
Freehand Text fonts: authors, copyright notices and licences (SIL OFL 1.1) in FONT-CREDITS.txt.
Questions and bugs: admin@dow4painter.com
