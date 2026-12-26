using System.Diagnostics;
using System.Globalization;
using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Sharp patterns (Andreas, Dec 23: "now that the stencils look high res.... can you go back and fix the 'patterns' so
/// they are high res too with similar methodology?").
/// A Pattern style bakes as two brush layers: the first colour, then the second colour masked by the pattern (the
/// layer's gradient, sampled with the texture's own sampler in the pattern's own UV layout, not the bake's). While a
/// Painter baker renders, each layer using one of the mod's patterns is pointed at a sharp copy of its design; the
/// layer gets its stored name back after the render, so a style still stores "dow4p_checks@1.37", and battles, the
/// picker's tiles and players without the mod see the usual texture. Dev modes (dev bridge "patsharp"): "aa" (default:
/// no mipmaps, edges smoothed over about one bake texel), "copy" (one copy texel per bake texel of the bake's own
/// layout: wrong, the pattern's layout is another), "probe" (every mipmap level its own value, to read back which level
/// the bake samples), "mips" (the usual design texture, uncompressed), "off".
/// </summary>
[HarmonyPatch]
internal static class PatternSharp
{
  /// <summary>Dev bridge "patsharp": off, aa, copy or probe in place of the config until the game closes.</summary>
  internal static string? ModeOverride;

  static string Mode => ModeOverride ?? (Plugin.Cfg.SharpPatterns.Value ? "aa" : "off");

  /// <summary>Dev bridge "patforce": every layer with one of the mod's patterns bakes with this one instead (a size
  /// without repainting); null: their own.</summary>
  internal static string? Force;

  /// <summary>Texture pixels of the 2048 px design per bake texel at size L (dev bridge "patdensity"). Measured on an
  /// Intercessor's pauldron (Dec 23): a check cell of 256 px over about 95 bake texels.</summary>
  internal static float Density = 2.7f;

  /// <summary>How a texel's coverage becomes the value the shader reads (dev bridge "patenc"): "auto" works it out
  /// from the layer's gradient (below); "half" (0.5 + coverage / 2), "low" (coverage / 2), "full" (coverage as is),
  /// "hard" (0 or 1, no smoothing).</summary>
  internal static string Encoding = "auto";

  /// <summary>The values for coverage 0 and 1 (0-255; a texel in between gets the straight line between them). The
  /// shader's mask: m = saturate(1 + alpha x (g + strength x (2 value - 1) - 1)), g the gradient's own ramp, 0 when its
  /// start and end are the same point (a pattern style's). The mask goes from m(0) to m(1); a texel covered c by the
  /// second colour should get m(0) + c x (m(1) - m(0)), and m is a straight line in the value, so the value is a
  /// straight line in c too: lo = value(m(0)), hi = value(m(1)). For alpha = strength = 1, g = 0: 128 and 255.</summary>
  static (int Lo, int Hi) Map(KingArt.Dow.ArmyPainter.Gradient g)
  {
    switch (Encoding)
    {
      case "half": return (128, 255);
      case "low": return (0, 127);
      case "full": return (0, 255);
      case "hard": return (-1, -1);
    }
    float a = g.alpha, s = g.strength;
    var span = g.end - g.start;
    if (a <= 0.001f || s <= 0.001f || g.shape != 0 || span.sqrMagnitude > 1e-12f)
    {
      // A real gradient as well (its ramp changes over the part), or nothing to show: hard edges.
      return (-1, -1);
    }
    static float Mask(float a, float s, float v) => Math.Clamp(1 + a * (s * (2 * v - 1) - 1), 0f, 1f);
    float m0 = Mask(a, s, 0), m1 = Mask(a, s, 1);
    // The value giving mask m: 1 + a (s (2 v - 1) - 1) = m.
    float Value(float m) => Math.Clamp(((m - 1) / a + 1 + s) / (2 * s), 0f, 1f);
    return ((int)MathF.Round(Value(m0) * 255), (int)MathF.Round(Value(m1) * 255));
  }

  const string Prefix = "dow4ps_";

  // Copies made: name -> texture, its design (an evicted copy's library entry goes back to the design's texture), size
  // and the frame it was last used.
  sealed class Copy
  {
    public Texture2D Tex = null!;
    public string Design = "";
    public long Bytes;
    public int Used;
  }

  static readonly Dictionary<string, Copy> Made = new();

  // Graphics memory the copies may keep; the least recently used ones go first (never one used this frame).
  const long Budget = 128L * 1024 * 1024;

  // Layers pointed at a copy during this render, with the pattern they store.
  static readonly List<(ArmyPainterBrushLayer Layer, string Pattern)> Pointed = new();
  static readonly HashSet<string> Logged = new();

  internal static string Last = "";
  static string _error = "";

  [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.RenderCallback))]
  static void Before(ArmyPainterModelBaker __instance)
  {
    using var perf = Perf.Measure(Perf.Bakes);
    Pointed.Clear();
    if (!Plugin.Cfg.PatternSurface.Value)
    {
      return;
    }
    try
    {
      // The patterns are already in the library: PatternPresent's prefix (0.16.1) runs before every bake.
      var mode = Mode;
      if ((mode == "off" && Force == null) || !Bake.InPainter || !Bake.IsPainter(__instance))
      {
        return;
      }
      Point(__instance, mode);
    }
    catch (Exception e)
    {
      if (_error != e.Message)
      {
        _error = e.Message;
        Plugin.Logger.LogWarning("Sharp patterns: " + e);
      }
    }
  }

  [HarmonyPostfix, HarmonyPriority(Priority.Last), HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.RenderCallback))]
  static void After()
  {
    foreach (var (layer, pattern) in Pointed)
    {
      if (layer != null && !layer.WasCollected && layer.gradient is { } g)
      {
        g.pattern = pattern;
        layer.gradient = g;
      }
    }
    Pointed.Clear();
  }

  static void Point(ArmyPainterModelBaker baker, string mode)
  {
    var stack = baker._stack;
    var lib = baker.Library;
    var d = baker._descriptors;
    if (stack == null || lib == null || d == null || d.Length == 0 || d[0].width <= 0 || d[0].height <= 0)
    {
      return;
    }
    int w = d[0].width, h = d[0].height;
    var info = new List<string>();
    for (var i = 0; i < stack.Count; i++)
    {
      // The gradient is a struct: read, change, write back.
      var layer = stack[i]?.TryCast<ArmyPainterBrushLayer>();
      var g = layer?.gradient;
      var stored = g?.pattern;
      if (layer == null || g == null || PatternLibrary.Parse(stored) == null)
      {
        continue;
      }
      var use = Force ?? stored!;
      if (PatternLibrary.Parse(use) is not { } p)
      {
        continue;
      }
      string name;
      if (mode == "off")
      {
        PatternLibrary.Ensure(use);
        name = use;
      }
      else
      {
        var (lo, hi) = Map(g);
        var (n, copy, scale) = mode switch
        {
          "copy" => GetCopy(p.Design, p.Scale, w, h, lo, hi),
          "probe" => GetProbe(p.Scale),
          "mips" => GetMips(p.Design, p.Scale),
          "fresh" => GetFresh(p.Design, p.Scale),
          _ => GetAa(p.Design, p.Scale, lo, hi),
        };
        Register(lib, n, copy.Tex, scale);
        name = n;
      }
      if (name == stored)
      {
        continue;
      }
      Pointed.Add((layer, stored!));
      g.pattern = name;
      layer.gradient = g;
      var line = $"{stored} [{Describe(lib, stored!)}] -> {name} (strength {g.strength:0.##}, alpha {g.alpha:0.##}, shape {g.shape:0.##}, start {g.start}, end {g.end})";
      info.Add(line);
      if (Logged.Add(line))
      {
        Plugin.Logger.LogInfo("Sharp patterns: " + line);
      }
    }
    if (info.Count > 0)
    {
      Last = $"{baker._modelData?.name} {w}x{h}: {string.Join(", ", info)}";
    }
  }

  /// <summary>Dev: the library's entry for a pattern name (whether its texture is alive, its size and format).</summary>
  static string Describe(ArmyPainterResourceLibrary lib, string name)
  {
    if (lib._textureLookupTable is not { } lookup || lib._textures is not { } arr || !lookup.TryGetValue(name, out var idx) || idx >= arr.Length)
    {
      return "not in the library";
    }
    var t = arr[idx];
    var tex = t.texture;
    if (tex == null)
    {
      return "no texture";
    }
    var t2 = tex.TryCast<Texture2D>();
    return $"{tex.name} {tex.width}x{tex.height} {t2?.format} mips {t2?.mipmapCount} {tex.filterMode} scale {t.scale.x:0.##}";
  }

  /// <summary>Dev "fresh": a new texture made exactly as PatternLibrary.Texture makes the design's (compressed, every
  /// mipmap level): whether the recipe or the texture made at start hides the pattern.</summary>
  static (string Name, Copy Copy, Vector2 Scale) GetFresh(string design, float scale)
  {
    var name = $"{Prefix}{design}_fresh@{Inv(scale)}";
    if (!Made.TryGetValue(name, out var copy) || copy.Tex == null || copy.Tex.WasCollected)
    {
      var size = PatternLibrary.Size;
      var camo = design == "camo" ? PatternLibrary.Camo() : null;
      var pixels = new Color32[size * size];
      Color32 off = new(0, 0, 0, 0), on = new(255, 255, 255, 255);
      for (var y = 0; y < size; y++)
      {
        for (var x = 0; x < size; x++)
        {
          pixels[y * size + x] = PatternLibrary.OnAt(design, x, y, camo) ? on : off;
        }
      }
      var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true) { name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
      tex.ignoreMipmapLimit = true;
      tex.SetPixels32((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32>)pixels);
      tex.Apply(true, false);
      tex.Compress(false);
      tex.Apply(false, true);
      copy = Keep(name, tex, design, size * size);
    }
    copy.Used = Time.frameCount;
    return (name, copy, new Vector2(scale, scale));
  }

  static string Inv(float f) => f.ToString("0.###", CultureInfo.InvariantCulture);

  static string Enc(int lo, int hi) => lo < 0 ? "hard" : $"{lo}-{hi}";

  /// <summary>The "aa" copy of a design at a size: one repeat of the design, no mipmaps, each texel the share of a box
  /// about one bake texel wide that the second colour covers. Density x scale texture pixels fall on a bake texel; a
  /// size shown bigger than that gets twice the texels (4096).</summary>
  static (string Name, Copy Copy, Vector2 Scale) GetAa(string design, float scale, int lo, int hi)
  {
    var t = Density * scale;
    var m = t < 1f ? 2 : 1;
    var n = PatternLibrary.Size * m;
    var box = MathF.Round(MathF.Max(1f, t * m) * 4) / 4;
    var name = $"{Prefix}{design}_aa{n}_b{Inv(box)}_{Enc(lo, hi)}@{Inv(scale)}";
    if (!Made.TryGetValue(name, out var copy) || copy.Tex == null || copy.Tex.WasCollected)
    {
      var watch = Stopwatch.StartNew();
      var data = DrawBox(design, n, box, lo, hi);
      var drawn = watch.ElapsedMilliseconds;
      var tex = new Texture2D(n, n, TextureFormat.R8, false, true)
      {
        name = name,
        wrapMode = TextureWrapMode.Repeat,
        filterMode = FilterMode.Bilinear,
        anisoLevel = 0,
      };
      tex.ignoreMipmapLimit = true;
      Upload(tex, data);
      copy = Keep(name, tex, design, data.Length);
      Plugin.Logger.LogInfo($"Sharp patterns: {design} ({Enc(lo, hi)}) at x{Inv(scale)}: {n} px, box {Inv(box)} px, drawn in {drawn} ms, {watch.ElapsedMilliseconds} ms with the upload");
    }
    copy.Used = Time.frameCount;
    return (name, copy, new Vector2(scale, scale));
  }

  /// <summary>Dev: a 2048 px texture with every mipmap level, level l holding mask 1 - l / 8 (0 from level 8): the bake
  /// shows which level its sampler picks (second colour: level 0, first colour: level 8 or more).</summary>
  static (string Name, Copy Copy, Vector2 Scale) GetProbe(float scale)
  {
    var name = $"{Prefix}probe@{Inv(scale)}";
    if (!Made.TryGetValue(name, out var copy) || copy.Tex == null || copy.Tex.WasCollected)
    {
      var size = PatternLibrary.Size;
      var total = 0;
      for (var s = size; s >= 1; s /= 2)
      {
        total += s * s * 4;
      }
      var data = new byte[total];
      var o = 0;
      var level = 0;
      for (var s = size; s >= 1; s /= 2, level++)
      {
        var mask = MathF.Max(0f, 1f - level / 8f);
        var v = (byte)MathF.Round((1 + mask) / 2 * 255);
        Array.Fill(data, v, o, s * s * 4);
        o += s * s * 4;
      }
      var tex = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
      {
        name = name,
        wrapMode = TextureWrapMode.Repeat,
        filterMode = FilterMode.Trilinear,
        anisoLevel = 4,
      };
      tex.ignoreMipmapLimit = true;
      Upload(tex, data);
      copy = Keep(name, tex, "checks", data.Length);
    }
    copy.Used = Time.frameCount;
    return (name, copy, new Vector2(scale, scale));
  }

  /// <summary>Dev "mips": the design texture as PatternLibrary makes it (hard texels, every mipmap level, trilinear),
  /// but uncompressed: whether the compression or the mipmaps hide the pattern in the bake.</summary>
  static (string Name, Copy Copy, Vector2 Scale) GetMips(string design, float scale)
  {
    var name = $"{Prefix}{design}_mips@{Inv(scale)}";
    if (!Made.TryGetValue(name, out var copy) || copy.Tex == null || copy.Tex.WasCollected)
    {
      var size = PatternLibrary.Size;
      var camo = design == "camo" ? PatternLibrary.Camo() : null;
      var levels = new List<byte[]>();
      var top = new byte[size * size];
      System.Threading.Tasks.Parallel.For(0, size, y =>
      {
        for (var x = 0; x < size; x++)
        {
          top[y * size + x] = PatternLibrary.OnAt(design, x, y, camo) ? (byte)255 : (byte)0;
        }
      });
      levels.Add(top);
      for (var n = size; n > 1; n /= 2)
      {
        var src = levels[^1];
        var m = n / 2;
        var dst = new byte[m * m];
        for (var y = 0; y < m; y++)
        {
          for (var x = 0; x < m; x++)
          {
            dst[y * m + x] = (byte)((src[2 * y * n + 2 * x] + src[2 * y * n + 2 * x + 1] + src[(2 * y + 1) * n + 2 * x] + src[(2 * y + 1) * n + 2 * x + 1] + 2) / 4);
          }
        }
        levels.Add(dst);
      }
      var data = levels.SelectMany(l => l).ToArray();
      var tex = new Texture2D(size, size, TextureFormat.R8, true, true)
      {
        name = name,
        wrapMode = TextureWrapMode.Repeat,
        filterMode = FilterMode.Trilinear,
        anisoLevel = 4,
      };
      tex.ignoreMipmapLimit = true;
      Upload(tex, data);
      copy = Keep(name, tex, design, data.Length);
    }
    copy.Used = Time.frameCount;
    return (name, copy, new Vector2(scale, scale));
  }

  /// <summary>Dev "copy": one copy texel per bake texel of the bake's own layout (a tile of the pattern's period, or
  /// the whole texture once when the period is bigger than the bake).</summary>
  static (string Name, Copy Copy, Vector2 Scale) GetCopy(string design, float scale, int w, int h, int lo, int hi)
  {
    var period = h / scale;
    var n = Mathf.RoundToInt(period);
    var tile = n >= 16 && (long)n * n <= (long)w * h;
    var name = tile ? $"{Prefix}{design}_{Enc(lo, hi)}_t{n}" : $"{Prefix}{design}_{Enc(lo, hi)}_u{w}x{h}@{Inv(scale)}";
    var size = tile ? new Vector2(h / (float)n, h / (float)n) : new Vector2(h / (float)w, 1f);
    if (!Made.TryGetValue(name, out var copy) || copy.Tex == null || copy.Tex.WasCollected)
    {
      var (tw, th) = tile ? (n, n) : (w, h);
      var k = tile ? (double)PatternLibrary.Size / n : (double)PatternLibrary.Size * scale / h;
      var data = Draw(design, tw, th, k, lo, hi);
      var tex = new Texture2D(tw, th, TextureFormat.R8, false, true)
      {
        name = name,
        wrapMode = TextureWrapMode.Repeat,
        filterMode = FilterMode.Bilinear,
        anisoLevel = 0,
      };
      tex.ignoreMipmapLimit = true;
      Upload(tex, data);
      copy = Keep(name, tex, design, data.Length);
    }
    copy.Used = Time.frameCount;
    return (name, copy, size);
  }

  static Copy Keep(string name, Texture2D tex, string design, long bytes)
  {
    UnityEngine.Object.DontDestroyOnLoad(tex);
    var copy = new Copy { Tex = tex, Design = design, Bytes = bytes, Used = Time.frameCount };
    Made[name] = copy;
    Trim();
    return copy;
  }

  static unsafe void Upload(Texture2D tex, byte[] data)
  {
    fixed (byte* p = data)
    {
      tex.LoadRawTextureData((IntPtr)p, data.Length);
    }
    // Graphics memory only: the copy is never read back.
    tex.Apply(false, true);
  }

  /// <summary>The value for a texel covered c by the second colour. Whole texels below lo keep the mask at 0 and a
  /// bilinear blend with their neighbour on the line (lo - 1); hard: 0 or 255 by the majority.</summary>
  static byte Value(float cover, int lo, int hi) =>
    lo < 0 ? (byte)(cover >= 0.5f ? 255 : 0)
    : cover <= 0f ? (byte)Math.Max(0, lo - 1)
    : cover >= 1f ? (byte)hi
    : (byte)(lo + (int)MathF.Round(cover * (hi - lo)));

  /// <summary>An n x n repeat of a design, one value per texel (R8): the share of a box of the given width (texels,
  /// centred on the texel) inside the second colour. Five points decide a whole texel (four box corners and the
  /// middle); the rest are sampled 8 x 8 (16 x 16 for boxes over 2 texels). Plain .NET maths on worker threads.</summary>
  internal static byte[] DrawBox(string design, int n, float box, int lo, int hi)
  {
    var camo = design == "camo" ? PatternLibrary.Camo() : null;
    var k = (float)PatternLibrary.Size / n;
    var half = box / 2;
    var sub = box <= 2 ? 8 : 16;
    var data = new byte[n * n];
    System.Threading.Tasks.Parallel.For(0, n, y =>
    {
      var cy = y + 0.5f;
      for (var x = 0; x < n; x++)
      {
        var cx = x + 0.5f;
        var a = PatternLibrary.OnAt(design, cx * k, cy * k, camo);
        float cover;
        if (a == PatternLibrary.OnAt(design, (cx - half) * k, (cy - half) * k, camo)
          && a == PatternLibrary.OnAt(design, (cx + half) * k, (cy - half) * k, camo)
          && a == PatternLibrary.OnAt(design, (cx - half) * k, (cy + half) * k, camo)
          && a == PatternLibrary.OnAt(design, (cx + half) * k, (cy + half) * k, camo))
        {
          cover = a ? 1f : 0f;
        }
        else
        {
          var count = 0;
          for (var j = 0; j < sub; j++)
          {
            var py = (cy - half + box * (j + 0.5f) / sub) * k;
            for (var i = 0; i < sub; i++)
            {
              if (PatternLibrary.OnAt(design, (cx - half + box * (i + 0.5f) / sub) * k, py, camo))
              {
                count++;
              }
            }
          }
          cover = count / (float)(sub * sub);
        }
        data[y * n + x] = Value(cover, lo, hi);
      }
    });
    return data;
  }

  /// <summary>Dev "copy": a w x h texture, k design pixels per texel. A texel whose four corners agree takes that
  /// colour; the others take the share of 8 x 8 points inside it.</summary>
  internal static byte[] Draw(string design, int w, int h, double k, int lo, int hi)
  {
    var camo = design == "camo" ? PatternLibrary.Camo() : null;
    var cw = w + 1;
    var corner = new bool[cw * (h + 1)];
    System.Threading.Tasks.Parallel.For(0, h + 1, y =>
    {
      var dy = (float)(y * k);
      for (var x = 0; x <= w; x++)
      {
        corner[y * cw + x] = PatternLibrary.OnAt(design, (float)(x * k), dy, camo);
      }
    });
    const int sub = 8;
    var data = new byte[w * h];
    System.Threading.Tasks.Parallel.For(0, h, y =>
    {
      for (var x = 0; x < w; x++)
      {
        var a = corner[y * cw + x];
        float cover;
        if (a == corner[y * cw + x + 1] && a == corner[(y + 1) * cw + x] && a == corner[(y + 1) * cw + x + 1])
        {
          cover = a ? 1f : 0f;
        }
        else
        {
          var count = 0;
          for (var j = 0; j < sub; j++)
          {
            var py = (float)((y + (j + 0.5) / sub) * k);
            for (var i = 0; i < sub; i++)
            {
              if (PatternLibrary.OnAt(design, (float)((x + (i + 0.5) / sub) * k), py, camo))
              {
                count++;
              }
            }
          }
          cover = count / (float)(sub * sub);
        }
        data[y * w + x] = Value(cover, lo, hi);
      }
    });
    return data;
  }

  /// <summary>A copy under its own name in the baker's library (a copy of the list, as PatternLibrary and Freehand do).</summary>
  static void Register(ArmyPainterResourceLibrary lib, string name, Texture2D tex, Vector2 scale)
  {
    var lookup = lib._textureLookupTable;
    var arr = lib._textures;
    if (lookup == null || arr == null)
    {
      return;
    }
    if (lookup.TryGetValue(name, out var idx) && idx < arr.Length)
    {
      var t = arr[idx];
      if (t.texture == null || t.texture.Pointer != tex.Pointer || t.scale.x != scale.x || t.scale.y != scale.y)
      {
        t.texture = tex;
        t.scale = scale;
        t.offset = Vector2.zero;
        arr[idx] = t;
      }
      return;
    }
    var list = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<ArmyPainterResourceLibrary.TexturePattern>(arr.Length + 1);
    for (var i = 0; i < arr.Length; i++)
    {
      list[i] = arr[i];
    }
    list[arr.Length] = new ArmyPainterResourceLibrary.TexturePattern { name = name, texture = tex, scale = scale, offset = Vector2.zero };
    lookup[name] = arr.Length;
    lib._textures = list;
  }

  /// <summary>Copies past the budget go, least recently used first; their library entries point back at the design.</summary>
  static void Trim()
  {
    var total = Made.Values.Sum(c => c.Bytes);
    foreach (var (name, copy) in Made.OrderBy(kv => kv.Value.Used).ToList())
    {
      if (total <= Budget || copy.Used >= Time.frameCount)
      {
        break;
      }
      Forget(name, copy);
      total -= copy.Bytes;
    }
  }

  static void Forget(string name, Copy copy)
  {
    Made.Remove(name);
    var design = PatternLibrary.Texture(copy.Design);
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<ArmyPainterResourceLibrary>()))
    {
      var lib = o.Cast<ArmyPainterResourceLibrary>();
      if (lib._textureLookupTable is { } lookup && lib._textures is { } arr && lookup.TryGetValue(name, out var idx) && idx < arr.Length)
      {
        var t = arr[idx];
        t.texture = design;
        arr[idx] = t;
      }
    }
    if (copy.Tex != null && !copy.Tex.WasCollected)
    {
      UnityEngine.Object.Destroy(copy.Tex);
    }
  }

  /// <summary>The Painter closed: the copies go (they are made again for the next visit).</summary>
  internal static void PainterClosed()
  {
    foreach (var (name, copy) in Made.ToList())
    {
      Forget(name, copy);
    }
  }

  /// <summary>Dev bridge: the mode, the copies kept and the last render's layers.</summary>
  internal static string Status() =>
    $"sharp patterns {Mode} (force {Force ?? "-"}, density {Inv(Density)}, encoding {Encoding}); {Made.Count} copies, {Made.Values.Sum(c => c.Bytes) / 1048576.0:0} MB: "
    + string.Join(", ", Made.Select(kv => $"{kv.Key} {kv.Value.Tex?.width}x{kv.Value.Tex?.height}")) + "\nlast: " + Last;

  /// <summary>The Painter bakes again (a setting changed).</summary>
  internal static void Rebake()
  {
    Studio.Scene?.SetBakerDirty();
  }
}
