using System.Text.Json;

namespace DoW4Painter.Freehand;

/// <summary>One character of a font atlas, in atlas pixels: its box (top-left origin), from the pen to the box's left
/// (bearing x), from the baseline up to the box's top (bearing y), and how far the pen moves after it.</summary>
internal readonly record struct Glyph(int X, int Y, int W, int H, float BearingX, float BearingY, float Advance);

/// <summary>
/// A font of the Text tool: a glyph atlas baked offline from a font file (Resources/fonts/&lt;id&gt;.png, 8-bit greyscale,
/// the value is coverage; &lt;id&gt;.json, the metrics at an em of 96 px), embedded in the DLL. The atlas is decoded on
/// first use. Plain .NET: the offline tests use it too.
/// </summary>
internal sealed class TextFont
{
  public string Id = "", Name = "", Group = "", Keys = "", Licence = "", Author = "", Source = "", Atlas = "";
  public float Em = 96, Ascent, Descent, LineHeight;
  public int Width, Height;
  /// <summary>The JSON's "order" when it has one (else last): the place in its group.</summary>
  public int Order = int.MaxValue;
  public readonly Dictionary<char, Glyph> Glyphs = new();
  internal Func<byte[]?>? ReadAtlas;
  /// <summary>Why the atlas can't be used, once it was tried ("" when fine).</summary>
  public string Problem = "";
  byte[]? _px;
  int _pw, _ph;
  bool _tried;

  /// <summary>The atlas's coverage (row 0 at the top), decoded on first use; null when it can't be read.</summary>
  public byte[]? Pixels(out int w, out int h)
  {
    if (!_tried)
    {
      _tried = true;
      try
      {
        var bytes = ReadAtlas?.Invoke();
        _px = bytes == null ? null : Png.ReadGray(bytes, out _pw, out _ph);
        Problem = bytes == null ? $"atlas {Atlas} missing" : _px == null ? $"atlas {Atlas} is not an 8-bit greyscale PNG" : "";
        if (_px != null && ((Width > 0 && Width != _pw) || (Height > 0 && Height != _ph)))
        {
          // The JSON's size is only a check: the glyph boxes are what count.
          Fonts.Log?.Invoke($"Freehand: font {Id}: atlas {Atlas} is {_pw}x{_ph}, the JSON says {Width}x{Height}");
        }
      }
      catch (Exception e)
      {
        _px = null;
        Problem = $"atlas {Atlas}: {e.Message}";
      }
      if (Problem != "")
      {
        Fonts.Log?.Invoke($"Freehand: font {Id}: {Problem}");
      }
    }
    w = _pw;
    h = _ph;
    return _px;
  }

  /// <summary>The glyph of a character: as typed, else the other case (fonts of capitals only).</summary>
  public bool TryGlyph(char c, out Glyph g)
  {
    return Glyphs.TryGetValue(c, out g) || Glyphs.TryGetValue(char.ToUpperInvariant(c), out g) || Glyphs.TryGetValue(char.ToLowerInvariant(c), out g);
  }
}

/// <summary>Typed lines in one font at one size as coverage (0..1, row 0 at the top, a pixel is a screen pixel). Lines
/// are centred; (OriginX, OriginY) is the middle of the text block, the point under the cursor.</summary>
internal sealed class TextBitmap
{
  public int W, H;
  public float[] Cov = Array.Empty<float>();
  public float OriginX, OriginY;
  /// <summary>Characters the font has no glyph for (left as spaces, never another glyph), and which ones.</summary>
  public int Missing;
  public string MissingChars = "";

  public float At(int x, int y) => x < 0 || y < 0 || x >= W || y >= H ? 0f : Cov[y * W + x];

  /// <summary>Bilinear, at a point in pixels (pixel centres at +0.5).</summary>
  public float Sample(float x, float y)
  {
    x -= 0.5f;
    y -= 0.5f;
    var x0 = (int)MathF.Floor(x);
    var y0 = (int)MathF.Floor(y);
    float fx = x - x0, fy = y - y0;
    var top = At(x0, y0) + (At(x0 + 1, y0) - At(x0, y0)) * fx;
    var bottom = At(x0, y0 + 1) + (At(x0 + 1, y0 + 1) - At(x0, y0 + 1)) * fx;
    return top + (bottom - top) * fy;
  }
}

/// <summary>Coverage (0..1) in Unity screen pixels (origin bottom left, row 0 at the bottom); (X0, Y0) is the box's
/// bottom-left pixel.</summary>
internal sealed class ScreenMask
{
  public int X0, Y0, W, H;
  public float[] Cov = Array.Empty<float>();

  float At(int x, int y) => x < 0 || y < 0 || x >= W || y >= H ? 0f : Cov[y * W + x];

  /// <summary>Bilinear, at a screen point (pixel centres at +0.5).</summary>
  public float Sample(float sx, float sy)
  {
    var x = sx - X0 - 0.5f;
    var y = sy - Y0 - 0.5f;
    var x0 = (int)MathF.Floor(x);
    var y0 = (int)MathF.Floor(y);
    float fx = x - x0, fy = y - y0;
    var lo = At(x0, y0) + (At(x0 + 1, y0) - At(x0, y0)) * fx;
    var hi = At(x0, y0 + 1) + (At(x0 + 1, y0 + 1) - At(x0, y0 + 1)) * fx;
    return lo + (hi - lo) * fy;
  }

  /// <summary>Pixels with any coverage, for the dev bridge.</summary>
  public int Inked => Cov.Count(v => v > 0.02f);
}

/// <summary>The Text tool's fonts (embedded resources "fonts/&lt;id&gt;.json" and their atlases) and its lettering:
/// lines laid out in a font, then turned and placed on the screen.</summary>
internal static class Fonts
{
  /// <summary>Warnings go here (the plugin's log; the offline tests print them).</summary>
  internal static Action<string>? Log;

  static List<TextFont>? _all;

  /// <summary>Every font, in the list's order: plain fonts first, then 40k, then the pop culture groups.</summary>
  internal static IReadOnlyList<TextFont> All => _all ??= Load(typeof(Fonts).Assembly);

  internal static TextFont? Find(string what) =>
    All.FirstOrDefault(f => f.Id.Equals(what, StringComparison.OrdinalIgnoreCase))
    ?? All.FirstOrDefault(f => f.Name.Equals(what, StringComparison.OrdinalIgnoreCase))
    ?? All.FirstOrDefault(f => f.Id.Contains(what, StringComparison.OrdinalIgnoreCase) || f.Name.Contains(what, StringComparison.OrdinalIgnoreCase));

  static List<TextFont> Load(System.Reflection.Assembly asm)
  {
    var names = asm.GetManifestResourceNames();
    byte[]? Read(string name)
    {
      using var s = asm.GetManifestResourceStream(name);
      if (s == null)
      {
        return null;
      }
      using var m = new MemoryStream();
      s.CopyTo(m);
      return m.ToArray();
    }
    return Load(names.Where(n => n.StartsWith("fonts/", StringComparison.Ordinal)).Select(n => n["fonts/".Length..]), n => Read("fonts/" + n));
  }

  /// <summary>Fonts from a set of files by name (&lt;id&gt;.json plus the atlas each names).</summary>
  internal static List<TextFont> Load(IEnumerable<string> files, Func<string, byte[]?> read)
  {
    var list = new List<TextFont>();
    foreach (var file in files.Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.Ordinal))
    {
      try
      {
        var json = read(file);
        if (json == null)
        {
          continue;
        }
        var f = Parse(json, Path.GetFileNameWithoutExtension(file));
        if (f.Glyphs.Count == 0)
        {
          Log?.Invoke($"Freehand: font {file} has no glyphs; left out");
          continue;
        }
        var atlas = f.Atlas;
        f.ReadAtlas = () => read(atlas);
        list.Add(f);
      }
      catch (Exception e)
      {
        Log?.Invoke($"Freehand: font {file} not read: {e.Message}");
      }
    }
    return Order(list);
  }

  static string Str(JsonElement o, params string[] names)
  {
    foreach (var n in names)
    {
      if (o.TryGetProperty(n, out var v))
      {
        return v.ValueKind switch
        {
          JsonValueKind.String => v.GetString() ?? "",
          JsonValueKind.Array => string.Join(" ", v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : x.ToString())),
          JsonValueKind.Null => "",
          _ => v.ToString(),
        };
      }
    }
    return "";
  }

  static float Num(JsonElement o, string name, float otherwise) =>
    o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? (float)v.GetDouble() : otherwise;

  internal static TextFont Parse(byte[] json, string fileId)
  {
    using var doc = JsonDocument.Parse(json);
    var o = doc.RootElement;
    var f = new TextFont
    {
      Id = Str(o, "id") is { Length: > 0 } id ? id : fileId,
      Name = Str(o, "name"),
      Group = Str(o, "group"),
      Keys = Str(o, "keys"),
      Licence = Str(o, "licence", "license"),
      Author = Str(o, "author"),
      Source = Str(o, "source"),
      Atlas = Str(o, "atlas"),
      Em = Num(o, "em", 96),
      Ascent = Num(o, "ascent", 0),
      Descent = MathF.Abs(Num(o, "descent", 0)),
      LineHeight = Num(o, "lineHeight", 0),
      Width = (int)Num(o, "width", 0),
      Height = (int)Num(o, "height", 0),
      Order = o.TryGetProperty("order", out var ord) && ord.ValueKind == JsonValueKind.Number ? ord.GetInt32() : int.MaxValue,
    };
    if (f.Name == "")
    {
      f.Name = f.Id;
    }
    if (f.Atlas == "")
    {
      f.Atlas = f.Id + ".png";
    }
    if (f.Em <= 0)
    {
      f.Em = 96;
    }
    if (o.TryGetProperty("glyphs", out var glyphs) && glyphs.ValueKind == JsonValueKind.Object)
    {
      foreach (var g in glyphs.EnumerateObject())
      {
        var v = g.Value;
        if (g.Name.Length != 1 || v.ValueKind != JsonValueKind.Array || v.GetArrayLength() < 7)
        {
          continue;
        }
        var n = v.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? (float)x.GetDouble() : 0f).ToArray();
        f.Glyphs[g.Name[0]] = new Glyph((int)n[0], (int)n[1], (int)n[2], (int)n[3], n[4], n[5], n[6]);
      }
    }
    return f;
  }

  /// <summary>Plain fonts first, then 40k, then the pop culture groups (by group name); in a group by the JSON's
  /// order, then by name.</summary>
  internal static List<TextFont> Order(List<TextFont> list) =>
    list.OrderBy(f => GroupRank(f.Group)).ThenBy(f => GroupRank(f.Group) == 2 ? f.Group : "", StringComparer.OrdinalIgnoreCase)
      .ThenBy(f => f.Order).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();

  /// <summary>0 plain (also no group), 1 Warhammer 40,000, 2 anything else (pop culture).</summary>
  internal static int GroupRank(string group)
  {
    var g = group.ToLowerInvariant();
    if (g == "" || new[] { "plain", "basic", "standard", "default", "regular", "latin" }.Any(g.Contains))
    {
      return 0;
    }
    return new[] { "40k", "40,000", "40 000", "40000", "warhammer", "imperi", "xenos" }.Any(g.Contains) ? 1 : 2;
  }

  // --- Lettering ---

  /// <summary>Largest side of a text block or its mask, in screen pixels.</summary>
  internal const int MaxSide = 4096;

  /// <summary>The lines ("\n" between them) in a font with its em at <paramref name="sizePx"/> screen pixels; null and
  /// why when it can't be drawn.</summary>
  internal static TextBitmap? Render(TextFont f, string text, float sizePx, out string why)
  {
    why = "";
    var atlas = f.Pixels(out var aw, out var ah);
    if (atlas == null)
    {
      why = $"font {f.Name}: {f.Problem}";
      return null;
    }
    var scale = MathF.Max(0.01f, sizePx) / f.Em;
    var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
    var space = f.TryGlyph(' ', out var sg) && sg.Advance > 0 ? sg.Advance : f.Em * 0.3f;
    var ascent = f.Ascent > 0 ? f.Ascent : f.Em * 0.8f;
    var descent = f.Descent > 0 ? f.Descent : f.Em * 0.2f;
    var lineHeight = f.LineHeight > 0 ? f.LineHeight : ascent + descent;
    var bitmap = new TextBitmap();
    // Pen positions first (font pixels, y down from the block's top), for the block's size and the ink's bounds.
    var widths = new float[lines.Length];
    for (var i = 0; i < lines.Length; i++)
    {
      foreach (var c in lines[i])
      {
        widths[i] += c != ' ' && f.TryGlyph(c, out var g) ? g.Advance : space;
      }
    }
    var blockW = MathF.Max(1f, widths.Max());
    var blockH = ascent + (lines.Length - 1) * lineHeight + descent;
    var placed = new List<(Glyph G, float Left, float Top)>();
    float minX = 0, minY = 0, maxX = blockW, maxY = blockH;
    for (var i = 0; i < lines.Length; i++)
    {
      var pen = (blockW - widths[i]) / 2f;
      var baseline = ascent + i * lineHeight;
      foreach (var c in lines[i])
      {
        if (c == ' ' || !f.TryGlyph(c, out var g))
        {
          if (c != ' ' && !char.IsWhiteSpace(c))
          {
            bitmap.Missing++;
            if (bitmap.MissingChars.IndexOf(c) < 0)
            {
              bitmap.MissingChars += c;
            }
          }
          pen += space;
          continue;
        }
        if (g.W > 0 && g.H > 0)
        {
          var left = pen + g.BearingX;
          var top = baseline - g.BearingY;
          placed.Add((g, left, top));
          minX = MathF.Min(minX, left);
          minY = MathF.Min(minY, top);
          maxX = MathF.Max(maxX, left + g.W);
          maxY = MathF.Max(maxY, top + g.H);
        }
        pen += g.Advance;
      }
    }
    const int pad = 2;
    var w = (int)MathF.Ceiling((maxX - minX) * scale) + 2 * pad;
    var h = (int)MathF.Ceiling((maxY - minY) * scale) + 2 * pad;
    if (w > MaxSide || h > MaxSide)
    {
      why = $"the text is too big on screen ({w} x {h} px): make it smaller or shorter";
      return null;
    }
    bitmap.W = w;
    bitmap.H = h;
    bitmap.Cov = new float[w * h];
    bitmap.OriginX = (blockW / 2f - minX) * scale + pad;
    bitmap.OriginY = (blockH / 2f - minY) * scale + pad;
    // Shrunk glyphs average a few samples per pixel (a box filter), so small text doesn't break up.
    var taps = Math.Clamp((int)MathF.Ceiling(1f / scale), 1, 6);
    foreach (var (g, left, top) in placed)
    {
      var gx = (left - minX) * scale + pad;
      var gy = (top - minY) * scale + pad;
      int x0 = Math.Max(0, (int)MathF.Floor(gx)), x1 = Math.Min(w, (int)MathF.Ceiling(gx + g.W * scale));
      int y0 = Math.Max(0, (int)MathF.Floor(gy)), y1 = Math.Min(h, (int)MathF.Ceiling(gy + g.H * scale));
      for (var y = y0; y < y1; y++)
      {
        for (var x = x0; x < x1; x++)
        {
          // The pixel's centre in the glyph's box (atlas pixels).
          var ax = (x + 0.5f - gx) / scale;
          var ay = (y + 0.5f - gy) / scale;
          float sum = 0;
          for (var j = 0; j < taps; j++)
          {
            for (var i = 0; i < taps; i++)
            {
              sum += GlyphAt(atlas, aw, ah, g, ax + ((i + 0.5f) / taps - 0.5f) / scale, ay + ((j + 0.5f) / taps - 0.5f) / scale);
            }
          }
          var v = sum / (taps * taps);
          var k = y * w + x;
          // Overlapping glyphs (joined scripts) keep the stronger coverage rather than adding up.
          if (v > bitmap.Cov[k])
          {
            bitmap.Cov[k] = v;
          }
        }
      }
    }
    return bitmap;
  }

  /// <summary>A glyph's coverage at a point of its box (atlas pixels, centres at +0.5), bilinear; nothing outside the
  /// box (the atlas's next glyph doesn't bleed in).</summary>
  static float GlyphAt(byte[] atlas, int aw, int ah, Glyph g, float lx, float ly)
  {
    var x = lx - 0.5f;
    var y = ly - 0.5f;
    var x0 = (int)MathF.Floor(x);
    var y0 = (int)MathF.Floor(y);
    float fx = x - x0, fy = y - y0;
    float T(int px, int py)
    {
      if (px < 0 || py < 0 || px >= g.W || py >= g.H)
      {
        return 0f;
      }
      int ax = g.X + px, ay = g.Y + py;
      return ax < 0 || ay < 0 || ax >= aw || ay >= ah ? 0f : atlas[ay * aw + ax] / 255f;
    }
    var top = T(x0, y0) + (T(x0 + 1, y0) - T(x0, y0)) * fx;
    var bottom = T(x0, y0 + 1) + (T(x0 + 1, y0 + 1) - T(x0, y0 + 1)) * fx;
    return top + (bottom - top) * fy;
  }

  /// <summary>The text block on the screen: its middle at (cx, cy) (Unity screen pixels, origin bottom left), turned
  /// <paramref name="degrees"/> counter-clockwise.</summary>
  internal static ScreenMask Place(TextBitmap b, float cx, float cy, float degrees)
  {
    var a = degrees * MathF.PI / 180f;
    float c = MathF.Cos(a), s = MathF.Sin(a);
    // The bitmap's corners around its origin (x right, y up), turned.
    float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
    foreach (var (lx, ly) in new[] { (-b.OriginX, b.OriginY), (b.W - b.OriginX, b.OriginY), (-b.OriginX, b.OriginY - b.H), (b.W - b.OriginX, b.OriginY - b.H) })
    {
      var x = cx + lx * c - ly * s;
      var y = cy + lx * s + ly * c;
      minX = MathF.Min(minX, x);
      minY = MathF.Min(minY, y);
      maxX = MathF.Max(maxX, x);
      maxY = MathF.Max(maxY, y);
    }
    var m = new ScreenMask { X0 = (int)MathF.Floor(minX) - 1, Y0 = (int)MathF.Floor(minY) - 1 };
    m.W = Math.Min(MaxSide, (int)MathF.Ceiling(maxX) + 1 - m.X0);
    m.H = Math.Min(MaxSide, (int)MathF.Ceiling(maxY) + 1 - m.Y0);
    m.Cov = new float[m.W * m.H];
    for (var y = 0; y < m.H; y++)
    {
      for (var x = 0; x < m.W; x++)
      {
        // The pixel's centre back in the bitmap: turned the other way around the cursor.
        var dx = m.X0 + x + 0.5f - cx;
        var dy = m.Y0 + y + 0.5f - cy;
        var lx = dx * c + dy * s;
        var ly = -dx * s + dy * c;
        m.Cov[y * m.W + x] = b.Sample(b.OriginX + lx, b.OriginY - ly);
      }
    }
    return m;
  }
}
