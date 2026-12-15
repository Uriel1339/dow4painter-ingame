using V3 = System.Numerics.Vector3;

namespace DoW4Painter.Freehand;

/// <summary>
/// A uniform grid over a posed mesh's triangles, so a dab looks at the triangles near the brush instead of all of them
/// (God Machines' Warlord Titan: 3 million triangles in 10 meshes, every dab tested them all and painting lagged, Dec 10).
/// Built on a worker thread when the posed copy is made (Part.StartGrid), for meshes of 20,000 triangles or more;
/// until it's ready, and for smaller meshes, the plain loop. A triangle sits in every cell its bounding box touches.
/// </summary>
internal sealed class TriGrid
{
  internal const int MinTriangles = 20_000;

  V3 _min, _cell;
  int _nx, _ny, _nz;
  int[] _start = Array.Empty<int>();
  int[] _tris = Array.Empty<int>();
  // Each triangle's last query, so one found in several cells is listed once.
  int[] _seen = Array.Empty<int>();
  int _query;

  /// <summary>The dev bridge's "trigrid on|off". Off until Dec 14: building it took 0.5 s per stroke on the main
  /// thread. Now it builds on a worker thread, and a still model keeps its copy (and grid) across strokes; Titan dabs
  /// took up to 27.7 ms without it (Andreas: "the game starts lagging BAD").</summary>
  internal static bool Enabled = true;

  internal static TriGrid? Build(Part p)
  {
    var count = p.Tri.Length / 3;
    if (!Enabled || count < MinTriangles)
    {
      return null;
    }
    var g = new TriGrid { _min = p.Min };
    var size = V3.Max(p.Max - p.Min, new V3(1e-3f));
    // About four triangles a cell, at most 256 cells a side.
    var target = Math.Clamp(count / 4, 1_000, 4_000_000);
    var side = MathF.Cbrt(size.X * size.Y * size.Z / target);
    g._nx = Math.Clamp((int)MathF.Ceiling(size.X / side), 1, 256);
    g._ny = Math.Clamp((int)MathF.Ceiling(size.Y / side), 1, 256);
    g._nz = Math.Clamp((int)MathF.Ceiling(size.Z / side), 1, 256);
    g._cell = new V3(size.X / g._nx, size.Y / g._ny, size.Z / g._nz);
    var cells = g._nx * g._ny * g._nz;
    var counts = new int[cells + 1];
    var v = p.V;
    var tri = p.Tri;
    for (var pass = 0; pass < 2; pass++)
    {
      for (var i = 0; i < tri.Length; i += 3)
      {
        V3 a = v[tri[i]], b = v[tri[i + 1]], c = v[tri[i + 2]];
        g.Range(V3.Min(a, V3.Min(b, c)), V3.Max(a, V3.Max(b, c)), out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
        for (var z = z0; z <= z1; z++)
        {
          for (var y = y0; y <= y1; y++)
          {
            for (var x = x0; x <= x1; x++)
            {
              var cell = (z * g._ny + y) * g._nx + x;
              if (pass == 0)
              {
                counts[cell + 1]++;
              }
              else
              {
                g._tris[counts[cell]++] = i;
              }
            }
          }
        }
      }
      if (pass == 0)
      {
        for (var k = 1; k <= cells; k++)
        {
          counts[k] += counts[k - 1];
        }
        g._start = (int[])counts.Clone();
        g._tris = new int[counts[cells]];
      }
    }
    g._seen = new int[count];
    return g;
  }

  void Range(V3 lo, V3 hi, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1)
  {
    var a = (lo - _min) / _cell;
    var b = (hi - _min) / _cell;
    x0 = Math.Clamp((int)MathF.Floor(a.X), 0, _nx - 1);
    y0 = Math.Clamp((int)MathF.Floor(a.Y), 0, _ny - 1);
    z0 = Math.Clamp((int)MathF.Floor(a.Z), 0, _nz - 1);
    x1 = Math.Clamp((int)MathF.Floor(b.X), 0, _nx - 1);
    y1 = Math.Clamp((int)MathF.Floor(b.Y), 0, _ny - 1);
    z1 = Math.Clamp((int)MathF.Floor(b.Z), 0, _nz - 1);
  }

  void Add(int cell, ref int[] buf, ref int n)
  {
    for (var k = _start[cell]; k < _start[cell + 1]; k++)
    {
      var i = _tris[k];
      if (_seen[i / 3] == _query)
      {
        continue;
      }
      _seen[i / 3] = _query;
      if (n == buf.Length)
      {
        Array.Resize(ref buf, buf.Length * 2);
      }
      buf[n++] = i;
    }
  }

  void Next()
  {
    if (++_query == int.MaxValue)
    {
      Array.Clear(_seen);
      _query = 1;
    }
  }

  /// <summary>The triangles (as index offsets into Tri) in the cells a box touches.</summary>
  internal int Query(V3 lo, V3 hi, ref int[] buf)
  {
    Next();
    var n = 0;
    Range(lo, hi, out var x0, out var y0, out var z0, out var x1, out var y1, out var z1);
    for (var z = z0; z <= z1; z++)
    {
      for (var y = y0; y <= y1; y++)
      {
        for (var x = x0; x <= x1; x++)
        {
          Add((z * _ny + y) * _nx + x, ref buf, ref n);
        }
      }
    }
    return n;
  }

  /// <summary>The triangles in the cells a ray passes through (3D DDA from where it enters the grid).</summary>
  internal int Ray(V3 o, V3 d, ref int[] buf) => Walk(o, d, ref buf, null);

  /// <summary>The cells a ray passes through, nearest first. With <paramref name="cell"/>: buf holds only that cell's
  /// triangles not seen before (index offsets into Tri) when it's called with their count and the distance along d
  /// where the ray leaves the cell; it returns true to stop (a hit nearer than that exit can't be beaten by a later
  /// cell). Without: all of them, collected in buf.</summary>
  internal int Walk(V3 o, V3 d, ref int[] buf, Func<int[], int, float, bool>? cell)
  {
    Next();
    var n = 0;
    var max = _min + _cell * new V3(_nx, _ny, _nz);
    // Where the ray enters and leaves the grid's box.
    float t0 = 0, t1 = float.MaxValue;
    for (var axis = 0; axis < 3; axis++)
    {
      var oa = axis == 0 ? o.X : axis == 1 ? o.Y : o.Z;
      var da = axis == 0 ? d.X : axis == 1 ? d.Y : d.Z;
      var lo = axis == 0 ? _min.X : axis == 1 ? _min.Y : _min.Z;
      var hi = axis == 0 ? max.X : axis == 1 ? max.Y : max.Z;
      if (MathF.Abs(da) < 1e-12f)
      {
        if (oa < lo || oa > hi)
        {
          return 0;
        }
        continue;
      }
      var ta = (lo - oa) / da;
      var tb = (hi - oa) / da;
      if (ta > tb)
      {
        (ta, tb) = (tb, ta);
      }
      t0 = MathF.Max(t0, ta);
      t1 = MathF.Min(t1, tb);
      if (t0 > t1)
      {
        return 0;
      }
    }
    var p = (o + d * (t0 + 1e-5f) - _min) / _cell;
    int x = Math.Clamp((int)p.X, 0, _nx - 1), y = Math.Clamp((int)p.Y, 0, _ny - 1), z = Math.Clamp((int)p.Z, 0, _nz - 1);
    int sx = d.X >= 0 ? 1 : -1, sy = d.Y >= 0 ? 1 : -1, sz = d.Z >= 0 ? 1 : -1;
    float Next1(float pos, int cellIndex, int step, float dir, float lo, float cell) =>
      MathF.Abs(dir) < 1e-12f ? float.MaxValue : (lo + (cellIndex + (step > 0 ? 1 : 0)) * cell - pos) / dir;
    var tx = Next1(o.X, x, sx, d.X, _min.X, _cell.X);
    var ty = Next1(o.Y, y, sy, d.Y, _min.Y, _cell.Y);
    var tz = Next1(o.Z, z, sz, d.Z, _min.Z, _cell.Z);
    var dx = MathF.Abs(d.X) < 1e-12f ? float.MaxValue : _cell.X / MathF.Abs(d.X);
    var dy = MathF.Abs(d.Y) < 1e-12f ? float.MaxValue : _cell.Y / MathF.Abs(d.Y);
    var dz = MathF.Abs(d.Z) < 1e-12f ? float.MaxValue : _cell.Z / MathF.Abs(d.Z);
    for (var guard = 0; guard < 4096; guard++)
    {
      if (cell != null)
      {
        n = 0;
      }
      Add((z * _ny + y) * _nx + x, ref buf, ref n);
      if (cell != null && cell(buf, n, MathF.Min(tx, MathF.Min(ty, tz))))
      {
        break;
      }
      if (tx <= ty && tx <= tz)
      {
        if (tx > t1)
        {
          break;
        }
        x += sx;
        tx += dx;
      }
      else if (ty <= tz)
      {
        if (ty > t1)
        {
          break;
        }
        y += sy;
        ty += dy;
      }
      else
      {
        if (tz > t1)
        {
          break;
        }
        z += sz;
        tz += dz;
      }
      if (x < 0 || y < 0 || z < 0 || x >= _nx || y >= _ny || z >= _nz)
      {
        break;
      }
    }
    return n;
  }
}
