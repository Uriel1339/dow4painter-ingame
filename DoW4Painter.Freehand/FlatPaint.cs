using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.Freehand;

/// <summary>A mesh as flat paint reads it: its points where they stood when the stamp was placed, its texture layout.</summary>
internal sealed class FlatMesh
{
  public V3[] V = Array.Empty<V3>();
  public V2[] Uv = Array.Empty<V2>();
  public int[] Tri = Array.Empty<int>();
  public bool ClampU, ClampV;
}

/// <summary>A flat stamp's place: the placing camera (right, up, forward, where it stood), the point clicked and the
/// stamp's turn and size. A point of the model is seen on the plane through the point clicked, facing the camera.</summary>
internal sealed class FlatView
{
  public readonly V3 Right, Up, Fwd, Eye, Origin;
  public readonly float HalfW, HalfH, Cos, Sin;
  /// <summary>How far ahead of the camera the point clicked lies.</summary>
  public readonly float Ahead;
  readonly float _ox, _oy;

  public FlatView(V3 right, V3 up, V3 fwd, V3 eye, V3 origin, float width, float height, float degrees)
  {
    (Right, Up, Fwd, Eye, Origin) = (right, up, fwd, eye, origin);
    HalfW = MathF.Max(1e-5f, width / 2);
    HalfH = MathF.Max(1e-5f, height / 2);
    var a = degrees * MathF.PI / 180f;
    (Cos, Sin) = (MathF.Cos(a), MathF.Sin(a));
    var o = origin - eye;
    Ahead = MathF.Max(1e-4f, V3.Dot(o, fwd));
    _ox = V3.Dot(o, right);
    _oy = V3.Dot(o, up);
  }

  /// <summary>A point as the stamp sees it: metres across and up from the point clicked (the stamp's own axes) and its
  /// depth; false behind the camera.</summary>
  public bool See(V3 p, out float x, out float y, out float depth)
  {
    var r = p - Eye;
    depth = V3.Dot(r, Fwd);
    if (depth < 1e-3f * Ahead)
    {
      x = y = 0;
      return false;
    }
    var k = Ahead / depth;
    var dx = V3.Dot(r, Right) * k - _ox;
    var dy = V3.Dot(r, Up) * k - _oy;
    x = Cos * dx + Sin * dy;
    y = -Sin * dx + Cos * dy;
    return true;
  }
}

/// <summary>
/// Paint laid flat, without a surface layout: stamps projected from the placing camera onto whatever shows under them,
/// across separate pieces, and the walk over the texels that flat and box fills use too. Plain .NET (no Unity), so the
/// offline tests run it as it is. Dec 26: the Gargant's zones are hundreds of small plates, so a stamp kept to the one
/// piece clicked came out in shreds.
/// </summary>
internal static class FlatPaint
{
  // --- Auto: surface or flat ---

  /// <summary>Auto lays a stamp flat on a zone of more than HugeZone triangles, and on a unit of more than HugeUnit
  /// triangles (titans, the Gargant) also on a zone in more than BrokenPieces pieces. Measured Dec 26: the biggest zone
  /// of 13 stock units (Space Marines to Knight Castellan and Monolith) has 35819 triangles and their biggest model
  /// 318316; the Gargant's zones go to 288823 triangles and 2339 pieces, the unit past a million.</summary>
  internal const int HugeZone = 50000, HugeUnit = 500000, BrokenPieces = 40;

  internal static bool TooBroken(int triangles, int pieces, int unit) => triangles > HugeZone || (unit > HugeUnit && pieces > BrokenPieces);

  /// <summary>How many different triangles a zone has (a face modelled twice counts once) and in how many pieces they
  /// hang together (corners at the same place joined, on a 0.1 mm grid).</summary>
  internal static (int Triangles, int Pieces) CountPieces(V3[] v, int[] tri, List<int> tris)
  {
    static (int, int, int) At(V3 p) => ((int)MathF.Round(p.X * 1e4f), (int)MathF.Round(p.Y * 1e4f), (int)MathF.Round(p.Z * 1e4f));
    var id = new Dictionary<(int, int, int), int>();
    var up = new List<int>();
    int Of(V3 p)
    {
      var k = At(p);
      if (!id.TryGetValue(k, out var i))
      {
        id[k] = i = up.Count;
        up.Add(i);
      }
      return i;
    }
    int Top(int i)
    {
      while (up[i] != i)
      {
        up[i] = up[up[i]];
        i = up[i];
      }
      return i;
    }
    var faces = new HashSet<(int, int, int)>();
    foreach (var t in tris)
    {
      int a = Of(v[tri[3 * t]]), b = Of(v[tri[3 * t + 1]]), c = Of(v[tri[3 * t + 2]]);
      if (a == b || b == c || a == c)
      {
        continue;
      }
      int lo = Math.Min(a, Math.Min(b, c)), hi = Math.Max(a, Math.Max(b, c));
      faces.Add((lo, a + b + c - lo - hi, hi));
      up[Top(b)] = Top(a);
      up[Top(c)] = Top(a);
    }
    return (faces.Count, faces.Select(f => Top(f.Item1)).Distinct().Count());
  }

  // --- The pose ---

  /// <summary>How a mesh stood: the turn, size and place that carry its rest pose onto the pose (12 numbers: three rows of
  /// a 3 x 3 and an offset), best over the points given; null when over 3% of them lie further off than
  /// <paramref name="tolerance"/> (the mesh is bent there).</summary>
  internal static float[]? Stood(V3[] rest, V3[] posed, List<int> points, float tolerance)
  {
    if (points.Count < 4)
    {
      return null;
    }
    // At most 4000 of them, evenly picked; twice more without those that lie off.
    var step = Math.Max(1, points.Count / 4000);
    var use = points.Where((_, i) => i % step == 0).ToList();
    var all = use;
    float[]? m = null;
    for (var round = 0; round < 3; round++)
    {
      m = Fit(rest, posed, use);
      if (m == null)
      {
        return null;
      }
      var limit = round == 0 ? MathF.Max(tolerance, Median(all.Select(i => V3.Distance(Move(m, rest[i]), posed[i])).ToList()) * 2) : tolerance;
      var near = all.Where(i => V3.Distance(Move(m, rest[i]), posed[i]) <= limit).ToList();
      if (near.Count < 4)
      {
        return null;
      }
      use = near;
    }
    return all.Count(i => V3.Distance(Move(m!, rest[i]), posed[i]) > tolerance) > all.Count * 0.03f ? null : m;
  }

  static float Median(List<float> list)
  {
    list.Sort();
    return list[list.Count / 2];
  }

  internal static V3 Move(float[] m, V3 p) => new(
    m[0] * p.X + m[1] * p.Y + m[2] * p.Z + m[9],
    m[3] * p.X + m[4] * p.Y + m[5] * p.Z + m[10],
    m[6] * p.X + m[7] * p.Y + m[8] * p.Z + m[11]);

  internal static V3[] Moved(float[] m, V3[] points)
  {
    var made = new V3[points.Length];
    for (var i = 0; i < points.Length; i++)
    {
      made[i] = Move(m, points[i]);
    }
    return made;
  }

  /// <summary>Turn (or mirror), size and place, least squares: the turn is the polar part of the points' covariance.</summary>
  static float[]? Fit(V3[] rest, V3[] posed, List<int> use)
  {
    double ax = 0, ay = 0, az = 0, bx = 0, by = 0, bz = 0;
    foreach (var i in use)
    {
      ax += rest[i].X;
      ay += rest[i].Y;
      az += rest[i].Z;
      bx += posed[i].X;
      by += posed[i].Y;
      bz += posed[i].Z;
    }
    var n = (double)use.Count;
    ax /= n;
    ay /= n;
    az /= n;
    bx /= n;
    by /= n;
    bz /= n;
    var h = new double[9];
    double va = 0, vb = 0;
    foreach (var i in use)
    {
      double px = rest[i].X - ax, py = rest[i].Y - ay, pz = rest[i].Z - az;
      double qx = posed[i].X - bx, qy = posed[i].Y - by, qz = posed[i].Z - bz;
      h[0] += qx * px;
      h[1] += qx * py;
      h[2] += qx * pz;
      h[3] += qy * px;
      h[4] += qy * py;
      h[5] += qy * pz;
      h[6] += qz * px;
      h[7] += qz * py;
      h[8] += qz * pz;
      va += px * px + py * py + pz * pz;
      vb += qx * qx + qy * qy + qz * qz;
    }
    if (va < 1e-12 || vb < 1e-12)
    {
      return null;
    }
    // Points on one plane leave the third axis open: it is taken as the first two's cross product.
    var scale = Math.Sqrt(h.Sum(x => x * x));
    if (Det(h) is var d && Math.Abs(d) < 1e-7 * scale * scale * scale)
    {
      return FitPlane(rest, posed, use, new V3((float)ax, (float)ay, (float)az), new V3((float)bx, (float)by, (float)bz), Math.Sqrt(vb / va));
    }
    // Newton's iteration to the nearest orthogonal matrix (R <- (R + R^-T) / 2), which keeps a mirror a mirror.
    var r = h.Select(x => x / scale).ToArray();
    for (var k = 0; k < 60; k++)
    {
      var c = Cofactors(r);
      var det = Det(r);
      if (Math.Abs(det) < 1e-300)
      {
        return null;
      }
      var g = Math.Pow(Math.Abs(det), -1.0 / 3);
      double change = 0;
      for (var j = 0; j < 9; j++)
      {
        var next = 0.5 * (g * r[j] + c[j] / det / g);
        change += Math.Abs(next - r[j]);
        r[j] = next;
      }
      if (change < 1e-12)
      {
        break;
      }
    }
    return Made(r, Math.Sqrt(vb / va), ax, ay, az, bx, by, bz);
  }

  static float[]? FitPlane(V3[] rest, V3[] posed, List<int> use, V3 ca, V3 cb, double size)
  {
    // Two far points from the middle, the second as far as can be from the first one's line.
    var first = use.OrderByDescending(i => V3.DistanceSquared(rest[i], ca)).First();
    var x = V3.Normalize(rest[first] - ca);
    var second = use.OrderByDescending(i => V3.Cross(rest[i] - ca, x).LengthSquared()).First();
    var z = V3.Cross(x, rest[second] - ca);
    var px = posed[first] - cb;
    var pz = V3.Cross(px, posed[second] - cb);
    if (z.Length() < 1e-9f || px.Length() < 1e-9f || pz.Length() < 1e-9f)
    {
      return null;
    }
    z = V3.Normalize(z);
    px = V3.Normalize(px);
    pz = V3.Normalize(pz);
    V3 y = V3.Cross(z, x), py = V3.Cross(pz, px);
    var r = new double[]
    {
      px.X * x.X + py.X * y.X + pz.X * z.X, px.X * x.Y + py.X * y.Y + pz.X * z.Y, px.X * x.Z + py.X * y.Z + pz.X * z.Z,
      px.Y * x.X + py.Y * y.X + pz.Y * z.X, px.Y * x.Y + py.Y * y.Y + pz.Y * z.Y, px.Y * x.Z + py.Y * y.Z + pz.Y * z.Z,
      px.Z * x.X + py.Z * y.X + pz.Z * z.X, px.Z * x.Y + py.Z * y.Y + pz.Z * z.Y, px.Z * x.Z + py.Z * y.Z + pz.Z * z.Z,
    };
    return Made(r, size, ca.X, ca.Y, ca.Z, cb.X, cb.Y, cb.Z);
  }

  static float[]? Made(double[] r, double s, double ax, double ay, double az, double bx, double by, double bz)
  {
    var m = new float[12];
    for (var j = 0; j < 9; j++)
    {
      m[j] = (float)(r[j] * s);
    }
    m[9] = (float)(bx - s * (r[0] * ax + r[1] * ay + r[2] * az));
    m[10] = (float)(by - s * (r[3] * ax + r[4] * ay + r[5] * az));
    m[11] = (float)(bz - s * (r[6] * ax + r[7] * ay + r[8] * az));
    return m.All(float.IsFinite) ? m : null;
  }

  static double Det(double[] m) => m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);

  static double[] Cofactors(double[] m) => new[]
  {
    m[4] * m[8] - m[5] * m[7], m[5] * m[6] - m[3] * m[8], m[3] * m[7] - m[4] * m[6],
    m[2] * m[7] - m[1] * m[8], m[0] * m[8] - m[2] * m[6], m[1] * m[6] - m[0] * m[7],
    m[1] * m[5] - m[2] * m[4], m[2] * m[3] - m[0] * m[5], m[0] * m[4] - m[1] * m[3],
  };

  /// <summary>The move (12 numbers, as Stood) that takes points where they are now back to where they were
  /// (<paramref name="was"/>, 3 numbers each), best over all of them; with three only, the triangle's own.</summary>
  internal static float[]? Back(V3[] v, int[] points, float[] was)
  {
    if (points.Length < 3 || was.Length != 3 * points.Length || points.Any(i => i < 0 || i >= v.Length))
    {
      return null;
    }
    if (points.Length == 3)
    {
      return Back(v[points[0]], v[points[1]], v[points[2]], was);
    }
    var now = points.Select(i => v[i]).ToArray();
    var then = points.Select((_, k) => new V3(was[3 * k], was[3 * k + 1], was[3 * k + 2])).ToArray();
    return Fit(now, then, Enumerable.Range(0, now.Length).ToList());
  }

  /// <summary>Up to 24 points of a mesh spread over what shows under a stamp, to carry it by (each the farthest from those
  /// before it).</summary>
  internal static int[] Spread(FlatView view, FlatMesh mesh, IEnumerable<FlatMesh> all)
  {
    var points = PointsUnder(view, mesh, Depths(view, all, 256));
    var step = Math.Max(1, points.Count / 3000);
    points = points.Where((_, i) => i % step == 0).ToList();
    var made = new List<int>();
    if (points.Count < 8)
    {
      return Array.Empty<int>();
    }
    var far = points.Select(i => V3.DistanceSquared(mesh.V[i], view.Origin)).Select(d => 1e9f - d).ToArray();
    while (made.Count < Math.Min(24, points.Count))
    {
      var best = Array.IndexOf(far, far.Max());
      made.Add(points[best]);
      for (var i = 0; i < far.Length; i++)
      {
        far[i] = MathF.Min(far[i], V3.DistanceSquared(mesh.V[points[i]], mesh.V[points[best]]));
      }
    }
    return made.ToArray();
  }

  static float[]? Back(V3 a, V3 b, V3 c, float[] was)
  {
    V3 wa = new(was[0], was[1], was[2]), wb = new(was[3], was[4], was[5]), wc = new(was[6], was[7], was[8]);
    static (V3 X, V3 Y, V3 Z)? Axes(V3 a, V3 b, V3 c)
    {
      var z = V3.Cross(b - a, c - a);
      if (z.Length() < 1e-12f)
      {
        return null;
      }
      var x = V3.Normalize(b - a);
      z = V3.Normalize(z);
      return (x, V3.Cross(z, x), z);
    }
    if (Axes(a, b, c) is not { } n || Axes(wa, wb, wc) is not { } w)
    {
      return null;
    }
    V3 Row(float x, float y, float z) => n.X * x + n.Y * y + n.Z * z;
    V3 r0 = Row(w.X.X, w.Y.X, w.Z.X), r1 = Row(w.X.Y, w.Y.Y, w.Z.Y), r2 = Row(w.X.Z, w.Y.Z, w.Z.Z);
    V3 cn = (a + b + c) / 3, cw = (wa + wb + wc) / 3;
    return new[]
    {
      r0.X, r0.Y, r0.Z, r1.X, r1.Y, r1.Z, r2.X, r2.Y, r2.Z,
      cw.X - V3.Dot(r0, cn), cw.Y - V3.Dot(r1, cn), cw.Z - V3.Dot(r2, cn),
    };
  }

  // --- What shows: a depth buffer over the stamp ---

  internal sealed class DepthMap
  {
    public int W, H;
    /// <summary>Pixels per metre on the stamp's plane.</summary>
    public float Scale;
    public float[] Depth = Array.Empty<float>();
    /// <summary>Which mesh shows at each pixel (its place in the list given; -1: none).</summary>
    public short[] Mesh = Array.Empty<short>();
    public FlatView View = null!;

    /// <summary>How much of a point shows (0 to 1, blended over the four pixels round it): x, y in the stamp's metres,
    /// slack: how far behind the nearest surface it may lie.</summary>
    public float Shows(float x, float y, float depth, float slack)
    {
      var px = (x + View.HalfW) * Scale - 0.5f;
      var py = (y + View.HalfH) * Scale - 0.5f;
      int ix = (int)MathF.Floor(px), iy = (int)MathF.Floor(py);
      float fx = px - ix, fy = py - iy;
      float At(int cx, int cy) => depth <= Depth[Math.Clamp(cy, 0, H - 1) * W + Math.Clamp(cx, 0, W - 1)] + slack ? 1 : 0;
      var lo = At(ix, iy) * (1 - fx) + At(ix + 1, iy) * fx;
      var hi = At(ix, iy + 1) * (1 - fx) + At(ix + 1, iy + 1) * fx;
      return lo * (1 - fy) + hi * fy;
    }

    /// <summary>The slack a surface needs so it doesn't hide itself: a pixel and a half, more on a slanted one.</summary>
    public float Slack(float depth, float facing)
    {
      var slope = MathF.Min(8f, MathF.Sqrt(MathF.Max(0f, 1f - facing * facing)) / MathF.Max(0.05f, facing));
      return depth / (View.Ahead * Scale) * (1.5f + 1.5f * slope);
    }
  }

  /// <summary>A mesh's points as the stamp sees them (x, y in metres on its plane, depth; NaN behind the camera).</summary>
  static V3[] Seen(FlatView view, FlatMesh mesh)
  {
    var made = new V3[mesh.V.Length];
    for (var i = 0; i < made.Length; i++)
    {
      made[i] = view.See(mesh.V[i], out var x, out var y, out var d) ? new V3(x, y, d) : new V3(float.NaN);
    }
    return made;
  }

  /// <summary>Whether a triangle may lie under the stamp's box (false with a corner behind the camera).</summary>
  static bool Under(FlatView view, V3 a, V3 b, V3 c, float room)
  {
    float w = view.HalfW + room, h = view.HalfH + room;
    return MathF.Min(a.X, MathF.Min(b.X, c.X)) <= w && MathF.Max(a.X, MathF.Max(b.X, c.X)) >= -w
      && MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) <= h && MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) >= -h
      && !float.IsNaN(a.X + b.X + c.X);
  }

  /// <summary>The nearest depth per pixel over the stamp's box, of all the meshes given.</summary>
  internal static DepthMap Depths(FlatView view, IEnumerable<FlatMesh> meshes, int side)
  {
    var scale = Math.Clamp(side, 32, 1024) / (2 * MathF.Max(view.HalfW, view.HalfH));
    var map = new DepthMap
    {
      View = view, Scale = scale,
      W = Math.Max(4, (int)MathF.Ceiling(view.HalfW * 2 * scale)), H = Math.Max(4, (int)MathF.Ceiling(view.HalfH * 2 * scale)),
    };
    var depth = map.Depth = new float[map.W * map.H];
    Array.Fill(depth, float.MaxValue);
    var owner = map.Mesh = new short[depth.Length];
    Array.Fill(owner, (short)-1);
    short number = -1;
    foreach (var mesh in meshes)
    {
      number++;
      var seen = Seen(view, mesh);
      var tri = mesh.Tri;
      for (var t = 0; t + 2 < tri.Length; t += 3)
      {
        V3 a = seen[tri[t]], b = seen[tri[t + 1]], c = seen[tri[t + 2]];
        if (!Under(view, a, b, c, 0))
        {
          continue;
        }
        float x0 = (a.X + view.HalfW) * scale, y0 = (a.Y + view.HalfH) * scale;
        float x1 = (b.X + view.HalfW) * scale, y1 = (b.Y + view.HalfH) * scale;
        float x2 = (c.X + view.HalfW) * scale, y2 = (c.Y + view.HalfH) * scale;
        var area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
        if (MathF.Abs(area) < 1e-9f)
        {
          continue;
        }
        var inv = 1f / area;
        int xs = Math.Max(0, (int)MathF.Ceiling(MathF.Min(x0, MathF.Min(x1, x2)) - 0.5f)), xe = Math.Min(map.W - 1, (int)MathF.Floor(MathF.Max(x0, MathF.Max(x1, x2)) - 0.5f));
        int ys = Math.Max(0, (int)MathF.Ceiling(MathF.Min(y0, MathF.Min(y1, y2)) - 0.5f)), ye = Math.Min(map.H - 1, (int)MathF.Floor(MathF.Max(y0, MathF.Max(y1, y2)) - 0.5f));
        // Depth is interpolated as 1/depth across the picture (perspective).
        float iw0 = 1f / a.Z, iw1 = 1f / b.Z, iw2 = 1f / c.Z;
        for (var y = ys; y <= ye; y++)
        {
          var qy = y + 0.5f;
          for (var x = xs; x <= xe; x++)
          {
            var qx = x + 0.5f;
            var l1 = ((qx - x0) * (y2 - y0) - (x2 - x0) * (qy - y0)) * inv;
            var l2 = ((x1 - x0) * (qy - y0) - (qx - x0) * (y1 - y0)) * inv;
            var l0 = 1 - l1 - l2;
            if (l0 < 0 || l1 < 0 || l2 < 0)
            {
              continue;
            }
            var d = 1f / (l0 * iw0 + l1 * iw1 + l2 * iw2);
            var k = y * map.W + x;
            if (d < depth[k])
            {
              depth[k] = d;
              owner[k] = number;
            }
          }
        }
      }
    }
    return map;
  }

  /// <summary>The points of a mesh that show under the stamp (all of those under it when fewer than 12 show).</summary>
  internal static List<int> PointsUnder(FlatView view, FlatMesh mesh, DepthMap map)
  {
    List<int> under = new(), shown = new();
    for (var i = 0; i < mesh.V.Length; i++)
    {
      if (view.See(mesh.V[i], out var x, out var y, out var d) && MathF.Abs(x) <= view.HalfW && MathF.Abs(y) <= view.HalfH)
      {
        under.Add(i);
        if (map.Shows(x, y, d, map.Slack(d, 0.4f)) > 0)
        {
          shown.Add(i);
        }
      }
    }
    return shown.Count >= 12 ? shown : under;
  }

  /// <summary>
  /// How the meshes under a stamp stand as it is placed (Stood, by name), so its paint can be made again from their rest
  /// poses whatever the animation does by then. Null when a mesh that shows there is bent or has no rest pose, or when the
  /// rest poses put together show anything else than the pose does on over 2% of the stamp (it is made again from the
  /// pose of that moment then, carried by Back): never some meshes one way and some the other, which don't line up.
  /// </summary>
  internal static Dictionary<string, float[]>? Standing(FlatView view, List<(string Name, V3[]? Own, FlatMesh Posed)> meshes)
  {
    var tolerance = MathF.Max(0.0015f, 0.006f * MathF.Max(view.HalfW, view.HalfH));
    var posed = Depths(view, meshes.Select(m => m.Posed), 256);
    var found = new Dictionary<string, float[]>();
    var again = new List<FlatMesh>();
    var shows = posed.Mesh.Where(k => k >= 0).GroupBy(k => k).ToDictionary(g => (int)g.Key, g => g.Count());
    var total = shows.Values.Sum();
    var number = -1;
    foreach (var (name, rest, mesh) in meshes)
    {
      number++;
      var m = rest != null && rest.Length == mesh.V.Length && !found.ContainsKey(name) && PointsUnder(view, mesh, posed) is { Count: >= 4 } under
        ? Stood(rest, mesh.V, under, tolerance) : null;
      if (m == null)
      {
        if (shows.GetValueOrDefault(number) > total / 100)
        {
          return null;
        }
        again.Add(mesh);
        continue;
      }
      found[name] = m;
      again.Add(new FlatMesh { V = Moved(m, rest!), Uv = mesh.Uv, Tri = mesh.Tri, ClampU = mesh.ClampU, ClampV = mesh.ClampV });
    }
    return found.Count == 0 || Differ(posed, Depths(view, again, 256), tolerance * 3) > 0.02f ? null : found;
  }

  /// <summary>The share of a stamp's pixels where two depth maps differ by more than <paramref name="tolerance"/>.</summary>
  internal static float Differ(DepthMap a, DepthMap b, float tolerance)
  {
    int on = 0, off = 0;
    for (var k = 0; k < a.Depth.Length; k++)
    {
      if (a.Depth[k] == float.MaxValue && b.Depth[k] == float.MaxValue)
      {
        continue;
      }
      on++;
      // A pixel on an edge moves with the smallest shift: near one of its neighbours is near enough.
      var near = false;
      int kx = k % a.W, ky = k / a.W;
      for (var dy = -1; dy <= 1 && !near; dy++)
      {
        for (var dx = -1; dx <= 1 && !near; dx++)
        {
          int x = kx + dx, y = ky + dy;
          near = x >= 0 && y >= 0 && x < a.W && y < a.H && MathF.Abs(a.Depth[k] - b.Depth[y * a.W + x]) <= tolerance;
        }
      }
      off += near ? 0 : 1;
    }
    return on == 0 ? 0 : off / (float)on;
  }

  // --- The paint ---

  /// <summary>Every texel of a triangle, and up to 0.7 texel outside it (bilinear sampling at UV island edges):
  /// its index, whether its centre is inside, and its surface point.</summary>
  internal static void Texels(FlatMesh mesh, int t, int size, Action<int, bool, V3> texel)
  {
    var tri = mesh.Tri;
    var a = mesh.V[tri[3 * t]];
    var e1 = mesh.V[tri[3 * t + 1]] - a;
    var e2 = mesh.V[tri[3 * t + 2]] - a;
    var ua = mesh.Uv[tri[3 * t]] * size;
    var f1 = mesh.Uv[tri[3 * t + 1]] * size - ua;
    var f2 = mesh.Uv[tri[3 * t + 2]] * size - ua;
    var detF = f1.X * f2.Y - f1.Y * f2.X;
    if (MathF.Abs(detF) < 1e-6f)
    {
      return;
    }
    var ub = ua + f1;
    var uc = ua + f2;
    var bx0 = (int)MathF.Floor(MathF.Min(ua.X, MathF.Min(ub.X, uc.X))) - 1;
    var bx1 = (int)MathF.Ceiling(MathF.Max(ua.X, MathF.Max(ub.X, uc.X))) + 1;
    var by0 = (int)MathF.Floor(MathF.Min(ua.Y, MathF.Min(ub.Y, uc.Y))) - 1;
    var by1 = (int)MathF.Ceiling(MathF.Max(ua.Y, MathF.Max(ub.Y, uc.Y))) + 1;
    if ((long)(bx1 - bx0) * (by1 - by0) > 4_000_000)
    {
      return;
    }
    var area = MathF.Abs(detF);
    var len0 = (uc - ub).Length();
    var len1 = f2.Length();
    var len2 = f1.Length();
    var invF = 1f / detF;
    for (var y = by0; y <= by1; y++)
    {
      var ty = Texel(y, size, mesh.ClampV);
      for (var x = bx0; x <= bx1; x++)
      {
        var qx = x + 0.5f - ua.X;
        var qy = y + 0.5f - ua.Y;
        var bs = (qx * f2.Y - qy * f2.X) * invF;
        var bt = (f1.X * qy - f1.Y * qx) * invF;
        var w0 = 1 - bs - bt;
        if (w0 * area < -0.7f * len0 || bs * area < -0.7f * len1 || bt * area < -0.7f * len2)
        {
          continue;
        }
        var sc = MathF.Max(0, bs);
        var tc = MathF.Max(0, bt);
        var sum = sc + tc;
        if (sum > 1)
        {
          sc /= sum;
          tc /= sum;
        }
        texel(ty * size + Texel(x, size, mesh.ClampU), bs >= 0 && bt >= 0 && w0 >= 0, a + e1 * sc + e2 * tc);
      }
    }
  }

  /// <summary>As Mesh3D.Texel: round to the other side, or the edge texel on a texture sampled clamped.</summary>
  static int Texel(int x, int size, bool clamp) => clamp ? Math.Clamp(x, 0, size - 1) : ((x % size) + size) % size;

  /// <summary>How much paint a surface takes by how it faces the camera (1: straight at it): none seen edge-on (under
  /// about 6 degrees), all of it from about 20 degrees on.</summary>
  internal static float Fade(float facing)
  {
    var t = Math.Clamp((facing - 0.1f) / 0.25f, 0f, 1f);
    return t * t * (3 - 2 * t);
  }

  /// <summary>
  /// A stamp from its camera onto the meshes given: every texel of the zone whose surface shows under it (Depths), faces
  /// the camera the way the one clicked does (<paramref name="side"/>) and isn't seen edge-on. <paramref name="shape"/>:
  /// the shape's three shares at a point of its box (-1 to 1, right and up); the results per texel go into a, b, c.
  /// </summary>
  internal static void Stamp(FlatView view, DepthMap map, IEnumerable<FlatMesh> meshes, int side, int size, Func<int, bool> zone,
    Func<float, float, (float A, float B, float C)> shape, byte[] a, byte[]? b, byte[]? c, byte[] flags)
  {
    foreach (var mesh in meshes)
    {
      var seen = Seen(view, mesh);
      var tri = mesh.Tri;
      for (var t = 0; t < tri.Length / 3; t++)
      {
        if (!Under(view, seen[tri[3 * t]], seen[tri[3 * t + 1]], seen[tri[3 * t + 2]], 0))
        {
          continue;
        }
        V3 pa = mesh.V[tri[3 * t]], pb = mesh.V[tri[3 * t + 1]], pc = mesh.V[tri[3 * t + 2]];
        var n = V3.Cross(pb - pa, pc - pa);
        var nl = n.Length();
        if (nl < 1e-12f)
        {
          continue;
        }
        var to = view.Eye - (pa + pb + pc) / 3;
        var facing = side * V3.Dot(n, to) / (nl * MathF.Max(1e-9f, to.Length()));
        var fade = Fade(facing);
        Texels(mesh, t, size, (idx, inside, at) =>
        {
          if (!zone(idx) || (flags[idx] == 2 && !inside))
          {
            return;
          }
          float wa = 0, wb = 0, wc = 0;
          if (fade > 0 && view.See(at, out var x, out var y, out var d) && MathF.Abs(x) <= view.HalfW * 1.02f && MathF.Abs(y) <= view.HalfH * 1.02f)
          {
            (wa, wb, wc) = shape(x / view.HalfW, y / view.HalfH);
            if (wa > 0 || wb > 0 || wc > 0)
            {
              var k = fade * map.Shows(x, y, d, map.Slack(d, facing));
              wa *= k;
              wb *= k;
              wc *= k;
            }
          }
          // A texel two triangles share (a part and its mirror image, a face modelled twice) takes the one that shows; a
          // texel inside a triangle is never painted as another one's rim.
          if (inside && flags[idx] < 2)
          {
            flags[idx] = 2;
            a[idx] = 0;
            if (b != null)
            {
              b[idx] = 0;
            }
            if (c != null)
            {
              c[idx] = 0;
            }
          }
          else if (!inside)
          {
            flags[idx] = 1;
          }
          a[idx] = Math.Max(a[idx], Byte(wa));
          if (b != null)
          {
            b[idx] = Math.Max(b[idx], Byte(wb));
          }
          if (c != null)
          {
            c[idx] = Math.Max(c[idx], Byte(wc));
          }
        });
      }
    }
  }

  static byte Byte(float share) => (byte)Math.Clamp(share * 255 + 0.5f, 0, 255);

  /// <summary>A texel's size on the surface under a stamp (0 when nothing faces it).</summary>
  internal static float TexelSize(FlatView view, IEnumerable<FlatMesh> meshes, int side, int size)
  {
    double world = 0, texels = 0;
    foreach (var mesh in meshes)
    {
      var seen = Seen(view, mesh);
      var tri = mesh.Tri;
      for (var t = 0; t < tri.Length; t += 3)
      {
        if (!Under(view, seen[tri[t]], seen[tri[t + 1]], seen[tri[t + 2]], 0))
        {
          continue;
        }
        var pa = mesh.V[tri[t]];
        var n = V3.Cross(mesh.V[tri[t + 1]] - pa, mesh.V[tri[t + 2]] - pa);
        if (side * V3.Dot(n, view.Eye - pa) <= 0)
        {
          continue;
        }
        var e1 = (mesh.Uv[tri[t + 1]] - mesh.Uv[tri[t]]) * size;
        var e2 = (mesh.Uv[tri[t + 2]] - mesh.Uv[tri[t]]) * size;
        world += n.Length() / 2;
        texels += MathF.Abs(e1.X * e2.Y - e1.Y * e2.X) / 2;
      }
    }
    return texels > 0 ? (float)Math.Sqrt(world / texels) : 0;
  }
}
