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
/// </summary>
internal static class PatternLibrary
{
  const int Size = 512;
  const string Prefix = "dow4p_";

  // name, tiling (the game's own patterns tile 4 times per texture)
  static readonly (string Name, float Scale)[] Designs =
  {
    ("checks", 1f), ("checks_small", 2f), ("hazard", 1f), ("stripes", 1f), ("dots", 1f), ("diamonds", 1f), ("camo", 1f),
  };

  static readonly Dictionary<string, Texture2D> Made = new();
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

  static void AddTo(ArmyPainterResourceLibrary lib)
  {
    var old = lib._textures;
    var lookup = lib._textureLookupTable;
    if (old == null || lookup == null || lookup.ContainsKey(Prefix + Designs[0].Name))
    {
      return;
    }
    var list = new Il2CppReferenceArray<ArmyPainterResourceLibrary.TexturePattern>(old.Length + Designs.Length);
    for (var i = 0; i < old.Length; i++)
    {
      list[i] = old[i];
    }
    for (var d = 0; d < Designs.Length; d++)
    {
      var (name, scale) = Designs[d];
      var p = new ArmyPainterResourceLibrary.TexturePattern();
      p.name = Prefix + name;
      p.texture = Texture(name);
      p.scale = new Vector2(scale, scale);
      p.offset = Vector2.zero;
      list[old.Length + d] = p;
      lookup[p.name] = old.Length + d;
    }
    lib._textures = list;
    Plugin.Logger.LogInfo($"Patterns: {Designs.Length} added to {lib.name} ({list.Length} in all)");
  }

  static Texture2D Texture(string name)
  {
    if (Made.TryGetValue(name, out var made) && made != null && !made.WasCollected)
    {
      return made;
    }
    var pixels = new Color32[Size * Size];
    var noise = name == "camo" ? Camo() : null;
    for (var y = 0; y < Size; y++)
    {
      for (var x = 0; x < Size; x++)
      {
        var v = Value(name, x, y, noise);
        // The game's shader blends the two colours by the texture's value (every channel the same).
        pixels[y * Size + x] = new Color32(v, v, v, v);
      }
    }
    var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) { name = Prefix + name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
    // The top level only: Apply builds the mipmaps (raw data would have to hold them all).
    tex.SetPixels32((Il2CppStructArray<Color32>)pixels);
    tex.Apply(true, true);
    UnityEngine.Object.DontDestroyOnLoad(tex);
    Made[name] = tex;
    return tex;
  }

  /// <summary>0 (first colour) or 255 (second colour) at a pixel of a design; the textures repeat seamlessly.</summary>
  static byte Value(string name, int x, int y, float[]? noise)
  {
    const int cell = Size / 8;
    bool on;
    switch (name)
    {
      case "checks":
      case "checks_small":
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
        var inside = Mathf.Abs(cx) + Mathf.Abs(cy) < cell / 2f;
        var odd = (x / cell + y / cell) % 2 == 1;
        on = inside == odd;
        break;
      }
      case "camo":
        on = noise![y * Size + x] > 0.52f;
        break;
      default:
        on = false;
        break;
    }
    return on ? (byte)255 : (byte)0;
  }

  /// <summary>Seamless blotchy noise: value noise on a wrapping lattice, two octaves.</summary>
  static float[] Camo()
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
      float tx = Mathf.SmoothStep(0, 1, fx - Mathf.Floor(fx)), ty = Mathf.SmoothStep(0, 1, fy - Mathf.Floor(fy));
      var a = Mathf.Lerp(l[y0 * n + x0], l[y0 * n + x1], tx);
      var b = Mathf.Lerp(l[y1 * n + x0], l[y1 * n + x1], tx);
      return Mathf.Lerp(a, b, ty);
    }
    var result = new float[Size * Size];
    for (var y = 0; y < Size; y++)
    {
      for (var x = 0; x < Size; x++)
      {
        float u = (float)x / Size, v = (float)y / Size;
        result[y * Size + x] = Sample(coarse, 6, u, v) * 0.7f + Sample(fine, 14, u, v) * 0.3f;
      }
    }
    return result;
  }
}
