using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// More patterns for the Pattern surface type (Andreas, Dec 8: "checker marks like Lamenters or old style orks, hazard
/// stripes like Iron Warriors"): the game's four are "default" (no texture), leather, metal and painted metal detail
/// maps. These are drawn here and added to every army's pattern list under their own names. A style stores its pattern
/// by name, so a player without the mod who redeems a scheme using one sees the game's fallback pattern instead.
/// Sharpness (Andreas, Dec 8: "why are the patterns so fuzzy/low-res looking"): the Painter bakes the pattern into the
/// model's own texture, so a pattern texel must not be bigger than a pixel of that bake; the designs are drawn at
/// 2048 px (0.6.0: 512) and compressed. Size ("making the checkers smaller/larger, while still filling the whole
/// area"): a style stores only the pattern's name, so each size is a pattern of its own (sharing its design's
/// texture), and the size travels with the scheme.
/// </summary>
internal static class PatternLibrary
{
  internal const int Size = 2048;
  const string Prefix = "dow4p_";

  internal static readonly string[] DesignNames = { "checks", "hazard", "stripes", "dots", "diamonds", "camo" };

  /// <summary>Name suffix, label and tiling of each size; "" and "_small" are 0.6.0's two.</summary>
  internal static readonly (string Suffix, string Label, float Scale)[] Sizes =
  {
    ("_large", "XL", 0.5f), ("", "L", 1f), ("_small", "M", 2f), ("_tiny", "S", 4f),
  };

  static IEnumerable<(string Name, string Design, float Scale)> Patterns() =>
    DesignNames.SelectMany(d => Sizes.Select(s => (d + s.Suffix, d, s.Scale)));

  static readonly Dictionary<string, Texture2D> Made = new();

  /// <summary>The design and tiling of one of the mod's pattern names: the four sizes ("dow4p_checks_small") or a free
  /// size ("dow4p_checks@1.37", PatternSize). Null for anything else.</summary>
  internal static (string Design, float Scale)? Parse(string? key)
  {
    if (key == null || !key.StartsWith(Prefix))
    {
      return null;
    }
    var at = key.IndexOf('@');
    if (at > 0)
    {
      var design = key.Substring(Prefix.Length, at - Prefix.Length);
      return DesignNames.Contains(design) && float.TryParse(key.Substring(at + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) && s >= 0.1f && s <= 20f
        ? (design, s) : null;
    }
    var (name, d, scale) = Patterns().FirstOrDefault(p => Prefix + p.Name == key);
    return name == null ? null : (d, scale);
  }

  internal static string FreeName(string design, float scale) => $"{Prefix}{design}@{PatternSize.Invariant(scale)}";

  /// <summary>A free size added to every resource library that doesn't have it yet (the first time anything asks).</summary>
  internal static void Ensure(string? key)
  {
    if (key == null || key.IndexOf('@') < 0 || !Plugin.Cfg.PatternSurface.Value || Parse(key) is not { } p)
    {
      return;
    }
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterResourceLibrary>()))
    {
      var lib = o.Cast<ArmyPainterResourceLibrary>();
      var old = lib._textures;
      var lookup = lib._textureLookupTable;
      if (old == null || lookup == null || lookup.ContainsKey(key) || !lookup.ContainsKey(Prefix + DesignNames[0]))
      {
        continue;
      }
      var list = new Il2CppReferenceArray<ArmyPainterResourceLibrary.TexturePattern>(old.Length + 1);
      for (var i = 0; i < old.Length; i++)
      {
        list[i] = old[i];
      }
      var t = new ArmyPainterResourceLibrary.TexturePattern();
      t.name = key;
      t.texture = Texture(p.Design);
      t.scale = new Vector2(p.Scale, p.Scale);
      t.offset = Vector2.zero;
      list[old.Length] = t;
      lookup[key] = old.Length;
      lib._textures = list;
    }
  }
  /// <summary>A pattern a bake is about to use, in its library. The patterns went in only when a style's surface type
  /// list opened (Install), so a scheme shown or played before that baked them as nothing: the second colour's layer
  /// found no texture (seen Dec 23). Free sizes as Ensure adds them.</summary>
  internal static void Present(ArmyPainterResourceLibrary lib, string key)
  {
    var lookup = lib._textureLookupTable;
    if (!Plugin.Cfg.PatternSurface.Value || lookup == null || lookup.ContainsKey(key) || Parse(key) == null)
    {
      return;
    }
    if (!lookup.ContainsKey(Prefix + DesignNames[0]))
    {
      Install();
      if (!lookup.ContainsKey(Prefix + DesignNames[0]))
      {
        // Not among the libraries Install finds (made after it ran).
        AddTo(lib);
      }
    }
    Ensure(key);
  }

  /// <summary>Adds the patterns to every resource library that doesn't have them yet.</summary>
  internal static void Install()
  {
    if (!Plugin.Cfg.PatternSurface.Value)
    {
      return;
    }
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterResourceLibrary>()))
    {
      var lib = o.Cast<ArmyPainterResourceLibrary>();
      try
      {
        AddTo(lib);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning($"Patterns: couldn't add to {lib.name}: {e.Message}");
      }
    }
  }

  internal static void Add(ArmyPainterResourceLibrary lib) => AddTo(lib);

  static void AddTo(ArmyPainterResourceLibrary lib)
  {
    var old = lib._textures;
    var lookup = lib._textureLookupTable;
    if (old == null || lookup == null || lookup.ContainsKey(Prefix + DesignNames[0]))
    {
      return;
    }
    var patterns = Patterns().ToList();
    var list = new Il2CppReferenceArray<ArmyPainterResourceLibrary.TexturePattern>(old.Length + patterns.Count);
    for (var i = 0; i < old.Length; i++)
    {
      list[i] = old[i];
    }
    for (var d = 0; d < patterns.Count; d++)
    {
      var (name, design, scale) = patterns[d];
      var p = new ArmyPainterResourceLibrary.TexturePattern();
      p.name = Prefix + name;
      p.texture = Texture(design);
      p.scale = new Vector2(scale, scale);
      p.offset = Vector2.zero;
      list[old.Length + d] = p;
      lookup[p.name] = old.Length + d;
    }
    lib._textures = list;
    Plugin.Logger.LogInfo($"Patterns: {patterns.Count} added to {lib.name} ({list.Length} in all)");
  }

  /// <summary>A tile picture for a pattern without a photo: its design as it repeats at that size, so the sizes read
  /// apart (XL 2 cells across, L 4, M 8, S 16). Null for other patterns.</summary>
  internal static Texture2D? Tile(string key)
  {
    var (name, design, scale) = Patterns().FirstOrDefault(p => Prefix + p.Name == key);
    if (name == null)
    {
      return null;
    }
    const int px = 128;
    // The tile shows this share of the texture (8 cells across), wrapping past 1.
    var share = 4f * scale / 8f;
    var camo = design == "camo" ? Camo() : null;
    var pixels = new Color32[px * px];
    Color32 off = new(25, 25, 25, 255), on = new(235, 235, 235, 255);
    // From the first spot that shows both colours (a big camo blotch can fill a whole XL tile).
    for (var start = 0; start < 8; start++)
    {
      var lit = 0;
      var origin = start * Size / 8;
      for (var y = 0; y < px; y++)
      {
        for (var x = 0; x < px; x++)
        {
          var tx = (origin + (int)(x * share * Size / px)) % Size;
          var ty = (origin + (int)(y * share * Size / px)) % Size;
          var hit = On(design, tx, ty, camo);
          lit += hit ? 1 : 0;
          pixels[y * px + x] = hit ? on : off;
        }
      }
      if (lit > px * px / 5 && lit < px * px * 4 / 5)
      {
        break;
      }
    }
    var tex = new Texture2D(px, px, TextureFormat.RGBA32, false) { name = "DoW4Painter_" + key, filterMode = FilterMode.Bilinear };
    tex.SetPixels32((Il2CppStructArray<Color32>)pixels);
    tex.Apply(false, true);
    UnityEngine.Object.DontDestroyOnLoad(tex);
    return tex;
  }

  internal static Texture2D Texture(string name)
  {
    if (Made.TryGetValue(name, out var made) && made != null && !made.WasCollected)
    {
      return made;
    }
    var pixels = new Color32[Size * Size];
    var camo = name == "camo" ? Camo() : null;
    // The game's shader blends the two colours by the texture's value (every channel the same). Two colours made once:
    // a Color32 made per pixel is a call into the game 4 million times.
    Color32 off = new(0, 0, 0, 0), on = new(255, 255, 255, 255);
    for (var y = 0; y < Size; y++)
    {
      for (var x = 0; x < Size; x++)
      {
        pixels[y * Size + x] = On(name, x, y, camo) ? on : off;
      }
    }
    var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) { name = Prefix + name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
    // Full size even when the game's texture quality drops the top mip levels.
    tex.ignoreMipmapLimit = true;
    // The top level only: Apply builds the mipmaps (raw data would have to hold them all). Compressed (like the game's
    // own patterns) to a quarter of the memory; two-tone blocks lose nothing.
    tex.SetPixels32((Il2CppStructArray<Color32>)pixels);
    tex.Apply(true, false);
    tex.Compress(false);
    tex.Apply(false, true);
    UnityEngine.Object.DontDestroyOnLoad(tex);
    Made[name] = tex;
    return tex;
  }

  /// <summary>Whether a pixel of a design takes the second colour; the textures repeat seamlessly. Plain .NET maths
  /// only (Unity's Mathf is a call into the game).</summary>
  static bool On(string name, int x, int y, Func<float, float, float>? camo)
  {
    const int cell = Size / 8;
    bool on;
    switch (name)
    {
      case "checks":
        on = (x / cell + y / cell) % 2 == 1;
        break;
      case "hazard":
        on = (x + y) / cell % 2 == 1;
        break;
      case "stripes":
        on = x / cell % 2 == 1;
        break;
      case "dots":
      {
        float dx = x % cell - cell / 2f, dy = y % cell - cell / 2f;
        on = dx * dx + dy * dy < cell * cell * 0.09f;
        break;
      }
      case "diamonds":
      {
        // Harlequin: diamonds on a square lattice, every other one coloured.
        var cx = x % cell - cell / 2f;
        var cy = y % cell - cell / 2f;
        var inside = MathF.Abs(cx) + MathF.Abs(cy) < cell / 2f;
        var odd = (x / cell + y / cell) % 2 == 1;
        on = inside == odd;
        break;
      }
      case "camo":
        on = camo!((float)x / Size, (float)y / Size) > 0.52f;
        break;
      default:
        on = false;
        break;
    }
    return on;
  }

  /// <summary>Whether a point of a design takes the second colour, at any point (x, y in the design's pixels, wrapping
  /// every Size): the same as On at whole pixels, so the sharp copies (PatternSharp) keep each design's layout.</summary>
  internal static bool OnAt(string name, float x, float y, Func<float, float, float>? camo)
  {
    const float cell = Size / 8f;
    x -= MathF.Floor(x / Size) * Size;
    y -= MathF.Floor(y / Size) * Size;
    switch (name)
    {
      case "checks":
        return ((int)(x / cell) + (int)(y / cell)) % 2 == 1;
      case "hazard":
        return (int)((x + y) / cell) % 2 == 1;
      case "stripes":
        return (int)(x / cell) % 2 == 1;
      case "dots":
      {
        float dx = x % cell - cell / 2f, dy = y % cell - cell / 2f;
        return dx * dx + dy * dy < cell * cell * 0.09f;
      }
      case "diamonds":
      {
        var cx = x % cell - cell / 2f;
        var cy = y % cell - cell / 2f;
        var inside = MathF.Abs(cx) + MathF.Abs(cy) < cell / 2f;
        var odd = ((int)(x / cell) + (int)(y / cell)) % 2 == 1;
        return inside == odd;
      }
      case "camo":
        return camo!(x / Size, y / Size) > 0.52f;
      default:
        return false;
    }
  }

  /// <summary>Seamless blotchy noise over the texture (u, v in 0..1): value noise on a wrapping lattice, two octaves.
  /// The same seed every time, so tiles match the texture. Reads only after it is made (safe on worker threads).</summary>
  internal static Func<float, float, float> Camo()
  {
    var rng = new System.Random(4040);
    float[] Lattice(int n)
    {
      var l = new float[n * n];
      for (var i = 0; i < l.Length; i++)
      {
        l[i] = (float)rng.NextDouble();
      }
      return l;
    }
    var coarse = Lattice(6);
    var fine = Lattice(14);
    float Sample(float[] l, int n, float u, float v)
    {
      var fx = u * n;
      var fy = v * n;
      int x0 = (int)fx % n, y0 = (int)fy % n, x1 = (x0 + 1) % n, y1 = (y0 + 1) % n;
      float Smooth(float t) => t * t * (3 - 2 * t);
      float Lerp(float a, float b, float t) => a + (b - a) * t;
      float tx = Smooth(fx - MathF.Floor(fx)), ty = Smooth(fy - MathF.Floor(fy));
      var a = Lerp(l[y0 * n + x0], l[y0 * n + x1], tx);
      var b = Lerp(l[y1 * n + x0], l[y1 * n + x1], tx);
      return Lerp(a, b, ty);
    }
    return (u, v) => Sample(coarse, 6, u, v) * 0.7f + Sample(fine, 14, u, v) * 0.3f;
  }
}
