using UnityEngine;
using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.Freehand;

/// <summary>The Stencil tool's paint: stamps (screen coverage, as the Text tool's letters) and Fill with pattern.</summary>
internal static partial class Brush
{
  /// <summary>Stencil stamps (one, or a row) onto the surface under them, as one stroke with the brush's colour and
  /// technique (masks, stipple, opacity; full flow), eraser and Protect, in the panel's zone (whole unit, the part or
  /// colour zone under the first stamp's middle). One undo step.</summary>
  internal static string StampStencil(List<ScreenMask> masks, TextTool.TextZone zone, string what, Vector2? click = null)
  {
    if (Stroking)
    {
      return LastStamp = "stencil: a stroke is under way";
    }
    if (masks.Count == 0)
    {
      return LastStamp = "stencil: nothing to stamp";
    }
    Resized.Clear();
    if (!BeginStroke(false, true, zone))
    {
      return LastStamp = "stencil: " + LastStamp;
    }
    try
    {
      var m = masks[0];
      var at = click ?? new Vector2(m.X0 + m.W / 2f, m.Y0 + m.H / 2f);
      return LastStamp = StampMasks(at, masks, "stencil " + what);
    }
    finally
    {
      EndStroke();
    }
  }

  /// <summary>
  /// Fill with pattern: the zone under the click (whole unit or Armoury piece, the part, or its colour zone) painted with
  /// a pattern in the brush's colour and a second colour (none: the paint under shows between), as one undo step. The
  /// pattern lies flat as seen from the camera (box: also from its sides and above, each surface taking the view it
  /// faces most), with its squares <paramref name="cell"/> world units a side, turned by <paramref name="angle"/>
  /// degrees and shifted by (offX, offY) cells, its origin where the click lands. Every texel of the zone takes it at
  /// its own surface point, so the squares stay even where the texture's layout is stretched; the far side of a part
  /// gets the pattern projected through. Colour, technique, metal, sheen, opacity, eraser and Protect as the brush.
  /// </summary>
  internal static string FillPattern(Vector2 at, PatternKind kind, float cell, float angle, float offX, float offY, Color32? second, string secondName, bool secondMetal, TextTool.TextZone zone, bool box)
  {
    if (Stroking)
    {
      return LastStamp = "pattern: a stroke is under way";
    }
    if (!EditGuard.MayPaint(out var why))
    {
      return LastStamp = "pattern: " + why;
    }
    if (Game.SchemeId == "" || Mesh3D.Build() == 0 || Game.Cam is not { } cam)
    {
      return LastStamp = "pattern: no model";
    }
    var watch = System.Diagnostics.Stopwatch.StartNew();
    // What is under the click: on the Armoury piece picked for painting alone while there is one (as Fill).
    var picked = PickedPiece();
    Mesh3D.Only = picked != null ? p => p.Piece == picked : null;
    var first = HitAt(at, out _);
    Mesh3D.Only = null;
    if (first == null && picked != null)
    {
      first = HitAt(at, out _);
      if (first == null)
      {
        return LastStamp = $"pattern: only the Armoury piece {picked} takes paint; click it";
      }
      _released = picked;
      Note = LetGoNote(picked);
      Plugin.Logger.LogInfo("Freehand: " + Note);
    }
    if (first is not { } h)
    {
      return LastStamp = $"pattern: nothing under the cursor at {at.x:0},{at.y:0}";
    }
    if (h.Part.AnyBaker == null || h.Part.Key == "")
    {
      return LastStamp = "pattern: the Armoury piece isn't painted by the Painter yet (no bake of it seen)";
    }
    ushort? centre = null;
    if (zone != TextTool.TextZone.Unit)
    {
      centre = KeyAt(h);
      if (centre == null)
      {
        return LastStamp = "pattern: no part there";
      }
    }
    bool InZone(ushort k) => k != ushort.MaxValue && (centre is not { } c || (zone == TextTool.TextZone.Colour ? k == c : k / 32 == c / 32));
    var piece = h.Part.Piece;
    // The unit's meshes (or the piece's); for a part or colour zone only those of the model clicked.
    var meshes = Mesh3D.Current.Where(p => p.Piece == piece && p.Key != "" && p.AnyBaker != null && (zone == TextTool.TextZone.Unit || p.Key == h.Part.Key)).ToList();

    // The pattern's axes: the camera's right and up (flat), turned by the angle; box adds forward for the sides and top.
    var t = cam.transform;
    var right = V3.Normalize(new V3(t.right.x, t.right.y, t.right.z));
    var up = V3.Normalize(new V3(t.up.x, t.up.y, t.up.z));
    var fwd = V3.Normalize(new V3(t.forward.x, t.forward.y, t.forward.z));
    var a = angle * MathF.PI / 180f;
    float ca = MathF.Cos(a), sa = MathF.Sin(a);
    (V3 X, V3 Y) Turned(V3 ax, V3 ay) => (ax * ca + ay * sa, -ax * sa + ay * ca);
    var planes = new[] { Turned(right, up), Turned(fwd, up), Turned(right, fwd) };
    var origin = h.Pos;
    var inv = 1f / MathF.Max(1e-4f, cell);

    var style = MakeStyle();
    style.Flow = 1;
    style.Parts = null;
    var protect = style.Protect;
    style.Protect = false;
    // Per model: the pattern per texel of the zone (0: not in it; else 1 + the first colour's share 0..255, plus 256 for
    // a texel whose centre lies in a triangle rather than at its rim, which wins where triangles meet).
    var work = new Dictionary<ModelPaint, ushort[]>();
    var order = new List<ModelPaint>();
    foreach (var p in meshes)
    {
      var baker = p.AnyBaker!;
      var md = baker._modelData;
      if (md == null)
      {
        continue;
      }
      var mp = Store.Get(Game.SchemeId, p.Key, true);
      if (mp == null || mp.Current != null)
      {
        continue;
      }
      if (mp.ModelName == "")
      {
        mp.ModelName = md.name ?? "";
        mp.VertexCount = baker.Mesh?.vertexCount ?? 0;
      }
      var maps = mp.Maps ??= ModelMaps.For(p.Key, md, mp.Size);
      if (maps == null)
      {
        continue;
      }
      if (style.Mask == MaskKind.Low && maps.Low.Length == 0)
      {
        LastLow = PrimerMap.Low(maps, baker);
      }
      if (!work.TryGetValue(mp, out var wt))
      {
        work[mp] = wt = new ushort[mp.Size * mp.Size];
        order.Add(mp);
      }
      PatternTexels(p, mp.Size, maps, wt, InZone, kind, origin, planes, box ? fwd : (V3?)null, right, up, inv, offX, offY);
    }
    var laid = watch.Elapsed.TotalMilliseconds;

    // The colours: the brush's (eraser: none, the pattern is erased) and the second.
    Color32? colourA = Eraser ? null : Color;
    var colourB = Eraser ? null : second;
    var same = colourA is { } ca1 && colourB is { } cb1 && ca1.r == cb1.r && ca1.g == cb1.g && ca1.b == cb1.b && Metal == secondMetal;
    var undo = new List<Store.UndoPart>();
    int texels = 0, models = 0, kept = 0;
    ModelPaint.Dab++;
    foreach (var mp in order)
    {
      var wt = work[mp];
      var size2 = wt.Length;
      int ia = colourA is { } ac ? LayerOf(mp, ac, Metal, style) : -1;
      int ib = colourB is { } bc ? LayerOf(mp, bc, secondMetal, style) : -1;
      // Protect: texels with paint of another colour stay as they are.
      bool[]? keep = null;
      if (protect)
      {
        keep = new bool[size2];
        for (var k = 0; k < mp.Layers.Count; k++)
        {
          if (k == ia || k == ib)
          {
            continue;
          }
          var cov = mp.Layers[k].Cov;
          for (var i = 0; i < size2; i++)
          {
            if (wt[i] != 0 && cov[i] > 40 && !keep[i])
            {
              keep[i] = true;
              kept++;
            }
          }
        }
      }
      // Two colours: the one whose layer lies lower takes the whole zone first, the upper one its share of the pattern
      // over it, so their edges blend into each other and nothing of the scheme shows between.
      var passes = new List<(Color32? Colour, bool Metal, string Name, bool Full, bool Invert)>();
      if (colourB == null || same)
      {
        passes.Add((colourA, Metal, ColorName, same, false));
      }
      else
      {
        var bLower = style.Kind != LayerKind.Paint || (ia < 0 && ib < 0) || (ib >= 0 && (ia < 0 || ib < ia));
        if (bLower)
        {
          passes.Add((colourB, secondMetal, secondName, true, false));
          passes.Add((colourA, Metal, ColorName, false, false));
        }
        else
        {
          passes.Add((colourA, Metal, ColorName, true, false));
          passes.Add((colourB, secondMetal, secondName, false, true));
        }
      }
      Store.UndoPart? firstUndo = null;
      var n = 0;
      foreach (var (colour, metal, name, full, invert) in passes)
      {
        var st = style.Copy();
        st.ColourName = name;
        mp.Begin(colour, st, metal);
        for (var i = 0; i < size2; i++)
        {
          var v = wt[i];
          if (v == 0 || (keep != null && keep[i]))
          {
            continue;
          }
          var w = (v - 1) & 255;
          var weight = full ? 255 : invert ? 255 - w : w;
          if (weight == 0)
          {
            continue;
          }
          mp.Touch(i, (byte)weight);
          n++;
        }
        var u = mp.End();
        firstUndo ??= u;
      }
      if (firstUndo != null)
      {
        undo.Add(firstUndo);
      }
      texels += wt.Count(v => v != 0);
      models++;
      mp.MarkDirty();
      if (Plugin.Cfg.AutoSave.Value)
      {
        Store.Save(mp);
      }
    }
    Store.PushUndo(undo);
    if (piece != null)
    {
      PieceDabbed = piece;
    }
    if (!BakeHook.Show)
    {
      BakeHook.Show = true;
    }
    RequestBake();
    var where = zone == TextTool.TextZone.Unit ? piece != null ? "the Armoury piece" : "the whole unit" : zone == TextTool.TextZone.Part ? $"part {centre!.Value / 32}" : $"colour zone {centre!.Value / 32}:{centre.Value % 32}";
    var colours = Eraser ? "eraser" : colourB == null ? $"{ColorName} (second: none)" : $"{ColorName} and {secondName}";
    return LastStamp = texels == 0
      ? $"pattern: no texel of {where} found ({meshes.Count} mesh(es))"
      : $"pattern {Shapes.PatternName(kind)} {cell * 100:0.##} cm on {where} of {h.Part.Name}: {texels} texels on {models} model(s), {colours}, {Preset}, laid {(box ? "box" : "flat")}{(kept > 0 ? $", {kept} kept by Protect" : "")} (pattern {laid:0} ms)";
  }

  /// <summary>The paint layer a colour would go into, as ModelPaint.FindOrAdd picks it for paint (-1: a new layer on
  /// top; tints and varnish always count as new).</summary>
  static int LayerOf(ModelPaint mp, Color32 c, bool metal, StrokeStyle st) =>
    st.Kind != LayerKind.Paint ? -1 : mp.Layers.FindIndex(l => l.Kind == LayerKind.Paint && !l.OnDecal && l.R == c.r && l.G == c.g && l.B == c.b && l.Metal == metal && MathF.Abs(l.Smooth - st.Smooth) < 0.01f);

  /// <summary>The pattern on every texel of one mesh that lies in the zone: each triangle's texels (up to 0.7 texel
  /// outside it, as a dab) at their surface point, projected on the pattern's plane.</summary>
  static void PatternTexels(Part p, int size, ModelMaps maps, ushort[] wt, Func<ushort, bool> inZone, PatternKind kind, V3 origin, (V3 X, V3 Y)[] planes, V3? fwdForBox, V3 right, V3 up, float inv, float offX, float offY)
  {
    var v = p.V;
    var uv = p.Uv;
    var tri = p.Tri;
    if (maps.Size != size)
    {
      return;
    }
    for (var i = 0; i + 2 < tri.Length; i += 3)
    {
      var a = v[tri[i]];
      var e1 = v[tri[i + 1]] - a;
      var e2 = v[tri[i + 2]] - a;
      var nrm = V3.Cross(e1, e2);
      var nl = nrm.Length();
      if (nl < 1e-12f)
      {
        continue;
      }
      var ua = uv[tri[i]] * size;
      var f1 = uv[tri[i + 1]] * size - ua;
      var f2 = uv[tri[i + 2]] * size - ua;
      var detF = f1.X * f2.Y - f1.Y * f2.X;
      if (MathF.Abs(detF) < 1e-6f)
      {
        continue;
      }
      var ub = ua + f1;
      var uc = ua + f2;
      var x0 = (int)MathF.Floor(MathF.Min(ua.X, MathF.Min(ub.X, uc.X))) - 1;
      var x1 = (int)MathF.Ceiling(MathF.Max(ua.X, MathF.Max(ub.X, uc.X))) + 1;
      var y0 = (int)MathF.Floor(MathF.Min(ua.Y, MathF.Min(ub.Y, uc.Y))) - 1;
      var y1 = (int)MathF.Ceiling(MathF.Max(ua.Y, MathF.Max(ub.Y, uc.Y))) + 1;
      if ((long)(x1 - x0) * (y1 - y0) > 4_000_000)
      {
        continue;
      }
      // The plane this triangle takes the pattern from.
      var plane = planes[0];
      if (fwdForBox is { } fwd)
      {
        float onF = MathF.Abs(V3.Dot(nrm, fwd)), onR = MathF.Abs(V3.Dot(nrm, right)), onU = MathF.Abs(V3.Dot(nrm, up));
        plane = onF >= onR && onF >= onU ? planes[0] : onR >= onU ? planes[1] : planes[2];
      }
      // The pattern's coordinates (in cells) are linear over the triangle: at its first corner, and per unit of s and t.
      var rel = a - origin;
      float px0 = V3.Dot(rel, plane.X) * inv + offX, py0 = V3.Dot(rel, plane.Y) * inv + offY;
      float pxs = V3.Dot(e1, plane.X) * inv, pxt = V3.Dot(e2, plane.X) * inv;
      float pys = V3.Dot(e1, plane.Y) * inv, pyt = V3.Dot(e2, plane.Y) * inv;
      // A texel's size in cells (the surface's world size per texel; seen at a slant on the plane it is smaller still,
      // which only sharpens the edges a little).
      var fw = MathF.Sqrt(nl / MathF.Abs(detF)) * inv;
      var area = MathF.Abs(detF);
      var len0 = (uc - ub).Length();
      var len1 = f2.Length();
      var len2 = f1.Length();
      var invF = 1f / detF;
      for (var y = y0; y <= y1; y++)
      {
        for (var x = x0; x <= x1; x++)
        {
          var tx = Mesh3D.Texel(x, size, p.ClampU);
          var ty = Mesh3D.Texel(y, size, p.ClampV);
          var idx = ty * size + tx;
          if (!inZone(maps.Part[idx]))
          {
            continue;
          }
          var qx = x + 0.5f - ua.X;
          var qy = y + 0.5f - ua.Y;
          var s = (qx * f2.Y - qy * f2.X) * invF;
          var t = (f1.X * qy - f1.Y * qx) * invF;
          var w0 = 1 - s - t;
          if (w0 * area < -0.7f * len0 || s * area < -0.7f * len1 || t * area < -0.7f * len2)
          {
            continue;
          }
          var inside = s >= 0 && t >= 0 && w0 >= 0;
          var was = wt[idx];
          if (was != 0 && (was > 256 || !inside))
          {
            continue;
          }
          var sc = MathF.Max(0, s);
          var tc = MathF.Max(0, t);
          var sum = sc + tc;
          if (sum > 1)
          {
            sc /= sum;
            tc /= sum;
          }
          var c = Shapes.Pattern(kind, px0 + pxs * sc + pxt * tc, py0 + pys * sc + pyt * tc, fw);
          wt[idx] = (ushort)(1 + (int)(Math.Clamp(c, 0f, 1f) * 255 + 0.5f) + (inside ? 256 : 0));
        }
      }
    }
  }

  // --- Repeat: a shape run around or along the part clicked ---

  /// <summary>The clicked part's own surface for Repeat (the colour zone's triangles in the Colour zone, else the body
  /// part's), as a part of its own that StampMask can be given; its main axes from the spread of its surface.</summary>
  sealed class PartShape
  {
    public Part Surface = null!;
    public V3 Centre;
    /// <summary>The axes, longest spread first.</summary>
    public V3[] Axis = new V3[3];
    public float[] Spread = new float[3];
    /// <summary>Triangle centres and areas (for the circle fit).</summary>
    public V3[] Mid = Array.Empty<V3>();
    public float[] Area = Array.Empty<float>();
  }

  static PartShape? ShapeOf(Hit h, TextTool.TextZone zone, out string why)
  {
    why = "";
    var p = h.Part;
    var md = p.AnyBaker?._modelData;
    if (string.IsNullOrEmpty(p.Key) || md == null)
    {
      why = "no part map there";
      return null;
    }
    var maps = Store.Get(Game.SchemeId, p.Key, false)?.Maps ?? ModelMaps.Cached(p.Key) ?? ModelMaps.For(p.Key, md, Plugin.PaintSize);
    if (maps == null || PartAt(h, maps) is not { } key)
    {
      why = "no part there";
      return null;
    }
    var uvs = p.Uv0.Length == p.V.Length ? p.Uv0 : p.Uv;
    var size = maps.Size;
    ushort KeyOf(V2 uv)
    {
      int x = (int)((uv.X - MathF.Floor(uv.X)) * size), y = (int)((uv.Y - MathF.Floor(uv.Y)) * size);
      return maps.Part[Math.Clamp(y, 0, size - 1) * size + Math.Clamp(x, 0, size - 1)];
    }
    bool Match(ushort k) => k != ushort.MaxValue && (zone == TextTool.TextZone.Colour ? k == key : k / 32 == key / 32);
    var tris = new List<int>();
    var mids = new List<V3>();
    var areas = new List<float>();
    var min = new V3(float.MaxValue);
    var max = new V3(float.MinValue);
    var v = p.V;
    var tri = p.Tri;
    for (var i = 0; i + 2 < tri.Length; i += 3)
    {
      int a = tri[i], b = tri[i + 1], c = tri[i + 2];
      var k = KeyOf((uvs[a] + uvs[b] + uvs[c]) / 3f);
      if (k == ushort.MaxValue)
      {
        k = KeyOf(uvs[a]);
      }
      if (!Match(k))
      {
        continue;
      }
      tris.Add(a);
      tris.Add(b);
      tris.Add(c);
      mids.Add((v[a] + v[b] + v[c]) / 3f);
      areas.Add(V3.Cross(v[b] - v[a], v[c] - v[a]).Length() / 2f);
      min = V3.Min(min, V3.Min(v[a], V3.Min(v[b], v[c])));
      max = V3.Max(max, V3.Max(v[a], V3.Max(v[b], v[c])));
    }
    if (tris.Count < 9)
    {
      why = "the part there is too small to go around";
      return null;
    }
    var shape = new PartShape
    {
      Surface = new Part
      {
        Name = p.Name, RendererId = p.RendererId, V = p.V, Uv = p.Uv, Uv0 = p.Uv0, Tri = tris.ToArray(), Min = min, Max = max,
        Baker = p.Baker, Helmet = p.Helmet, Piece = p.Piece, Key = p.Key, Skinned = p.Skinned,
      },
      Mid = mids.ToArray(),
      Area = areas.ToArray(),
    };
    // The spread (area-weighted covariance of the triangle centres) and its axes.
    double total = 0;
    var centre = V3.Zero;
    for (var i = 0; i < shape.Mid.Length; i++)
    {
      total += shape.Area[i];
      centre += shape.Mid[i] * shape.Area[i];
    }
    centre /= (float)Math.Max(total, 1e-12);
    var cov = new double[3, 3];
    for (var i = 0; i < shape.Mid.Length; i++)
    {
      var d = shape.Mid[i] - centre;
      var e = new double[] { d.X, d.Y, d.Z };
      for (var r = 0; r < 3; r++)
      {
        for (var c = 0; c < 3; c++)
        {
          cov[r, c] += shape.Area[i] * e[r] * e[c];
        }
      }
    }
    var (vals, vecs) = Eigen3(cov);
    shape.Centre = centre;
    for (var i = 0; i < 3; i++)
    {
      shape.Spread[i] = (float)Math.Sqrt(Math.Max(0, vals[i] / Math.Max(total, 1e-12)));
      shape.Axis[i] = V3.Normalize(new V3((float)vecs[0, i], (float)vecs[1, i], (float)vecs[2, i]));
    }
    return shape;
  }

  /// <summary>Eigenvalues (largest first) and eigenvectors (columns) of a symmetric 3x3 matrix (Jacobi).</summary>
  static (double[] Values, double[,] Vectors) Eigen3(double[,] m)
  {
    var a = (double[,])m.Clone();
    var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
    for (var sweep = 0; sweep < 50; sweep++)
    {
      var off = Math.Abs(a[0, 1]) + Math.Abs(a[0, 2]) + Math.Abs(a[1, 2]);
      if (off < 1e-18)
      {
        break;
      }
      for (var p = 0; p < 2; p++)
      {
        for (var q = p + 1; q < 3; q++)
        {
          if (Math.Abs(a[p, q]) < 1e-30)
          {
            continue;
          }
          var theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
          var t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
          var c = 1 / Math.Sqrt(t * t + 1);
          var s = t * c;
          for (var k = 0; k < 3; k++)
          {
            var akp = a[k, p];
            var akq = a[k, q];
            a[k, p] = c * akp - s * akq;
            a[k, q] = s * akp + c * akq;
          }
          for (var k = 0; k < 3; k++)
          {
            var apk = a[p, k];
            var aqk = a[q, k];
            a[p, k] = c * apk - s * aqk;
            a[q, k] = s * apk + c * aqk;
          }
          for (var k = 0; k < 3; k++)
          {
            var vkp = v[k, p];
            var vkq = v[k, q];
            v[k, p] = c * vkp - s * vkq;
            v[k, q] = s * vkp + c * vkq;
          }
        }
      }
    }
    var order = new[] { 0, 1, 2 }.OrderByDescending(i => a[i, i]).ToArray();
    var values = order.Select(i => a[i, i]).ToArray();
    var vectors = new double[3, 3];
    for (var c = 0; c < 3; c++)
    {
      for (var r = 0; r < 3; r++)
      {
        vectors[r, c] = v[r, order[c]];
      }
    }
    return (values, vectors);
  }

  /// <summary>The nearest point where a ray meets the part's surface, or null.</summary>
  static V3? RayOnto(Part p, V3 o, V3 d)
  {
    var best = float.MaxValue;
    var v = p.V;
    var tri = p.Tri;
    for (var i = 0; i + 2 < tri.Length; i += 3)
    {
      var a = v[tri[i]];
      var e1 = v[tri[i + 1]] - a;
      var e2 = v[tri[i + 2]] - a;
      var pv = V3.Cross(d, e2);
      var det = V3.Dot(e1, pv);
      if (MathF.Abs(det) < 1e-12f)
      {
        continue;
      }
      var inv = 1f / det;
      var tv = o - a;
      var u = V3.Dot(tv, pv) * inv;
      if (u < 0 || u > 1)
      {
        continue;
      }
      var qv = V3.Cross(tv, e1);
      var w = V3.Dot(d, qv) * inv;
      if (w < 0 || u + w > 1)
      {
        continue;
      }
      var t = V3.Dot(e2, qv) * inv;
      if (t > 1e-5f && t < best)
      {
        best = t;
      }
    }
    return best < float.MaxValue ? o + d * best : null;
  }

  /// <summary>A camera of our own (Repeat's stamps round the back of a part): at a point, looking one way, its screen
  /// <paramref name="px"/> pixels square with <paramref name="wpp"/> world units per pixel at <paramref name="dist"/>.</summary>
  static CamView ViewFrom(V3 pos, V3 fwd, V3 up, float wpp, float dist, int px)
  {
    fwd = V3.Normalize(fwd);
    var right = V3.Normalize(V3.Cross(up, fwd));
    up = V3.Cross(fwd, right);
    var tanHalf = wpp * px / (2f * dist);
    var k = 1f / tanHalf;
    var view = new CamView { X = 0, Y = 0, Width = px, Height = px, Pos = pos, Fwd = fwd, PixelAt1 = 2f * tanHalf / px };
    var m = view.M;
    m[0] = right.X * k;
    m[1] = right.Y * k;
    m[2] = right.Z * k;
    m[3] = -V3.Dot(right, pos) * k;
    m[4] = up.X * k;
    m[5] = up.Y * k;
    m[6] = up.Z * k;
    m[7] = -V3.Dot(up, pos) * k;
    m[12] = fwd.X;
    m[13] = fwd.Y;
    m[14] = fwd.Z;
    m[15] = -V3.Dot(fwd, pos);
    view.Ray = (x, y) => (pos, V3.Normalize(fwd + right * ((x / px * 2f - 1f) * tanHalf) + up * ((y / px * 2f - 1f) * tanHalf)));
    return view;
  }

  /// <summary>
  /// Which way Repeat goes round a part, from the spread of its surface (centre, axes longest first, spreads, triangle
  /// centres and areas) and the click (point, surface normal): clicked on the face of a flat part (a pad's face, a rim)
  /// a ring round its thinnest axis on that face, unless the part curves one way only like a tube (a greave's front
  /// plate), then round the tube's axis; clicked on a side, round the axis across the click that a circle fits best
  /// (the thinnest first: a pad's or a belt's side). The middle is a least-squares circle (Kasa) through the triangle
  /// centres near the click's height: a greave's front plate is part of a tube whose middle lies behind it.
  /// </summary>
  internal static (V3 Axis, V3 Middle, bool OnFace, string How) RingAxis(V3 centre, V3[] axes, float[] spread, V3[] mids, float[] areas, V3 click, V3 normal, float tall)
  {
    var extent = MathF.Max(spread[0] * 3.5f, 1e-3f);
    (V3 Axis, V3 Middle, float Radius, float Error, bool Ok) Fit(V3 ax, bool band)
    {
      var q1 = MathF.Abs(ax.X) < 0.9f ? V3.Normalize(V3.Cross(ax, V3.UnitX)) : V3.Normalize(V3.Cross(ax, V3.UnitY));
      var q2 = V3.Cross(ax, q1);
      var t0 = V3.Dot(click - centre, ax);
      var half = MathF.Max(tall * 0.75f, spread[0] * 0.25f);
      bool In(V3 d) => !band || MathF.Abs(V3.Dot(d, ax) - t0) <= half;
      double sw = 0, sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0, sxz = 0, syz = 0, sz = 0;
      var used = 0;
      for (var i = 0; i < mids.Length; i++)
      {
        var d = mids[i] - centre;
        if (!In(d))
        {
          continue;
        }
        double x = V3.Dot(d, q1), y = V3.Dot(d, q2), z = x * x + y * y, w = areas[i];
        sw += w;
        sx += w * x;
        sy += w * y;
        sxx += w * x * x;
        syy += w * y * y;
        sxy += w * x * y;
        sxz += w * x * z;
        syz += w * y * z;
        sz += w * z;
        used++;
      }
      var plain = centre + ax * t0;
      // x^2 + y^2 + D x + E y + F = 0 in the least squares: [sxx sxy sx; sxy syy sy; sx sy sw] [D E F] = -[sxz syz sz].
      var det = sxx * (syy * sw - sy * sy) - sxy * (sxy * sw - sy * sx) + sx * (sxy * sy - syy * sx);
      if (used < 6 || sw <= 0 || Math.Abs(det) < 1e-30)
      {
        return (ax, plain, 0, float.MaxValue, false);
      }
      double r1 = -sxz, r2 = -syz, r3 = -sz;
      var dD = (r1 * (syy * sw - sy * sy) - sxy * (r2 * sw - sy * r3) + sx * (r2 * sy - syy * r3)) / det;
      var dE = (sxx * (r2 * sw - sy * r3) - r1 * (sxy * sw - sy * sx) + sx * (sxy * r3 - r2 * sx)) / det;
      var dF = (sxx * (syy * r3 - r2 * sy) - sxy * (sxy * r3 - r2 * sx) + r1 * (sxy * sy - syy * sx)) / det;
      double cx = -dD / 2, cy = -dE / 2;
      var rr = cx * cx + cy * cy - dF;
      if (rr <= 0)
      {
        return (ax, plain, 0, float.MaxValue, false);
      }
      var r = Math.Sqrt(rr);
      double err = 0;
      for (var i = 0; i < mids.Length; i++)
      {
        var d = mids[i] - centre;
        if (!In(d))
        {
          continue;
        }
        double x = V3.Dot(d, q1) - cx, y = V3.Dot(d, q2) - cy;
        var off = Math.Sqrt(x * x + y * y) - r;
        err += areas[i] * off * off;
      }
      var rel = (float)(Math.Sqrt(err / sw) / r);
      // A circle far bigger than the part: it is flat that way, no tube round this axis.
      var ok = r < 2 * extent && Math.Sqrt(cx * cx + cy * cy) < 4 * extent;
      return (ax, ok ? plain + q1 * (float)cx + q2 * (float)cy : plain, (float)r, rel, ok);
    }
    var faceOn = MathF.Abs(V3.Dot(normal, axes[2]));
    if (faceOn > 0.7f)
    {
      // On a face: a tube if exactly one of the two ways along the face curves (a greave), else a ring on the face.
      var f0 = Fit(axes[0], true);
      var f1 = Fit(axes[1], true);
      var best = f0.Error <= f1.Error ? f0 : f1;
      var other = f0.Error <= f1.Error ? f1 : f0;
      if (best.Ok && best.Error < 0.12f && (!other.Ok || other.Error > 2.5f * best.Error))
      {
        return (best.Axis, best.Middle, false, $"round its length (fit {best.Error:0.00} vs {other.Error:0.00})");
      }
      var face = Fit(axes[2], false);
      return (axes[2], face.Middle, true, $"round its face (fits {f0.Error:0.00}/{f1.Error:0.00})");
    }
    // On a side: the thinnest axis when a circle fits round it, else the best fitting axis across the click.
    var thin = Fit(axes[2], true);
    if (thin.Ok && thin.Error < 0.2f && faceOn < 0.5f)
    {
      return (thin.Axis, thin.Middle, false, $"round its side (fit {thin.Error:0.00})");
    }
    var pick = Fit(axes[0], true);
    if (MathF.Abs(V3.Dot(normal, axes[1])) < 0.5f && Fit(axes[1], true) is var f && f.Ok && (!pick.Ok || f.Error < pick.Error || MathF.Abs(V3.Dot(normal, axes[0])) >= 0.5f))
    {
      pick = f;
    }
    return (pick.Axis, pick.Middle, false, $"round it (fit {pick.Error:0.00})");
  }

  /// <summary>
  /// Repeat around: the shape stamped <paramref name="copies"/> times round the part (or colour zone) clicked, as one
  /// stroke, on that part's surface only. Round its side (RingAxis: a greave, an arm, a pad's or a belt's side) the
  /// copies go round like a band, each seen square-on from outside with its top along the axis as it points up on
  /// screen; round its face (a pad's face, a rim) they go round a circle on it, each one's top pointing out from the
  /// middle. The circle goes through the click. Spacing null: spread evenly all round; else the gap between copies as a
  /// share of the shape's width, the copies centred on the click. Copies that find no surface of the part are left out.
  /// Each copy is a stamp seen from a camera of its own, so the back of a part takes paint too.
  /// </summary>
  internal static string StampAround(Vector2 at, TextBitmap b, float degrees, int copies, float? spacing, TextTool.TextZone zone, string what)
  {
    if (Stroking)
    {
      return LastStamp = "stencil: a stroke is under way";
    }
    Resized.Clear();
    if (!BeginStroke(false, true, zone))
    {
      return LastStamp = "stencil: " + LastStamp;
    }
    try
    {
      var tool = "stencil " + what;
      if (StampStart(at, tool, out var fail) is not { } h || Game.Cam is not { } cam)
      {
        return LastStamp = fail;
      }
      if (ShapeOf(h, zone, out var why) is not { } shape)
      {
        return LastStamp = $"{tool}: {why}";
      }
      var view = View(cam);
      var side = V3.Dot(h.Normal, view.Pos - h.Pos) >= 0 ? 1 : -1;
      // The shape's size in the world: as big as it shows at the cursor.
      var wpp = view.PixelAt1 * MathF.Max(1e-3f, V3.Dot(h.Pos - view.Pos, view.Fwd));
      var turn = degrees * MathF.PI / 180f;
      float wide = (MathF.Abs(MathF.Cos(turn)) * b.W + MathF.Abs(MathF.Sin(turn)) * b.H) * wpp;
      float tall = (MathF.Abs(MathF.Sin(turn)) * b.W + MathF.Abs(MathF.Cos(turn)) * b.H) * wpp;
      var ext = MathF.Max(wide, tall);
      // The axis and the circle's middle (RingAxis), and whether the copies go round the part's side or round its face.
      var ring = RingAxis(shape.Centre, shape.Axis, shape.Spread, shape.Mid, shape.Area, h.Pos, V3.Normalize(h.Normal), tall);
      var axis = ring.Axis;
      var middle = ring.Middle;
      var onFace = ring.OnFace;
      var r0 = h.Pos - middle;
      r0 -= axis * V3.Dot(r0, axis);
      var radius = r0.Length();
      if (radius < 1e-3f)
      {
        return LastStamp = $"{tool}: the click is on the part's middle; click nearer its edge to go round it";
      }
      var u0 = r0 / radius;
      var v0 = V3.Cross(axis, u0);
      // Which way is up for a side ring: the axis as it points up on screen (else towards the camera).
      var camUp = V3.Normalize(new V3(cam.transform.up.x, cam.transform.up.y, cam.transform.up.z));
      var upAxis = MathF.Abs(V3.Dot(axis, camUp)) > 0.2f ? axis * MathF.Sign(V3.Dot(axis, camUp)) : axis * (V3.Dot(axis, view.Pos - h.Pos) >= 0 ? 1 : -1);
      // A face ring is seen from the side of the face the camera is on.
      var faceSide = V3.Dot(view.Pos - h.Pos, axis) >= 0 ? 1f : -1f;
      var n = Math.Clamp(copies, 1, 60);
      var step = spacing is { } gap ? wide * (1 + gap) / radius : 2 * MathF.PI / n;
      if (n * step > 2 * MathF.PI + 1e-4f)
      {
        step = 2 * MathF.PI / n;
      }
      var dist = MathF.Max(4 * ext, 0.25f);
      var reachOut = radius + ext + shape.Spread[0] * 2 + 0.05f;
      const int px = 4096;
      var mask = Fonts.Place(b, px / 2f, px / 2f, degrees);
      int painted = 0, missed = 0, texels = 0;
      var info = "";
      for (var k = 0; k < n; k++)
      {
        var angle = spacing == null ? k * step : (k - (n - 1) / 2f) * step;
        var dir = u0 * MathF.Cos(angle) + v0 * MathF.Sin(angle);
        V3? onto;
        CamView own;
        if (onFace)
        {
          var from = middle + dir * radius + axis * faceSide * reachOut;
          onto = RayOnto(shape.Surface, from, -axis * faceSide);
          if (onto is not { } q)
          {
            missed++;
            continue;
          }
          own = ViewFrom(q + axis * faceSide * dist, -axis * faceSide, dir, wpp, dist, px);
        }
        else
        {
          onto = RayOnto(shape.Surface, middle + dir * reachOut, -dir);
          if (onto is not { } q)
          {
            missed++;
            continue;
          }
          own = ViewFrom(q + dir * dist, -dir, upAxis, wpp, dist, px);
        }
        ModelPaint.Dab++;
        var took = Mesh3D.StampMask(mask, own, 1e-3f, dist + 2 * reachOut, side, PaintForDab, out var said, new[] { shape.Surface });
        texels += took;
        if (took > 0)
        {
          painted++;
        }
        info = said;
      }
      return LastStamp = StampEnd(tool, h, texels, $"{painted} of {n} copies {ring.How}{(missed > 0 ? $", {missed} found no surface" : "")} ({radius * 100:0.#} cm from the middle); last: {info}");
    }
    finally
    {
      EndStroke();
    }
  }

  /// <summary>
  /// Repeat along: the shape stamped <paramref name="copies"/> times along the part's (or colour zone's) length through
  /// the click, as seen from the camera, as one stroke. Spacing null: spread evenly over the part's length; else the
  /// gap between copies as a share of the shape's extent along the part, centred on the click.
  /// </summary>
  internal static string StampAlong(Vector2 at, TextBitmap b, float degrees, int copies, float? spacing, TextTool.TextZone zone, string what)
  {
    if (Game.Cam is not { } cam || Mesh3D.Build() == 0)
    {
      return LastStamp = "stencil: no model";
    }
    if (HitAt(at, out _) is not { } h)
    {
      return LastStamp = $"stencil: nothing under the cursor at {at.x:0},{at.y:0}";
    }
    if (ShapeOf(h, zone, out var why) is not { } shape)
    {
      return LastStamp = $"stencil {what}: {why}";
    }
    var view = View(cam);
    var axis = shape.Axis[0];
    // Along the length as it shows on screen: left to right, or bottom to top.
    if (!view.Project(h.Pos, out var hx, out var hy, out _) || !view.Project(h.Pos + axis * 0.01f, out var ax, out var ay, out _))
    {
      return LastStamp = "stencil: the part isn't in front of the camera";
    }
    var screenDir = new Vector2(ax - hx, ay - hy);
    if (screenDir.magnitude < 1e-4f)
    {
      return LastStamp = "stencil: the part points at the camera; turn the model to run along it";
    }
    screenDir.Normalize();
    var turn = degrees * MathF.PI / 180f;
    // The shape's extent along that line on screen, in pixels.
    var alongPx = MathF.Abs(screenDir.x * MathF.Cos(turn) + screenDir.y * MathF.Sin(turn)) * b.W + MathF.Abs(-screenDir.x * MathF.Sin(turn) + screenDir.y * MathF.Cos(turn)) * b.H;
    var wpp = view.PixelAt1 * MathF.Max(1e-3f, V3.Dot(h.Pos - view.Pos, view.Fwd));
    var t0 = V3.Dot(h.Pos - shape.Centre, axis);
    float tMin = float.MaxValue, tMax = float.MinValue;
    foreach (var m in shape.Mid)
    {
      var t = V3.Dot(m - shape.Centre, axis);
      tMin = MathF.Min(tMin, t);
      tMax = MathF.Max(tMax, t);
    }
    var n = Math.Clamp(copies, 1, 60);
    var offsets = new List<float>();
    if (spacing is { } gap)
    {
      var step = alongPx * wpp * (1 + gap);
      for (var k = 0; k < n; k++)
      {
        offsets.Add((k - (n - 1) / 2f) * step);
      }
    }
    else
    {
      for (var k = 0; k < n; k++)
      {
        offsets.Add(tMin + (k + 0.5f) * (tMax - tMin) / n - t0);
      }
    }
    // The copy nearest the click first: it decides the zone and the part.
    offsets.Sort((x, y) => MathF.Abs(x).CompareTo(MathF.Abs(y)));
    var masks = new List<ScreenMask>();
    foreach (var off in offsets)
    {
      if (view.Project(h.Pos + axis * off, out var sx, out var sy, out _))
      {
        masks.Add(Fonts.Place(b, sx, sy, degrees));
      }
    }
    return StampStencil(masks, zone, what, at);
  }
}
