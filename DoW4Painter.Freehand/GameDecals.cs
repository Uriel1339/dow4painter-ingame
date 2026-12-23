using Il2CppInterop.Runtime;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.Ingame.Config;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.Freehand;

/// <summary>
/// The game's own decals as stencil shapes ("Game decal"): the Painter's pickable decals, each read back once from the
/// Painter's resource library (its colour zones are its red, green and blue channels) and stamped as coverage, all its
/// zones or one of them, clipped like any stamp. Nothing of the game is copied into the paint files: a record keeps the
/// decal's name and is drawn again from the game's own picture.
/// </summary>
internal static class GameDecals
{
  static List<(string Pattern, string Name)>? _list;
  static float _listAt = -100;

  /// <summary>The pickable decals (one per picture), by name; flames and fire first.</summary>
  internal static List<(string Pattern, string Name)> List()
  {
    if (_list != null && _list.Count > 0 && Time.unscaledTime - _listAt < 30)
    {
      return _list;
    }
    var seen = new HashSet<string>();
    var list = new List<(string, string)>();
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterPickableDecalDefinition>()))
    {
      var d = o.Cast<ArmyPainterPickableDecalDefinition>();
      var pattern = d.TexturePattern ?? "";
      if (pattern != "" && seen.Add(pattern))
      {
        list.Add((pattern, NameOf(pattern)));
      }
    }
    bool Fiery(string s) => s.Contains("flame", StringComparison.OrdinalIgnoreCase) || s.Contains("fire", StringComparison.OrdinalIgnoreCase);
    _list = list.OrderBy(x => Fiery(x.Item1) ? 0 : 1).ThenBy(x => x.Item2, StringComparer.OrdinalIgnoreCase).ToList();
    _listAt = Time.unscaledTime;
    return _list;
  }

  /// <summary>A decal's readable name (decal-names.json: "Fire Lords"), else one from its picture's name
  /// (decal_sm_chapter_firelords -> "sm chapter firelords").</summary>
  internal static string NameOf(string pattern)
  {
    if (Entries().TryGetValue(pattern, out var e) && e.Name != "")
    {
      return e.Name;
    }
    var s = pattern;
    foreach (var cut in new[] { "decal_", "Decal_", "tex_", "T_" })
    {
      if (s.StartsWith(cut, StringComparison.Ordinal))
      {
        s = s[cut.Length..];
      }
    }
    return s.Replace('_', ' ').Trim();
  }

  /// <summary>The decal whose name or picture holds the text (dev bridge), or null.</summary>
  internal static string? Find(string text) =>
    List().FirstOrDefault(x => x.Pattern.Equals(text, StringComparison.OrdinalIgnoreCase)).Pattern
    ?? List().FirstOrDefault(x => x.Name.Equals(text, StringComparison.OrdinalIgnoreCase)).Pattern
    ?? List().FirstOrDefault(x => x.Pattern.Contains(text, StringComparison.OrdinalIgnoreCase) || x.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).Pattern;

  // --- Names and groups: decal-names.json (embedded; the site's decal guide list) ---

  /// <summary>A decal as the decal guide lists it: its readable name, army, section (Generic, a chapter, Knight Houses,
  /// Clans...) and group (a purpose such as Squad markings, or a chapter's name).</summary>
  internal sealed record Entry(string Picture, string Name, string Army, string Section, string Group);

  static Dictionary<string, Entry>? _entries;

  static Dictionary<string, Entry> Entries()
  {
    if (_entries != null)
    {
      return _entries;
    }
    var d = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
    try
    {
      using var s = typeof(GameDecals).Assembly.GetManifestResourceStream("decal-names.json");
      if (s != null)
      {
        using var doc = System.Text.Json.JsonDocument.Parse(s);
        foreach (var e in doc.RootElement.GetProperty("decals").EnumerateArray())
        {
          string Get(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() ?? "" : "";
          var pic = Get("picture");
          if (pic != "")
          {
            d[pic] = new Entry(pic, Get("name"), Get("army"), Get("section"), Get("group"));
          }
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Freehand: decal names not read: " + e.Message);
    }
    _entries = d;
    return d;
  }

  /// <summary>The decal's entry, or one made up for a decal the list hasn't got (a game update): army by its picture's
  /// prefix, group "Other".</summary>
  internal static Entry InfoOf(string pattern)
  {
    if (Entries().TryGetValue(pattern, out var e))
    {
      return e;
    }
    var army = pattern.StartsWith("spm_") ? "Space Marines" : pattern.StartsWith("adm_") ? "Adeptus Mechanicus" : pattern.StartsWith("nec_") ? "Necrons" : pattern.StartsWith("ork_") ? "Orks" : "Every army";
    return new Entry(pattern, NameOf(pattern), army, "Other", "Other");
  }

  /// <summary>How many colour zones a decal has, from its picture's name (_r 1, _rg 2, _rgb 3).</summary>
  internal static int Zones(string pattern)
  {
    var cut = Math.Max(pattern.LastIndexOf('_'), pattern.LastIndexOf('.'));
    var tail = cut >= 0 ? pattern[(cut + 1)..].ToLowerInvariant() : "";
    if (tail is "r" or "rg" or "rgb" or "rgba" or "srgb")
    {
      return tail.Contains('b') ? 3 : tail.Contains('g') ? 2 : 1;
    }
    return 3;
  }

  /// <summary>The decal list's tabs: the four armies (their chapters, houses, dynasties and clans, then their own
  /// markings by purpose) and every army's markings by purpose.</summary>
  internal static readonly string[] Tabs = { "Space Marines", "Adeptus Mechanicus", "Necrons", "Orks", "By purpose" };

  static List<(string Name, List<string> Patterns)>[]? _groups;
  static int _groupsOf = -1;

  // Sections in lore order (the First Founding's numbers), then the rest as listed.
  static readonly string[] SectionOrder = { "Dark Angels", "White Scars", "Space Wolves", "Imperial Fists", "Blood Angels", "Iron Hands", "Ultramarines", "Salamanders", "Raven Guard", "Origin unknown", "Knight Houses", "Forge worlds", "Dynasties", "Clans" };

  static readonly (string Name, Func<Entry, bool> Has)[] Purposes =
  {
    ("Flames and fire", e => Has(e.Picture, "flame") || Has(e.Picture, "fire") || Has(e.Name, "flame") || Has(e.Name, "fire")),
    ("Skulls", e => (Has(e.Name, "skull") || Has(e.Picture, "skull")) && e.Group != "Skull numerals"),
    ("Numbers and letters", e => e.Group is "Company markings" or "Gear numerals" or "Greek letters" or "Skull numerals" or "Unit numbers" or "Designations"),
    ("Squad and unit markings", e => e.Group is "Squad markings" or "Specialist markings" or "Vehicle markings" or "Maniple symbols" or "Cohort sigils" or "Skitarii markings" or "Knight markings" or "Dynasty markings" or "Markings"),
    ("Cogs and production marks", e => e.Group is "Cog markings" or "Production marks"),
    ("Patterns", e => e.Group == "Patterns" || Has(e.Name, "pattern") || Has(e.Name, "checker")),
    ("Honours and seals", e => e.Group == "Honours and seals" || Has(e.Name, "aquila")),
    ("Other markings", e => e.Group is "Other markings" or "Gorkanaut" or "Every army" or "Other" or "Skulls"),
  };

  static bool Has(string s, string part) => s.Contains(part, StringComparison.OrdinalIgnoreCase);

  /// <summary>A tab's groups (a chapter with its successors, a purpose...), each with its decals in the list's order.</summary>
  internal static List<(string Name, List<string> Patterns)> Groups(int tab)
  {
    var list = List();
    if (_groups == null || _groupsOf != list.Count)
    {
      _groupsOf = list.Count;
      _groups = new List<(string, List<string>)>[Tabs.Length];
      // The guide's order (decal-names.json), then decals it hasn't got.
      var order = Entries().Keys.Select((k, i) => (k, i)).ToDictionary(x => x.k, x => x.i, StringComparer.OrdinalIgnoreCase);
      var all = list.Select(x => InfoOf(x.Pattern)).OrderBy(e => order.TryGetValue(e.Picture, out var i) ? i : int.MaxValue).ThenBy(e => e.Name).ToList();
      for (var t = 0; t < 4; t++)
      {
        var army = Tabs[t];
        var mine = all.Where(e => e.Army == army).ToList();
        var groups = new List<(string, List<string>)>();
        // Chapters (with their successors), Knight Houses, Forge worlds, Dynasties, Clans first; then the army's own
        // markings by their group.
        foreach (var section in mine.Where(e => e.Section != "Generic").Select(e => e.Section).Distinct()
          .OrderBy(x => Array.IndexOf(SectionOrder, x) is var i && i >= 0 ? i : 99))
        {
          var name = section == "Origin unknown" ? "Other chapters" : section;
          groups.Add((name, mine.Where(e => e.Section == section).Select(e => e.Picture).ToList()));
        }
        foreach (var group in mine.Where(e => e.Section == "Generic").Select(e => e.Group).Distinct())
        {
          groups.Add((group, mine.Where(e => e.Section == "Generic" && e.Group == group).Select(e => e.Picture).ToList()));
        }
        _groups[t] = groups;
      }
      _groups[4] = Purposes.Select(p => (p.Name, all.Where(p.Has).Select(e => e.Picture).ToList())).Where(g => g.Item2.Count > 0).ToList();
    }
    return _groups[Math.Clamp(tab, 0, Tabs.Length - 1)];
  }

  /// <summary>The decals whose name, army, section, group or picture hold every word of the text.</summary>
  internal static List<string> Search(string text)
  {
    var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (words.Length == 0)
    {
      return new();
    }
    return List().Select(x => InfoOf(x.Pattern))
      .Where(e => words.All(w => Has(e.Name, w) || Has(e.Army, w) || Has(e.Section, w) || Has(e.Group, w) || Has(e.Picture, w)))
      .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).Select(e => e.Picture).ToList();
  }

  /// <summary>Where a decal sits in the list (its tab and group), for opening the list at the decal shown.</summary>
  internal static (int Tab, int Group) Where(string pattern)
  {
    for (var t = 0; t < Tabs.Length; t++)
    {
      var groups = Groups(t);
      for (var g = 0; g < groups.Count; g++)
      {
        if (groups[g].Patterns.Contains(pattern))
        {
          return (t, g);
        }
      }
    }
    return (0, 0);
  }

  // --- Small pictures for the list ---

  static readonly Dictionary<string, Texture2D?> Thumbs = new();
  static readonly List<string> ThumbWanted = new();
  const int ThumbSide = 96;

  /// <summary>A decal's small picture for the list (its zones in white, gold and red, as the Colour 2 and 3 buttons),
  /// or null until made: asked for here, made a few a frame (ThumbWork).</summary>
  internal static Texture2D? Thumb(string pattern)
  {
    if (Thumbs.TryGetValue(pattern, out var t))
    {
      if (t == null || !t.WasCollected)
      {
        return t;
      }
      Thumbs.Remove(pattern);
    }
    if (!ThumbWanted.Contains(pattern))
    {
      ThumbWanted.Add(pattern);
    }
    return null;
  }

  internal static readonly Color32 Zone1Shown = new(236, 232, 222, 255), Zone2Shown = new(222, 181, 92, 255), Zone3Shown = new(196, 64, 52, 255);

  /// <summary>Makes up to <paramref name="max"/> wanted small pictures (each one small read-back of the Painter's sprite).</summary>
  internal static void ThumbWork(int max)
  {
    for (var n = 0; n < max && ThumbWanted.Count > 0; n++)
    {
      var pattern = ThumbWanted[0];
      ThumbWanted.RemoveAt(0);
      Texture2D? made = null;
      try
      {
        made = MakeThumb(pattern);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Freehand: decal picture {pattern} not made: {e.Message}");
      }
      Thumbs[pattern] = made;
    }
  }

  /// <summary>Forget the wanted list (the list closed or turned a page).</summary>
  internal static void ThumbsNotWanted() => ThumbWanted.Clear();

  static Texture2D? MakeThumb(string pattern)
  {
    // The Painter's UI sprite (small, always there); fitted into the square with its shape kept.
    var src = Copies(pattern).Where(c => c.From.StartsWith("sprite")).Select(c => ((Texture, Rect, string)?)c).FirstOrDefault() ?? Source(pattern);
    if (src is not { } s)
    {
      return null;
    }
    var (tex, r, _) = s;
    var side = ThumbSide;
    var w = r.width >= r.height ? side : Math.Max(4, (int)MathF.Round(side * r.width / MathF.Max(1, r.height)));
    var h = r.height >= r.width ? side : Math.Max(4, (int)MathF.Round(side * r.height / MathF.Max(1, r.width)));
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    Color32[] px;
    try
    {
      Graphics.Blit(tex, rt, new Vector2(r.width / tex.width, r.height / tex.height), new Vector2(r.x / tex.width, r.y / tex.height));
      RenderTexture.active = rt;
      var read = new Texture2D(w, h, TextureFormat.RGBA32, false);
      read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
      px = read.GetPixels32();
      UnityEngine.Object.Destroy(read);
    }
    finally
    {
      RenderTexture.active = before;
      RenderTexture.ReleaseTemporary(rt);
    }
    // Centred in the square; rows stay bottom up (as read, as textures go).
    var outPx = new Color32[side * side];
    int ox = (side - w) / 2, oy = (side - h) / 2;
    for (var y = 0; y < h; y++)
    {
      for (var x = 0; x < w; x++)
      {
        var c = px[y * w + x];
        var a = c.a / 255f;
        float c1 = c.r / 255f * a, c2 = c.g / 255f * a, c3 = c.b / 255f * a;
        var cov = MathF.Max(c1, MathF.Max(c2, c3));
        if (cov <= 0.002f)
        {
          continue;
        }
        float k2 = Math.Clamp(c2 / cov, 0f, 1f), k3 = Math.Clamp(c3 / cov, 0f, 1f);
        float cr = Zone1Shown.r, cg = Zone1Shown.g, cb = Zone1Shown.b;
        cr += (Zone2Shown.r - cr) * k2;
        cg += (Zone2Shown.g - cg) * k2;
        cb += (Zone2Shown.b - cb) * k2;
        cr += (Zone3Shown.r - cr) * k3;
        cg += (Zone3Shown.g - cg) * k3;
        cb += (Zone3Shown.b - cb) * k3;
        outPx[(oy + y) * side + ox + x] = new Color32((byte)cr, (byte)cg, (byte)cb, (byte)Math.Clamp(cov * 255 + 0.5f, 0, 255));
      }
    }
    var thumb = new Texture2D(side, side, TextureFormat.RGBA32, false) { name = "DoW4Freehand_decalthumb", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
    thumb.SetPixels32((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32>)outPx);
    thumb.Apply(false, true);
    Keep.Asset(thumb);
    return thumb;
  }

  // Read back once per picture: its zones' coverage (R, G, B times alpha), the picture's size.
  sealed class Picture
  {
    public int W, H;
    public float[] R = Array.Empty<float>(), G = Array.Empty<float>(), B = Array.Empty<float>();
  }

  static readonly Dictionary<string, Picture?> Pictures = new();
  static List<ArmyPainterResourceLibrary>? _libraries;
  static float _librariesAt = -100;

  /// <summary>Where a picture is taken from: "auto" the largest copy the game has (the texture a unit's decal bake has
  /// bound for it, the library's texture of it, or its sprite), "sprite" the Painter's UI sprite only, "raw" that sprite
  /// without the edge sharpening (dev: comparisons).</summary>
  internal static string SourceMode = "auto";

  static void Libraries()
  {
    if (_libraries == null || Time.unscaledTime - _librariesAt > 10)
    {
      _libraries = new();
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterResourceLibrary>()))
      {
        _libraries.Add(o.Cast<ArmyPainterResourceLibrary>());
      }
      _librariesAt = Time.unscaledTime;
    }
  }

  /// <summary>Every copy of the picture the game holds: its texture, its rectangle in it (pixels) and where it was found.</summary>
  static List<(Texture Tex, Rect Rect, string From)> Copies(string pattern)
  {
    Libraries();
    var found = new List<(Texture, Rect, string)>();
    foreach (var lib in _libraries!)
    {
      if (lib == null || lib.WasCollected)
      {
        continue;
      }
      if (lib._spriteLookupTable is { } names && lib._sprites is { } sprites && names.ContainsKey(pattern))
      {
        var i = names[pattern];
        if (i >= 0 && i < sprites.Length && sprites[i] is { } sp && sp.texture != null)
        {
          found.Add((sp.texture, sp.textureRect, $"sprite of {lib.name}"));
        }
      }
      if (lib._textureLookupTable is { } lookup && lib._textures is { } textures && lookup.ContainsKey(pattern))
      {
        var i = lookup[pattern];
        if (i >= 0 && i < textures.Length && textures[i].texture is { } tex)
        {
          var p = textures[i];
          var s = p.scale.x > 0 && p.scale.y > 0 ? p.scale : Vector2.one;
          found.Add((tex, new Rect(p.offset.x * tex.width, p.offset.y * tex.height, s.x * tex.width, s.y * tex.height), $"texture of {lib.name}"));
        }
      }
    }
    // What the units' decal bakes bound for it: its part of the texture by the slot's scale and offset, else a texture
    // of its own (named after it) whole.
    if (Seen.TryGetValue(pattern, out var drawn))
    {
      foreach (var (slot, tex, st) in drawn)
      {
        if (tex == null || tex.WasCollected)
        {
          continue;
        }
        if (st.x > 0 && st.y > 0 && (st.x < 1 || st.y < 1))
        {
          found.Add((tex, new Rect(st.z * tex.width, st.w * tex.height, st.x * tex.width, st.y * tex.height), $"bake {slot} (scale-offset)"));
        }
        else if (tex.name.Contains(pattern, StringComparison.OrdinalIgnoreCase))
        {
          found.Add((tex, new Rect(0, 0, tex.width, tex.height), $"bake {slot}"));
        }
      }
    }
    return found;
  }

  /// <summary>The copy read: the largest (or the sprite, SourceMode "sprite").</summary>
  static (Texture Tex, Rect Rect, string From)? Source(string pattern)
  {
    var all = Copies(pattern);
    if (SourceMode is "sprite" or "raw")
    {
      return all.Where(c => c.From.StartsWith("sprite")).Select(c => ((Texture, Rect, string)?)c).FirstOrDefault();
    }
    return all.OrderByDescending(c => c.Rect.width * c.Rect.height).Select(c => ((Texture, Rect, string)?)c).FirstOrDefault();
  }

  static string[]? _slots;

  /// <summary>The decal bake shader's texture slots (from the libraries' decal material).</summary>
  static string[] Slots()
  {
    if (_slots != null)
    {
      return _slots;
    }
    var slots = new List<string>();
    try
    {
      Libraries();
      foreach (var lib in _libraries!)
      {
        if (lib?.DecalMaterial?.shader is { } sh)
        {
          for (var i = 0; i < sh.GetPropertyCount(); i++)
          {
            if (sh.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Texture && !slots.Contains(sh.GetPropertyName(i)))
            {
              slots.Add(sh.GetPropertyName(i));
            }
          }
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Freehand: decal shader slots not read: " + e.Message);
    }
    if (slots.Count > 0)
    {
      _slots = slots.ToArray();
    }
    return slots.ToArray();
  }

  /// <summary>What each decal's bake bound last, by its stencil (texture slot, texture, and the slot's scale and offset
  /// when the shader has one), recorded as the game sets up each decal's draw.</summary>
  static readonly Dictionary<string, List<(string Slot, Texture Tex, Vector4 St)>> Seen = new();

  /// <summary>ArmyPainterBrushDecal.Render has run (postfix in BakeHook): its shared property block holds this decal's
  /// textures now.</summary>
  internal static void Rendered(ArmyPainterBrushDecal d)
  {
    var stencil = d.stencil ?? "";
    var props = ArmyPainterBrushDecal._properties;
    if (stencil == "" || props == null)
    {
      return;
    }
    var list = new List<(string, Texture, Vector4)>();
    foreach (var slot in Slots())
    {
      var t = props.GetTexture(slot);
      if (t != null)
      {
        list.Add((slot, t, props.GetVector(slot + "_ST")));
      }
    }
    Seen[stencil] = list;
  }

  /// <summary>Dev: the decal shader's slots, what each decal drawn so far has bound, and every copy of the picture
  /// (largest first; "decal probe NAME").</summary>
  internal static string Probe(string pattern)
  {
    var lines = new List<string> { "slots: " + string.Join(", ", Slots()) };
    Libraries();
    foreach (var lib in _libraries!)
    {
      if (lib?.DecalMaterial is { } m)
      {
        lines.Add($"{lib.name}: decal material {m.name} shader {m.shader?.name}: " + string.Join(", ", Slots().Select(s => $"{s}={Tex(m.GetTexture(s))}")));
      }
    }
    foreach (var (stencil, slots) in Seen)
    {
      lines.Add($"  drawn '{stencil}': " + string.Join("; ", slots.Select(x => $"{x.Slot}={Tex(x.Tex)} st {x.St}")));
    }
    if (pattern != "")
    {
      foreach (var c in Copies(pattern).OrderByDescending(c => c.Rect.width * c.Rect.height))
      {
        lines.Add($"{pattern}: {c.From}: {Tex(c.Tex)}, {c.Rect.width:0}x{c.Rect.height:0} at {c.Rect.x:0},{c.Rect.y:0}");
      }
    }
    return string.Join("\n", lines);
  }

  static string Tex(Texture? t) => t == null ? "none" : $"{t.name} {t.width}x{t.height}";

  /// <summary>The picture read back (at most 1024 pixels on its longer side), or null when the game hasn't got it.</summary>
  static Picture? Read(string pattern)
  {
    var key = SourceMode + "|" + pattern;
    if (Pictures.TryGetValue(key, out var had))
    {
      return had;
    }
    Picture? made = null;
    try
    {
      if (Source(pattern) is { } src)
      {
        var (tex, r, from) = src;
        var side = Math.Clamp((int)MathF.Max(r.width, r.height), 64, 1024);
        var w = Math.Max(8, (int)MathF.Round(side * r.width / MathF.Max(r.width, r.height)));
        var h = Math.Max(8, (int)MathF.Round(side * r.height / MathF.Max(r.width, r.height)));
        var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var before = RenderTexture.active;
        Texture2D read;
        try
        {
          Graphics.Blit(tex, rt, new Vector2(r.width / tex.width, r.height / tex.height), new Vector2(r.x / tex.width, r.y / tex.height));
          RenderTexture.active = rt;
          read = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "DoW4Freehand_decal" };
          read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
        }
        finally
        {
          RenderTexture.active = before;
          RenderTexture.ReleaseTemporary(rt);
        }
        var px = read.GetPixels32();
        UnityEngine.Object.Destroy(read);
        made = new Picture { W = w, H = h, R = new float[w * h], G = new float[w * h], B = new float[w * h] };
        for (var y = 0; y < h; y++)
        {
          for (var x = 0; x < w; x++)
          {
            // Row 0 of the read is the picture's bottom; the bitmap's row 0 its top.
            var c = px[y * w + x];
            var i = (h - 1 - y) * w + x;
            var a = c.a / 255f;
            made.R[i] = c.r / 255f * a;
            made.G[i] = c.g / 255f * a;
            made.B[i] = c.b / 255f * a;
          }
        }
        Plugin.Logger.LogInfo($"Freehand: game decal {pattern} read ({w}x{h} of {tex.name} {tex.width}x{tex.height}, {from})");
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo($"Freehand: game decal {pattern} not read: {e.Message}");
    }
    Pictures[key] = made;
    return made;
  }

  /// <summary>Width : height of the decal's picture (1 when unknown).</summary>
  internal static float Aspect(string pattern) => Read(pattern) is { } p ? p.W / (float)p.H : 1f;

  /// <summary>Which zones a part number takes: 1 all, 2..4 the first, second or third colour zone alone.</summary>
  internal static string PartName(int part) => part switch { 2 => "colour 1", 3 => "colour 2", 4 => "colour 3", _ => "all" };

  /// <summary>The decal's coverage at w x h (part: 1 all its zones, 2..4 one zone), or null when unknown.</summary>
  internal static TextBitmap? Bitmap(string pattern, int part, int w, int h)
  {
    if (Read(pattern) is not { } p)
    {
      return null;
    }
    var b = new TextBitmap { W = w, H = h, Cov = new float[w * h], OriginX = w / 2f, OriginY = h / 2f };
    var src = new TextBitmap { W = p.W, H = p.H, Cov = new float[p.W * p.H] };
    for (var i = 0; i < src.Cov.Length; i++)
    {
      src.Cov[i] = part switch { 2 => p.R[i], 3 => p.G[i], 4 => p.B[i], _ => MathF.Max(p.R[i], MathF.Max(p.G[i], p.B[i])) };
    }
    float kx = p.W / (float)w, ky = p.H / (float)h;
    // The pictures are small (the Painter's sprite atlas): blown up, the smooth in-between of their edge is narrowed
    // back to about one pixel, so the edges stay crisp instead of blurred or stepped.
    var k = MathF.Max(kx, ky);
    var e = Math.Clamp(0.5f * k, 0.06f, 0.5f);
    for (var y = 0; y < h; y++)
    {
      for (var x = 0; x < w; x++)
      {
        var s = src.Sample((x + 0.5f) * kx, (y + 0.5f) * ky);
        if (k < 1 && SourceMode != "raw")
        {
          var t = Math.Clamp((s - 0.5f + e) / (2 * e), 0f, 1f);
          s = t * t * (3 - 2 * t);
        }
        b.Cov[y * w + x] = s;
      }
    }
    return b;
  }

  /// <summary>How much of each zone the decal has (dev bridge: which part holds what).</summary>
  internal static string Describe(string pattern)
  {
    if (Read(pattern) is not { } p)
    {
      return $"{pattern}: not found in the Painter's libraries";
    }
    float Share(float[] c) => c.Count(v => v > 0.5f) / (float)c.Length;
    return $"{pattern} ({NameOf(pattern)}): {p.W}x{p.H}, zone 1 {Share(p.R) * 100:0.#}%, zone 2 {Share(p.G) * 100:0.#}%, zone 3 {Share(p.B) * 100:0.#}%";
  }
}
