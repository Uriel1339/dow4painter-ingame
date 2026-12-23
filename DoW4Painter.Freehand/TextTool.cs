using System.Diagnostics;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>
/// The Text tool (Discord, Dec 16: "Is there a way to type? ... Typing would certainly fill the scrolls more
/// efficiently"; Andreas: "allow typing on the purity seals and we should use also our custom fonts ... eldar runes,
/// tau letters, etc."). A few typed lines in one of the embedded fonts (Fonts), at a size and a turn, in the brush's
/// colour. A preview follows the cursor; a click stamps the letters on the unit or an Armoury piece (Brush.StampText):
/// every texel under them takes paint, so they read upright from the camera and follow the surface. A stamp is one
/// stroke: one undo step, only in Edit scheme, saved as strokes are (Discard Changes takes it back). While the bar's
/// text box has the keyboard, the game's keyboard is switched off (its camera and hotkeys) and the brush's keys rest,
/// until every key is up again.
/// </summary>
internal static class TextTool
{
  internal static bool On { get; private set; }
  /// <summary>What the box holds; "\n" between lines.</summary>
  internal static string Content = "";
  /// <summary>The font's em in screen pixels.</summary>
  internal static float Size = 40f;
  /// <summary>Degrees, counter-clockwise on screen.</summary>
  internal static float Rotation;
  internal static string LastResult = "";
  internal static double LastMs;
  static string _fontId = "";

  internal const string NoFonts = "No fonts installed";

  /// <summary>The font in use: the one picked, else the list's first; null without fonts.</summary>
  internal static TextFont? Font
  {
    get
    {
      var all = Fonts.All;
      return all.Count == 0 ? null : all.FirstOrDefault(f => f.Id == _fontId) ?? all[0];
    }
  }

  /// <summary>On: the brush comes on with it (a click on the model stamps instead of painting a stroke).</summary>
  internal static void SetOn(bool on)
  {
    if (on == On)
    {
      return;
    }
    On = on;
    if (on)
    {
      // The zone follows the brush's Stay in part until the player picks one on the Text panel.
      if (!_zoneChosen)
      {
        Zone = Brush.StayInPart ? TextZone.Part : TextZone.Unit;
      }
      // One stamping tool at a time.
      Stencil.SetOn(false);
      Brush.SetOn(true);
      Brush.Filling = false;
      Brush.Picking = false;
    }
    else
    {
      Hud.FocusText(false);
    }
  }

  internal static string SetFont(string what)
  {
    var f = Fonts.Find(what);
    if (f == null)
    {
      return Fonts.All.Count == 0 ? NoFonts : "no font " + what;
    }
    _fontId = f.Id;
    return $"font {f.Id}: {f.Name} ({f.Group})";
  }

  /// <summary>The next or previous font in the list's order (plain, 40k, the others), round the end.</summary>
  internal static string StepFont(int by)
  {
    var all = Fonts.All;
    if (all.Count == 0)
    {
      return NoFonts;
    }
    var f = Font;
    var i = 0;
    while (i < all.Count && all[i] != f)
    {
      i++;
    }
    i %= all.Count;
    return SetFont(all[((i + by) % all.Count + all.Count) % all.Count].Id);
  }

  /// <summary>The first font of the next or previous group, round the end: with many fonts, a group in a click.</summary>
  internal static string StepGroup(int by)
  {
    var all = Fonts.All;
    if (all.Count == 0)
    {
      return NoFonts;
    }
    var groups = all.Select(f => f.Group).Distinct().ToList();
    var g = Math.Max(0, groups.IndexOf(Font?.Group ?? ""));
    var to = groups[((g + by) % groups.Count + groups.Count) % groups.Count];
    return SetFont(all.First(f => f.Group == to).Id);
  }

  internal static void SetSize(float px) => Size = MathF.Round(Math.Clamp(px, 4f, 400f), 1);

  internal static void SetRotation(float degrees)
  {
    var r = degrees % 360f;
    Rotation = r > 180f ? r - 360f : r <= -180f ? r + 360f : r;
  }

  // --- Zone ---

  internal enum TextZone { Unit, Part, Colour }

  /// <summary>Where the letters may land (testers, Dec 16: "can we limit em to a zone?"; Andreas: "if you put letters on
  /// a shoulder pauldron ... it doesn't overrun on backpack/trim"): the whole unit (or Armoury piece) under the click;
  /// the body part under the click (the pauldron with its trim); or its colour zone, the scheme's layer there (the
  /// pauldron's face without its trim). On an Armoury piece the same, in the piece's own parts.</summary>
  internal static TextZone Zone = TextZone.Part;
  static bool _zoneChosen;

  internal static string ZoneName => Zone switch { TextZone.Unit => "whole unit", TextZone.Part => "this part", _ => "colour zone" };

  internal static string SetZone(TextZone z)
  {
    Zone = z;
    _zoneChosen = true;
    _clipOf = "";
    return "text zone: " + ZoneName;
  }

  internal static string StepZone() => SetZone((TextZone)(((int)Zone + 1) % 3));

  // --- Letters ---

  static string _laidOut = "";
  static TextBitmap? _bitmap;
  static string _why = "";

  /// <summary>The letters as set now, laid out again when the text, font or size change; null and why when there are
  /// none.</summary>
  internal static TextBitmap? Bitmap(out string why)
  {
    var f = Font;
    if (f == null)
    {
      why = NoFonts;
      return null;
    }
    if (string.IsNullOrWhiteSpace(Content))
    {
      why = "type something in the Text box first";
      return null;
    }
    var key = $"{f.Id}|{Size}|{Content}";
    if (key != _laidOut)
    {
      _laidOut = key;
      _bitmap = Fonts.Render(f, Content, Size, out _why);
    }
    why = _why;
    return _bitmap;
  }

  /// <summary>A click with the Text tool: the letters stamped with their middle at this screen point (Unity pixels,
  /// origin bottom left).</summary>
  internal static string StampAt(Vector2 at)
  {
    var watch = Stopwatch.StartNew();
    var b = Bitmap(out var why);
    if (b == null)
    {
      return LastResult = Brush.LastStamp = "text: " + why;
    }
    var said = Brush.StampText(at, Fonts.Place(b, at.x, at.y, Rotation));
    LastMs = watch.Elapsed.TotalMilliseconds;
    return LastResult = $"{said} ({LastMs:0} ms)";
  }

  // --- Keyboard ---

  /// <summary>The bar's text box has the keyboard.</summary>
  internal static bool Typing => Hud.TextFocused;

  /// <summary>The keys are the text box's: while it has the keyboard, and after that until every key is up.</summary>
  internal static bool KeysTaken => Typing || _settling;

  /// <summary>The box has the keyboard or had it a moment ago (a click elsewhere may reach the brush before or after the
  /// box lets go).</summary>
  internal static bool JustTyped => Typing || Time.unscaledTime - _typedAt < 0.25f;

  static float _typedAt = -10f;
  static bool _settling;
  static float _settleBy;
  static Keyboard? _blocked;
  static bool _blockFailed;

  /// <summary>The game's keyboard is switched off for typing now.</summary>
  internal static bool GameKeysOff => _blocked != null;

  /// <summary>Every frame, before the brush: the game's keyboard off while the box has it, back once the box lets go
  /// and every key is up (a second at most). A key still held then (the Esc or Enter that ended the typing) would reach
  /// the game and the brush as a fresh press.</summary>
  internal static void Tick()
  {
    if (Typing && Game.PainterOpen)
    {
      _typedAt = Time.unscaledTime;
      _settling = true;
      _settleBy = Time.unscaledTime + 1f;
      if (_blocked == null && !_blockFailed && Plugin.Cfg.TextBlocksKeys.Value)
      {
        Block();
      }
      return;
    }
    if (!_settling)
    {
      return;
    }
    if (Time.unscaledTime < _settleBy && AnyKeyHeld())
    {
      return;
    }
    _settling = false;
    Unblock();
  }

  /// <summary>The Input System's keyboard off: the game's camera keys, hotkeys and Esc read it; the box gets its keys
  /// through Unity's own text events.</summary>
  static void Block()
  {
    try
    {
      var kb = Keyboard.current;
      if (kb == null)
      {
        return;
      }
      InputSystem.DisableDevice(kb, false);
      _blocked = kb;
    }
    catch (Exception e)
    {
      _blockFailed = true;
      Plugin.Logger.LogWarning("Freehand: the game's keyboard can't be switched off while typing (the brush keys still rest): " + e.Message);
    }
  }

  static void Unblock()
  {
    var kb = _blocked;
    _blocked = null;
    if (kb == null)
    {
      return;
    }
    try
    {
      if (!kb.WasCollected)
      {
        InputSystem.EnableDevice(kb);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Freehand: the game's keyboard not switched back on: " + e.Message);
    }
  }

  static bool AnyKeyHeld()
  {
    // Keyboard keys only (0x01 to 0x06 are the mouse buttons).
    for (var vk = 0x08; vk <= 0xFE; vk++)
    {
      if (Native.KeyHeld(vk))
      {
        return true;
      }
    }
    return false;
  }

  // --- Preview ---

  static Texture2D? _preview;
  static string _previewOf = "";

  /// <summary>The letters in the brush's colour with a rim in a contrasting shade (seen on any paint), for the preview
  /// at the cursor; made again when the letters or the colour change. Null when there are no letters.</summary>
  internal static Texture2D? Preview(out TextBitmap? b)
  {
    b = Bitmap(out _);
    if (b == null || (long)b.W * b.H > 4_000_000)
    {
      return null;
    }
    var c = Brush.Eraser ? new Color32(235, 235, 235, 255) : Brush.Color;
    var clip = _clipDone && _cells.Length == _cols * _rows && _cols == (b.W + _cell - 1) / _cell && _rows == (b.H + _cell - 1) / _cell;
    var key = $"{_laidOut}|{c.r},{c.g},{c.b}|{(clip ? _clipVersion : -1)}";
    if (key == _previewOf && _preview != null && !_preview.WasCollected)
    {
      return _preview;
    }
    _previewOf = key;
    if (_preview == null || _preview.WasCollected || _preview.width != b.W || _preview.height != b.H)
    {
      if (_preview != null && !_preview.WasCollected)
      {
        Object.Destroy(_preview);
      }
      _preview = new Texture2D(b.W, b.H, TextureFormat.RGBA32, false) { name = "DoW4Freehand_text", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
      Keep.Asset(_preview);
    }
    var rim = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f > 110 ? 0f : 210f;
    var px = new Color32[b.W * b.H];
    for (var y = 0; y < b.H; y++)
    {
      for (var x = 0; x < b.W; x++)
      {
        var cov = b.At(x, y);
        float near = 0;
        for (var dy = -1; dy <= 1; dy++)
        {
          for (var dx = -1; dx <= 1; dx++)
          {
            near = MathF.Max(near, b.At(x + dx, y + dy));
          }
        }
        var edge = near * 0.6f * (1 - cov);
        var a = cov + edge;
        var k = a > 0 ? cov / a : 0;
        // Texture rows go bottom up. Letters the zone cuts: faint red.
        if (clip && _cells[y / _cell * _cols + x / _cell] == Cut)
        {
          px[(b.H - 1 - y) * b.W + x] = new Color32(230, 40, 30, (byte)MathF.Min(255, a * 110 + 0.5f));
          continue;
        }
        px[(b.H - 1 - y) * b.W + x] = new Color32((byte)(c.r * k + rim * (1 - k)), (byte)(c.g * k + rim * (1 - k)), (byte)(c.b * k + rim * (1 - k)), (byte)MathF.Min(255, a * 255 + 0.5f));
      }
    }
    _preview.SetPixels32((Il2CppStructArray<Color32>)px);
    _preview.Apply(false, false);
    return _preview;
  }

  // --- Clipping on the preview ---

  // Which letters the zone cuts, shown on the preview before the click: once the cursor rests, rays through a grid of
  // cells over the letters (cells with ink only) find what lies under each, about two milliseconds' worth per frame. A
  // cell off the model, on another piece, or (by the zone) on another part or colour zone than the click is cut.
  const byte NoInk = 0, Untested = 1, Kept = 2, Cut = 3;
  static string _clipOf = "";
  static float _restSince;
  static int _cell = 8, _cols, _rows, _next = -1, _clipVersion;
  static bool _clipDone;
  static byte[] _cells = Array.Empty<byte>();
  static Vector2 _clipAt;
  static string? _centrePiece;
  static ushort? _centreKey;
  internal static int CutCells, InkCells;

  /// <summary>Every frame while the preview shows (Hud).</summary>
  internal static void TickClip(Vector2 at, TextBitmap b)
  {
    var key = $"{_laidOut}|{Rotation}|{Zone}|{Mathf.RoundToInt(at.x)},{Mathf.RoundToInt(at.y)}|{Game.SchemeId}|{Store.UndoCount}";
    if (key != _clipOf)
    {
      _clipOf = key;
      _restSince = Time.unscaledTime;
      _next = -1;
      if (_clipDone)
      {
        _clipDone = false;
        CutCells = 0;
        _clipVersion++;
      }
      return;
    }
    if (Brush.Stroking || _clipDone)
    {
      return;
    }
    if (_next < 0)
    {
      if (Time.unscaledTime - _restSince < 0.1f || !StartClip(at, b))
      {
        return;
      }
    }
    Run(b, 2.0);
  }

  /// <summary>Cells tested for this long at most; the pass ends when every cell is.</summary>
  static void Run(TextBitmap b, double ms)
  {
    var watch = Stopwatch.StartNew();
    var a = Rotation * MathF.PI / 180f;
    float c = MathF.Cos(a), s = MathF.Sin(a);
    while (_next < _cells.Length && watch.Elapsed.TotalMilliseconds < ms)
    {
      var i = _next++;
      if (_cells[i] != Untested)
      {
        continue;
      }
      // The cell's middle, from the letters' origin (x right, y up), turned as Fonts.Place turns the letters.
      var lx = (i % _cols + 0.5f) * _cell - b.OriginX;
      var ly = b.OriginY - (i / _cols + 0.5f) * _cell;
      var screen = new Vector2(_clipAt.x + lx * c - ly * s, _clipAt.y + lx * s + ly * c);
      _cells[i] = Brush.HitAt(screen, out _) is { } h && Inside(h) ? Kept : Cut;
    }
    if (_next >= _cells.Length)
    {
      _clipDone = true;
      CutCells = _cells.Count(v => v == Cut);
      _clipVersion++;
    }
  }

  /// <summary>Dev bridge: a whole pass at this screen point now; the preview shows it while the cursor rests there.</summary>
  internal static string ClipNow(Vector2 at)
  {
    var b = Bitmap(out var why);
    if (b == null)
    {
      return why;
    }
    var watch = Stopwatch.StartNew();
    if (!StartClip(at, b))
    {
      return "text clip: nothing under " + $"{at.x:0},{at.y:0}";
    }
    Run(b, double.MaxValue);
    _clipOf = $"{_laidOut}|{Rotation}|{Zone}|{Mathf.RoundToInt(at.x)},{Mathf.RoundToInt(at.y)}|{Game.SchemeId}|{Store.UndoCount}";
    return $"text clip at {at.x:0},{at.y:0}, zone {ZoneName}: {CutCells} of {InkCells} inked cells ({_cell} px) cut, on {(_centrePiece ?? "the unit")}, part {(_centreKey is { } k ? $"{k / 32}:{k % 32}" : "-")} ({watch.Elapsed.TotalMilliseconds:0} ms)";
  }

  static bool StartClip(Vector2 at, TextBitmap b)
  {
    _next = int.MaxValue;
    _clipDone = true;
    CutCells = 0;
    if (Game.Cam == null || Game.SchemeId == "" || Mesh3D.Build() == 0 || Brush.HitAt(at, out _) is not { } h)
    {
      _cells = Array.Empty<byte>();
      _cols = _rows = 0;
      return false;
    }
    _clipDone = false;
    _clipAt = at;
    _centrePiece = h.Part.Piece;
    _centreKey = Zone == TextZone.Unit ? null : Brush.KeyAt(h);
    _cell = Math.Max(6, (int)MathF.Ceiling(MathF.Sqrt(b.W * (float)b.H / 500f)));
    _cols = (b.W + _cell - 1) / _cell;
    _rows = (b.H + _cell - 1) / _cell;
    _cells = new byte[_cols * _rows];
    for (var y = 0; y < b.H; y++)
    {
      for (var x = 0; x < b.W; x++)
      {
        if (b.At(x, y) > 0.2f)
        {
          _cells[y / _cell * _cols + x / _cell] = Untested;
        }
      }
    }
    InkCells = _cells.Count(v => v == Untested);
    _next = 0;
    return true;
  }

  /// <summary>A hit the letters may paint: on the same piece (or the unit) as the click, in the zone's part.</summary>
  static bool Inside(Hit h)
  {
    if (h.Part.Piece != _centrePiece)
    {
      return false;
    }
    if (Zone == TextZone.Unit || _centreKey is not { } centre)
    {
      return true;
    }
    if (Brush.KeyAt(h) is not { } k)
    {
      return false;
    }
    return Zone == TextZone.Colour ? k == centre : k / 32 == centre / 32;
  }

  // --- Dev bridge ---

  internal static string Status()
  {
    var f = Font;
    var b = Bitmap(out var why);
    var letters = b != null ? $"letters {b.W}x{b.H} px{(b.Missing > 0 ? $", {b.Missing} character(s) not in the font" : "")}" : why;
    return $"text tool {(On ? "on" : "off")} (brush {(Brush.On ? "on" : "off")}), zone {ZoneName}{(_clipDone ? $" (preview: {CutCells} of {InkCells} cells cut)" : "")}, {Fonts.All.Count} font(s), font {(f == null ? "none" : $"{f.Id} ({f.Name}, {f.Group})")}, size {Size:0.#} px, turn {Rotation:0.#} deg, text \"{Content.Replace("\n", "\\n")}\"; {letters}; "
      + $"typing {Typing}, game keyboard {(GameKeysOff ? "off" : "on")}{(Plugin.Cfg.TextBlocksKeys.Value ? "" : " (switching it off is disabled)")}{(_blockFailed ? " (switching it off failed, see the log)" : "")}; last: {LastResult}";
  }

  internal static string FontList() =>
    Fonts.All.Count == 0
      ? NoFonts
      : string.Join("\n", Fonts.All.Select((f, i) => $"{i}: {f.Id} | {f.Name} | {(f.Group == "" ? "(no group)" : f.Group)} | {f.Licence} | {f.Author} | {f.Glyphs.Count} glyphs{(f.Keys != "" ? " | keys " + f.Keys : "")}{(f.Problem != "" ? " | " + f.Problem : "")}{(f == Font ? " (in use)" : "")}"));

  /// <summary>The letters as laid out, and as placed (turned) at the screen's middle, as PNGs in the Freehand folder.</summary>
  internal static string SavePng()
  {
    var b = Bitmap(out var why);
    if (b == null)
    {
      return why;
    }
    Directory.CreateDirectory(Plugin.Folder);
    static byte[] Bytes(float[] cov) => cov.Select(v => (byte)Math.Clamp(v * 255 + 0.5f, 0, 255)).ToArray();
    var letters = Path.Combine(Plugin.Folder, "text-letters.png");
    Png.WriteGray(letters, Bytes(b.Cov), b.W, b.H);
    var m = Fonts.Place(b, Screen.width / 2f, Screen.height / 2f, Rotation);
    // The mask's rows go bottom up: the file shows it as on screen.
    var flipped = new float[m.Cov.Length];
    for (var y = 0; y < m.H; y++)
    {
      Array.Copy(m.Cov, y * m.W, flipped, (m.H - 1 - y) * m.W, m.W);
    }
    var placed = Path.Combine(Plugin.Folder, "text-placed.png");
    Png.WriteGray(placed, Bytes(flipped), m.W, m.H);
    return $"saved {letters} ({b.W}x{b.H}) and {placed} ({m.W}x{m.H}, {m.Inked} pixels inked)";
  }
}
