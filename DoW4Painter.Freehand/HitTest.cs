using Il2CppInterop.Runtime;
using KingArt.Dow.ArmyPainter;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.Freehand;

/// <summary>One drawn mesh of the model, posed, in world space, with the baker whose texture it shows.</summary>
internal sealed class Part
{
  public string Name = "";
  public int RendererId;
  public V3[] V = Array.Empty<V3>();
  public V2[] Uv = Array.Empty<V2>();
  /// <summary>The bake's own UVs (channel 0), where the paint shows up in the baked textures.</summary>
  public V2[] Uv0 = Array.Empty<V2>();
  public int[] Tri = Array.Empty<int>();
  public V3 Min, Max;
  public ArmyPainterModelBakerScope? Baker;
  V3? _centre;
  TriGrid? _grid;
  bool _gridTried;

  /// <summary>The part's triangle grid (big meshes only; null means: loop over all).</summary>
  public TriGrid? Grid
  {
    get
    {
      if (!_gridTried)
      {
        _gridTried = true;
        _grid = TriGrid.Build(this);
      }
      return _grid;
    }
  }

  /// <summary>The mean of the part's posed vertices (on its plane of symmetry for a symmetric part).</summary>
  public V3 Centre
  {
    get
    {
      if (_centre is { } c)
      {
        return c;
      }
      var sum = V3.Zero;
      foreach (var v in V)
      {
        sum += v;
      }
      _centre = V.Length > 0 ? sum / V.Length : (Min + Max) / 2f;
      return _centre.Value;
    }
  }
}

internal struct Hit
{
  public Part Part;
  public int Tri;
  public float Dist;
  public V3 Pos;
  public V3 Normal;
  public V2 Uv;
  public V2 Uv0;
  public V3 RayDir;
}

/// <summary>
/// The hit test and the brush, in plain .NET: the posed model is copied once per stroke (SkinnedMeshRenderer.BakeMesh,
/// as the painter mod's parade does), then rays and dabs are worked out on .NET arrays. Unity's own
/// RaycastHit.textureCoord would need a MeshCollider and readable meshes.
/// </summary>
internal static class Mesh3D
{
  static readonly List<Part> Parts = new();
  static readonly Dictionary<int, Mesh> Temp = new();
  static readonly Dictionary<int, ArmyPainterModelBakerScope?> BakerOf = new();
  static int _modelId;
  internal static string LastInfo = "";
  internal static double LastBuildMs;
  internal static int Reused;
  // Triangles a grid query found (index offsets into a part's Tri).
  static int[] _candidates = new int[4096];
  static V3[] _pose = Array.Empty<V3>();

  /// <summary>Where the model's bones are (up to 64 of each skinned mesh), to tell whether it moved since the last copy.</summary>
  static V3[] PoseOf(Transform model)
  {
    var list = new List<V3>();
    var t0 = model.position;
    list.Add(new V3(t0.x, t0.y, t0.z));
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var bones = c.Cast<SkinnedMeshRenderer>().bones;
      if (bones == null)
      {
        continue;
      }
      var step = Math.Max(1, bones.Length / 64);
      for (var i = 0; i < bones.Length; i += step)
      {
        var b = bones[i];
        if (b == null)
        {
          continue;
        }
        var p = b.position;
        var f = b.forward;
        list.Add(new V3(p.x, p.y, p.z));
        list.Add(new V3(f.x, f.y, f.z));
      }
    }
    return list.ToArray();
  }

  // What a mesh keeps whatever its pose (UVs and triangles), per renderer: read once, not on every stroke (God Machines'
  // Titan, 3 million triangles: reading them again per stroke stalled the game for seconds, Dec 10).
  static readonly Dictionary<int, (int Vertices, int Channel, V2[] Uv, V2[] Uv0, int[] Tri)> Static = new();

  internal static IReadOnlyList<Part> Current => Parts;

  /// <summary>Copies every drawn mesh of the model on show in its current pose.</summary>
  internal static int Build()
  {
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var model = Game.Model;
    if (model == null)
    {
      Parts.Clear();
      return 0;
    }
    // The same model in the same pose (animation paused, or a still unit): the last copy still fits.
    var pose = PoseOf(model);
    if (Parts.Count > 0 && model.GetInstanceID() == _modelId && pose.Length > 0 && pose.Length == _pose.Length
      && pose.Zip(_pose).All(t => V3.DistanceSquared(t.First, t.Second) < 1e-5f))
    {
      LastBuildMs = watch.Elapsed.TotalMilliseconds;
      Reused++;
      return Parts.Count;
    }
    _pose = pose;
    Parts.Clear();
    if (model.GetInstanceID() != _modelId)
    {
      _modelId = model.GetInstanceID();
      foreach (var m in Temp.Values)
      {
        if (m != null && !m.WasCollected)
        {
          Object.Destroy(m);
        }
      }
      Temp.Clear();
      BakerOf.Clear();
      Static.Clear();
    }
    var bakers = Game.Bakers();
    var uvChannel = Plugin.Cfg.UvChannel.Value;
    var skipped = new List<string>();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
    {
      var r = c.Cast<Renderer>();
      if (!r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff)
      {
        continue;
      }
      Mesh? mesh = null;
      // World = rotation and position (BakeMesh with useScale already holds the scale), or the full matrix.
      Func<UnityEngine.Vector3, V3> toWorld;
      var smr = r.TryCast<SkinnedMeshRenderer>();
      if (smr != null)
      {
        if (smr.sharedMesh == null)
        {
          continue;
        }
        var id = r.GetInstanceID();
        if (!Temp.TryGetValue(id, out mesh) || mesh == null || mesh.WasCollected)
        {
          mesh = new Mesh();
          Temp[id] = mesh;
        }
        smr.BakeMesh(mesh, true);
        var p = r.transform.position;
        var q = r.transform.rotation;
        var pos = new V3(p.x, p.y, p.z);
        var rot = new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
        toWorld = v => V3.Transform(new V3(v.x, v.y, v.z), rot) + pos;
      }
      else if (r.TryCast<MeshRenderer>() != null)
      {
        var mf = r.GetComponent(Il2CppType.Of<MeshFilter>())?.Cast<MeshFilter>();
        mesh = mf?.sharedMesh;
        if (mesh == null || !mesh.isReadable)
        {
          skipped.Add(r.name + " (not readable)");
          continue;
        }
        var m = r.localToWorldMatrix;
        toWorld = v => new V3(m.m00 * v.x + m.m01 * v.y + m.m02 * v.z + m.m03, m.m10 * v.x + m.m11 * v.y + m.m12 * v.z + m.m13, m.m20 * v.x + m.m21 * v.y + m.m22 * v.z + m.m23);
      }
      else
      {
        continue;
      }
      var part = Read(mesh, toWorld, uvChannel, r.GetInstanceID());
      if (part == null)
      {
        skipped.Add(r.name + " (no UVs)");
        continue;
      }
      part.Name = r.name;
      part.RendererId = r.GetInstanceID();
      if (!BakerOf.TryGetValue(part.RendererId, out var baker))
      {
        baker = Match(r, bakers);
        BakerOf[part.RendererId] = baker;
      }
      part.Baker = baker;
      Parts.Add(part);
    }
    LastBuildMs = watch.Elapsed.TotalMilliseconds;
    LastInfo = $"{Parts.Count} meshes, {Parts.Sum(p => p.Tri.Length / 3)} triangles, copied in {LastBuildMs:0} ms; baker of each: "
      + string.Join(", ", Parts.Select(p => $"{p.Name}={p.Baker?.AssetGUID?[..Math.Min(8, p.Baker.AssetGUID.Length)] ?? "none"}"))
      + (skipped.Count > 0 ? "; skipped " + string.Join(", ", skipped) : "");
    return Parts.Count;
  }

  /// <summary>One UV channel of a mesh as .NET vectors; null when the mesh has none there.</summary>
  internal static V2[]? ReadUv(Mesh mesh, int channel, int n)
  {
    Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<UnityEngine.Vector2>? arr = channel switch
    {
      0 => mesh.uv,
      1 => mesh.uv2,
      2 => mesh.uv3,
      3 => mesh.uv4,
      _ => null,
    };
    if (arr != null)
    {
      if (arr.Length != n)
      {
        return null;
      }
      var span = arr.AsSpan();
      var fast = new V2[n];
      for (var i = 0; i < n; i++)
      {
        fast[i] = new V2(span[i].x, span[i].y);
      }
      return fast;
    }
    var list = new Il2CppSystem.Collections.Generic.List<UnityEngine.Vector2>();
    mesh.GetUVs(channel, list);
    if (list.Count != n)
    {
      return null;
    }
    var r = new V2[n];
    for (var i = 0; i < n; i++)
    {
      var u = list[i];
      r[i] = new V2(u.x, u.y);
    }
    return r;
  }

  /// <summary>The model on show's meshes, posed, for UV statistics (dev bridge "uvinfo").</summary>
  internal static string UvInfo()
  {
    var lines = new List<string>();
    var model = Game.Model;
    if (model == null)
    {
      return "no model";
    }
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
    {
      var r = c.Cast<Renderer>();
      var smr = r.TryCast<SkinnedMeshRenderer>();
      var mesh = smr?.sharedMesh;
      if (smr == null || mesh == null || !r.enabled)
      {
        continue;
      }
      var baked = new Mesh();
      smr.BakeMesh(baked, true);
      var n = baked.vertexCount;
      var tri = baked.triangles.AsSpan().ToArray();
      for (var ch = 0; ch < 8; ch++)
      {
        var uv = ReadUv(baked, ch, n);
        if (uv == null)
        {
          continue;
        }
        var min = new V2(float.MaxValue);
        var max = new V2(float.MinValue);
        foreach (var x in uv)
        {
          min = V2.Min(min, x);
          max = V2.Max(max, x);
        }
        // Overlap: triangle centres on a 256 grid inside 0..1; cells hit by triangles of more than one island are
        // approximated by cells hit twice by triangles far apart in 3D.
        var owner = new int[256 * 256];
        Array.Fill(owner, -1);
        int clash = 0, cells = 0;
        for (var i = 0; i < tri.Length; i += 3)
        {
          var cuv = (uv[tri[i]] + uv[tri[i + 1]] + uv[tri[i + 2]]) / 3;
          var fx = cuv.X - MathF.Floor(cuv.X);
          var fy = cuv.Y - MathF.Floor(cuv.Y);
          var cell = (int)(fy * 255) * 256 + (int)(fx * 255);
          if (owner[cell] < 0)
          {
            owner[cell] = i;
            cells++;
          }
          else
          {
            clash++;
          }
        }
        lines.Add($"{r.name} uv{ch}: {min} .. {max}, {tri.Length / 3} triangles on {cells} grid cells ({clash} share a cell)");
      }
      Object.Destroy(baked);
    }
    return string.Join(Environment.NewLine, lines);
  }

  static Part? Read(Mesh mesh, Func<UnityEngine.Vector3, V3> toWorld, int uvChannel, int rendererId)
  {
    var verts = mesh.vertices;
    var n = verts.Length;
    if (n == 0)
    {
      return null;
    }
    var part = new Part { V = new V3[n], Uv = new V2[n] };
    var vs = verts.AsSpan();
    var min = new V3(float.MaxValue);
    var max = new V3(float.MinValue);
    for (var i = 0; i < n; i++)
    {
      var w = toWorld(vs[i]);
      part.V[i] = w;
      min = V3.Min(min, w);
      max = V3.Max(max, w);
    }
    part.Min = min;
    part.Max = max;
    if (Static.TryGetValue(rendererId, out var kept) && kept.Vertices == n && kept.Channel == uvChannel)
    {
      part.Uv = kept.Uv;
      part.Uv0 = kept.Uv0;
      part.Tri = kept.Tri;
      return part;
    }
    var uvs = ReadUv(mesh, uvChannel, n);
    if (uvs == null)
    {
      return null;
    }
    part.Uv = uvs;
    part.Uv0 = uvChannel == 0 ? uvs : ReadUv(mesh, 0, n) ?? uvs;
    var tris = new List<int>();
    for (var s = 0; s < mesh.subMeshCount; s++)
    {
      try
      {
        if (mesh.GetSubMesh(s).topology != MeshTopology.Triangles)
        {
          continue;
        }
        var t = mesh.GetTriangles(s);
        var ts = t.AsSpan();
        for (var i = 0; i < ts.Length; i++)
        {
          tris.Add(ts[i]);
        }
      }
      catch (Exception e)
      {
        // Lines or points: nothing to paint on.
        Plugin.Logger.LogInfo($"Freehand: submesh {s} of {mesh.name} skipped: {e.Message}");
      }
    }
    part.Tri = tris.ToArray();
    Static[rendererId] = (n, uvChannel, part.Uv, part.Uv0, part.Tri);
    return part;
  }

  /// <summary>The baker whose textures this renderer's material shows (the Painter binds each baker's output to its
  /// model's materials); with a single baker, that one.</summary>
  static ArmyPainterModelBakerScope? Match(Renderer r, List<ArmyPainterModelBakerScope> bakers)
  {
    if (bakers.Count == 0)
    {
      return null;
    }
    var ids = new HashSet<int>();
    try
    {
      var mats = r.sharedMaterials;
      foreach (var mat in mats)
      {
        if (mat == null)
        {
          continue;
        }
        var sh = mat.shader;
        for (var i = 0; i < sh.GetPropertyCount(); i++)
        {
          if (sh.GetPropertyType(i) == ShaderPropertyType.Texture && mat.GetTexture(sh.GetPropertyName(i)) is { } t)
          {
            ids.Add(t.GetInstanceID());
          }
        }
      }
      if (r.HasPropertyBlock() && mats.Length > 0 && mats[0] != null)
      {
        var block = new MaterialPropertyBlock();
        r.GetPropertyBlock(block);
        var sh = mats[0].shader;
        for (var i = 0; i < sh.GetPropertyCount(); i++)
        {
          if (sh.GetPropertyType(i) == ShaderPropertyType.Texture && block.GetTexture(sh.GetPropertyName(i)) is { } t)
          {
            ids.Add(t.GetInstanceID());
          }
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo($"Freehand: textures of {r.name}: {e.Message}");
    }
    foreach (var b in bakers)
    {
      var tex = b.RenderTexture?._textures;
      for (var i = 0; tex != null && i < tex.Length; i++)
      {
        if (tex[i] != null && ids.Contains(tex[i].GetInstanceID()))
        {
          return b;
        }
      }
    }
    return bakers.Count == 1 ? bakers[0] : null;
  }

  /// <summary>The nearest surface under a camera ray (both faces count).</summary>
  internal static Hit? Raycast(V3 o, V3 d)
  {
    Hit? best = null;
    var bestT = float.MaxValue;
    foreach (var p in Parts)
    {
      if (!RayBox(o, d, p.Min, p.Max, bestT))
      {
        continue;
      }
      var v = p.V;
      var tri = p.Tri;
      var found = p.Grid is { } grid ? grid.Ray(o, d, ref _candidates) : -1;
      var count = found >= 0 ? found : tri.Length / 3;
      for (var k = 0; k < count; k++)
      {
        var i = found >= 0 ? _candidates[k] : k * 3;
        var a = v[tri[i]];
        var e1 = v[tri[i + 1]] - a;
        var e2 = v[tri[i + 2]] - a;
        // Möller-Trumbore.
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
        if (t <= 0 || t >= bestT)
        {
          continue;
        }
        bestT = t;
        var uv = p.Uv;
        var b0 = 1 - u - w;
        best = new Hit
        {
          Part = p,
          Tri = i / 3,
          Dist = t,
          Pos = o + d * t,
          Normal = V3.Normalize(V3.Cross(e1, e2)),
          Uv = uv[tri[i]] * b0 + uv[tri[i + 1]] * u + uv[tri[i + 2]] * w,
          Uv0 = p.Uv0[tri[i]] * b0 + p.Uv0[tri[i + 1]] * u + p.Uv0[tri[i + 2]] * w,
          RayDir = d,
        };
      }
    }
    return best;
  }

  /// <summary>The nearest point of the posed model's surface to p within maxDist (symmetry); null when none.</summary>
  internal static Hit? Closest(V3 p, float maxDist)
  {
    Hit? best = null;
    var bestD = maxDist * maxDist;
    foreach (var part in Parts)
    {
      if (V3.DistanceSquared(V3.Clamp(p, part.Min, part.Max), p) > bestD)
      {
        continue;
      }
      var v = part.V;
      var tri = part.Tri;
      var reach = new V3(MathF.Sqrt(bestD));
      var found = part.Grid is { } grid ? grid.Query(p - reach, p + reach, ref _candidates) : -1;
      var count = found >= 0 ? found : tri.Length / 3;
      for (var k = 0; k < count; k++)
      {
        var i = found >= 0 ? _candidates[k] : k * 3;
        var a = v[tri[i]];
        var b = v[tri[i + 1]];
        var c = v[tri[i + 2]];
        if (V3.DistanceSquared(V3.Clamp(p, V3.Min(a, V3.Min(b, c)), V3.Max(a, V3.Max(b, c))), p) > bestD)
        {
          continue;
        }
        var (q, u, w) = ClosestOnTriangle(p, a, b, c);
        var d2 = V3.DistanceSquared(q, p);
        if (d2 >= bestD)
        {
          continue;
        }
        bestD = d2;
        var b0 = 1 - u - w;
        var n = V3.Cross(b - a, c - a);
        best = new Hit
        {
          Part = part,
          Tri = i / 3,
          Dist = MathF.Sqrt(d2),
          Pos = q,
          Normal = n.LengthSquared() > 1e-24f ? V3.Normalize(n) : V3.UnitY,
          Uv = part.Uv[tri[i]] * b0 + part.Uv[tri[i + 1]] * u + part.Uv[tri[i + 2]] * w,
          Uv0 = part.Uv0[tri[i]] * b0 + part.Uv0[tri[i + 1]] * u + part.Uv0[tri[i + 2]] * w,
        };
      }
    }
    return best;
  }

  /// <summary>Closest point on triangle abc to p, with the barycentric weights of b and c (Ericson, Real-Time Collision
  /// Detection 5.1.5).</summary>
  static (V3 Q, float U, float W) ClosestOnTriangle(V3 p, V3 a, V3 b, V3 c)
  {
    var ab = b - a;
    var ac = c - a;
    var ap = p - a;
    float d1 = V3.Dot(ab, ap), d2 = V3.Dot(ac, ap);
    if (d1 <= 0 && d2 <= 0)
    {
      return (a, 0, 0);
    }
    var bp = p - b;
    float d3 = V3.Dot(ab, bp), d4 = V3.Dot(ac, bp);
    if (d3 >= 0 && d4 <= d3)
    {
      return (b, 1, 0);
    }
    var vc = d1 * d4 - d3 * d2;
    if (vc <= 0 && d1 >= 0 && d3 <= 0)
    {
      var t = d1 / (d1 - d3);
      return (a + ab * t, t, 0);
    }
    var cp = p - c;
    float d5 = V3.Dot(ab, cp), d6 = V3.Dot(ac, cp);
    if (d6 >= 0 && d5 <= d6)
    {
      return (c, 0, 1);
    }
    var vb = d5 * d2 - d1 * d6;
    if (vb <= 0 && d2 >= 0 && d6 <= 0)
    {
      var t = d2 / (d2 - d6);
      return (a + ac * t, 0, t);
    }
    var va = d3 * d6 - d5 * d4;
    if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
    {
      var t = (d4 - d3) / (d4 - d3 + (d5 - d6));
      return (b + (c - b) * t, 1 - t, t);
    }
    var denom = 1f / (va + vb + vc);
    var vv = vb * denom;
    var ww = vc * denom;
    return (a + ab * vv + ac * ww, vv, ww);
  }

  static bool RayBox(V3 o, V3 d, V3 min, V3 max, float maxT)
  {
    float t0 = 0, t1 = maxT;
    for (var k = 0; k < 3; k++)
    {
      var ok = k == 0 ? o.X : k == 1 ? o.Y : o.Z;
      var dk = k == 0 ? d.X : k == 1 ? d.Y : d.Z;
      var lo = k == 0 ? min.X : k == 1 ? min.Y : min.Z;
      var hi = k == 0 ? max.X : k == 1 ? max.Y : max.Z;
      if (MathF.Abs(dk) < 1e-12f)
      {
        if (ok < lo || ok > hi)
        {
          return false;
        }
        continue;
      }
      var a = (lo - ok) / dk;
      var b = (hi - ok) / dk;
      if (a > b)
      {
        (a, b) = (b, a);
      }
      t0 = MathF.Max(t0, a);
      t1 = MathF.Min(t1, b);
      if (t0 > t1)
      {
        return false;
      }
    }
    return true;
  }

  /// <summary>
  /// A dab: every texel whose surface point lies within <paramref name="radius"/> (world units) of the hit takes paint,
  /// weighted by its 3D distance (a 3D brush, so a dab crosses UV seams). Triangles facing away from the hit surface
  /// (the back of a thin plate) are left out. <paramref name="paintFor"/> gives the paint of a mesh's model (and starts
  /// the stroke there). Returns the texels touched.
  /// </summary>
  internal static int Stamp(Hit h, float radius, float hardness, Func<Part, ModelPaint?> paintFor)
  {
    var touched = 0;
    var r2 = radius * radius;
    var P = h.Pos;
    var N = h.Normal;
    foreach (var p in Parts)
    {
      // The model box against the brush ball.
      var closest = V3.Clamp(P, p.Min, p.Max);
      if (V3.DistanceSquared(closest, P) > r2)
      {
        continue;
      }
      var mp = paintFor(p);
      if (mp?.Current == null)
      {
        continue;
      }
      var size = mp.Size;
      var v = p.V;
      var uv = p.Uv;
      var tri = p.Tri;
      var ball = new V3(radius);
      var found = p.Grid is { } grid ? grid.Query(P - ball, P + ball, ref _candidates) : -1;
      var count = found >= 0 ? found : tri.Length / 3;
      for (var k = 0; k < count; k++)
      {
        var i = found >= 0 ? _candidates[k] : k * 3;
        var a = v[tri[i]];
        var b = v[tri[i + 1]];
        var c = v[tri[i + 2]];
        var tmin = V3.Min(a, V3.Min(b, c));
        var tmax = V3.Max(a, V3.Max(b, c));
        if (V3.DistanceSquared(V3.Clamp(P, tmin, tmax), P) > r2)
        {
          continue;
        }
        var e1 = b - a;
        var e2 = c - a;
        var n = V3.Cross(e1, e2);
        var nl = n.Length();
        if (nl < 1e-12f || V3.Dot(n, N) < -0.3f * nl)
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
        // The brush's disc on this triangle's plane, in UV texels: its centre and half size along u and v.
        float g11 = V3.Dot(e1, e1), g12 = V3.Dot(e1, e2), g22 = V3.Dot(e2, e2);
        var detG = g11 * g22 - g12 * g12;
        if (detG < 1e-20f)
        {
          continue;
        }
        float i11 = g22 / detG, i12 = -g12 / detG, i22 = g11 / detG;
        var rp = P - a;
        float r1 = V3.Dot(e1, rp), r2b = V3.Dot(e2, rp);
        var s0 = i11 * r1 + i12 * r2b;
        var t0 = i12 * r1 + i22 * r2b;
        var cu = ua.X + s0 * f1.X + t0 * f2.X;
        var cv = ua.Y + s0 * f1.Y + t0 * f2.Y;
        // M = F G^-1 F^T: the disc's extent along u and v.
        var m00 = f1.X * f1.X * i11 + 2 * f1.X * f2.X * i12 + f2.X * f2.X * i22;
        var m11 = f1.Y * f1.Y * i11 + 2 * f1.Y * f2.Y * i12 + f2.Y * f2.Y * i22;
        var hu = radius * MathF.Sqrt(MathF.Max(0, m00));
        var hv = radius * MathF.Sqrt(MathF.Max(0, m11));
        var ub = ua + f1;
        var uc = ua + f2;
        var x0 = (int)MathF.Floor(MathF.Max(cu - hu, MathF.Min(ua.X, MathF.Min(ub.X, uc.X))) - 1);
        var x1 = (int)MathF.Ceiling(MathF.Min(cu + hu, MathF.Max(ua.X, MathF.Max(ub.X, uc.X))) + 1);
        var y0 = (int)MathF.Floor(MathF.Max(cv - hv, MathF.Min(ua.Y, MathF.Min(ub.Y, uc.Y))) - 1);
        var y1 = (int)MathF.Ceiling(MathF.Min(cv + hv, MathF.Max(ua.Y, MathF.Max(ub.Y, uc.Y))) + 1);
        if (x1 < x0 || y1 < y0 || (long)(x1 - x0) * (y1 - y0) > 4_000_000)
        {
          continue;
        }
        // Texels up to 0.7 texel outside the triangle count too, so bilinear sampling at UV island edges stays full.
        var area = MathF.Abs(detF);
        var len0 = (uc - ub).Length();
        var len1 = f2.Length();
        var len2 = f1.Length();
        var invF = 1f / detF;
        for (var y = y0; y <= y1; y++)
        {
          for (var x = x0; x <= x1; x++)
          {
            var qx = x + 0.5f - ua.X;
            var qy = y + 0.5f - ua.Y;
            var s = (qx * f2.Y - qy * f2.X) * invF;
            var t = (f1.X * qy - f1.Y * qx) * invF;
            var w0 = 1 - s - t;
            if (w0 * area < -0.7f * len0 || s * area < -0.7f * len1 || t * area < -0.7f * len2)
            {
              continue;
            }
            // Clamped into the triangle for the surface point.
            var sc = MathF.Max(0, s);
            var tc = MathF.Max(0, t);
            var sum = sc + tc;
            if (sum > 1)
            {
              sc /= sum;
              tc /= sum;
            }
            var q = a + e1 * sc + e2 * tc;
            var d2 = V3.DistanceSquared(q, P);
            if (d2 >= r2)
            {
              continue;
            }
            var wgt = Falloff(MathF.Sqrt(d2) / radius, hardness);
            if (wgt <= 0)
            {
              continue;
            }
            var tx = ((x % size) + size) % size;
            var ty = ((y % size) + size) % size;
            mp.Touch(ty * size + tx, (byte)MathF.Min(255, wgt * 255 + 0.5f));
            touched++;
          }
        }
      }
    }
    return touched;
  }

  static float Falloff(float d, float hardness)
  {
    if (d <= hardness)
    {
      return 1;
    }
    var t = (d - hardness) / MathF.Max(1e-4f, 1 - hardness);
    if (t >= 1)
    {
      return 0;
    }
    return 1 - t * t * (3 - 2 * t);
  }
}
