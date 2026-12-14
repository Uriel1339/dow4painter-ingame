using KingArt.Dow.ArmyPainter;
using UnityEngine;
using Object = UnityEngine.Object;
using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.Freehand;

/// <summary>
/// Zenithal and slapchop primer: how bright the primer is on every texel. Zenithal is sprayed black all over, then grey
/// from the side (about 45 degrees) and white from straight above, so surfaces facing up come out white, sides grey,
/// undersides black, and recesses stay darker. Slapchop adds a white drybrush on the raised edges. The light direction
/// comes from the posed model's normals (world up), rasterised into the model's UV layout once when the primer is
/// chosen; recesses and edges from the model's own effect mask (ModelMaps).
/// </summary>
internal static class PrimerMap
{
  static float S(float lo, float hi, float v)
  {
    var t = Math.Clamp((v - lo) / (hi - lo), 0f, 1f);
    return t * t * (3 - 2 * t);
  }

  internal static string Make(ModelPaint mp, ArmyPainterModelBakerScope b, bool slapchop)
  {
    if (Mesh3D.Build() == 0)
    {
      return "no model meshes";
    }
    var n = mp.Size;
    var up = new float[n * n];
    var has = new bool[n * n];
    var tris = 0;
    foreach (var p in Mesh3D.Current)
    {
      if (p.AnyBaker == null || p.AnyBaker.Pointer != b.Pointer)
      {
        continue;
      }
      // Vertex normals: the faces around each vertex (UV seams split vertices, which is fine here).
      var vn = new V3[p.V.Length];
      for (var i = 0; i < p.Tri.Length; i += 3)
      {
        var fn = V3.Cross(p.V[p.Tri[i + 1]] - p.V[p.Tri[i]], p.V[p.Tri[i + 2]] - p.V[p.Tri[i]]);
        vn[p.Tri[i]] += fn;
        vn[p.Tri[i + 1]] += fn;
        vn[p.Tri[i + 2]] += fn;
      }
      for (var i = 0; i < vn.Length; i++)
      {
        var l = vn[i].Length();
        vn[i] = l > 1e-12f ? vn[i] / l : V3.UnitY;
      }
      for (var i = 0; i < p.Tri.Length; i += 3)
      {
        int ia = p.Tri[i], ib = p.Tri[i + 1], ic = p.Tri[i + 2];
        Raster(p.Uv0[ia] * n, p.Uv0[ib] * n, p.Uv0[ic] * n, vn[ia].Y, vn[ib].Y, vn[ic].Y, n, up, has);
        tris++;
      }
    }
    var maps = mp.Maps ??= ModelMaps.For(b, n);
    var cov = new byte[n * n];
    var lit = 0;
    for (var t = 0; t < cov.Length; t++)
    {
      if (!has[t])
      {
        continue;
      }
      var ny = up[t];
      // Black underneath, grey on the sides (from about 45 degrees), white from straight above.
      var v = 0.04f + 0.4f * S(-0.35f, 0.2f, ny) + 0.46f * S(0.45f, 0.9f, ny);
      if (maps != null)
      {
        // Recesses keep more of the black; slapchop's drybrush catches the raised edges.
        v *= 1f - 0.55f * maps.Cavity[t] / 255f;
        if (slapchop)
        {
          v = MathF.Max(v, S(0.25f, 0.55f, maps.Edge[t] / 255f));
        }
      }
      // v is the brightness as seen (sRGB); the white coat blends in linear space, so its coverage is v made linear
      // relative to the white it is drawn with (0.9).
      v = Math.Clamp(v, 0f, 0.9f);
      cov[t] = (byte)(Math.Clamp(Mathf.GammaToLinearSpace(v) / Mathf.GammaToLinearSpace(0.9f), 0f, 1f) * 255 + 0.5f);
      lit++;
    }
    mp.PrimerCov = cov;
    mp.PrimerDirty = true;
    return $"{(slapchop ? "slapchop" : "zenithal")} shades from {tris} triangles on {lit} texels";
  }

  /// <summary>Dust and pigment: strongest at the bottom of the posed model (its lowest third), more on surfaces facing
  /// up and in recesses. Written into the model's maps once.</summary>
  internal static string Low(ModelMaps maps, ArmyPainterModelBaker b)
  {
    if (Mesh3D.Build() == 0)
    {
      return "no model meshes";
    }
    var n = maps.Size;
    var up = new float[n * n];
    var height = new float[n * n];
    var has = new bool[n * n];
    float minY = float.MaxValue, maxY = float.MinValue;
    foreach (var p in Mesh3D.Current)
    {
      if (p.AnyBaker == null || p.AnyBaker.Pointer != b.Pointer)
      {
        continue;
      }
      minY = MathF.Min(minY, p.Min.Y);
      maxY = MathF.Max(maxY, p.Max.Y);
    }
    if (maxY <= minY)
    {
      return "no height";
    }
    foreach (var p in Mesh3D.Current)
    {
      if (p.AnyBaker == null || p.AnyBaker.Pointer != b.Pointer)
      {
        continue;
      }
      var vn = Normals(p);
      for (var i = 0; i < p.Tri.Length; i += 3)
      {
        int ia = p.Tri[i], ib = p.Tri[i + 1], ic = p.Tri[i + 2];
        Raster(p.Uv0[ia] * n, p.Uv0[ib] * n, p.Uv0[ic] * n, vn[ia].Y, vn[ib].Y, vn[ic].Y, n, up, has);
        Raster(p.Uv0[ia] * n, p.Uv0[ib] * n, p.Uv0[ic] * n, (p.V[ia].Y - minY) / (maxY - minY), (p.V[ib].Y - minY) / (maxY - minY), (p.V[ic].Y - minY) / (maxY - minY), n, height, has);
      }
    }
    var low = new byte[n * n];
    var lit = 0;
    for (var t = 0; t < low.Length; t++)
    {
      if (!has[t])
      {
        continue;
      }
      var v = S(0.4f, 0.0f, height[t]) * (0.35f + 0.65f * S(-0.3f, 0.5f, up[t]));
      v = MathF.Max(v, S(0.5f, 0.1f, height[t]) * maps.Cavity[t] / 255f);
      low[t] = (byte)(Math.Clamp(v, 0f, 1f) * 255 + 0.5f);
      lit += low[t] > 40 ? 1 : 0;
    }
    maps.Low = low;
    return $"dust map: {lit} texels low on the model (height {minY:0.00} .. {maxY:0.00})";
  }

  static V3[] Normals(Part p)
  {
    var vn = new V3[p.V.Length];
    for (var i = 0; i < p.Tri.Length; i += 3)
    {
      var fn = V3.Cross(p.V[p.Tri[i + 1]] - p.V[p.Tri[i]], p.V[p.Tri[i + 2]] - p.V[p.Tri[i]]);
      vn[p.Tri[i]] += fn;
      vn[p.Tri[i + 1]] += fn;
      vn[p.Tri[i + 2]] += fn;
    }
    for (var i = 0; i < vn.Length; i++)
    {
      var l = vn[i].Length();
      vn[i] = l > 1e-12f ? vn[i] / l : V3.UnitY;
    }
    return vn;
  }

  /// <summary>Writes an interpolated per-vertex value into every texel of a UV triangle (texel units), with a 0.7 texel
  /// margin so bilinear sampling at island borders stays inside.</summary>
  static void Raster(V2 a, V2 b, V2 c, float ya, float yb, float yc, int n, float[] up, bool[] has)
  {
    var f1 = b - a;
    var f2 = c - a;
    var det = f1.X * f2.Y - f1.Y * f2.X;
    if (MathF.Abs(det) < 1e-6f)
    {
      return;
    }
    var x0 = (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)) - 1);
    var x1 = (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X)) + 1);
    var y0 = (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - 1);
    var y1 = (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) + 1);
    if ((long)(x1 - x0) * (y1 - y0) > 4_000_000)
    {
      return;
    }
    var area = MathF.Abs(det);
    var len0 = (c - b).Length();
    var len1 = f2.Length();
    var len2 = f1.Length();
    var inv = 1f / det;
    for (var y = y0; y <= y1; y++)
    {
      for (var x = x0; x <= x1; x++)
      {
        var qx = x + 0.5f - a.X;
        var qy = y + 0.5f - a.Y;
        var s = (qx * f2.Y - qy * f2.X) * inv;
        var t = (f1.X * qy - f1.Y * qx) * inv;
        var w0 = 1 - s - t;
        if (w0 * area < -0.7f * len0 || s * area < -0.7f * len1 || t * area < -0.7f * len2)
        {
          continue;
        }
        var tx = ((x % n) + n) % n;
        var ty = ((y % n) + n) % n;
        var i = ty * n + tx;
        up[i] = Math.Clamp(w0, 0, 1) * ya + Math.Clamp(s, 0, 1) * yb + Math.Clamp(t, 0, 1) * yc;
        has[i] = true;
      }
    }
  }

  /// <summary>Brightness as a texture the overlay draws: white, the brightness in alpha.</summary>
  internal static unsafe Texture2D Texture(Texture2D? reuse, byte[] cov, int w, int h)
  {
    var tex = reuse != null && !reuse.WasCollected && reuse.width == w && reuse.height == h ? reuse
      : new Texture2D(w, h, TextureFormat.RGBA32, false, true) { name = "DoW4Freehand_primer", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
    tex.ignoreMipmapLimit = true;
    Keep.Asset(tex);
    var buf = new byte[w * h * 4];
    fixed (byte* o = buf)
    {
      for (var i = 0; i < w * h; i++)
      {
        o[i * 4] = 255;
        o[i * 4 + 1] = 255;
        o[i * 4 + 2] = 255;
        o[i * 4 + 3] = cov[i];
      }
      tex.LoadRawTextureData((IntPtr)o, buf.Length);
    }
    tex.Apply(false, false);
    return tex;
  }
}
