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
  /// <summary>Rem-Forge Mark VII's helmet baker when this mesh is its helmet (Helmet); Baker is null then.</summary>
  public ArmyPainterModelBaker? Helmet;
  /// <summary>The Armoury's pack id when this mesh is one of its pieces (Pieces), else null.</summary>
  public string? Piece;
  /// <summary>The piece's own baker, looked up on every use (the Armoury makes it again when the piece's part map
  /// changes); null until it baked (Baker is null then).</summary>
  public ArmyPainterModelBaker? PieceBaker => Piece != null ? Pieces.BakerOf(Piece) : null;
  /// <summary>Where this mesh's paint is kept: the Painter baker's GUID, or the helmet's or piece's key; "" for none.</summary>
  public string Key = "";
  public ArmyPainterModelBaker? AnyBaker => Baker != null ? Baker : Helmet != null ? Helmet : PieceBaker;
  /// <summary>The mesh's own vertices (a skinned mesh's rest pose; a rigid mesh in its local space), in the order of V;
  /// null when the game's mesh can't be read. Mirror works on these: the rest pose is symmetric, the posed model isn't.</summary>
  public V3[]? Rest;
  public bool Skinned;
  /// <summary>Per triangle: its connected piece (vertices welded by rest position), e.g. a gun modelled into the body mesh.</summary>
  public int[]? Island;
  public V3[]? IslandMin, IslandMax;
  /// <summary>Per island: its own plane of symmetry (normal, plane offset along it, share of vertices that mirror onto the piece).</summary>
  public Dictionary<int, (V3 Normal, float At, float Score)>? Symmetry;
  V3? _centre;
  TriGrid? _grid;
  Task<TriGrid?>? _gridTask;

  /// <summary>Builds the triangle grid on a worker thread (big meshes only): it reads only V, Tri, Min and Max, which
  /// don't change once the part is made.</summary>
  public void StartGrid()
  {
    if (_gridTask == null && TriGrid.Enabled && Tri.Length / 3 >= TriGrid.MinTriangles)
    {
      _gridTask = Task.Run(() => TriGrid.Build(this));
    }
  }

  /// <summary>The part's triangle grid once it's built (big meshes only; null means: loop over all).</summary>
  public TriGrid? Grid
  {
    get
    {
      if (_grid == null && TriGrid.Enabled)
      {
        StartGrid();
        if (_gridTask is { IsCompletedSuccessfully: true } t)
        {
          _grid = t.Result;
        }
      }
      return TriGrid.Enabled ? _grid : null;
    }
  }

  /// <summary>For the dev bridge's "time": built, building, or none.</summary>
  public string GridState => _grid != null || _gridTask is { IsCompletedSuccessfully: true } ? "built" : _gridTask == null ? "none" : _gridTask.IsFaulted ? "failed" : "building";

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

/// <summary>The Painter camera as plain numbers, for paint projected from the screen (the Text tool): its world-to-clip
/// matrix (row major), its pixel rectangle, where it stands and looks, the size of a screen pixel at depth 1, and rays
/// through screen points.</summary>
internal sealed class CamView
{
  public readonly float[] M = new float[16];
  public float X, Y, Width, Height;
  public V3 Pos, Fwd;
  public float PixelAt1;
  public Func<float, float, (V3 O, V3 D)> Ray = (_, _) => (V3.Zero, V3.UnitZ);

  /// <summary>A world point on screen (Unity pixels, origin bottom left) and its depth along the view; false behind the
  /// camera.</summary>
  public bool Project(V3 p, out float sx, out float sy, out float w)
  {
    var m = M;
    w = m[12] * p.X + m[13] * p.Y + m[14] * p.Z + m[15];
    if (w <= 1e-5f)
    {
      sx = sy = 0;
      return false;
    }
    var inv = 1f / w;
    sx = X + ((m[0] * p.X + m[1] * p.Y + m[2] * p.Z + m[3]) * inv * 0.5f + 0.5f) * Width;
    sy = Y + ((m[4] * p.X + m[5] * p.Y + m[6] * p.Z + m[7]) * inv * 0.5f + 0.5f) * Height;
    return true;
  }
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

  /// <summary>The model's renderers, plus the Armoury's skinned pieces (helmets, heads, hoods, arms: "Armoury_&lt;pack
  /// id&gt;" SkinnedMeshRenderers it puts beside the model, on the model's parent, riding the unit's bones). Dec 19,
  /// Andreas: "freehand paint and such on those pieces doesn't really work": the hit test never saw them, so strokes
  /// went through them onto the armour behind.</summary>
  internal static List<Renderer> Surfaces(Transform model)
  {
    var list = new List<Renderer>();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
    {
      list.Add(c.Cast<Renderer>());
    }
    var parent = model.parent;
    for (var i = 0; parent != null && i < parent.childCount; i++)
    {
      var t = parent.GetChild(i);
      if (t == model || !t.gameObject.activeInHierarchy || !t.name.StartsWith(Pieces.Prefix, StringComparison.Ordinal))
      {
        continue;
      }
      if (t.GetComponent(Il2CppType.Of<SkinnedMeshRenderer>())?.TryCast<SkinnedMeshRenderer>() is { } smr)
      {
        list.Add(smr);
      }
    }
    return list;
  }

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
    // The Armoury's pieces: put on, taken off, moved, turned or sized while the unit stands still.
    foreach (var r in Surfaces(model))
    {
      if (Pieces.PackOf(r) == null)
      {
        continue;
      }
      var t = r.transform;
      var p = t.position;
      var f = t.forward;
      var u = t.up;
      list.Add(new V3(p.x, p.y, p.z));
      list.Add(new V3(f.x, f.y, f.z));
      list.Add(new V3(u.x, u.y, u.z) * t.lossyScale.x);
    }
    return list.ToArray();
  }

  // What a mesh keeps whatever its pose (UVs and triangles), per renderer: read once, not on every stroke (God Machines'
  // Titan, 3 million triangles: reading them again per stroke stalled the game for seconds, Dec 10). Kept with the mesh
  // it was read from: Rem-Forge Mark VII swaps a body's mesh for a copy with the head folded away, same vertex count.
  static readonly Dictionary<int, (int Vertices, int Channel, int Mesh, V2[] Uv, V2[] Uv0, int[] Tri)> Static = new();

  /// <summary>Meshes another mod adds to the model (Rem-Forge Mark VII's helmets, "RemForge_MkVII"): they block the
  /// brush, but get no baker of the Painter's (their paint is the other mod's own bake). With the Painter's only baker
  /// as a guess, helmet strokes landed on the body texture at helmet UVs.</summary>
  internal static bool Foreign(Renderer r) => r.name.StartsWith("RemForge_") || r.name.StartsWith(Pieces.Prefix);

  /// <summary>The meshes the hit test sees (and dabs reach, unless DabOnly says otherwise); null: all. Set per stroke
  /// (Brush: a stroke stays on the Armoury piece or the unit it starts on; on the piece picked for painting alone while
  /// there is one).</summary>
  internal static Func<Part, bool>? Only;

  /// <summary>The meshes dabs reach when they differ from Only's (a stroke on the unit: pieces hide the unit behind them
  /// but take no paint).</summary>
  internal static Func<Part, bool>? DabOnly;

  internal static IReadOnlyList<Part> Current => Parts;

  static float Ratio(float a, float b) => MathF.Abs(b) < 1e-6f ? 1f : a / b;

  /// <summary>Each copied mesh's box next to the box Unity draws it in, and the renderer's scale (a model scaled after
  /// loading, God Machines 0.1.5's Painter Titan at 0.25, Dec 13, would show here as boxes of different sizes).</summary>
  internal static string Boxes()
  {
    var model = Game.Model;
    if (model == null || Build() == 0)
    {
      return "no model";
    }
    var lines = new List<string>();
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false))
    {
      var r = c.Cast<Renderer>();
      var p = Parts.FirstOrDefault(x => x.RendererId == r.GetInstanceID());
      if (p == null)
      {
        continue;
      }
      var b = r.bounds;
      var ours = p.Max - p.Min;
      var size = b.size;
      var ratio = size.magnitude > 1e-4f ? ours.Length() / size.magnitude : 0;
      var ls = r.transform.lossyScale;
      lines.Add($"{p.Name}: copy {p.Min.X:0.00},{p.Min.Y:0.00},{p.Min.Z:0.00}..{p.Max.X:0.00},{p.Max.Y:0.00},{p.Max.Z:0.00} | drawn {b.min.x:0.00},{b.min.y:0.00},{b.min.z:0.00}..{b.max.x:0.00},{b.max.y:0.00},{b.max.z:0.00} | size ratio {ratio:0.00} | lossy scale {ls.x:0.###}");
    }
    var root = model.lossyScale;
    return $"model {model.name} lossy scale {root.x:0.###}\n" + string.Join("\n", lines);
  }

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
      // A piece's key needs the unit's Painter baker, which can come after the copy.
      foreach (var p in Parts)
      {
        if (p.Piece != null && p.Key == "")
        {
          p.Key = Pieces.Key(p.Piece);
        }
      }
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
    foreach (var r in Surfaces(model))
    {
      // Shadow casters only (Rem-Forge's fallback hides the original body this way) are not on screen. Except a skin
      // the Armoury draws as a copy without the triangles a piece covers (Armoury 0.4.0 "hides", e.g. its chest wings):
      // the copy (ArmouryHid_<name>, outside the model) is the same skin, so the skin stays the surface to paint.
      if (!r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff
        || (r.shadowCastingMode == ShadowCastingMode.ShadowsOnly && !ArmouryDraws(r)))
      {
        continue;
      }
      Mesh? mesh = null;
      Mesh? triFrom = null;
      var source = 0;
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
        // A skin the Armoury draws as a copy without the triangles its pieces hide (helmets, heads: "ArmouryHid_<name>",
        // a MeshRenderer, same vertices in the same order): that copy's triangles, so the hidden head under a helmet
        // doesn't catch the stroke (Dec 19, Andreas: Freehand reached the Phobos Captain helmet on the Librarian only
        // with "Freehand: this piece only" on). Positions and UVs stay the skin's own.
        if (r.shadowCastingMode == ShadowCastingMode.ShadowsOnly && DrawnCopy(r) is { } shown && shown.vertexCount == smr.sharedMesh.vertexCount)
        {
          triFrom = shown;
        }
        smr.BakeMesh(mesh, true);
        source = triFrom != null ? HashCode.Combine(smr.sharedMesh.GetInstanceID(), triFrom.GetInstanceID(), IndexCount(triFrom)) : smr.sharedMesh.GetInstanceID();
        var p = r.transform.position;
        var q = r.transform.rotation;
        var pos = new V3(p.x, p.y, p.z);
        var rot = new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
        // BakeMesh leaves out the scale of the mesh's parents (God Machines 0.1.5 shrinks the Painter's Titan to a
        // quarter on its root, Dec 13: the copy stood 4x the drawn size and every stroke missed): the parents' scale
        // (lossy over local) goes on before the rotation.
        var ls = r.transform.lossyScale;
        var lo = r.transform.localScale;
        var sc = new V3(Ratio(ls.x, lo.x), Ratio(ls.y, lo.y), Ratio(ls.z, lo.z));
        toWorld = (sc - V3.One).LengthSquared() < 1e-6f
          ? v => V3.Transform(new V3(v.x, v.y, v.z), rot) + pos
          : v => V3.Transform(new V3(v.x * sc.X, v.y * sc.Y, v.z * sc.Z), rot) + pos;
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
        source = mesh.GetInstanceID();
        var m = r.localToWorldMatrix;
        toWorld = v => new V3(m.m00 * v.x + m.m01 * v.y + m.m02 * v.z + m.m03, m.m10 * v.x + m.m11 * v.y + m.m12 * v.z + m.m13, m.m20 * v.x + m.m21 * v.y + m.m22 * v.z + m.m23);
      }
      else
      {
        continue;
      }
      var part = Read(mesh, toWorld, uvChannel, r.GetInstanceID(), source, triFrom);
      if (part == null)
      {
        skipped.Add(r.name + " (no UVs)");
        continue;
      }
      part.Name = r.name;
      part.RendererId = r.GetInstanceID();
      if (!BakerOf.TryGetValue(part.RendererId, out var baker))
      {
        baker = Match(r, bakers, !Foreign(r));
        BakerOf[part.RendererId] = baker;
      }
      part.Baker = baker;
      part.Key = baker?.AssetGUID ?? "";
      if (baker == null && r.name == Freehand.Helmet.MeshName && Freehand.Helmet.Live() is { } helmet)
      {
        part.Helmet = helmet;
        part.Key = Freehand.Helmet.Key(helmet);
      }
      if (baker == null && Pieces.PackOf(r) is { } pack)
      {
        part.Piece = pack;
        part.Key = Pieces.Key(pack);
      }
      part.Skinned = smr != null;
      if (part.Piece != null)
      {
        // An Armoury piece that "conforms" gets its positions bent to the armour on each place or move (same
        // triangles and UVs; Armoury agent, Dec 16): its rest copy is read again, not kept.
        RestCache.Remove(part.RendererId);
      }
      part.Rest = RestOf(part.RendererId, smr != null ? smr.sharedMesh : mesh, part.V.Length) ?? (smr != null ? RestByBones(smr, part.RendererId, part.V.Length) : null);
      part.StartGrid();
      Parts.Add(part);
    }
    LastBuildMs = watch.Elapsed.TotalMilliseconds;
    LastInfo = $"{Parts.Count} meshes, {Parts.Sum(p => p.Tri.Length / 3)} triangles, copied in {LastBuildMs:0} ms; baker of each: "
      + string.Join(", ", Parts.Select(p => $"{p.Name}={(p.Key == "" ? "none" : p.Key[..Math.Min(8, p.Key.Length)])}{(p.Helmet != null ? " (Mark VII helmet)" : "")}{(p.Piece != null ? " (Armoury piece)" : "")}"))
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

  static Part? Read(Mesh mesh, Func<UnityEngine.Vector3, V3> toWorld, int uvChannel, int rendererId, int source, Mesh? triFrom = null)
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
    if (Static.TryGetValue(rendererId, out var kept) && kept.Vertices == n && kept.Channel == uvChannel && kept.Mesh == source)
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
    var tm = triFrom ?? mesh;
    for (var s = 0; s < tm.subMeshCount; s++)
    {
      try
      {
        if (tm.GetSubMesh(s).topology != MeshTopology.Triangles)
        {
          continue;
        }
        var t = tm.GetTriangles(s);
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
    Static[rendererId] = (n, uvChannel, source, part.Uv, part.Uv0, part.Tri);
    return part;
  }

  /// <summary>The baker whose textures this renderer's material shows (the Painter binds each baker's output to its
  /// model's materials); with a single baker, that one (not for another mod's meshes: <paramref name="guess"/> false).</summary>
  static ArmyPainterModelBakerScope? Match(Renderer r, List<ArmyPainterModelBakerScope> bakers, bool guess = true)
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
    return guess && bakers.Count == 1 ? bakers[0] : null;
  }

  /// <summary>The Armoury draws this (shadow-only) skin as a copy without the triangles its pieces hide.</summary>
  static bool ArmouryDraws(Renderer r)
  {
    var copy = GameObject.Find("ArmouryHid_" + r.gameObject.name);
    return copy != null && copy.activeInHierarchy;
  }

  /// <summary>The mesh of the Armoury's drawn copy of a shadow-only skin (its triangles are the ones on show), or null.</summary>
  static Mesh? DrawnCopy(Renderer r)
  {
    var copy = GameObject.Find("ArmouryHid_" + r.gameObject.name);
    var mf = copy != null && copy.activeInHierarchy ? copy.GetComponent(Il2CppType.Of<MeshFilter>())?.TryCast<MeshFilter>() : null;
    return mf != null && mf.sharedMesh != null && mf.sharedMesh.isReadable ? mf.sharedMesh : null;
  }

  static int IndexCount(Mesh m)
  {
    var n = 0;
    for (var s = 0; s < m.subMeshCount; s++)
    {
      n += (int)m.GetIndexCount(s);
    }
    return n;
  }

  /// <summary>The nearest surface under a camera ray (both faces count).</summary>
  internal static Hit? Raycast(V3 o, V3 d)
  {
    Hit? best = null;
    var bestT = float.MaxValue;
    var only = Only;
    foreach (var p in Parts)
    {
      if ((only != null && !only(p)) || !RayBox(o, d, p.Min, p.Max, bestT))
      {
        continue;
      }
      if (p.Grid is { } grid)
      {
        // Cell by cell along the ray, nearest first, until a hit lies before the cell's far side (Dec 14: collecting
        // every triangle along the ray first kept Titan dabs at 11 ms with the grid on).
        var part = p;
        grid.Walk(o, d, ref _candidates, (buf, n, exit) =>
        {
          for (var k = 0; k < n; k++)
          {
            RayTri(part, buf[k], o, d, ref best, ref bestT);
          }
          return bestT <= exit;
        });
        continue;
      }
      for (var i = 0; i < p.Tri.Length; i += 3)
      {
        RayTri(p, i, o, d, ref best, ref bestT);
      }
    }
    return best;
  }

  /// <summary>One triangle (index offset i into Tri) against the ray: keeps it in best when it's the nearest so far.</summary>
  static void RayTri(Part p, int i, V3 o, V3 d, ref Hit? best, ref float bestT)
  {
    var v = p.V;
    var tri = p.Tri;
    var a = v[tri[i]];
    var e1 = v[tri[i + 1]] - a;
    var e2 = v[tri[i + 2]] - a;
    // Möller-Trumbore.
    var pv = V3.Cross(d, e2);
    var det = V3.Dot(e1, pv);
    if (MathF.Abs(det) < 1e-12f)
    {
      return;
    }
    var inv = 1f / det;
    var tv = o - a;
    var u = V3.Dot(tv, pv) * inv;
    if (u < 0 || u > 1)
    {
      return;
    }
    var qv = V3.Cross(tv, e1);
    var w = V3.Dot(d, qv) * inv;
    if (w < 0 || u + w > 1)
    {
      return;
    }
    var t = V3.Dot(e2, qv) * inv;
    if (t <= 0 || t >= bestT)
    {
      return;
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

  // Rest-pose vertices per renderer (they don't change; null when the mesh can't be read).
  static readonly Dictionary<int, V3[]?> RestCache = new();

  static V3[]? RestOf(int rendererId, Mesh? mesh, int n)
  {
    if (RestCache.TryGetValue(rendererId, out var kept) && (kept == null || kept.Length == n))
    {
      return kept;
    }
    V3[]? rest = null;
    try
    {
      if (mesh != null && !mesh.WasCollected && mesh.isReadable && mesh.vertexCount == n)
      {
        var vs = mesh.vertices.AsSpan();
        rest = new V3[n];
        for (var i = 0; i < n; i++)
        {
          rest[i] = new V3(vs[i].x, vs[i].y, vs[i].z);
        }
      }
    }
    catch (Exception)
    {
      rest = null;
    }
    RestCache[rendererId] = rest;
    return rest;
  }

  // Rest poses made by posing the skeleton (meshes the game doesn't let us read).
  static readonly Dictionary<int, V3[]?> RestBaked = new();

  /// <summary>
  /// A skinned mesh's rest pose when its vertices can't be read: every bone is put where the mesh's bind poses say it
  /// stood when the mesh was skinned, the mesh is copied (BakeMesh), and the bones go back, all within this frame.
  /// </summary>
  static V3[]? RestByBones(SkinnedMeshRenderer smr, int rendererId, int n)
  {
    if (RestBaked.TryGetValue(rendererId, out var kept) && (kept == null || kept.Length == n))
    {
      return kept;
    }
    V3[]? rest = null;
    var bones = smr.bones;
    var saved = new List<(Transform T, UnityEngine.Vector3 P, Quaternion R, UnityEngine.Vector3 S)>();
    try
    {
      var bind = smr.sharedMesh.bindposes;
      if (bones != null && bind != null && bones.Length == bind.Length && bones.Length > 0)
      {
        var order = new List<(int Depth, int I)>();
        for (var i = 0; i < bones.Length; i++)
        {
          if (bones[i] == null)
          {
            continue;
          }
          var d = 0;
          for (var t = bones[i].parent; t != null; t = t.parent)
          {
            d++;
          }
          order.Add((d, i));
        }
        order.Sort((a, b) => a.Depth.CompareTo(b.Depth));
        var toWorld = smr.transform.localToWorldMatrix;
        foreach (var (_, i) in order)
        {
          var t = bones[i];
          saved.Add((t, t.localPosition, t.localRotation, t.localScale));
        }
        foreach (var (_, i) in order)
        {
          var m = toWorld * bind[i].inverse;
          bones[i].SetPositionAndRotation(m.GetColumn(3), m.rotation);
        }
        var baked = new Mesh();
        smr.BakeMesh(baked, true);
        var vs = baked.vertices.AsSpan();
        if (vs.Length == n)
        {
          rest = new V3[n];
          for (var i = 0; i < n; i++)
          {
            rest[i] = new V3(vs[i].x, vs[i].y, vs[i].z);
          }
        }
        Object.Destroy(baked);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Rest pose: " + e.Message);
      rest = null;
    }
    finally
    {
      for (var k = saved.Count - 1; k >= 0; k--)
      {
        var (t, pos, rot, scale) = saved[k];
        t.localPosition = pos;
        t.localRotation = rot;
        t.localScale = scale;
      }
    }
    RestBaked[rendererId] = rest;
    return rest;
  }

  /// <summary>Connected pieces of a part's rest mesh (vertices welded by position): an island per triangle and its box.</summary>
  static void Islands(Part p, float weld)
  {
    if (p.Island != null || p.Rest is not { } rest)
    {
      return;
    }
    var tri = p.Tri;
    var parent = new int[rest.Length];
    for (var i = 0; i < parent.Length; i++)
    {
      parent[i] = i;
    }
    int Find(int x)
    {
      while (parent[x] != x)
      {
        parent[x] = parent[parent[x]];
        x = parent[x];
      }
      return x;
    }
    void Union(int a, int b)
    {
      a = Find(a);
      b = Find(b);
      if (a != b)
      {
        parent[a] = b;
      }
    }
    // Vertices split at UV seams share a position: weld them.
    var at = new Dictionary<(int, int, int), int>();
    var q = 1f / MathF.Max(weld, 1e-6f);
    for (var i = 0; i < rest.Length; i++)
    {
      var key = ((int)MathF.Round(rest[i].X * q), (int)MathF.Round(rest[i].Y * q), (int)MathF.Round(rest[i].Z * q));
      if (at.TryGetValue(key, out var first))
      {
        Union(i, first);
      }
      else
      {
        at[key] = i;
      }
    }
    for (var i = 0; i + 2 < tri.Length; i += 3)
    {
      Union(tri[i], tri[i + 1]);
      Union(tri[i], tri[i + 2]);
    }
    var ids = new Dictionary<int, int>();
    var island = new int[tri.Length / 3];
    var mins = new List<V3>();
    var maxs = new List<V3>();
    for (var t = 0; t < island.Length; t++)
    {
      var root = Find(tri[t * 3]);
      if (!ids.TryGetValue(root, out var id))
      {
        id = ids.Count;
        ids[root] = id;
        mins.Add(new V3(float.MaxValue));
        maxs.Add(new V3(float.MinValue));
      }
      island[t] = id;
      for (var k = 0; k < 3; k++)
      {
        var v = rest[tri[t * 3 + k]];
        mins[id] = V3.Min(mins[id], v);
        maxs[id] = V3.Max(maxs[id], v);
      }
    }
    p.Island = island;
    p.IslandMin = mins.ToArray();
    p.IslandMax = maxs.ToArray();
  }

  /// <summary>A piece's plane of symmetry. Its candidates are planes through the piece's centre across each of its
  /// principal axes (a gun lies at an angle in the rest pose), shifted a little either way; on up to 400 of its vertices,
  /// the plane whose mirror lands most often on another of its vertices wins (a gun's barrel axis isn't one; its width is).</summary>
  static (V3 Normal, float At, float Score) PieceSymmetry(Part p, int island, float tol)
  {
    p.Symmetry ??= new Dictionary<int, (V3, float, float)>();
    if (p.Symmetry.TryGetValue(island, out var kept))
    {
      return kept;
    }
    var rest = p.Rest!;
    var tri = p.Tri;
    var verts = new HashSet<int>();
    for (var t = 0; t < p.Island!.Length; t++)
    {
      if (p.Island[t] == island)
      {
        verts.Add(tri[t * 3]);
        verts.Add(tri[t * 3 + 1]);
        verts.Add(tri[t * 3 + 2]);
      }
    }
    var cell = tol * 2;
    var q = 1f / cell;
    (int, int, int) Key(V3 v) => ((int)MathF.Floor(v.X * q), (int)MathF.Floor(v.Y * q), (int)MathF.Floor(v.Z * q));
    var grid = new HashSet<(int, int, int)>();
    var centre = V3.Zero;
    foreach (var i in verts)
    {
      grid.Add(Key(rest[i]));
      centre += rest[i];
    }
    centre /= Math.Max(1, verts.Count);
    bool Near(V3 v)
    {
      var (x, y, z) = Key(v);
      for (var dx = -1; dx <= 1; dx++)
      {
        for (var dy = -1; dy <= 1; dy++)
        {
          for (var dz = -1; dz <= 1; dz++)
          {
            if (grid.Contains((x + dx, y + dy, z + dz)))
            {
              return true;
            }
          }
        }
      }
      return false;
    }
    // Covariance of the piece's vertices and its eigenvectors (Jacobi).
    double xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
    foreach (var i in verts)
    {
      var d = rest[i] - centre;
      xx += d.X * d.X; xy += d.X * d.Y; xz += d.X * d.Z; yy += d.Y * d.Y; yz += d.Y * d.Z; zz += d.Z * d.Z;
    }
    var axes = Eigenvectors(new[,] { { xx, xy, xz }, { xy, yy, yz }, { xz, yz, zz } });
    var list = verts.ToList();
    var step = Math.Max(1, list.Count / 400);
    var sample = new List<V3>();
    for (var k = 0; k < list.Count; k += step)
    {
      sample.Add(rest[list[k]]);
    }
    var best = (Normal: V3.UnitX, At: 0f, Score: 0f);
    foreach (var n0 in axes.Concat(new[] { V3.UnitX, V3.UnitY, V3.UnitZ }))
    {
      var n = V3.Normalize(n0);
      float lo = float.MaxValue, hi = float.MinValue;
      foreach (var v in sample)
      {
        var d = V3.Dot(v, n);
        lo = MathF.Min(lo, d);
        hi = MathF.Max(hi, d);
      }
      var extent = hi - lo;
      if (extent <= cell * 2)
      {
        continue;
      }
      var mid = V3.Dot(centre, n);
      for (var k = -20; k <= 20; k++)
      {
        var at = mid + k * extent * 0.005f;
        var hits = 0;
        foreach (var v in sample)
        {
          if (Near(v - 2f * (V3.Dot(v, n) - at) * n))
          {
            hits++;
          }
        }
        var score = sample.Count > 0 ? (float)hits / sample.Count : 0;
        if (score > best.Score)
        {
          best = (n, at, score);
        }
      }
    }
    p.Symmetry[island] = best;
    return best;
  }

  /// <summary>The eigenvectors of a symmetric 3x3 matrix (Jacobi rotations).</summary>
  static V3[] Eigenvectors(double[,] a)
  {
    var v = new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
    for (var sweep = 0; sweep < 32; sweep++)
    {
      var off = Math.Abs(a[0, 1]) + Math.Abs(a[0, 2]) + Math.Abs(a[1, 2]);
      if (off < 1e-12)
      {
        break;
      }
      for (var pi = 0; pi < 2; pi++)
      {
        for (var qi = pi + 1; qi < 3; qi++)
        {
          if (Math.Abs(a[pi, qi]) < 1e-15)
          {
            continue;
          }
          var theta = (a[qi, qi] - a[pi, pi]) / (2 * a[pi, qi]);
          var t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
          if (theta == 0)
          {
            t = 1;
          }
          var c = 1 / Math.Sqrt(t * t + 1);
          var sn = t * c;
          for (var k = 0; k < 3; k++)
          {
            var akp = a[k, pi];
            var akq = a[k, qi];
            a[k, pi] = c * akp - sn * akq;
            a[k, qi] = sn * akp + c * akq;
          }
          for (var k = 0; k < 3; k++)
          {
            var apk = a[pi, k];
            var aqk = a[qi, k];
            a[pi, k] = c * apk - sn * aqk;
            a[qi, k] = sn * apk + c * aqk;
          }
          for (var k = 0; k < 3; k++)
          {
            var vkp = v[k, pi];
            var vkq = v[k, qi];
            v[k, pi] = c * vkp - sn * vkq;
            v[k, qi] = sn * vkp + c * vkq;
          }
        }
      }
    }
    return new[]
    {
      new V3((float)v[0, 0], (float)v[1, 0], (float)v[2, 0]),
      new V3((float)v[0, 1], (float)v[1, 1], (float)v[2, 1]),
      new V3((float)v[0, 2], (float)v[1, 2], (float)v[2, 2]),
    };
  }

  /// <summary>The closest rest-pose surface point of a part to q within maxDist (optionally on one island only).</summary>
  static (int Tri, float U, float W, float D2)? ClosestRest(Part p, V3 q, float maxDist, int island)
  {
    if (p.Rest is not { } rest)
    {
      return null;
    }
    var tri = p.Tri;
    var best = maxDist * maxDist;
    (int, float, float, float)? found = null;
    for (var t = 0; t * 3 + 2 < tri.Length; t++)
    {
      if (island >= 0 && p.Island != null && p.Island[t] != island)
      {
        continue;
      }
      var a = rest[tri[t * 3]];
      var b = rest[tri[t * 3 + 1]];
      var c = rest[tri[t * 3 + 2]];
      if (V3.DistanceSquared(V3.Clamp(q, V3.Min(a, V3.Min(b, c)), V3.Max(a, V3.Max(b, c))), q) > best)
      {
        continue;
      }
      var (pt, u, w) = ClosestOnTriangle(q, a, b, c);
      var d2 = V3.DistanceSquared(pt, q);
      if (d2 < best)
      {
        best = d2;
        found = (t, u, w, d2);
      }
    }
    return found;
  }

  /// <summary>A posed hit on a part's triangle at barycentric weights (u for b, w for c).</summary>
  static Hit HitOn(Part p, int t, float u, float w)
  {
    var tri = p.Tri;
    int i0 = tri[t * 3], i1 = tri[t * 3 + 1], i2 = tri[t * 3 + 2];
    var b0 = 1 - u - w;
    var a = p.V[i0];
    var b = p.V[i1];
    var c = p.V[i2];
    var n = V3.Cross(b - a, c - a);
    return new Hit
    {
      Part = p,
      Tri = t,
      Pos = a * b0 + b * u + c * w,
      Normal = n.LengthSquared() > 1e-24f ? V3.Normalize(n) : V3.UnitY,
      Uv = p.Uv[i0] * b0 + p.Uv[i1] * u + p.Uv[i2] * w,
      Uv0 = p.Uv0[i0] * b0 + p.Uv0[i1] * u + p.Uv0[i2] * w,
    };
  }

  /// <summary>Barycentric weights (of b and c) of a point on triangle abc.</summary>
  static (float U, float W) Bary(V3 p, V3 a, V3 b, V3 c)
  {
    var v0 = b - a;
    var v1 = c - a;
    var v2 = p - a;
    float d00 = V3.Dot(v0, v0), d01 = V3.Dot(v0, v1), d11 = V3.Dot(v1, v1), d20 = V3.Dot(v2, v0), d21 = V3.Dot(v2, v1);
    var den = d00 * d11 - d01 * d01;
    if (MathF.Abs(den) < 1e-30f)
    {
      return (0, 0);
    }
    return ((d11 * d20 - d01 * d21) / den, (d00 * d21 - d01 * d20) / den);
  }

  /// <summary>Last mirror decision, for the dev bridge.</summary>
  internal static string LastMirror = "";

  /// <summary>
  /// The mirror of a hit, found on the rest pose (Andreas, Dec 13: painting a Necron's right arm put paint on its spine;
  /// "the expected behavior would be the same part on the other arm ... the same orb on the opposite side" of the gun).
  /// First the unit's left-right plane (rest x = 0) across all skinned meshes: the other arm, leg, shoulder. If no surface
  /// lies there, the hit's own piece (a gun, a banner) across its own middle, along x, then z. Only a point that sits on
  /// the surface (within a fraction of a percent of the unit's size) counts: no guessing on the posed model.
  /// <paramref name="available"/> is false when the part's mesh couldn't be read (the caller falls back).
  /// </summary>
  internal static Hit? MirrorInRest(Hit h, float radius, out bool available)
  {
    var p = h.Part;
    LastMirror = "";
    available = p.Rest != null;
    if (p.Rest is not { } rest)
    {
      return null;
    }
    var tri = p.Tri;
    var t0 = h.Tri * 3;
    var (u0, w0) = Bary(h.Pos, p.V[tri[t0]], p.V[tri[t0 + 1]], p.V[tri[t0 + 2]]);
    var r = rest[tri[t0]] * (1 - u0 - w0) + rest[tri[t0 + 1]] * u0 + rest[tri[t0 + 2]] * w0;
    // Sizes in rest units: the unit's rest box (its skinned meshes, or this rigid mesh) and the brush radius scaled
    // from posed to rest.
    var min = new V3(float.MaxValue);
    var max = new V3(float.MinValue);
    var pmin = new V3(float.MaxValue);
    var pmax = new V3(float.MinValue);
    foreach (var q in Parts)
    {
      if (q.Rest == null || q.Skinned != p.Skinned || (!p.Skinned && q != p))
      {
        continue;
      }
      foreach (var v in q.Rest)
      {
        min = V3.Min(min, v);
        max = V3.Max(max, v);
      }
      pmin = V3.Min(pmin, q.Min);
      pmax = V3.Max(pmax, q.Max);
    }
    var size = V3.Distance(min, max);
    var scale = size / MathF.Max(1e-6f, V3.Distance(pmin, pmax));
    var tol = MathF.Max(size * 0.004f, 1e-5f);
    var same = radius * scale;
    // 1. The unit's left-right plane.
    if (p.Skinned)
    {
      if (MathF.Abs(r.X) < same)
      {
        LastMirror = $"middle (rest x {r.X:0.000})";
        return null;
      }
      var m = new V3(-r.X, r.Y, r.Z);
      Part? bestPart = null;
      (int Tri, float U, float W, float D2)? best = null;
      foreach (var q in Parts)
      {
        if (!q.Skinned || q.Rest == null)
        {
          continue;
        }
        if (ClosestRest(q, m, best is { } b0 ? MathF.Sqrt(b0.D2) : tol, -1) is { } f)
        {
          best = f;
          bestPart = q;
        }
      }
      if (best is { } b && bestPart != null)
      {
        LastMirror = $"unit plane: {bestPart.Name} ({MathF.Sqrt(b.D2) / size * 100:0.00}% off)";
        return HitOn(bestPart, b.Tri, b.U, b.W);
      }
    }
    // 2. The hit's own piece (a gun, a banner) across its own plane of symmetry, found from its vertices: the axis and
    // offset where most of them land on another of its vertices (a gun's barrel axis isn't one; its width is).
    Islands(p, tol * 0.25f);
    var isl = p.Island![h.Tri];
    var sym = PieceSymmetry(p, isl, tol);
    LastMirror = $"piece {isl}: best plane normal {sym.Normal}, {sym.Score * 100:0}% symmetric";
    if (sym.Score >= 0.5f)
    {
      var m = r - 2f * (V3.Dot(r, sym.Normal) - sym.At) * sym.Normal;
      if (V3.Distance(m, r) < tol * 4)
      {
        LastMirror = "on the piece's own middle";
        return null;
      }
      if (ClosestRest(p, m, tol * 2, isl) is { } f)
      {
        LastMirror = $"piece {isl} across its own plane ({sym.Score * 100:0}% symmetric, {MathF.Sqrt(f.D2) / size * 100:0.00}% off)";
        return HitOn(p, f.Tri, f.U, f.W);
      }
    }
    LastMirror += ", no symmetric surface";
    return null;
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
    var only = DabOnly ?? Only;
    foreach (var p in Parts)
    {
      if (only != null && !only(p))
      {
        continue;
      }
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

  /// <summary>
  /// A stamp of screen coverage (the Text tool's letters): every texel whose surface point shows on screen under the
  /// mask takes paint, weighted by the mask there, so the letters read upright from the camera and follow the surface.
  /// What shows comes from a depth buffer over the mask's box, drawn from the triangles there (on big meshes those the
  /// grid finds between depths zLo and zHi, which the caller probed): no ray per pixel. Only surfaces facing the camera
  /// the way the one under the cursor does take paint (<paramref name="side"/> 1: front faces, -1: back faces), and none
  /// seen edge-on. Returns the texels touched.
  /// </summary>
  internal static int StampMask(ScreenMask mask, CamView cam, float zLo, float zHi, int side, Func<Part, ModelPaint?> paintFor, out string info)
  {
    int mw = mask.W, mh = mask.H;
    var depth = new float[mw * mh];
    Array.Fill(depth, float.MaxValue);
    var only = Only;
    var dabOnly = DabOnly ?? Only;
    // Rays through the box's corners: the slice of space the grid is asked for, and the texels under the box.
    var corners = new[] { cam.Ray(mask.X0, mask.Y0), cam.Ray(mask.X0 + mw, mask.Y0), cam.Ray(mask.X0, mask.Y0 + mh), cam.Ray(mask.X0 + mw, mask.Y0 + mh) };
    var sliceMin = new V3(float.MaxValue);
    var sliceMax = new V3(float.MinValue);
    foreach (var (o, d) in corners)
    {
      var along = V3.Dot(d, cam.Fwd);
      if (along < 1e-4f)
      {
        continue;
      }
      var start = V3.Dot(o - cam.Pos, cam.Fwd);
      foreach (var z in new[] { MathF.Max(zLo, start), MathF.Max(zHi, start) })
      {
        var q = o + d * ((z - start) / along);
        sliceMin = V3.Min(sliceMin, q);
        sliceMax = V3.Max(sliceMax, q);
      }
    }
    if (sliceMin.X > sliceMax.X)
    {
      info = "the letters' box isn't in front of the camera";
      return 0;
    }
    var kept = new List<(Part P, List<int> Tris)>();
    int seen = 0, over = 0;
    foreach (var p in Parts)
    {
      if ((only != null && !only(p)) || !BoxOnMask(p.Min, p.Max, mask, cam))
      {
        continue;
      }
      var grid = p.Grid;
      if (grid != null && (p.Min.X > sliceMax.X || p.Min.Y > sliceMax.Y || p.Min.Z > sliceMax.Z || p.Max.X < sliceMin.X || p.Max.Y < sliceMin.Y || p.Max.Z < sliceMin.Z))
      {
        continue;
      }
      var found = grid != null ? grid.Query(sliceMin, sliceMax, ref _candidates) : -1;
      var count = found >= 0 ? found : p.Tri.Length / 3;
      var list = new List<int>();
      for (var k = 0; k < count; k++)
      {
        var i = found >= 0 ? _candidates[k] : k * 3;
        if (DepthOf(p, i, mask, cam, depth))
        {
          list.Add(i);
        }
      }
      seen += count;
      over += list.Count;
      if (list.Count > 0)
      {
        kept.Add((p, list));
      }
    }
    var touched = 0;
    var painted = 0;
    // Texels counted once (neighbouring triangles share the texels along their edges, and UV islands may overlap): the
    // count said is texels inked, not touches.
    var inked = new HashSet<long>();
    var outOfPart = 0;
    var paints = new Dictionary<ModelPaint, long>();
    foreach (var (p, list) in kept)
    {
      if (dabOnly != null && !dabOnly(p))
      {
        continue;
      }
      var mp = paintFor(p);
      if (mp?.Current == null)
      {
        continue;
      }
      if (!paints.TryGetValue(mp, out var paintKey))
      {
        paints[mp] = paintKey = (long)paints.Count << 32;
      }
      var size = mp.Size;
      var v = p.V;
      var uv = p.Uv;
      var tri = p.Tri;
      foreach (var i in list)
      {
        var a = v[tri[i]];
        var b = v[tri[i + 1]];
        var c = v[tri[i + 2]];
        var e1 = b - a;
        var e2 = c - a;
        var n = V3.Cross(e1, e2);
        var nl = n.Length();
        if (nl < 1e-12f)
        {
          continue;
        }
        var toCam = cam.Pos - (a + b + c) / 3f;
        var facing = side * V3.Dot(n, toCam) / (nl * MathF.Max(toCam.Length(), 1e-9f));
        // Facing away, or seen edge-on (the letters would smear along it).
        if (facing < 0.08f)
        {
          continue;
        }
        // How far this surface may lie behind the depth buffer and still be what shows: a pixel and a half, more on a
        // slanted surface (its depth changes faster from pixel to pixel), as a share of the depth.
        var slope = MathF.Min(8f, MathF.Sqrt(MathF.Max(0f, 1f - facing * facing)) / facing);
        var tolerance = cam.PixelAt1 * (1.5f + 1.5f * slope);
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
        float bx0 = MathF.Min(ua.X, MathF.Min(ub.X, uc.X)), bx1 = MathF.Max(ua.X, MathF.Max(ub.X, uc.X));
        float by0 = MathF.Min(ua.Y, MathF.Min(ub.Y, uc.Y)), by1 = MathF.Max(ua.Y, MathF.Max(ub.Y, uc.Y));
        // The box's corners on this triangle's plane, in texels: only texels within them can be under the mask (a big
        // triangle with the letters on a corner of it).
        float g11 = V3.Dot(e1, e1), g12 = V3.Dot(e1, e2), g22 = V3.Dot(e2, e2);
        var detG = g11 * g22 - g12 * g12;
        if (detG < 1e-20f)
        {
          continue;
        }
        float i11 = g22 / detG, i12 = -g12 / detG, i22 = g11 / detG;
        float cx0 = float.MaxValue, cx1 = float.MinValue, cy0 = float.MaxValue, cy1 = float.MinValue;
        var bounded = true;
        foreach (var (o, d) in corners)
        {
          var den = V3.Dot(d, n);
          var along = MathF.Abs(den) < 1e-12f * nl ? -1f : V3.Dot(a - o, n) / den;
          if (along <= 0)
          {
            // The corner's ray doesn't meet the plane in front of the camera: no bound from the corners.
            bounded = false;
            break;
          }
          var rp = o + d * along - a;
          float r1 = V3.Dot(e1, rp), r2 = V3.Dot(e2, rp);
          var s0 = i11 * r1 + i12 * r2;
          var t0 = i12 * r1 + i22 * r2;
          var qu = ua.X + s0 * f1.X + t0 * f2.X;
          var qv = ua.Y + s0 * f1.Y + t0 * f2.Y;
          cx0 = MathF.Min(cx0, qu);
          cx1 = MathF.Max(cx1, qu);
          cy0 = MathF.Min(cy0, qv);
          cy1 = MathF.Max(cy1, qv);
        }
        if (bounded)
        {
          bx0 = MathF.Max(bx0, cx0);
          bx1 = MathF.Min(bx1, cx1);
          by0 = MathF.Max(by0, cy0);
          by1 = MathF.Min(by1, cy1);
        }
        int x0 = (int)MathF.Floor(bx0) - 1, x1 = (int)MathF.Ceiling(bx1) + 1;
        int y0 = (int)MathF.Floor(by0) - 1, y1 = (int)MathF.Ceiling(by1) + 1;
        if (x1 < x0 || y1 < y0 || (long)(x1 - x0) * (y1 - y0) > 4_000_000)
        {
          continue;
        }
        // Texels bigger than a screen pixel (seen up close) average a few samples each, so letter edges stay smooth.
        cam.Project(a, out var pax, out var pay, out _);
        cam.Project(b, out var pbx, out var pby, out _);
        cam.Project(c, out var pcx, out var pcy, out _);
        var screenArea = MathF.Abs((pbx - pax) * (pcy - pay) - (pcx - pax) * (pby - pay));
        var taps = Math.Clamp((int)MathF.Ceiling(MathF.Sqrt(screenArea / MathF.Abs(detF)) - 0.25f), 1, 4);
        // Texels up to 0.7 texel outside the triangle count too, as for a dab (bilinear sampling at UV island edges).
        var area = MathF.Abs(detF);
        var len0 = (uc - ub).Length();
        var len1 = f2.Length();
        var len2 = f1.Length();
        var invF = 1f / detF;
        var any = false;
        for (var y = y0; y <= y1; y++)
        {
          for (var x = x0; x <= x1; x++)
          {
            var qx = x + 0.5f - ua.X;
            var qy = y + 0.5f - ua.Y;
            var s = (qx * f2.Y - qy * f2.X) * invF;
            var t = (f1.X * qy - f1.Y * qx) * invF;
            var rest = 1 - s - t;
            if (rest * area < -0.7f * len0 || s * area < -0.7f * len1 || t * area < -0.7f * len2)
            {
              continue;
            }
            float sum = 0;
            for (var j = 0; j < taps; j++)
            {
              for (var k = 0; k < taps; k++)
              {
                // A point in the texel (its centre with one sample), as weights of the triangle's corners, clamped into it.
                var ox = (k + 0.5f) / taps - 0.5f;
                var oy = (j + 0.5f) / taps - 0.5f;
                var sc = MathF.Max(0, s + (ox * f2.Y - oy * f2.X) * invF);
                var tc = MathF.Max(0, t + (f1.X * oy - f1.Y * ox) * invF);
                var st = sc + tc;
                if (st > 1)
                {
                  sc /= st;
                  tc /= st;
                }
                if (!cam.Project(a + e1 * sc + e2 * tc, out var sx, out var sy, out var w))
                {
                  continue;
                }
                var px = (int)MathF.Floor(sx - mask.X0);
                var py = (int)MathF.Floor(sy - mask.Y0);
                // Off the mask, or hidden: something lies nearer at that pixel than this surface can.
                if (px < 0 || py < 0 || px >= mw || py >= mh || w > depth[py * mw + px] + tolerance * w)
                {
                  continue;
                }
                sum += mask.Sample(sx, sy);
              }
            }
            var wgt = sum / (taps * taps);
            if (wgt < 0.004f)
            {
              continue;
            }
            var tx = ((x % size) + size) % size;
            var ty = ((y % size) + size) % size;
            var took = mp.Touch(ty * size + tx, (byte)MathF.Min(255, wgt * 255 + 0.5f));
            if (took == 0 && inked.Add(paintKey | (uint)(ty * size + tx)))
            {
              touched++;
            }
            else if (took == 1)
            {
              outOfPart++;
            }
            any = true;
          }
        }
        if (any)
        {
          painted++;
        }
      }
    }
    info = $"{seen} triangles near, {over} over the letters' box, {painted} took paint{(outOfPart > 0 ? $", {outOfPart} texel touches kept out by Stay in part" : "")}";
    return touched;
  }

  /// <summary>A box (a part's) may show inside the mask's box on screen; true too when part of it is behind the camera.</summary>
  static bool BoxOnMask(V3 min, V3 max, ScreenMask mask, CamView cam)
  {
    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
    for (var k = 0; k < 8; k++)
    {
      var p = new V3((k & 1) == 0 ? min.X : max.X, (k & 2) == 0 ? min.Y : max.Y, (k & 4) == 0 ? min.Z : max.Z);
      if (!cam.Project(p, out var sx, out var sy, out _))
      {
        return true;
      }
      x0 = MathF.Min(x0, sx);
      y0 = MathF.Min(y0, sy);
      x1 = MathF.Max(x1, sx);
      y1 = MathF.Max(y1, sy);
    }
    return x1 >= mask.X0 && y1 >= mask.Y0 && x0 <= mask.X0 + mask.W && y0 <= mask.Y0 + mask.H;
  }

  /// <summary>One triangle (index offset i into Tri) into the depth buffer over the mask's box: the nearest depth per
  /// pixel centre. True when it lies over the box at all (its texels may be under the letters where it covers no pixel
  /// centre); false too when a corner is behind the camera.</summary>
  static bool DepthOf(Part p, int i, ScreenMask mask, CamView cam, float[] depth)
  {
    var v = p.V;
    var tri = p.Tri;
    if (!cam.Project(v[tri[i]], out var x0, out var y0, out var w0) || !cam.Project(v[tri[i + 1]], out var x1, out var y1, out var w1)
      || !cam.Project(v[tri[i + 2]], out var x2, out var y2, out var w2))
    {
      return false;
    }
    x0 -= mask.X0;
    x1 -= mask.X0;
    x2 -= mask.X0;
    y0 -= mask.Y0;
    y1 -= mask.Y0;
    y2 -= mask.Y0;
    float minX = MathF.Min(x0, MathF.Min(x1, x2)), maxX = MathF.Max(x0, MathF.Max(x1, x2));
    float minY = MathF.Min(y0, MathF.Min(y1, y2)), maxY = MathF.Max(y0, MathF.Max(y1, y2));
    if (maxX < 0 || maxY < 0 || minX > mask.W || minY > mask.H)
    {
      return false;
    }
    var area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0);
    if (MathF.Abs(area) < 1e-9f)
    {
      return true;
    }
    var inv = 1f / area;
    int xs = Math.Max(0, (int)MathF.Ceiling(minX - 0.5f)), xe = Math.Min(mask.W - 1, (int)MathF.Floor(maxX - 0.5f));
    int ys = Math.Max(0, (int)MathF.Ceiling(minY - 0.5f)), ye = Math.Min(mask.H - 1, (int)MathF.Floor(maxY - 0.5f));
    // Depth is interpolated as 1/w across the screen (perspective).
    float iw0 = 1f / w0, iw1 = 1f / w1, iw2 = 1f / w2;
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
        var k = y * mask.W + x;
        if (d < depth[k])
        {
          depth[k] = d;
        }
      }
    }
    return true;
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
