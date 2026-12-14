using System.Diagnostics;
using System.Runtime.InteropServices;
using KingArt.Dow.ArmyPainter;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>
/// A model's surface positions in its own UV layout, rendered on the GPU with the game's own position pass (the decal
/// baker's UVPositionTexture material), so it works on meshes the CPU can't read. Rows follow the paint masks (row 0 =
/// v 0): the orientation is chosen by comparing the covered texels with the model's region mask.
/// </summary>
internal sealed class PosMap
{
  public int W, H;
  /// <summary>x, y, z per texel; NaN where the mesh has no texel.</summary>
  public float[] P = Array.Empty<float>();
  public string Info = "";

  public bool Has(int i) => !float.IsNaN(P[i * 3]);

  internal static PosMap? Render(ArmyPainterModelData md, ArmyPainterResourceLibrary? lib, int w, int h, out string why)
  {
    var mesh = md.SourceMesh;
    var pos = lib?._positionTexture;
    var mat = pos?._material;
    if (mesh == null || pos == null || mat == null)
    {
      why = $"no mesh ({mesh != null}), position texture ({pos != null}) or material ({mat != null})";
      return null;
    }
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
    var cmd = new CommandBuffer { name = "DoW4Freehand position map" };
    cmd.SetRenderTarget(rt);
    cmd.ClearRenderTarget(false, true, new Color(0, 0, 0, 0));
    cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
    for (var s = 0; s < mesh.subMeshCount; s++)
    {
      cmd.DrawMesh(mesh, Matrix4x4.identity, mat, s, pos._positionPass);
    }
    Graphics.ExecuteCommandBuffer(cmd);
    cmd.Release();
    var prev = RenderTexture.active;
    RenderTexture.active = rt;
    var t = new Texture2D(w, h, TextureFormat.RGBAFloat, false, true);
    t.ReadPixels(new Rect(0, 0, w, h), 0, 0);
    t.Apply(false, false);
    RenderTexture.active = prev;
    RenderTexture.ReleaseTemporary(rt);
    var f = MemoryMarshal.Cast<byte, float>(t.GetRawTextureData().AsSpan());
    var m = new PosMap { W = w, H = h, P = new float[w * h * 3] };
    var n = 0;
    var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
    var max = -min;
    for (var i = 0; i < w * h; i++)
    {
      float x = f[i * 4], y = f[i * 4 + 1], z = f[i * 4 + 2], a = f[i * 4 + 3];
      if ((x == 0 && y == 0 && z == 0 && a == 0) || float.IsNaN(x) || float.IsInfinity(x))
      {
        m.P[i * 3] = float.NaN;
        continue;
      }
      m.P[i * 3] = x;
      m.P[i * 3 + 1] = y;
      m.P[i * 3 + 2] = z;
      min = Vector3.Min(min, new Vector3(x, y, z));
      max = Vector3.Max(max, new Vector3(x, y, z));
      n++;
    }
    Object.Destroy(t);
    var flip = m.Orient(md, out var agree);
    m.Info = $"{md.name} {w}x{h}: {n} texels ({100f * n / (w * h):0}%), box {min} .. {max}, mesh bounds {mesh.bounds.size}, rows {(flip ? "flipped" : "as rendered")} (region mask agreement {agree:0.00})";
    why = "";
    return n == 0 ? null : m;
  }

  /// <summary>Flips the rows when that matches the model's region mask coverage better (the mask's rows are the paint
  /// masks' rows). Returns whether it flipped.</summary>
  bool Orient(ArmyPainterModelData md, out float agree)
  {
    agree = 0;
    const int s = 512;
    var region = ModelMaps.Read(md.RegionMaskTexture, s);
    if (region == null)
    {
      return false;
    }
    int same = 0, flipped = 0, total = 0;
    for (var y = 0; y < H; y += 4)
    {
      for (var x = 0; x < W; x += 4)
      {
        var has = Has(y * W + x);
        var rx = Math.Min(s - 1, x * s / W);
        var ry = Math.Min(s - 1, y * s / H);
        var ryf = Math.Min(s - 1, (H - 1 - y) * s / H);
        var a = region[(ry * s + rx) * 4 + 3] >= 128;
        var af = region[(ryf * s + rx) * 4 + 3] >= 128;
        same += a == has ? 1 : 0;
        flipped += af == has ? 1 : 0;
        total++;
      }
    }
    if (flipped <= same)
    {
      agree = (float)same / Math.Max(1, total);
      return false;
    }
    agree = (float)flipped / Math.Max(1, total);
    var row = new float[W * 3];
    for (var y = 0; y < H / 2; y++)
    {
      var a = y * W * 3;
      var b = (H - 1 - y) * W * 3;
      Array.Copy(P, a, row, 0, W * 3);
      Array.Copy(P, b, P, a, W * 3);
      Array.Copy(row, 0, P, b, W * 3);
    }
    return true;
  }

  // --- Disk cache (LOD0 maps are made in the Painter; battles only load the far-view models) ---

  static string Dir => Path.Combine(Plugin.Folder, "lods");

  internal static string PathFor(string model) => Path.Combine(Dir, Store.BaseName(model) + "_LOD0.pos");

  internal void Save(string model)
  {
    Directory.CreateDirectory(Dir);
    using var f = new BinaryWriter(File.Create(PathFor(model) + ".tmp"));
    f.Write(0x50465744); // "DWFP"
    f.Write(W);
    f.Write(H);
    foreach (var v in P)
    {
      f.Write((Half)v);
    }
    f.Close();
    File.Move(PathFor(model) + ".tmp", PathFor(model), true);
  }

  internal static PosMap? Load(string model)
  {
    var path = PathFor(model);
    if (!File.Exists(path))
    {
      return null;
    }
    try
    {
      using var f = new BinaryReader(File.OpenRead(path));
      if (f.ReadInt32() != 0x50465744)
      {
        return null;
      }
      var m = new PosMap { W = f.ReadInt32(), H = f.ReadInt32() };
      m.P = new float[m.W * m.H * 3];
      for (var i = 0; i < m.P.Length; i++)
      {
        m.P[i] = (float)f.ReadHalf();
      }
      m.Info = "loaded " + path;
      return m;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Freehand: position map " + path + " unreadable: " + e.Message);
      return null;
    }
  }
}

/// <summary>
/// The player's paint (made on the Painter's LOD0 model) redrawn in the layout of another level of detail: every texel
/// of the other model takes the paint of the nearest LOD0 surface point (3D grid search over the LOD0 position map).
/// Battles bake their units' LOD3 model assets, which have their own UV layout (seen 2026-12-09).
/// </summary>
internal static class LodMap
{
  internal const int MapW = 2048, MapH = 1024;
  static readonly Dictionary<string, PosMap?> Lod0 = new();
  static readonly Dictionary<string, (ModelPaint Source, int Revision, LodPaint Paint)> Derived = new();
  internal static string Last = "";

  /// <summary>Painter: makes and saves the LOD0 position map of a model on show if there is none yet.</summary>
  internal static string EnsureLod0(ArmyPainterModelBakerScope b, bool force = false)
  {
    var md = b._modelData;
    if (md == null)
    {
      return "no model data";
    }
    var name = md.name;
    if (!force && File.Exists(PosMap.PathFor(name)))
    {
      return name + ": position map on disk";
    }
    var sw = Stopwatch.StartNew();
    var m = PosMap.Render(md, b.Library, MapW, MapH, out var why);
    if (m == null)
    {
      return name + ": no position map: " + why;
    }
    m.Save(name);
    Lod0[Store.BaseName(name)] = m;
    Plugin.Logger.LogInfo($"Freehand: position map {m.Info}, saved in {sw.ElapsedMilliseconds} ms");
    return m.Info + $" ({sw.ElapsedMilliseconds} ms)";
  }

  static PosMap? Lod0Map(string modelName)
  {
    var key = Store.BaseName(modelName);
    if (!Lod0.TryGetValue(key, out var m))
    {
      m = PosMap.Load(modelName);
      Lod0[key] = m;
    }
    return m;
  }

  /// <summary>Battle bake of another LOD (inside RenderCallback): the paint in that model's layout, made once per
  /// model and paint revision.</summary>
  internal static LodPaint? For(ModelPaint mp, ArmyPainterModelBaker baker)
  {
    var md = baker._modelData;
    if (md == null)
    {
      return null;
    }
    var key = mp.Scheme + "|" + md.name;
    // The same paint object, unchanged (paint loaded again from disk is a new object).
    if (Derived.TryGetValue(key, out var d) && ReferenceEquals(d.Source, mp) && d.Revision == mp.Revision
      && d.Paint.Layers.All(l => l.Tex != null) && (d.Paint.PrimerShades is null || d.Paint.PrimerShades != null))
    {
      return d.Paint;
    }
    var sw = Stopwatch.StartNew();
    var lod0 = Lod0Map(mp.ModelName != "" ? mp.ModelName : md.name);
    if (lod0 == null)
    {
      Last = $"{md.name}: no LOD0 position map for {mp.ModelName} (open the unit in the Painter once)";
      Plugin.Logger.LogInfo("Freehand: " + Last);
      return null;
    }
    var src = PosMap.Render(md, baker.Library, MapW, MapH, out var why);
    if (src == null)
    {
      Last = $"{md.name}: no position map: {why}";
      Plugin.Logger.LogInfo("Freehand: " + Last);
      return null;
    }
    var t0 = sw.ElapsedMilliseconds;
    var map = Remap(src, lod0, out var stats);
    var t1 = sw.ElapsedMilliseconds;
    var lp = LodPaint.Derive(mp, map, lod0, src.W, src.H);
    if (Derived.TryGetValue(key, out var old))
    {
      foreach (var l in old.Paint.Layers)
      {
        Object.Destroy(l.Tex);
      }
      if (old.Paint.PrimerShades != null)
      {
        Object.Destroy(old.Paint.PrimerShades);
      }
    }
    Derived[key] = (mp, mp.Revision, lp);
    Last = $"{md.name} from {mp.ModelName}: {src.Info}; remap {stats}; {lp.Layers.Count} colours; {t0} ms map, {t1 - t0} ms remap, {sw.ElapsedMilliseconds - t1} ms paint";
    Plugin.Logger.LogInfo("Freehand: battle LOD " + Last);
    return lp;
  }

  /// <summary>For each texel of <paramref name="src"/> with a surface point, the index of the nearest texel of
  /// <paramref name="dst"/> (-1: none within reach).</summary>
  internal static int[] Remap(PosMap src, PosMap dst, out string stats)
  {
    // Grid over the destination's points.
    var min = new System.Numerics.Vector3(float.MaxValue);
    var max = new System.Numerics.Vector3(float.MinValue);
    var pts = new List<int>();
    for (var i = 0; i < dst.W * dst.H; i++)
    {
      if (!dst.Has(i))
      {
        continue;
      }
      var p = new System.Numerics.Vector3(dst.P[i * 3], dst.P[i * 3 + 1], dst.P[i * 3 + 2]);
      min = System.Numerics.Vector3.Min(min, p);
      max = System.Numerics.Vector3.Max(max, p);
      pts.Add(i);
    }
    var ext = max - min;
    var cell = MathF.Max(1e-4f, MathF.Max(ext.X, MathF.Max(ext.Y, ext.Z)) / 256f);
    long Key(int x, int y, int z) => ((long)(x + 1024) << 42) | ((long)(y + 1024) << 21) | (long)(z + 1024);
    (int, int, int) CellOf(float x, float y, float z) => ((int)MathF.Floor((x - min.X) / cell), (int)MathF.Floor((y - min.Y) / cell), (int)MathF.Floor((z - min.Z) / cell));
    var keys = new long[pts.Count];
    var idx = pts.ToArray();
    for (var k = 0; k < idx.Length; k++)
    {
      var i = idx[k];
      var (cx, cy, cz) = CellOf(dst.P[i * 3], dst.P[i * 3 + 1], dst.P[i * 3 + 2]);
      keys[k] = Key(cx, cy, cz);
    }
    Array.Sort(keys, idx);
    var cells = new Dictionary<long, (int Start, int Count)>();
    for (var k = 0; k < keys.Length;)
    {
      var e = k;
      while (e < keys.Length && keys[e] == keys[k])
      {
        e++;
      }
      cells[keys[k]] = (k, e - k);
      k = e;
    }
    var map = new int[src.W * src.H];
    int found = 0, missed = 0;
    double sum = 0;
    const int maxRing = 8;
    for (var t = 0; t < map.Length; t++)
    {
      map[t] = -1;
      if (!src.Has(t))
      {
        continue;
      }
      float x = src.P[t * 3], y = src.P[t * 3 + 1], z = src.P[t * 3 + 2];
      var (cx, cy, cz) = CellOf(x, y, z);
      var best = -1;
      var bestD = float.MaxValue;
      for (var r = 0; r <= maxRing; r++)
      {
        // Shell r: cells with max(|dx|,|dy|,|dz|) == r.
        for (var dx = -r; dx <= r; dx++)
        {
          for (var dy = -r; dy <= r; dy++)
          {
            for (var dz = -r; dz <= r; dz++)
            {
              if (Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz))) != r || !cells.TryGetValue(Key(cx + dx, cy + dy, cz + dz), out var c))
              {
                continue;
              }
              for (var k = c.Start; k < c.Start + c.Count; k++)
              {
                var i = idx[k];
                float ex = dst.P[i * 3] - x, ey = dst.P[i * 3 + 1] - y, ez = dst.P[i * 3 + 2] - z;
                var d2 = ex * ex + ey * ey + ez * ez;
                if (d2 < bestD)
                {
                  bestD = d2;
                  best = i;
                }
              }
            }
          }
        }
        // A point found in shell r can't be beaten by one beyond shell r + 1.
        if (best >= 0 && MathF.Sqrt(bestD) <= r * cell)
        {
          break;
        }
      }
      map[t] = best;
      if (best >= 0)
      {
        found++;
        sum += MathF.Sqrt(bestD);
      }
      else
      {
        missed++;
      }
    }
    // The same UV in both layouts: how far apart the surface points are (small when the layouts are the same).
    int both = 0, near = 0;
    double same = 0;
    if (src.W == dst.W && src.H == dst.H)
    {
      for (var t = 0; t < map.Length; t++)
      {
        if (!src.Has(t) || !dst.Has(t))
        {
          continue;
        }
        float ex = src.P[t * 3] - dst.P[t * 3], ey = src.P[t * 3 + 1] - dst.P[t * 3 + 1], ez = src.P[t * 3 + 2] - dst.P[t * 3 + 2];
        var dd = MathF.Sqrt(ex * ex + ey * ey + ez * ez);
        same += dd;
        both++;
        near += dd < 0.01f ? 1 : 0;
      }
    }
    stats = $"{found} texels matched (mean distance {(found > 0 ? sum / found * 1000 : 0):0.0} mm, cell {cell * 1000:0.0} mm), {missed} too far; same UV in both: {both} texels, mean {(both > 0 ? same / both * 1000 : 0):0} mm apart, {(both > 0 ? 100.0 * near / both : 0):0}% within 1 cm";
    return map;
  }
}

/// <summary>Paint redrawn in another LOD's layout: one texture per colour (white, coverage in alpha).</summary>
internal sealed class LodPaint
{
  public int W, H;
  public Color? Primer;
  public Texture2D? PrimerShades;
  public readonly List<Overlay.Coat> Layers = new();

  internal static unsafe LodPaint Derive(ModelPaint mp, int[] map, PosMap dst, int w, int h)
  {
    var lp = new LodPaint { W = w, H = h, Primer = Overlay.PrimerOf(mp.Primer, mp.PrimerKind) };
    var n = mp.Size;
    // Where each texel reads from in the paint masks.
    var from = new int[map.Length];
    for (var t = 0; t < map.Length; t++)
    {
      var d = map[t];
      if (d < 0)
      {
        from[t] = -1;
        continue;
      }
      var dx = d % dst.W;
      var dy = d / dst.W;
      var mx = Math.Min(n - 1, (int)((dx + 0.5f) * n / dst.W));
      var my = Math.Min(n - 1, (int)((dy + 0.5f) * n / dst.H));
      from[t] = my * n + mx;
    }
    var buf = new byte[w * h * 4];
    if (mp.Primer && mp.PrimerCov != null && mp.PrimerKind is "zenithal" or "slapchop")
    {
      var shades = new byte[w * h];
      for (var t = 0; t < from.Length; t++)
      {
        shades[t] = from[t] >= 0 ? mp.PrimerCov[from[t]] : (byte)0;
      }
      lp.PrimerShades = PrimerMap.Texture(null, shades, w, h);
    }
    foreach (var l in mp.Layers)
    {
      var any = false;
      fixed (byte* o = buf)
      {
        for (var t = 0; t < from.Length; t++)
        {
          var c = from[t] >= 0 ? l.Cov[from[t]] : (byte)0;
          o[t * 4] = 255;
          o[t * 4 + 1] = 255;
          o[t * 4 + 2] = 255;
          o[t * 4 + 3] = c;
          any |= c != 0;
        }
        if (!any)
        {
          continue;
        }
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true) { name = "DoW4Freehand_lod_" + l.Hex, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        tex.ignoreMipmapLimit = true;
        tex.LoadRawTextureData((IntPtr)o, buf.Length);
        tex.Apply(false, true);
        Keep.Asset(tex);
        lp.Layers.Add(new Overlay.Coat(tex, new Color(l.R / 255f, l.G / 255f, l.B / 255f, 1f), l.Metal, l.Kind, l.OnDecal, l.Smooth));
      }
    }
    return lp;
  }
}
