# Freehand painting (DoW4 Painter)

Paint on your unit in the Army Painter with a brush, like painting a miniature. The paint goes on top of the scheme's styles, decals and effects, is saved on your PC, and shows on your units in single-player skirmish battles.

Version 0.4.1. Ships with the DoW4 Painter mod as `BepInEx/plugins/DoW4Painter/DoW4Painter.Freehand.dll` (it will become part of the main DLL later). Settings: `BepInEx/config/com.uriel1339.dow4painter.freehand.cfg`.

## Painting

The **–** above the bar's right corner folds the bar to a small "Freehand brush +" tab; the tab, or F10, opens it again (remembered as [Brush] Folded).

1. Open the Painter (Basic or Advanced). The brush bar is at the bottom middle.
2. Press F10 (or click "Brush off (F10)") to turn the brush on. While it is on, the unit stands still and the left mouse paints instead of picking parts. The right mouse and the wheel still turn and zoom the camera.
3. Click Edit scheme, then paint with the left mouse. The ring at the cursor shows the brush size. Outside Edit scheme the brush, eraser, Fill, Clear unit, primer and Undo/Redo leave the paint alone and the bar says "Open Edit scheme to paint" (so a brush left on can't spoil a finished paint job); Pick and Hide paint still work.
4. F10 again turns the brush off, so you can pick parts and use the Painter as usual.

The bar has two modes; the Mode button at its bottom right switches (remembered as [Hud] Mode). Basic, the start, is two rows:

| Row | Controls |
|---|---|
| 1 | Brush on/off; current colour (click: colour picker); the 8 last colours; Pick (eyedropper); Eraser; Fill; Text; Undo; Redo |
| 2 | Size and Opacity, each with - and +; Stay in part; Mirror |
| last | What the brush does now and the keys; Mode |

Advanced has every row:

| Row | Controls |
|---|---|
| 1 | as in Basic |
| 2 | Techniques: Base coat, Layer, Shade, Contrast, Drybrush, Edge highlight, Glaze, Stipple, Airbrush, Detail, Dot |
| 3 | Varnish; Chipping; Dust; Metal; Sheen; Use Painter style; Hide paint; Clear unit |
| 4 | Size, Hardness, Opacity, Flow, each with - and + |
| 5 | Stay in part; Protect other paint; Primer; Decals on top of or under the paint; Steady (stabiliser); Mirror (symmetry); Paints (the paints used) |
| last | What the brush does now and the keys; Mode |

The keys work in both modes, and what was set in Advanced (a technique, Protect, a primer...) stays on in Basic: the status line names the technique.

Keys while the brush is on:

| Key | Does |
|---|---|
| 1 to 8 | one of the last 8 colours |
| X | eraser on/off |
| F | fill: the next click fills a part (Shift+click: the whole unit) |
| L | stabiliser on/off |
| M | mirror (symmetry) on/off |
| [ and ] | brush smaller / bigger |
| - and = | less / more opacity |
| Ctrl+Z | undo |
| Ctrl+Y or Ctrl+Shift+Z | redo |
| Shift+click | straight line from where the last stroke ended |
| Alt+click | take the colour under the cursor |
| F10 | brush off |

### Colours

Click the current colour on the bar to open the picker (on a wide screen it opens on the left, over the Painter's menus):
- the square (saturation, brightness) and the strip next to it (hue) mix any colour;
- the grid on the right is the Painter's own colour list, including the Citadel colours of the DoW4 Painter mod; hover shows the name, click takes it;
- Metal: metallic paint. Colours with a metal name (Leadbelcher, Retributor Armour, Balthasar Gold...) switch it on by themselves;
- Pick (or Alt+click) takes a colour from the model.

### Techniques

Each technique sets opacity, hardness and flow; some use the model's own masks for raised edges and recesses. You can change size, hardness, opacity and flow afterwards. Shade, Contrast and Glaze are transparent like the real paints: they darken and tint what is under them (primer, scheme or earlier paint) instead of covering it.

| Technique | What it does |
|---|---|
| Base coat | solid, opaque |
| Layer | 80 % opacity, for building up |
| Shade | transparent; pools in recesses, a trace on flat areas (use a dark colour) |
| Contrast | transparent; stains everything, stronger in recesses (best over a light primer) |
| Drybrush | raised edges only, soft, builds up with each pass |
| Edge highlight | thin, on raised edges only (brush at most 12 px) |
| Glaze | transparent, 20 %, soft: shifts the colour underneath |
| Stipple | random dots |
| Airbrush | very soft, builds up slowly |
| Gloss | varnish: makes the surface shiny (lenses, gems, blood); no colour |
| Detail | hard and fine, at most 3 px, for thin lines and trim |
| Dot | one round dot per click: eyes, lenses, rivets, spot highlights |

### Helpers

- Fill (F, or the Fill button): the next click covers a whole part with the current colour and technique, in one undoable step. With parts selected in the Painter it fills those (select them with the brush off; the DoW4 Painter's Shift+A selects them all); Shift+click fills the whole unit. A Shade fill is an all-over wash, a Drybrush fill catches every edge.
- In part (on by default): a stroke stays inside the parts selected in the Painter, or, with nothing selected, inside the part where the stroke starts.
- Protect: a stroke doesn't paint over other colours, like masking fluid. The eraser still removes paint.
- Steady (L): a stroke stabiliser for the mouse. The brush follows the cursor at a short distance (the ring shows where it is), so shaky hand movements become smooth lines.
- Mirror (M): every dab also lands on the other side of the unit (left and right knee, both cheeks). The Painter's poses aren't fully symmetric, so where the other side is too far off the mirrored dab is left out.
- Paints: lists the paints on the unit, with their names from the Painter's colour list (the Citadel names of the DoW4 Painter mod, "near ..." for mixed colours), metal, the techniques you used and how much of the model each covers, and the primer. "Copy and save" puts the list on the clipboard and saves it as `paints-used.txt` next to the paint, for painting the real model.
- Primer: click to step through off, grey, black, white, zenithal and slapchop. The unit shows the primer instead of the scheme, like an unpainted miniature, and you paint on that. Zenithal is black with grey from the side and white from above; slapchop adds a white drybrush on the edges, a good start for Contrast. Your scheme isn't changed; "off" brings its colours back.

### Text

Text stamps words onto the model: a name on a banner, a kill tally, a squad number, Imperial or xenos script.

1. Click Text on the bar. A low panel opens above it.
2. Type in the box. Enter starts a new line. While the box has the keyboard, the game's keys (camera, hotkeys) and the brush keys are off. Esc or a click elsewhere ends typing (a click on the model then only ends typing, it doesn't stamp yet); the keys come back once all are released.
3. Pick a font: < and > step through all fonts (plain first, then 40k, then the others); a click on the font's name jumps to the next group (Shift+click: the one before). The empty box says how the font is typed (capitals only, Latin letters as runes...); the line under the font gives its name and licence. Size and Turn: - and + (Shift: finer steps); the middle of Turn puts the letters upright again.
4. The text shows at the cursor in the brush's colour. Change the colour with the bar or the picker as usual.
5. Click the model. The text lands as seen from the camera and follows the curves of the surface. One click is one undo step.

Like the brush, Text only paints in Edit scheme, and Discard Changes takes the text away again. The technique's opacity, the eraser (it erases in the shape of the letters), In part and Protect apply; Mirror doesn't, as mirrored letters would read backwards. Close (or Text on the bar) goes back to the brush; F10 turns the brush and Text off together. The status line says when a character isn't in the font and how the last stamp went.

The fonts are built into the DLL as letter sheets (a PNG plus a JSON per font, from `Resources/fonts/`), baked at 96 px from free fonts. `fonts/FONT-CREDITS.txt` lists each font's author, source and licence (the licence texts are in `fonts/licences/`); both are also inside the DLL, next to the letter sheets. Without fonts the panel says "No fonts installed" and clicks do nothing.

## Where the paint goes

- Paint belongs to the scheme on show and the unit type: every Intercessor in that scheme gets the same paint.
- It is saved after every stroke in `BepInEx/config/DoW4Painter.Freehand/paint/<scheme>/<model>/` (`paint.json` plus one greyscale PNG per colour). Deleting a folder removes that paint.
- Battles: your paint shows on your units in single-player skirmish battles, for the scheme your army uses. Battles draw units with a simpler model whose texture is laid out differently, so Freehand carries the paint over through the model's surface. For that, open each painted unit once in the Painter after installing (it prepares a file in `BepInEx/config/DoW4Painter.Freehand/lods/`). Never in multiplayer; other players never see your paint.
- The paint follows the scheme edit: Save keeps it, Discard Changes puts it back as it was when the edit opened (strokes, fills, erasing, Clear unit and primer). If the game closes or crashes during an edit, the next start puts the paint back too, as the game drops that unsaved edit. A copy of the paint as the edit found it is kept in `BepInEx/config/DoW4Painter.Freehand/edit-backup/` until then. Scheme codes made during an edit carry the paint as last saved.

## Limits

- Paint a saved scheme. A new scheme gets a new name when you save it, and paint made before saving stays with the old one.
- No matte or satin varnish, no texture paints: only gloss can be added, and the normal map stays as the scheme has it.
- Mirrored parts (some shoulder pads) take the paint on both sides.
- The brush also reaches nearby surfaces facing the same way (an arm close to the chest) unless In part stops it.
- In battles, paint on very thin parts can also show on their back, and a battle takes about a second longer to load per painted unit type.
- No pen pressure; no recipes yet (a base, shade and highlight in one click).
- Turning the brush off un-pauses the unit's animation, even if the Studio had paused it.

## Settings

| Section, key | Default | Meaning |
|---|---|---|
| General, Enabled | true | false: Freehand does nothing. |
| Brush, ToggleKey | 0x79 (F10) | Windows key code of the brush key. |
| Brush, Size / Opacity / Hardness | 24 / 1 / 0.6 | Brush at the start. |
| Brush, Colors | 8 colours | The recent colours at the start, `Name=#RRGGBB`, comma separated. |
| Brush, Panel | true | The bar, the picker and the ring. |
| Hud, Mode | Basic | Basic: the bar's two everyday rows. Advanced: every row. |
| Paint, MaskSize | 2048 | Paint resolution per model (256 to 4096). Saved paint keeps its size. 4096 is sharper up close but takes 16 MB of memory and 64 MB of graphics memory per colour and unit type (2048: 4 and 16 MB). |
| Paint, AutoSave | true | Save after every stroke. |
| Paint, RebakesPerSecond | 10 | How often the unit is redrawn while you paint. |
| Battle, Paint | true | Your paint on your units in single-player skirmish battles. |
| Battle, AiArmies | false | Also on AI armies that use one of your painted schemes. |
| Text, BlockGameKeys | true | While the Text box has the keyboard, the game's keyboard input is switched off. false: only the brush keys stand down. |

## Sources for the techniques

1. Warhammer Colour, The Paint Range: https://paint.warhammer.com/the-paint-range
2. The Army Painter, What is drybrushing: https://thearmypainter.com/blogs/explore/what-is-drybrushing-miniature-painting
3. The Army Painter, What is layering: https://thearmypainter.com/blogs/explore/what-is-layering-miniature-painting
4. The Army Painter, What is glazing: https://thearmypainter.com/blogs/explore/what-is-glazing-miniature-painting
5. Wargamer, Contrast paint: https://www.wargamer.com/warhammer-40k/contrast-paint
6. Age of Miniatures, How to use washes: https://ageofminiatures.com/how-to-use-washes-miniatures/
7. The Army Painter, What is zenithal priming: https://thearmypainter.com/blogs/explore/what-is-zenithal-miniature-painting
8. The Army Painter, Varnishes 101: https://thearmypainter.com/blogs/explore/paint-like-a-pro-varnishes-101
9. Red Grass Creative, Painters Arsenal (stippling, edge highlighting): https://redgrasscreative.com/?p=366109
10. Wayland Games, Citadel Air: https://www.waylandgames.co.uk/2581-citadel-air

Test log and what is verified in game: `dev_docs/changelog/2026-12-09_freehand-*.md`. How it works and the test commands: `dev_docs/ARCHITECTURE.md`, Freehand.
