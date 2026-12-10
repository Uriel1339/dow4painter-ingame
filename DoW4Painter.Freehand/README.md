# Freehand painting (DoW4 Painter)

Paint on your unit in the Army Painter with a brush, like painting a miniature. The paint goes on top of the scheme's styles, decals and effects, is saved on your PC, and shows on your units in single-player skirmish battles.

Version 0.4.1. Ships with the DoW4 Painter mod as `BepInEx/plugins/DoW4Painter/DoW4Painter.Freehand.dll` (it will become part of the main DLL later). Settings: `BepInEx/config/com.uriel1339.dow4painter.freehand.cfg`.

## Painting

The **–** above the bar's right corner folds the bar to a small "Freehand brush +" tab; the tab, or F10, opens it again (remembered as [Brush] Folded).

1. Open the Painter (Basic or Advanced). The brush bar is at the bottom middle.
2. Press F10 (or click "Brush off (F10)") to turn the brush on. While it is on, the unit stands still and the left mouse paints instead of picking parts. The right mouse and the wheel still turn and zoom the camera.
3. Paint with the left mouse. The ring at the cursor shows the brush size.
4. F10 again turns the brush off, so you can pick parts and use the Painter as usual.

The bar:

| Row | Controls |
|---|---|
| 1 | Brush on/off; current colour (click: colour picker); the 8 last colours; Pick (eyedropper); Eraser; Fill; Undo; Redo |
| 2 | Techniques: Base coat, Layer, Shade, Contrast, Drybrush, Edge highlight, Glaze, Stipple, Airbrush, Gloss, Detail, Dot |
| 3 | Size, Hard (edge hardness), Opac (opacity), Flow, each with - and +; In part; Protect; Primer |
| 4 | What the brush does now and the keys; Steady (stabiliser); Mirror (symmetry); Paints (the paints used) |

Keys while the brush is on:

| Key | Does |
|---|---|
| 1 to 8 | one of the last 8 colours |
| E | eraser on/off |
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

## Where the paint goes

- Paint belongs to the scheme on show and the unit type: every Intercessor in that scheme gets the same paint.
- It is saved after every stroke in `BepInEx/config/DoW4Painter.Freehand/paint/<scheme>/<model>/` (`paint.json` plus one greyscale PNG per colour). Deleting a folder removes that paint.
- Battles: your paint shows on your units in single-player skirmish battles, for the scheme your army uses. Battles draw units with a simpler model whose texture is laid out differently, so Freehand carries the paint over through the model's surface. For that, open each painted unit once in the Painter after installing (it prepares a file in `BepInEx/config/DoW4Painter.Freehand/lods/`). Never in multiplayer; other players never see your paint.
- The scheme itself is not changed: Save, Discard Changes and scheme codes neither keep nor remove the paint.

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
| Paint, MaskSize | 2048 | Paint resolution per model (256 to 4096). Saved paint keeps its size. 4096 is sharper up close but takes 16 MB of memory and 64 MB of graphics memory per colour and unit type (2048: 4 and 16 MB). |
| Paint, AutoSave | true | Save after every stroke. |
| Paint, RebakesPerSecond | 10 | How often the unit is redrawn while you paint. |
| Battle, Paint | true | Your paint on your units in single-player skirmish battles. |
| Battle, AiArmies | false | Also on AI armies that use one of your painted schemes. |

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
