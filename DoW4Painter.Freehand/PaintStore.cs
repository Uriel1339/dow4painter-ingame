using System.Text.Json;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>How a layer goes over what is under it. Paint: an opaque coat (at its coverage). Tint: a transparent paint
/// (Shade, Contrast, Glaze) that multiplies what is under it by its colour. Gloss: varnish, smoothness only.</summary>
internal enum LayerKind { Paint, Tint, Gloss }

/// <summary>One colour of paint on one model: coverage (0..255) per texel of the model's UV space, and the texture the
/// bake reads it from. Row 0 is v = 0, as Unity stores textures.</summary>
internal sealed class PaintLayer
{
  public byte R, G, B;
  public LayerKind Kind;
  /// <summary>The paint's name when it came from the colour list (Citadel names), else empty; for the paints-used list.</summary>
  public string Name = "";
  /// <summary>The techniques this colour was put on with, in the order first used ("Base coat, Drybrush").</summary>
  public string Techniques = "";
  /// <summary>Metallic paint (gold, silver...): the bake's mask map says metal under it; else it says not metal.</summary>
  public bool Metal;
  /// <summary>Paint on a decal (a stroke that started on one with In part on): drawn after the decals.</summary>
  public bool OnDecal;
  /// <summary>Sheen, 0 matte .. 1 mirror. -1: the coat's own (acrylic paint, metallic paint, gloss varnish).</summary>
  public float Smooth = -1;
  public byte[] Cov;
  public Texture2D? Tex;
  public string TexFormat = "";
  public bool Dirty = true;
  /// <summary>The stamp or fill (StampRecord.Id) this layer draws, 0 for brush paint. A record's layers are made again
  /// from it when it changes; brush strokes never paint into them (FindOrAdd skips them).</summary>
  public int Record;
  /// <summary>Which of its record's colours: 0 the first, 1 the second.</summary>
  public int RecordPart;
  /// <summary>A brush stroke or the eraser covered part of this record layer since it was made (kept when the record
  /// is made again: StampRecords).</summary>
  public bool Eroded;

  public PaintLayer(byte r, byte g, byte b, int size)
  {
    R = r;
    G = g;
    B = b;
    Cov = new byte[size * size];
  }

  public string Hex => $"#{R:X2}{G:X2}{B:X2}";

  public void Dispose()
  {
    // A plain reference check: no texture, no call into the game (the offline tests use this too).
    if (Tex is not null && !Tex.WasCollected)
    {
      Object.Destroy(Tex);
    }
    Tex = null;
  }
}

/// <summary>Which of the model's own masks shapes a stroke.</summary>
/// <summary>Low: where dust and pigment settle (PrimerMap.Low).</summary>
internal enum MaskKind { None, Edges, Recesses, Low }

/// <summary>How a stroke lays paint down (from the brush settings and the technique preset).</summary>
internal sealed class StrokeStyle
{
  public float Opacity = 1;
  /// <summary>1: each texel takes the strongest dab once. Below 1: every dab adds this share (airbrush, drybrush).</summary>
  public float Flow = 1;
  public MaskKind Mask;
  /// <summary>The mask's values from Lo to Hi fade the paint in; Floor is what areas outside the mask still get.</summary>
  public float Lo, Hi = 1, Floor;
  /// <summary>Stipple: share of 3-texel cells that take paint (0: off).</summary>
  public float Stipple;
  public int Seed;
  /// <summary>Body parts (ModelMaps.Key) the stroke may paint; null: anywhere.</summary>
  public HashSet<ushort>? Parts;
  /// <summary>Texels already holding another colour stay as they are (masking fluid); the eraser ignores it.</summary>
  public bool Protect;
  /// <summary>A decal's colour zone (0..255 per texel) the stroke keeps to; null: no decal limit.</summary>
  public byte[]? Zone;
  /// <summary>The model Zone belongs to ("": any; a selected stamp's area keeps to its own model).</summary>
  public string ZoneModel = "";
  /// <summary>A record (stamp or fill) whose layers Protect leaves open (the selected stamp the brush paints inside), 0:
  /// none.</summary>
  public int SpareRecord;
  /// <summary>The stroke paints on the decals (its layers are drawn after them) and leaves the paint under them alone.</summary>
  public bool OnDecal;
  /// <summary>What the stroke lays down: paint, a transparent tint or varnish.</summary>
  public LayerKind Kind;
  /// <summary>Sheen of the coat (varnish: gloss, satin or matte; paint: the brush's sheen), -1: the coat's own.</summary>
  public float Smooth = -1;
  /// <summary>Sponge chipping: share of the noise that stays bare (0: off); chips are where the noise is above it.</summary>
  public float Chips;
  /// <summary>The technique and the colour's name (paints-used list).</summary>
  public string Technique = "";
  public string ColourName = "";

  /// <summary>A copy (Fill with pattern paints its two colours with one style).</summary>
  public StrokeStyle Copy() => (StrokeStyle)MemberwiseClone();
}

/// <summary>The paint of one model asset in one scheme: its colours in painting order (later ones on top).</summary>
internal sealed class ModelPaint
{
  public string Scheme = "";
  public string Model = "";
  public string ModelName = "";
  public int VertexCount;
  public int Size;
  /// <summary>A primer under the paint instead of the scheme's colours (the scheme itself is untouched).</summary>
  public bool Primer;
  /// <summary>Which primer: grey, black, white, zenithal (black, grey from the side, white from above) or slapchop
  /// (zenithal plus white on the edges).</summary>
  public string PrimerKind = "grey";
  /// <summary>Zenithal and slapchop: the primer's brightness per texel (0 black .. 255 white); made in the Painter from
  /// the posed model (PrimerMap).</summary>
  public byte[]? PrimerCov;
  internal Texture2D? PrimerTex;
  internal bool PrimerDirty = true;
  public readonly List<PaintLayer> Layers = new();
  /// <summary>Stamps and fills kept as objects (StampRecords): what they are and where; their paint is in the layers
  /// with their Id.</summary>
  public readonly List<StampRecord> Records = new();
  public bool Unsaved;
  internal Stroke? Current;
  /// <summary>The model's part and effect masks, when known (needed for part limits and technique masks).</summary>
  internal ModelMaps? Maps;
  /// <summary>Counts dabs (Brush), so a build-up dab adds to a texel once even where triangles overlap at edges.</summary>
  internal static ushort Dab;

  public bool Empty => Layers.Count == 0 && !Primer;
  public string Key => Store.Key(Scheme, Model);

  /// <summary>Paint in progress, worked out from the coverage before the stroke (also the undo copy).</summary>
  internal sealed class Stroke
  {
    public byte[] W = Array.Empty<byte>();
    public ushort[] DabOf = Array.Empty<ushort>();
    public byte[]?[] Pre = Array.Empty<byte[]?>();
    public int LayersBefore;
    public int Target;
    public StrokeStyle Style = new();
    /// <summary>Per layer: Protect leaves it open (the selected stamp's layers); null: none.</summary>
    public bool[]? Spare;
  }

  public int FindOrAdd(byte r, byte g, byte b) => FindOrAdd(r, g, b, LayerKind.Paint, false);

  public int FindOrAdd(byte r, byte g, byte b, LayerKind kind, bool onDecal) => FindOrAdd(r, g, b, kind, onDecal, false, -1);

  static bool SameSheen(float a, float b) => MathF.Abs(a - b) < 0.01f;

  /// <summary>The layer a stroke paints into. Paint: the paint layer of this colour, metal and sheen wherever it is.
  /// Tint and varnish go over everything painted so far: the last layer if it is the same, else a new one on top.</summary>
  public int FindOrAdd(byte r, byte g, byte b, LayerKind kind, bool onDecal, bool metal, float smooth)
  {
    // A stamp's or fill's own layers (Record) never take brush paint.
    if (kind == LayerKind.Paint)
    {
      for (var i = 0; i < Layers.Count; i++)
      {
        var l = Layers[i];
        if (l.Record == 0 && l.Kind == LayerKind.Paint && l.OnDecal == onDecal && l.R == r && l.G == g && l.B == b && l.Metal == metal && SameSheen(l.Smooth, smooth))
        {
          return i;
        }
      }
    }
    else if (Layers.Count > 0 && Layers[^1] is var last && last.Record == 0 && last.Kind == kind && last.OnDecal == onDecal
      && (kind == LayerKind.Gloss ? SameSheen(last.Smooth, smooth) : last.R == r && last.G == g && last.B == b))
    {
      return Layers.Count - 1;
    }
    Layers.Add(new PaintLayer(r, g, b, Size) { Kind = kind, OnDecal = onDecal, Metal = kind == LayerKind.Paint && metal, Smooth = smooth });
    return Layers.Count - 1;
  }

  /// <summary>Starts a stroke on this model (the first dab that reaches it); null colour: the eraser.</summary>
  public void Begin(Color32? colour, float opacity) => Begin(colour, new StrokeStyle { Opacity = opacity }, false);

  public void Begin(Color32? colour, StrokeStyle style, bool metal)
  {
    var before = Layers.Count;
    var target = colour is { } c ? FindOrAdd(c.r, c.g, c.b, style.Kind, style.OnDecal, metal, style.Smooth) : -1;
    if (target >= 0)
    {
      var tl = Layers[target];
      if (style.ColourName != "" && !style.ColourName.StartsWith('#'))
      {
        tl.Name = style.ColourName;
      }
      if (style.Technique != "" && !tl.Techniques.Split(", ").Contains(style.Technique))
      {
        tl.Techniques = tl.Techniques == "" ? style.Technique : tl.Techniques + ", " + style.Technique;
      }
    }
    var pre = new byte[]?[Layers.Count];
    for (var k = 0; k < Layers.Count; k++)
    {
      pre[k] = k < before ? (byte[])Layers[k].Cov.Clone() : null;
    }
    bool[]? spare = null;
    if (style.SpareRecord != 0 && Layers.Any(l => l.Record == style.SpareRecord))
    {
      spare = Layers.Select(l => l.Record == style.SpareRecord).ToArray();
    }
    Current = new Stroke
    {
      W = new byte[Size * Size],
      DabOf = style.Flow < 1 ? new ushort[Size * Size] : Array.Empty<ushort>(),
      Pre = pre,
      LayersBefore = before,
      Target = target,
      Style = style,
      Spare = spare,
    };
  }

  static float Smooth(float lo, float hi, float v)
  {
    var t = Math.Clamp((v - lo) / Math.Max(1e-4f, hi - lo), 0f, 1f);
    return t * t * (3 - 2 * t);
  }

  internal static float Hash(int x, int y, int seed)
  {
    unchecked
    {
      var h = (uint)(x * 374761393 + y * 668265263 + seed * 1274126177);
      h = (h ^ (h >> 13)) * 1274126177;
      return (h ^ (h >> 16)) / (float)uint.MaxValue;
    }
  }

  /// <summary>Smooth value noise in blobs of about 9 texels (sponge chips), 0..1.</summary>
  internal static float ChipNoise(int x, int y, int seed)
  {
    const float scale = 9f;
    float fx = x / scale, fy = y / scale;
    int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
    float tx = fx - x0, ty = fy - y0;
    tx = tx * tx * (3 - 2 * tx);
    ty = ty * ty * (3 - 2 * ty);
    float a = Hash(x0, y0, seed), b = Hash(x0 + 1, y0, seed), c = Hash(x0, y0 + 1, seed), d = Hash(x0 + 1, y0 + 1, seed);
    return (a + (b - a) * tx) + ((c + (d - c) * tx) - (a + (b - a) * tx)) * ty;
  }

  /// <summary>A dab's weight (0..255) at one texel, through the stroke's filters. Returns 0 when the texel takes the
  /// paint (or has it already), 1 when Stay in part keeps it out, 2 when another filter does (zone, protect, chips,
  /// stipple).</summary>
  public int Touch(int i, byte w)
  {
    var s = Current!;
    var st = s.Style;
    var maps = Maps;
    if (st.Parts != null && maps != null && !st.Parts.Contains(maps.Part[i]))
    {
      return 1;
    }
    if (st.Zone != null && (i >= st.Zone.Length || st.Zone[i] == 0 || (st.ZoneModel != "" && st.ZoneModel != Model)))
    {
      return 2;
    }
    if (st.Protect && s.Target >= 0)
    {
      var spare = s.Spare;
      // Inside the selected stamp: what lies under it is hidden by it there; only paint over it protects.
      var from = 0;
      if (spare != null)
      {
        for (var k = 0; k < spare.Length && k < s.Pre.Length; k++)
        {
          if (spare[k] && s.Pre[k] is { } sp && sp[i] > 40)
          {
            from = Math.Max(from, k + 1);
          }
        }
      }
      for (var k = from; k < s.Pre.Length; k++)
      {
        if (k != s.Target && (spare == null || k >= spare.Length || !spare[k]) && s.Pre[k] is { } p && p[i] > 40)
        {
          return 2;
        }
      }
    }
    if (st.Chips > 0 && ChipNoise(i % Size, i / Size, st.Seed) < st.Chips)
    {
      return 2;
    }
    float f = w / 255f;
    if (st.Zone != null)
    {
      f *= st.Zone[i] / 255f;
    }
    if (st.Mask != MaskKind.None && maps != null)
    {
      var m = st.Mask switch
      {
        MaskKind.Edges => maps.Edge[i] / 255f,
        MaskKind.Recesses => maps.Cavity[i] / 255f,
        _ => maps.Low.Length > i ? maps.Low[i] / 255f : 0f,
      };
      f *= st.Floor + (1 - st.Floor) * Smooth(st.Lo, st.Hi, m);
    }
    if (st.Stipple > 0 && Hash(i % Size / 3, i / Size / 3, st.Seed) >= st.Stipple)
    {
      return 2;
    }
    byte nw;
    if (st.Flow >= 1)
    {
      nw = (byte)Math.Min(255, f * 255 + 0.5f);
      if (nw <= s.W[i])
      {
        return 0;
      }
    }
    else
    {
      // Build-up: once per dab, each adds its share of what is left.
      if (s.DabOf[i] == Dab)
      {
        return 0;
      }
      s.DabOf[i] = Dab;
      nw = (byte)Math.Min(255, s.W[i] + (255 - s.W[i]) * st.Flow * f + 0.5f);
      if (nw == s.W[i])
      {
        return 0;
      }
    }
    s.W[i] = nw;
    var a = st.Opacity * nw / 255f;
    for (var k = 0; k < Layers.Count; k++)
    {
      // Paint on decals and paint under them are drawn apart: a stroke leaves the other kind alone. The eraser takes
      // both (Andreas, Dec 13: "the eraser doesn't work to remove those metallic paints I applied manually on the decal").
      if (Layers[k].OnDecal != st.OnDecal && s.Target >= 0)
      {
        continue;
      }
      int pre = k < s.Pre.Length && s.Pre[k] is { } p ? p[i] : 0;
      float v;
      if (k == s.Target)
      {
        v = pre + a * (255 - pre);
      }
      else if (s.Target < 0 || (k > s.Target && st.Kind == LayerKind.Paint))
      {
        // Erasing, or a colour painted earlier on top of this one: the new paint covers it (a wash or varnish
        // covers nothing; it goes over what is there).
        v = pre * (1 - a);
      }
      else
      {
        continue;
      }
      var nv = (byte)(v + 0.5f);
      var lk = Layers[k];
      if (lk.Record != 0 && k != s.Target && nv != lk.Cov[i])
      {
        lk.Eroded = true;
      }
      lk.Cov[i] = nv;
    }
    return 0;
  }

  /// <summary>Counts changes, so paint redrawn for other levels of detail (LodMap) knows when it is stale.</summary>
  public int Revision;

  /// <summary>
  /// The paint at another size (texels per side): every colour and the primer's shades resampled (bilinear between
  /// texel centres), the model's masks read again at the new size on next use. Only between strokes. The paint as it was is
  /// kept with the next undo step (Store.SizeStep): the older steps' copies have the old size, and undoing that step
  /// brings it back. The Text tool makes coarse paint finer this way (TextPaintSize).
  /// </summary>
  internal bool Resize(int n)
  {
    if (n == Size || n < 16 || Current != null)
    {
      return false;
    }
    var old = Size;
    Store.Resizing(this);
    foreach (var l in Layers)
    {
      if (l.Cov.Length == old * old)
      {
        l.Cov = Resample(l.Cov, old, n);
      }
      else
      {
        l.Cov = new byte[n * n];
      }
      l.Dispose();
    }
    if (PrimerCov != null)
    {
      PrimerCov = PrimerCov.Length == old * old ? Resample(PrimerCov, old, n) : null;
      PrimerDirty = true;
    }
    Size = n;
    Maps = null;
    MarkDirty();
    return true;
  }

  /// <summary>The paint at its size now: the arrays themselves, no copies (a resize puts new ones in).</summary>
  internal (int Size, List<(PaintLayer L, byte[] Cov)> Covs, byte[]? Primer) TakeSize() =>
    (Size, Layers.Select(l => (l, l.Cov)).ToList(), PrimerCov);

  /// <summary>Back to a size taken with TakeSize.</summary>
  internal void PutSize((int Size, List<(PaintLayer L, byte[] Cov)> Covs, byte[]? Primer) was)
  {
    foreach (var (l, cov) in was.Covs)
    {
      l.Cov = cov;
      l.Dispose();
    }
    PrimerCov = was.Primer;
    PrimerDirty = true;
    Size = was.Size;
    Maps = null;
    MarkDirty();
  }

  /// <summary>A square map at another size, bilinear between texel centres (edges clamped).</summary>
  internal static byte[] Resample(byte[] src, int from, int to)
  {
    var dst = new byte[to * to];
    var k = (float)from / to;
    for (var y = 0; y < to; y++)
    {
      var sy = (y + 0.5f) * k - 0.5f;
      var y0 = Math.Clamp((int)MathF.Floor(sy), 0, from - 1);
      var y1 = Math.Min(y0 + 1, from - 1);
      var fy = Math.Clamp(sy - y0, 0f, 1f);
      int r0 = y0 * from, r1 = y1 * from, o = y * to;
      for (var x = 0; x < to; x++)
      {
        var sx = (x + 0.5f) * k - 0.5f;
        var x0 = Math.Clamp((int)MathF.Floor(sx), 0, from - 1);
        var x1 = Math.Min(x0 + 1, from - 1);
        var fx = Math.Clamp(sx - x0, 0f, 1f);
        float a = src[r0 + x0], b = src[r0 + x1], c = src[r1 + x0], d = src[r1 + x1];
        var top = a + (b - a) * fx;
        var bottom = c + (d - c) * fx;
        dst[o + x] = (byte)(top + (bottom - top) * fy + 0.5f);
      }
    }
    return dst;
  }

  public void MarkDirty()
  {
    Revision++;
    foreach (var l in Layers)
    {
      l.Dirty = true;
    }
    Unsaved = true;
  }

  public Store.UndoPart? End()
  {
    var s = Current;
    Current = null;
    if (s == null)
    {
      return null;
    }
    // The undo copy keeps only what the stroke changed: nothing of a colour it left as it was, and of the others the
    // rows from the first changed one to the last. A whole copy of every colour of every model a stroke reached filled
    // the 192 MB budget in about 5 strokes on God Machines' Titan (Dec 23), and undo then lost the oldest strokes.
    var from = new int[s.Pre.Length];
    for (var k = 0; TrimUndo && k < s.Pre.Length && k < Layers.Count; k++)
    {
      if (s.Pre[k] is not { } pre || pre.Length != Size * Size || Layers[k].Cov.Length != pre.Length)
      {
        continue;
      }
      var (y0, y1) = ChangedRows(pre, Layers[k].Cov, Size);
      if (y0 < 0)
      {
        s.Pre[k] = null;
      }
      else if (y1 - y0 + 1 < Size)
      {
        s.Pre[k] = pre.AsSpan(y0 * Size, (y1 - y0 + 1) * Size).ToArray();
        from[k] = y0;
      }
    }
    return new Store.UndoPart(this, s.Pre, s.LayersBefore, null, from);
  }

  /// <summary>Undo copies keep only the changed rows (dev bridge "undotrim off": whole copies, as before Dec 23).</summary>
  internal static bool TrimUndo = true;

  /// <summary>The first and last rows where two square maps differ; (-1, -1) when they are the same.</summary>
  static (int, int) ChangedRows(byte[] a, byte[] b, int size)
  {
    var y0 = 0;
    while (y0 < size && a.AsSpan(y0 * size, size).SequenceEqual(b.AsSpan(y0 * size, size)))
    {
      y0++;
    }
    if (y0 == size)
    {
      return (-1, -1);
    }
    var y1 = size - 1;
    while (y1 > y0 && a.AsSpan(y1 * size, size).SequenceEqual(b.AsSpan(y1 * size, size)))
    {
      y1--;
    }
    return (y0, y1);
  }

  public void Clear()
  {
    foreach (var l in Layers)
    {
      l.Dispose();
    }
    Layers.Clear();
    Records.Clear();
    Unsaved = true;
  }
}

/// <summary>Paint per (scheme, model asset): in memory, on disk (BepInEx/config/DoW4Painter.Freehand/paint/scheme/model:
/// paint.json and one grayscale PNG per colour), and undo.</summary>
internal static class Store
{
  static readonly Dictionary<string, ModelPaint?> Cache = new();

  internal static string Key(string scheme, string model) => scheme + "|" + model;

  internal static string Safe(string s)
  {
    var bad = Path.GetInvalidFileNameChars();
    var t = new string(s.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).Trim();
    return t == "" ? "_" : t;
  }

  internal static string Dir(string scheme, string model) => Path.Combine(Plugin.Folder, "paint", Safe(scheme), Safe(model));

  /// <summary>The paint of a model in a scheme: from memory, else from disk; with <paramref name="create"/> a new
  /// empty one when there is none.</summary>
  internal static ModelPaint? Get(string scheme, string model, bool create)
  {
    if (scheme == "" || model == "")
    {
      return null;
    }
    var key = Key(scheme, model);
    if (!Cache.TryGetValue(key, out var mp))
    {
      mp = Load(scheme, model);
      Cache[key] = mp;
    }
    if (mp == null && create)
    {
      mp = new ModelPaint { Scheme = scheme, Model = model, Size = Plugin.PaintSize };
      Cache[key] = mp;
    }
    return mp;
  }

  internal static IEnumerable<ModelPaint> InMemory => Cache.Values.Where(m => m != null)!;

  /// <summary>Model name without the level of detail ("spm_intercessor_LOD2" -> "spm_intercessor"): battles bake each
  /// LOD's own model asset, the Painter shows LOD0.</summary>
  internal static string BaseName(string name)
  {
    var n = name.Replace("(Clone)", "").Trim();
    var i = n.LastIndexOf("_LOD", StringComparison.OrdinalIgnoreCase);
    return i > 0 && n[(i + 4)..].All(char.IsDigit) ? n[..i] : n;
  }

  /// <summary>Per scheme: model base name -> model asset GUID of the paint on disk (read from paint.json).</summary>
  static readonly Dictionary<string, Dictionary<string, string>> NameIndex = new();

  static Dictionary<string, string> Index(string scheme)
  {
    if (NameIndex.TryGetValue(scheme, out var idx))
    {
      return idx;
    }
    idx = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    var dir = Path.Combine(Plugin.Folder, "paint", Safe(scheme));
    if (Directory.Exists(dir))
    {
      foreach (var json in Directory.GetFiles(dir, "paint.json", SearchOption.AllDirectories))
      {
        try
        {
          var d = JsonSerializer.Deserialize<FileData>(File.ReadAllText(json));
          if (d != null && d.ModelName != "" && (d.Layers.Count > 0 || d.Primer))
          {
            idx[BaseName(d.ModelName)] = d.Model != "" ? d.Model : Path.GetFileName(Path.GetDirectoryName(json)!);
          }
        }
        catch (Exception)
        {
          // A damaged file: that model shows no paint in battles.
        }
      }
    }
    foreach (var mp in InMemory.Where(m => m.Scheme == scheme && !m.Empty && m.ModelName != ""))
    {
      idx[BaseName(mp.ModelName)] = mp.Model;
    }
    NameIndex[scheme] = idx;
    return idx;
  }

  /// <summary>The scheme has paint on any model (on disk or in memory).</summary>
  internal static bool HasPaint(string scheme) =>
    scheme != "" && (Index(scheme).Count > 0 || InMemory.Any(m => m.Scheme == scheme && !m.Empty));

  /// <summary>The paint of a model in a scheme by asset GUID, else by model name across levels of detail.</summary>
  internal static ModelPaint? Find(string scheme, string guid, string modelName)
  {
    if (guid != "" && Get(scheme, guid, false) is { Empty: false } byGuid)
    {
      return byGuid;
    }
    return modelName != "" && Index(scheme).TryGetValue(BaseName(modelName), out var g) ? Get(scheme, g, false) : null;
  }

  sealed class FileData
  {
    public int Version { get; set; } = 1;
    public string Mod { get; set; } = Plugin.Version;
    public string Scheme { get; set; } = "";
    public string Model { get; set; } = "";
    public string ModelName { get; set; } = "";
    public int VertexCount { get; set; }
    public int UvChannel { get; set; }
    public int Size { get; set; }
    public bool Primer { get; set; }
    /// <summary>grey (also when missing), black, white, zenithal, slapchop.</summary>
    public string PrimerKind { get; set; } = "grey";
    public List<LayerData> Layers { get; set; } = new();
    /// <summary>Stamps and fills kept as objects (absent in older saves; older Freehand reads their layers as paint).</summary>
    public List<StampRecord>? Records { get; set; }
  }

  sealed class LayerData
  {
    public string Color { get; set; } = "";
    public bool Metal { get; set; }
    /// <summary>paint (also when missing), tint or gloss.</summary>
    public string Kind { get; set; } = "paint";
    public string Name { get; set; } = "";
    public string Techniques { get; set; } = "";
    public string File { get; set; } = "";
    /// <summary>Paint on a decal (drawn after the decals); absent in older saves.</summary>
    public bool OnDecal { get; set; }
    /// <summary>Sheen 0..1 (varnish: gloss, satin, matte; paint: the brush's sheen); absent: the coat's own.</summary>
    public float? Smooth { get; set; }
    /// <summary>The stamp or fill this layer draws (StampRecord.Id); absent or 0: brush paint.</summary>
    public int Record { get; set; }
    public int RecordPart { get; set; }
    public bool Eroded { get; set; }
  }

  static ModelPaint? Load(string scheme, string model)
  {
    var dir = Dir(scheme, model);
    var json = Path.Combine(dir, "paint.json");
    if (!File.Exists(json))
    {
      return null;
    }
    try
    {
      var d = JsonSerializer.Deserialize<FileData>(File.ReadAllText(json));
      if (d == null || d.Size <= 0)
      {
        return null;
      }
      var mp = new ModelPaint { Scheme = scheme, Model = model, ModelName = d.ModelName, VertexCount = d.VertexCount, Size = d.Size, Primer = d.Primer, PrimerKind = string.IsNullOrEmpty(d.PrimerKind) ? "grey" : d.PrimerKind };
      var primerPng = Path.Combine(dir, "primer.png");
      if (File.Exists(primerPng) && Png.ReadGray(primerPng, out var pw, out var ph) is { } pp && pw == d.Size && ph == d.Size)
      {
        mp.PrimerCov = new byte[pw * ph];
        for (var y = 0; y < ph; y++)
        {
          Buffer.BlockCopy(pp, (ph - 1 - y) * pw, mp.PrimerCov, y * pw, pw);
        }
      }
      foreach (var l in d.Layers)
      {
        var px = Png.ReadGray(Path.Combine(dir, l.File), out var w, out var h);
        if (px == null || w != d.Size || h != d.Size)
        {
          Plugin.Logger.LogWarning($"Freehand: {l.File} in {dir} is unreadable or the wrong size; skipped");
          continue;
        }
        var c = ParseHex(l.Color);
        var layer = new PaintLayer(c.r, c.g, c.b, d.Size) { Metal = l.Metal, Kind = l.Kind == "tint" ? LayerKind.Tint : l.Kind == "gloss" ? LayerKind.Gloss : LayerKind.Paint, Name = l.Name ?? "", Techniques = l.Techniques ?? "", OnDecal = l.OnDecal, Smooth = l.Smooth ?? -1, Record = l.Record, RecordPart = l.RecordPart, Eroded = l.Eroded };
        // The file shows the UV layout the usual way up (v grows upwards).
        for (var y = 0; y < h; y++)
        {
          Buffer.BlockCopy(px, (h - 1 - y) * w, layer.Cov, y * w, w);
        }
        mp.Layers.Add(layer);
      }
      if (d.Records != null)
      {
        mp.Records.AddRange(d.Records);
      }
      // A record without layers (a damaged save) is dropped; layers of a record not listed are plain paint.
      mp.Records.RemoveAll(r => mp.Layers.All(l => l.Record != r.Id));
      foreach (var l in mp.Layers.Where(l => l.Record != 0 && mp.Records.All(r => r.Id != l.Record)))
      {
        l.Record = 0;
      }
      Plugin.Logger.LogInfo($"Freehand: loaded {mp.Layers.Count} colours{(mp.Records.Count > 0 ? $" ({mp.Records.Count} stamps and fills)" : "")} for {mp.ModelName} ({model}) in scheme {scheme}");
      return mp;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning($"Freehand: couldn't load {json}: {e.Message}");
      return null;
    }
  }

  static readonly object SaveLock = new();
  static int _saving;

  /// <summary>Saves are written in the background (a 2048 px PNG per colour takes tens of milliseconds); this many are
  /// still being written.</summary>
  internal static int Saving => _saving;

  /// <summary>Copies the paint now and writes it on a worker thread, one save at a time, each file replaced whole.</summary>
  /// <summary>Any texel painted: 8 at a time (a LINQ Any over a 4096 layer took tens of milliseconds at each stroke's
  /// end on the Titan's many layers).</summary>
  internal static bool AnyPaint(byte[] cov)
  {
    var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ulong>(cov.AsSpan());
    foreach (var w in words)
    {
      if (w != 0)
      {
        return true;
      }
    }
    for (var i = words.Length * 8; i < cov.Length; i++)
    {
      if (cov[i] != 0)
      {
        return true;
      }
    }
    return false;
  }

  internal static void Save(ModelPaint mp)
  {
    var dir = Dir(mp.Scheme, mp.Model);
    // Blank colours (cleared or erased) aren't written; a stamp's or fill's are (they keep its place in the order).
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var kept = mp.Layers.Where(l => l.Record != 0 || AnyPaint(l.Cov)).Select(l => (l.Hex, l.Metal, Kind: l.Kind.ToString().ToLowerInvariant(), l.Name, l.Techniques, l.OnDecal, l.Smooth, Cov: (byte[])l.Cov.Clone(), l.Record, l.RecordPart, l.Eroded)).ToList();
    var d = new FileData { Scheme = mp.Scheme, Model = mp.Model, ModelName = mp.ModelName, VertexCount = mp.VertexCount, UvChannel = Plugin.Cfg.UvChannel.Value, Size = mp.Size, Primer = mp.Primer, PrimerKind = mp.PrimerKind, Records = mp.Records.Count > 0 ? mp.Records.Select(r => r.Clone()).ToList() : null };
    var primerCov = mp.Primer && mp.PrimerCov != null ? (byte[])mp.PrimerCov.Clone() : null;
    var size = mp.Size;
    mp.Unsaved = false;
    NameIndex.Remove(mp.Scheme);
    FrameLog.Add("save copy", watch.Elapsed.TotalMilliseconds);
    Interlocked.Increment(ref _saving);
    Task.Run(() =>
    {
      try
      {
        lock (SaveLock)
        {
          Write(dir, d, kept, size, primerCov);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning($"Freehand: couldn't save {dir}: {e.Message}");
      }
      finally
      {
        Interlocked.Decrement(ref _saving);
      }
    });
  }

  static void Write(string dir, FileData d, List<(string Hex, bool Metal, string Kind, string Name, string Techniques, bool OnDecal, float Smooth, byte[] Cov, int Record, int RecordPart, bool Eroded)> kept, int size, byte[]? primerCov)
  {
    if (kept.Count == 0 && !d.Primer)
    {
      if (Directory.Exists(dir))
      {
        Directory.Delete(dir, true);
      }
      return;
    }
    Directory.CreateDirectory(dir);
    var flipped = new byte[size * size];
    for (var i = 0; i < kept.Count; i++)
    {
      // The file shows the UV layout the usual way up (v grows upwards).
      for (var y = 0; y < size; y++)
      {
        Buffer.BlockCopy(kept[i].Cov, y * size, flipped, (size - 1 - y) * size, size);
      }
      var file = $"layer{i}.png";
      Png.WriteGray(Path.Combine(dir, file + ".tmp"), flipped, size, size);
      File.Move(Path.Combine(dir, file + ".tmp"), Path.Combine(dir, file), true);
      d.Layers.Add(new LayerData { Color = kept[i].Hex, Metal = kept[i].Metal, Kind = kept[i].Kind, Name = kept[i].Name, Techniques = kept[i].Techniques, OnDecal = kept[i].OnDecal, Smooth = kept[i].Smooth >= 0 ? kept[i].Smooth : null, File = file, Record = kept[i].Record, RecordPart = kept[i].RecordPart, Eroded = kept[i].Eroded });
    }
    var primerPng = Path.Combine(dir, "primer.png");
    if (primerCov != null)
    {
      for (var y = 0; y < size; y++)
      {
        Buffer.BlockCopy(primerCov, y * size, flipped, (size - 1 - y) * size, size);
      }
      Png.WriteGray(primerPng + ".tmp", flipped, size, size);
      File.Move(primerPng + ".tmp", primerPng, true);
    }
    else if (File.Exists(primerPng))
    {
      File.Delete(primerPng);
    }
    foreach (var old in Directory.GetFiles(dir, "layer*.png"))
    {
      if (d.Layers.All(x => x.File != Path.GetFileName(old)))
      {
        File.Delete(old);
      }
    }
    var json = Path.Combine(dir, "paint.json");
    File.WriteAllText(json + ".tmp", JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true }));
    File.Move(json + ".tmp", json, true);
  }

  internal static int SaveAll()
  {
    var n = 0;
    foreach (var mp in InMemory.Where(m => m.Unsaved).ToList())
    {
      Save(mp);
      n++;
    }
    return n;
  }

  /// <summary>Drops every model of a scheme from memory (dev clean-up); returns how many.</summary>
  internal static int Forget(string scheme)
  {
    var keys = Cache.Where(kv => kv.Value?.Scheme == scheme || kv.Key.StartsWith(scheme + "|")).Select(kv => kv.Key).ToList();
    foreach (var k in keys)
    {
      Cache[k]?.Clear();
      Cache.Remove(k);
    }
    NameIndex.Remove(scheme);
    return keys.Count;
  }

  /// <summary>Drops what is in memory for this key and reads it from disk again.</summary>
  internal static ModelPaint? Reload(string scheme, string model)
  {
    var key = Key(scheme, model);
    if (Cache.TryGetValue(key, out var old) && old != null)
    {
      old.Clear();
    }
    Cache.Remove(key);
    return Get(scheme, model, false);
  }

  internal static Color32 ParseHex(string hex)
  {
    hex = hex.Trim().TrimStart('#');
    if (hex.Length < 6)
    {
      return new Color32(255, 0, 255, 255);
    }
    return new Color32(Convert.ToByte(hex[..2], 16), Convert.ToByte(hex.Substring(2, 2), 16), Convert.ToByte(hex.Substring(4, 2), 16), 255);
  }

  // --- Undo ---

  /// <summary>One model's paint before a change. Pre: per colour its coverage before (null: the change left it as it
  /// was), whole or, from a stroke, only rows From[k] onward (shorter than the whole map; the rest was not changed).</summary>
  internal sealed record UndoPart(ModelPaint Paint, byte[]?[] Pre, int LayersBefore, RecordStep? Rec = null, int[]? From = null);

  /// <summary>A stamp's or fill's change (placed, edited, moved, deleted, reordered, cleared) as a copy of how one
  /// model's paint was: its layers in order, the arrays and colours of the layers the change touches, and its records.
  /// Record changes never write into arrays (they put new ones in), so the arrays kept here stay as they were.</summary>
  internal sealed class RecordStep
  {
    public List<PaintLayer> Order = new();
    public List<(PaintLayer L, byte[] Cov, byte R, byte G, byte B, bool Metal, string Name, string Techniques, LayerKind Kind, float Smooth, int Record, int RecordPart, bool Eroded)> Own = new();
    public List<StampRecord> Records = new();

    public long Bytes => Own.Sum(o => (long)o.Cov.Length);
  }

  /// <summary>How a model's paint is now, for a record change: its order, records, and the layers given.</summary>
  internal static RecordStep Capture(ModelPaint mp, IEnumerable<PaintLayer> touched) => new()
  {
    Order = mp.Layers.ToList(),
    Own = touched.Distinct().Select(l => (l, l.Cov, l.R, l.G, l.B, l.Metal, l.Name, l.Techniques, l.Kind, l.Smooth, l.Record, l.RecordPart, l.Eroded)).ToList(),
    Records = mp.Records.Select(r => r.Clone()).ToList(),
  };

  static void Restore(ModelPaint mp, RecordStep st)
  {
    mp.Layers.Clear();
    mp.Layers.AddRange(st.Order);
    foreach (var o in st.Own)
    {
      var l = o.L;
      l.Cov = o.Cov;
      (l.R, l.G, l.B, l.Metal, l.Name, l.Techniques, l.Kind, l.Smooth, l.Record, l.RecordPart, l.Eroded) = (o.R, o.G, o.B, o.Metal, o.Name, o.Techniques, o.Kind, o.Smooth, o.Record, o.RecordPart, o.Eroded);
      l.Dirty = true;
    }
    mp.Records.Clear();
    mp.Records.AddRange(st.Records.Select(r => r.Clone()));
    mp.MarkDirty();
  }

  static readonly List<List<UndoPart>> Undo = new();
  const long UndoBudget = 192L * 1024 * 1024;

  internal static void PushUndo(List<UndoPart> parts)
  {
    if (parts.Count == 0)
    {
      return;
    }
    // A new stroke ends what could be redone.
    Redo.Clear();
    Undo.Add(parts);
    SharedUndo.Added(parts);
    if (Resized.Count > 0)
    {
      Sizes.Add(parts, Resized.ToList());
      Resized.Clear();
    }
    // Oldest strokes go first once the copies pass the budget (the last stroke always stays).
    while (Undo.Count > 1 && UndoBytes > UndoBudget)
    {
      Undo.RemoveAt(0);
      LetGo++;
    }
  }

  /// <summary>Memory the undo copies take.</summary>
  internal static long UndoBytes => Undo.Sum(u => u.Sum(p => p.Pre.Sum(a => (long)(a?.Length ?? 0)) + (p.Rec?.Bytes ?? 0))
    + (Sizes.TryGetValue(u, out var z) ? z.Sum(s => s.Other.Covs.Sum(c => (long)c.Cov.Length)) : 0));

  /// <summary>A model's paint made finer: how it is at the size it doesn't have now (the coarse paint while the step is
  /// done, the fine one while it is undone).</summary>
  internal sealed class SizeStep
  {
    public ModelPaint Paint = null!;
    public (int Size, List<(PaintLayer L, byte[] Cov)> Covs, byte[]? Primer) Other;

    public void Swap()
    {
      var now = Paint.TakeSize();
      Paint.PutSize(Other);
      Other = now;
    }
  }

  /// <summary>Paint made finer since the last step: goes with the next one (the text or stencil it was made finer for).
  /// Until Dec 26 the older strokes on that model could not be undone any more.</summary>
  static readonly List<SizeStep> Resized = new();
  static readonly System.Runtime.CompilerServices.ConditionalWeakTable<List<UndoPart>, List<SizeStep>> Sizes = new();

  internal static void Resizing(ModelPaint mp)
  {
    if (Undo.Any(u => u.Any(p => p.Paint == mp)) || Redo.Any(r => r.Undo.Any(p => p.Paint == mp)))
    {
      Resized.Add(new SizeStep { Paint = mp, Other = mp.TakeSize() });
    }
  }

  /// <summary>Paint made finer for a stamp that then made no step: back first, the older steps are at the old size.</summary>
  static void SizesBack()
  {
    for (var i = Resized.Count - 1; i >= 0; i--)
    {
      Resized[i].Swap();
    }
    Resized.Clear();
  }

  /// <summary>Undo steps let go (the memory budget) since the scheme's edit began; Undo says so when it runs out.</summary>
  internal static int LetGo;

  internal static object? TopUndo => Undo.Count > 0 ? Undo[^1] : null;
  internal static object? TopRedo => Redo.Count > 0 ? Redo[^1].Undo : null;
  internal static void DropRedo() => Redo.Clear();

  internal static int UndoCount => Undo.Count;
  internal static int RedoCount => Redo.Count;

  /// <summary>Undo and redo steps on a scheme's paint gone (its paint was put back as an edit found it, EditGuard).</summary>
  internal static void DropHistory(string scheme)
  {
    LetGo = 0;
    Resized.RemoveAll(s => s.Paint.Scheme == scheme);
    Undo.RemoveAll(u => u.Any(p => p.Paint.Scheme == scheme));
    Redo.RemoveAll(r => r.Undo.Any(p => p.Paint.Scheme == scheme) || r.Redo.Any(p => p.Paint.Scheme == scheme));
  }

  /// <summary>What undo took back, to put it again (redo): per model the coverage after the stroke of the colours that
  /// existed before it, and the colours the stroke added. Undo only swaps arrays, so these are the stroke's own arrays,
  /// no copies.</summary>
  internal sealed record RedoPart(ModelPaint Paint, List<(int Layer, byte[] Cov)> After, List<PaintLayer> Added, RecordStep? Rec = null);

  static readonly List<(List<UndoPart> Undo, List<RedoPart> Redo)> Redo = new();

  /// <summary>Puts the models back as they were before the last stroke (or clear).</summary>
  /// <summary>The models the last undo or redo changed (asset GUIDs), for a bake of those only.</summary>
  internal static readonly List<string> LastModels = new();

  internal static bool UndoLast()
  {
    if (Undo.Count == 0)
    {
      return false;
    }
    SizesBack();
    var parts = Undo[^1];
    LastModels.Clear();
    LastModels.AddRange(parts.Select(p => p.Paint.Model).Distinct());
    Undo.RemoveAt(Undo.Count - 1);
    var redo = new List<RedoPart>();
    foreach (var p in parts)
    {
      var mp = p.Paint;
      if (p.Rec != null)
      {
        // A record change: as the model was before it (what it is now kept for redo).
        var now = Capture(mp, p.Rec.Own.Select(o => o.L).Concat(mp.Layers.Where(l => !p.Rec.Order.Contains(l))));
        Restore(mp, p.Rec);
        redo.Add(new RedoPart(mp, new(), new(), now));
        continue;
      }
      var after = new List<(int, byte[])>();
      for (var k = 0; k < p.Pre.Length && k < mp.Layers.Count; k++)
      {
        if (p.Pre[k] is { } pre)
        {
          var now = mp.Layers[k].Cov;
          after.Add((k, now));
          if (pre.Length == now.Length)
          {
            mp.Layers[k].Cov = pre;
            continue;
          }
          // Only the changed rows were kept: the rest is as the stroke left it (later steps are undone already).
          var whole = (byte[])now.Clone();
          var at = (p.From is { } f && k < f.Length ? f[k] : 0) * mp.Size;
          if (at + pre.Length <= whole.Length)
          {
            Buffer.BlockCopy(pre, 0, whole, at, pre.Length);
          }
          mp.Layers[k].Cov = whole;
        }
      }
      var added = new List<PaintLayer>();
      for (var k = mp.Layers.Count - 1; k >= p.LayersBefore; k--)
      {
        mp.Layers[k].Dispose();
        added.Insert(0, mp.Layers[k]);
        mp.Layers.RemoveAt(k);
      }
      redo.Add(new RedoPart(mp, after, added));
      mp.MarkDirty();
    }
    if (Sizes.TryGetValue(parts, out var sizes))
    {
      for (var i = sizes.Count - 1; i >= 0; i--)
      {
        sizes[i].Swap();
        if (!LastModels.Contains(sizes[i].Paint.Model))
        {
          LastModels.Add(sizes[i].Paint.Model);
        }
      }
    }
    Redo.Add((parts, redo));
    return true;
  }

  /// <summary>Puts the last undone stroke back.</summary>
  internal static bool RedoLast()
  {
    if (Redo.Count == 0)
    {
      return false;
    }
    SizesBack();
    var (undo, redo) = Redo[^1];
    Redo.RemoveAt(Redo.Count - 1);
    LastModels.Clear();
    LastModels.AddRange(redo.Select(r => r.Paint.Model).Distinct());
    if (Sizes.TryGetValue(undo, out var sizes))
    {
      foreach (var s in sizes)
      {
        s.Swap();
        if (!LastModels.Contains(s.Paint.Model))
        {
          LastModels.Add(s.Paint.Model);
        }
      }
    }
    foreach (var r in redo)
    {
      var mp = r.Paint;
      if (r.Rec != null)
      {
        Restore(mp, r.Rec);
        continue;
      }
      foreach (var (k, cov) in r.After)
      {
        if (k < mp.Layers.Count)
        {
          mp.Layers[k].Cov = cov;
        }
      }
      foreach (var l in r.Added)
      {
        l.Dirty = true;
        mp.Layers.Add(l);
      }
      mp.MarkDirty();
    }
    // Back on the undo list as it was (not through PushUndo, which would drop the rest of the redo list).
    Undo.Add(undo);
    return true;
  }

  /// <summary>Several models cleared as one undo step (the Clear unit button); returns how many had paint.</summary>
  internal static int ClearUndoable(IEnumerable<ModelPaint> paints)
  {
    var parts = new List<UndoPart>();
    foreach (var mp in paints)
    {
      if (mp.Empty)
      {
        continue;
      }
      if (mp.Records.Count > 0)
      {
        parts.Add(ClearWithRecords(mp));
        continue;
      }
      var pre = mp.Layers.Select(l => (byte[]?)l.Cov).ToArray();
      foreach (var l in mp.Layers)
      {
        l.Cov = new byte[mp.Size * mp.Size];
      }
      mp.MarkDirty();
      parts.Add(new(mp, pre, mp.Layers.Count));
    }
    PushUndo(parts);
    return parts.Count;
  }

  /// <summary>Clearing is undoable: the colours stay (empty) and the undo copy keeps their coverage.</summary>
  /// <summary>A model with stamps or fills cleared: every colour blank, the records and their layers gone; one record
  /// step (undo puts all of it back).</summary>
  static UndoPart ClearWithRecords(ModelPaint mp)
  {
    var before = Capture(mp, mp.Layers);
    foreach (var l in mp.Layers)
    {
      l.Cov = new byte[mp.Size * mp.Size];
    }
    mp.Layers.RemoveAll(l => l.Record != 0);
    mp.Records.Clear();
    StampRecords.Forget(mp);
    mp.MarkDirty();
    return new UndoPart(mp, Array.Empty<byte[]?>(), mp.Layers.Count, before);
  }

  internal static void ClearUndoable(ModelPaint mp)
  {
    if (mp.Records.Count > 0)
    {
      PushUndo(new List<UndoPart> { ClearWithRecords(mp) });
      return;
    }
    var pre = mp.Layers.Select(l => (byte[]?)l.Cov).ToArray();
    foreach (var l in mp.Layers)
    {
      l.Cov = new byte[mp.Size * mp.Size];
    }
    mp.MarkDirty();
    PushUndo(new List<UndoPart> { new(mp, pre, mp.Layers.Count) });
  }
}
