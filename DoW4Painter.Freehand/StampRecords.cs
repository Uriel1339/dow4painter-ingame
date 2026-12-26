using UnityEngine;
using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.Freehand;

/// <summary>
/// A stamp or fill kept as an object (Andreas, Dec 22: "you can't really change the color of the stencil? e.g. select
/// it and change it like a normal decal?"): what it is, where it sits on the surface and how it is painted. Its paint is
/// made from it (StampRecords.Raster) into layers of its own (PaintLayer.Record), so it can be selected, recoloured,
/// moved, scaled, turned, changed and deleted later, saved in paint.json with the paint (scheme codes carry it).
/// Kinds: "stamp" (a shape at a place), "fill" (a pattern over a zone), "band" (flames rising round a part).
/// </summary>
internal sealed class StampRecord
{
  public int Id { get; set; }
  /// <summary>Records made by one click on several models share it (a fill over the whole unit).</summary>
  public int Group { get; set; }
  public string Kind { get; set; } = "stamp";
  /// <summary>The shape's id (Shapes.All); for fills the pattern's shape.</summary>
  public string Shape { get; set; } = "";
  /// <summary>Shape "decal": the game decal's picture (GameDecals); Count then says which of its colour zones (1: all of
  /// them, the second and third in ColourB and ColourC when those are set).</summary>
  public string Decal { get; set; } = "";
  public int Count { get; set; }
  // Flames.
  public float Variation { get; set; } = 0.5f;
  public float Curl { get; set; } = 0.6f;
  public int Seed { get; set; } = 1;
  /// <summary>Band: the flames' height as a share of the part's.</summary>
  public float FlameHeight { get; set; } = 0.6f;
  // Fill.
  public string Pattern { get; set; } = "";
  public float Cell { get; set; } = 0.03f;
  /// <summary>Degrees, counter-clockwise: the pattern's angle (fill).</summary>
  public float Angle { get; set; }
  public float OffX { get; set; }
  public float OffY { get; set; }
  /// <summary>surface (the zone laid flat on its own), flat (from the camera that placed it) or box (fills only).</summary>
  public string Laid { get; set; } = "surface";
  /// <summary>Flat and box: the placing camera's right, up and forward (9 numbers) and the pattern's origin (3).</summary>
  public float[]? Plane { get; set; }
  public float[]? Origin { get; set; }
  /// <summary>Flat stamps: where the placing camera stood (3), and which way the surfaces it paints are wound (1: facing
  /// it; -1: the one clicked was seen from behind).</summary>
  public float[]? Eye { get; set; }
  public int Side { get; set; } = 1;
  /// <summary>Flat and box: how the meshes stood when it was placed, so its paint comes out the same in any pose. Stood:
  /// per mesh what carries its rest pose there (FlatPaint.Stood, 12 numbers). Meshes without: from their pose of the
  /// moment, carried back by points of the record's mesh (HeldBy, vertex numbers) to where they were (Held, 3 each).
  /// Neither in records from before Dec 26: the pose of the moment as it is.</summary>
  public Dictionary<string, float[]>? Stood { get; set; }
  public int[]? HeldBy { get; set; }
  public float[]? Held { get; set; }
  // Where (stamp): the mesh, the triangle and the point in it (weights of its corners 1 and 2).
  public string Mesh { get; set; } = "";
  public int Tri { get; set; } = -1;
  public float B1 { get; set; }
  public float B2 { get; set; }
  /// <summary>Degrees, counter-clockwise, against the part's up on its surface.</summary>
  public float Rot { get; set; }
  /// <summary>Mirrored on the surface's layout (it was placed seeing the surface from behind, e.g. a pad's inside), so it
  /// shows as it was seen.</summary>
  public bool Flip { get; set; }
  /// <summary>The shape's width and height in metres.</summary>
  public float Width { get; set; }
  public float Height { get; set; }
  /// <summary>"" one, "around", "along", "row" (to the end point).</summary>
  public string Repeat { get; set; } = "";
  public int Copies { get; set; } = 1;
  public float? Spacing { get; set; }
  public int EndTri { get; set; } = -1;
  public float EndB1 { get; set; }
  public float EndB2 { get; set; }
  // The zone: unit, part (all its colour zones) or colour (the part as Stay in part keeps to); the key clicked.
  public string Zone { get; set; } = "colour";
  public int ZoneKey { get; set; } = -1;
  // Colours: the first; the second (a fill's other squares, the flames' inner colour, a game decal's second colour
  // zone) or none; the third (a game decal's third zone) or none. A decal's zone without its own colour takes the first.
  public string ColourA { get; set; } = "#FFFFFF";
  public bool MetalA { get; set; }
  public string NameA { get; set; } = "";
  public string? ColourB { get; set; }
  public bool MetalB { get; set; }
  public string NameB { get; set; } = "";
  public string? ColourC { get; set; }
  public bool MetalC { get; set; }
  public string NameC { get; set; } = "";
  // Technique (the brush's when placed).
  public string Preset { get; set; } = "";
  public float Opacity { get; set; } = 1;
  public string Mask { get; set; } = "None";
  public float Lo { get; set; }
  public float Hi { get; set; } = 1;
  public float Floor { get; set; }
  public float Stipple { get; set; }
  public int StyleSeed { get; set; }
  public float Chips { get; set; }
  public string LayerKind { get; set; } = "paint";
  public float Smooth { get; set; } = -1;
  public bool Protect { get; set; }

  public StampRecord Clone()
  {
    var c = (StampRecord)MemberwiseClone();
    c.Plane = Plane?.ToArray();
    c.Origin = Origin?.ToArray();
    c.Eye = Eye?.ToArray();
    c.Held = Held?.ToArray();
    c.HeldBy = HeldBy?.ToArray();
    c.Stood = Stood?.ToDictionary(x => x.Key, x => x.Value.ToArray());
    return c;
  }

  /// <summary>Laid flat (or box) from the camera that placed it: no surface layout is needed.</summary>
  [System.Text.Json.Serialization.JsonIgnore]
  public bool FromCamera => Laid != "surface" && Plane is { Length: 9 } && Origin is { Length: 3 }
    && (Kind == "fill" || (Kind == "stamp" && Repeat == "" && Eye is { Length: 3 }));

  /// <summary>Back onto the surface: nothing of the camera kept.</summary>
  public void ToSurface()
  {
    Laid = "surface";
    Plane = Origin = Eye = Held = null;
    Stood = null;
    Side = 1;
    HeldBy = null;
  }

  [System.Text.Json.Serialization.JsonIgnore]
  public bool HasSecond => !string.IsNullOrEmpty(ColourB);

  [System.Text.Json.Serialization.JsonIgnore]
  public bool HasThird => !string.IsNullOrEmpty(ColourC);

  [System.Text.Json.Serialization.JsonIgnore]
  public FlameLook Look => new(Math.Max(1, Count), Variation, Curl, Seed);

  [System.Text.Json.Serialization.JsonIgnore]
  public string Title => Kind switch
  {
    "fill" => $"fill {Pattern} {Cell * 100:0.##} cm",
    "band" => $"flame band x{Count}",
    _ => $"{(Shape == "decal" ? "decal " + GameDecals.NameOf(Decal) : Shapes.Find(Shape)?.Name ?? Shape)}{(Repeat != "" ? $" x{Copies} {Repeat}" : "")}",
  };
}

/// <summary>
/// Stamps and fills as objects: placing, making their paint, selecting, changing, moving, deleting and reordering them,
/// each one undo step (Store.RecordStep). A record's paint is laid on the zone's surface layout (SurfaceLayout: the zone
/// unfolded on its own, from the mesh, never the camera), so it is the same from every view and can be made again after
/// any change; or flat from the camera that placed it (FlatPaint), which needs no layout and crosses separate pieces. Brush paint over a record covers it as paint covers paint; the covered share stays covered when the
/// record is made again (PaintLayer.Eroded). The selected record is outlined in the bake and, with Stay in part, is the
/// area the brush keeps to (Brush.BeginStroke); Protect leaves it open then.
/// </summary>
internal static class StampRecords
{
  // --- Selection ---

  internal static ModelPaint? SelPaint { get; private set; }
  internal static int SelId { get; private set; }

  internal static StampRecord? Selected =>
    SelPaint != null && SelPaint.Scheme == Game.SchemeId ? SelPaint.Records.FirstOrDefault(r => r.Id == SelId) : null;

  internal static void Select(ModelPaint? mp, int id)
  {
    if (SelPaint == mp && SelId == id)
    {
      return;
    }
    SelPaint = mp;
    SelId = mp == null ? 0 : id;
    Brush.RequestBake();
  }

  internal static void Deselect() => Select(null, 0);

  /// <summary>A model's records gone (cleared): its selection and cached layouts with it.</summary>
  internal static void Forget(ModelPaint mp)
  {
    if (SelPaint == mp)
    {
      SelPaint = null;
      SelId = 0;
    }
  }

  // --- Layouts ---

  /// <summary>One region of a mesh laid out: its triangles (mesh triangle numbers), their layout, and a texel's size in
  /// the world there.</summary>
  sealed class Region
  {
    public Part P = null!;
    public int[] Tris = Array.Empty<int>();
    public SurfaceLayout Layout = null!;
    public Dictionary<int, int> Slot = new();
    public float TexelWorld;
  }

  static readonly Dictionary<string, List<Region>> Layouts = new();
  // Layouts given up (SurfaceLayout.Run.LimitMs), with what to tell the player: not tried again on every call.
  static readonly Dictionary<string, string> GivenUp = new();

  /// <summary>Zones of more triangles than this are laid out on a worker thread (smaller ones took 135 ms at most, on
  /// 681 zones of Space Marines and the Gargant, Dec 26).</summary>
  const int BigZone = 2000;
  /// <summary>The longest a layout may take on the worker thread: the game runs on meanwhile, so a slower PC gets the
  /// Gargant's hull too (263354 triangles in one piece).</summary>
  const double WorkerLimitMs = 180000;
  /// <summary>What a call says when a layout it needs is being worked out; nothing was changed then.</summary>
  internal const string Working = "Working out this part's surface...";

  /// <summary>A zone's regions laid out, or why not, and the log's lines.</summary>
  sealed record Worked(List<Region>? Regions, string Why, List<string> Log);

  static readonly LayoutQueue<Worked> Queue = new();
  static int _queueModel, _saidSeconds;
  // The change that waits for its layout: the next change to the same record goes on from it.
  static List<(ModelPaint Mp, StampRecord Rec)>? _waitingEdit;

  /// <summary>A stamp, fill or change waits for its layout.</summary>
  internal static bool Awaited => Queue.Awaited;

  /// <summary>After a call that said Working: what to do once that layout is done. A change (<paramref name="alone"/>)
  /// takes the place of any other that waits: it has them in it (Edited).</summary>
  internal static void WhenReady(Action then, bool alone) => Queue.WhenReady(() =>
  {
    _waitingEdit = null;
    then();
  }, alone);

  /// <summary>Whatever waits for a layout is let go (the layout itself is still finished and kept).</summary>
  internal static void DropWaiting()
  {
    _waitingEdit = null;
    if (Queue.Drop())
    {
      Stencil.LastResult = "stencil: the one that waited was let go";
    }
  }

  /// <summary>Layouts under way stopped (another unit, the Painter left, the game quits).</summary>
  internal static void StopLayouts()
  {
    _waitingEdit = null;
    if (Queue.Stop())
    {
      Stencil.LastResult = "stencil: not placed, its unit is no longer on show";
    }
  }

  /// <summary>Every frame: a layout that is done is kept, and what waited for it goes on.</summary>
  internal static void Tick()
  {
    if (!Queue.Busy)
    {
      // Only between calls: a fill over many meshes needs all of its layouts at once.
      if (Layouts.Count > 48)
      {
        Layouts.Clear();
        GivenUp.Clear();
      }
      return;
    }
    if (!Game.PainterOpen || Game.Model?.GetInstanceID() != _queueModel)
    {
      StopLayouts();
      return;
    }
    Queue.Tick((key, task) =>
    {
      if (task.IsCompletedSuccessfully)
      {
        Take(key, task.Result, out _);
      }
    });
    if (Queue.Awaited && (int)Queue.Seconds is var s && s != _saidSeconds)
    {
      _saidSeconds = s;
      if (s > 0)
      {
        Stencil.LastResult = $"{Working} {s} s";
      }
    }
  }

  /// <summary>A zone's layouts kept (or that they were given up) and what they said logged.</summary>
  static List<Region>? Take(string key, Worked made, out string why)
  {
    foreach (var line in made.Log)
    {
      if (made.Regions == null)
      {
        Plugin.Logger.LogWarning(line);
      }
      else
      {
        Plugin.Logger.LogInfo(line);
      }
    }
    why = made.Why;
    if (made.Regions == null)
    {
      GivenUp[key] = made.Why;
      return null;
    }
    Layouts[key] = made.Regions;
    return made.Regions;
  }

  internal static Func<ushort, bool> ZoneTest(string zone, int key) =>
    k => k != ushort.MaxValue && (zone == "unit" || key < 0 || (zone == "colour" ? k == key : k / 32 == key / 32));

  /// <summary>The mesh of a model a record is on: by name, else the first of the model's.</summary>
  internal static Part? MeshOf(ModelPaint mp, string name)
  {
    Mesh3D.Build();
    var parts = Mesh3D.Current.Where(p => p.Key == mp.Model && p.AnyBaker != null).ToList();
    return parts.FirstOrDefault(p => p.Name == name) ?? parts.FirstOrDefault();
  }

  /// <summary>
  /// The regions a record is laid on: the zone's triangles of the mesh (those with any of four points in the zone),
  /// split by body part for the whole unit, each region unfolded (SurfaceLayout). A single stamp on the whole unit takes
  /// the surface round its point only (within reach of its size), so it isn't cut where body parts meet. Cached per
  /// mesh, zone and (for such stamps) point.
  /// </summary>
  /// <summary>The triangles without the second copy of any face that has the same three corners (either winding); the
  /// triangle clicked (<paramref name="first"/>) is the copy kept.</summary>
  static List<int> OneOfEachFace(Part p, List<int> tris, int first, out int twins)
  {
    twins = 0;
    var v = p.V;
    var tri = p.Tri;
    // Corners compared at a 0.1 mm grid in world space.
    static (long, long, long) Q(System.Numerics.Vector3 x) => ((long)MathF.Round(x.X * 1e4f), (long)MathF.Round(x.Y * 1e4f), (long)MathF.Round(x.Z * 1e4f));
    var seen = new HashSet<((long, long, long), (long, long, long), (long, long, long))>();
    var kept = new List<int>(tris.Count);
    var order = first >= 0 && tris.Contains(first) ? tris.Where(t => t != first).Prepend(first) : tris;
    foreach (var t in order)
    {
      var c = new[] { Q(v[tri[3 * t]]), Q(v[tri[3 * t + 1]]), Q(v[tri[3 * t + 2]]) };
      Array.Sort(c);
      if (seen.Add((c[0], c[1], c[2])))
      {
        kept.Add(t);
      }
      else
      {
        twins++;
      }
    }
    return kept;
  }

  /// <summary>The regions (see above); null with Working while a big zone's are worked out on the worker thread, and null
  /// with what to tell the player when their surface can't be laid flat.</summary>
  static List<Region>? RegionsFor(Part p, ModelMaps maps, StampRecord rec, out string why)
  {
    why = "";
    var local = rec.Kind == "stamp" && rec.Zone == "unit" && rec.Repeat == "" && rec.Tri >= 0;
    var reach = MathF.Max(rec.Width, rec.Height) * 0.9f + 0.01f;
    var key = $"{p.RendererId}|{p.Tri.Length}|{maps.Size}|{rec.Zone}|{rec.ZoneKey}|{(local ? $"{rec.Tri}|{MathF.Round(reach * 200)}" : "")}|{(rec.Kind != "fill" && rec.Zone == "unit" && !local ? rec.Tri : -1)}";
    if (Layouts.TryGetValue(key, out var cached))
    {
      return cached;
    }
    if (GivenUp.TryGetValue(key, out var gaveUp))
    {
      why = gaveUp;
      return null;
    }
    if (Queue.Has(key))
    {
      why = Working;
      return null;
    }
    var test = ZoneTest(rec.Zone, rec.ZoneKey);
    var uvs = p.Uv;
    var size = maps.Size;
    ushort KeyAt(V2 uv)
    {
      int x = (int)((uv.X - MathF.Floor(uv.X)) * size), y = (int)((uv.Y - MathF.Floor(uv.Y)) * size);
      return maps.Part[Math.Clamp(y, 0, size - 1) * size + Math.Clamp(x, 0, size - 1)];
    }
    var tri = p.Tri;
    var v = p.V;
    var nt = tri.Length / 3;
    V3? anchor = null;
    if (rec.Tri >= 0 && rec.Tri < nt)
    {
      var t0 = rec.Tri * 3;
      anchor = v[tri[t0]] * (1 - rec.B1 - rec.B2) + v[tri[t0 + 1]] * rec.B1 + v[tri[t0 + 2]] * rec.B2;
    }
    var groups = new Dictionary<int, List<int>>();
    for (var t = 0; t < nt; t++)
    {
      int ia = tri[3 * t], ib = tri[3 * t + 1], ic = tri[3 * t + 2];
      V2 a = uvs[ia], b = uvs[ib], c = uvs[ic];
      var mid = (a + b + c) / 3;
      var group = -1;
      foreach (var q in new[] { mid, mid + (a - mid) * 0.7f, mid + (b - mid) * 0.7f, mid + (c - mid) * 0.7f })
      {
        var k = KeyAt(q);
        if (test(k))
        {
          group = rec.Zone == "unit" ? k / 32 : 0;
          break;
        }
      }
      if (group < 0 && t == rec.Tri)
      {
        // The triangle clicked is in it whatever its sample points say (a sliver at the zone's edge).
        group = rec.Zone == "unit" ? Math.Max(0, rec.ZoneKey) / 32 : 0;
      }
      if (group < 0)
      {
        continue;
      }
      if (local)
      {
        var m = (v[ia] + v[ib] + v[ic]) / 3;
        if (V3.Distance(m, anchor!.Value) > reach)
        {
          continue;
        }
        group = 0;
      }
      (groups.TryGetValue(group, out var list) ? list : groups[group] = new List<int>()).Add(t);
    }
    // A stamp (with Repeat) or flame band on the whole unit: the body part it is on only.
    if (rec.Kind != "fill" && rec.Zone == "unit" && !local)
    {
      var with = groups.Where(g => g.Value.Contains(rec.Tri)).Select(g => g.Key).ToList();
      groups = groups.Where(g => with.Contains(g.Key)).ToDictionary(g => g.Key, g => g.Value);
    }
    if (groups.Sum(g => g.Value.Count) <= BigZone)
    {
      return Take(key, LayOut(p, groups, rec.Tri, size, $"{rec.Zone} {rec.ZoneKey}", new SurfaceLayout.Run()), out why);
    }
    // The part's arrays are .NET copies made once per pose and never written again (Mesh3D), so the worker reads them.
    int clicked = rec.Tri;
    var zone = $"{rec.Zone} {rec.ZoneKey}";
    _queueModel = Game.Model?.GetInstanceID() ?? 0;
    Queue.Ask(key, stop => LayOut(p, groups, clicked, size, zone, new SurfaceLayout.Run
    {
      LimitMs = WorkerLimitMs, Threads = Math.Max(1, Environment.ProcessorCount / 2), Background = true, Stop = stop,
    }));
    why = Working;
    return null;
  }

  /// <summary>Groups of a mesh's triangles each laid out as a region. Works on any thread: it reads the part's .NET arrays
  /// only, nothing of Unity's.</summary>
  static Worked LayOut(Part p, Dictionary<int, List<int>> groups, int clicked, int size, string zone, SurfaceLayout.Run run)
  {
    var log = new List<string>();
    var tri = p.Tri;
    var v = p.V;
    var regions = new List<Region>();
    var count = 0;
    try
    {
      foreach (var (_, all) in groups.OrderBy(g => g.Key))
      {
        // A face modelled twice, back to back (God Machines' Titan draws its faces from both sides this way), folds the
        // layout over itself: one of each pair is laid out; the other shares its texels.
        var list = OneOfEachFace(p, all, clicked, out var twins);
        if (twins > 0)
        {
          log.Add($"Freehand: layout of {p.Name}: {twins} faces modelled twice left out");
        }
        count = list.Count;
        var flat = new int[list.Count * 3];
        for (var i = 0; i < list.Count; i++)
        {
          flat[3 * i] = tri[3 * list[i]];
          flat[3 * i + 1] = tri[3 * list[i] + 1];
          flat[3 * i + 2] = tri[3 * list[i] + 2];
        }
        var shape = RestFits(p, list) ? p.Rest! : v;
        var lay = SurfaceLayout.Build(shape, v, flat, V3.UnitY, run);
        var r = new Region { P = p, Tris = list.ToArray(), Layout = lay };
        double area3 = 0, areaUv = 0;
        for (var i = 0; i < list.Count; i++)
        {
          r.Slot[list[i]] = i;
          int ia = flat[3 * i], ib = flat[3 * i + 1], ic = flat[3 * i + 2];
          area3 += V3.Cross(v[ib] - v[ia], v[ic] - v[ia]).Length() / 2;
          var e1 = (p.Uv[ib] - p.Uv[ia]) * size;
          var e2 = (p.Uv[ic] - p.Uv[ia]) * size;
          areaUv += MathF.Abs(e1.X * e2.Y - e1.Y * e2.X) / 2;
        }
        r.TexelWorld = areaUv > 0 ? (float)Math.Sqrt(area3 / areaUv) : 0.001f;
        regions.Add(r);
        log.Add($"Freehand: layout of {p.Name} {zone}: {lay.Describe()}");
      }
    }
    catch (OperationCanceledException)
    {
      throw;
    }
    catch (Exception e)
    {
      log.Add($"Freehand: layout of {p.Name} {zone} given up: {count} triangles, {e.GetType().Name}: {e.Message}");
      return new Worked(null, e is SurfaceLayout.TooLongException
        ? $"this part's surface is too detailed for stencils ({count} triangles); the brush works there"
        : "this part's surface can't be laid flat (see the log); the brush works there", log);
    }
    return new Worked(regions, regions.Count == 0 ? "no triangles of the zone found" : "", log);
  }

  /// <summary>The rest pose fits the triangles (their sizes against the pose's agree: the part isn't bent by skinning),
  /// so the layout is the same in every pose.</summary>
  static bool RestFits(Part p, List<int> tris)
  {
    var rest = p.Rest;
    if (rest == null || rest.Length != p.V.Length || tris.Count == 0)
    {
      return false;
    }
    var ratios = new List<float>(tris.Count);
    foreach (var t in tris)
    {
      int a = p.Tri[3 * t], b = p.Tri[3 * t + 1], c = p.Tri[3 * t + 2];
      var ar = V3.Cross(rest[b] - rest[a], rest[c] - rest[a]).Length();
      var ap = V3.Cross(p.V[b] - p.V[a], p.V[c] - p.V[a]).Length();
      if (ar > 1e-20f && ap > 1e-20f)
      {
        ratios.Add(ap / ar);
      }
    }
    if (ratios.Count < tris.Count / 2)
    {
      return false;
    }
    ratios.Sort();
    var med = ratios[ratios.Count / 2];
    var off = ratios.Count(r => MathF.Abs(r / med - 1) > 0.2f);
    return off <= ratios.Count / 10;
  }

  /// <summary>Where a point of a mesh triangle lies in its region's layout: the region, piece and u, v.</summary>
  static (Region R, int Piece, V2 At)? Locate(List<Region> regions, int tri, float b1, float b2)
  {
    foreach (var r in regions)
    {
      if (r.Slot.TryGetValue(tri, out var s))
      {
        var c = r.Layout.Corner;
        return (r, r.Layout.PieceOf[s], c[3 * s] * (1 - b1 - b2) + c[3 * s + 1] * b1 + c[3 * s + 2] * b2);
      }
    }
    return null;
  }

  // --- Making a record's paint ---

  internal readonly record struct Raster(byte[] A, byte[]? B, byte[]? C, int X0, int Y0, int X1, int Y1, int Texels, string Info);

  /// <summary>The mesh a record is on, its model's masks, and the meshes it is laid on: a stamp or band on its own, a fill
  /// or flat stamp on every mesh of the model. Null with the reason when they aren't known.</summary>
  static (Part P, ModelMaps Maps, List<Part> On)? PartsFor(ModelPaint mp, StampRecord rec, out string why)
  {
    why = "";
    if (MeshOf(mp, rec.Mesh) is not { } p || p.AnyBaker?._modelData is not { } md)
    {
      why = "its model isn't on show";
      return null;
    }
    var maps = mp.Maps ??= ModelMaps.For(p.Key, md, mp.Size);
    if (maps == null || maps.Size != mp.Size)
    {
      why = "the model's masks aren't known";
      return null;
    }
    return (p, maps, rec.Kind != "fill" && !rec.FromCamera ? new List<Part> { p } : MeshesOf(mp));
  }

  /// <summary>Whether every layout the records need is there (or known to fail, which Make then says). False: the first
  /// one missing is being worked out, and WhenReady means it.</summary>
  static bool Ready(IEnumerable<(ModelPaint Mp, StampRecord Rec)> list)
  {
    foreach (var (mp, rec) in list)
    {
      if (rec.FromCamera || PartsFor(mp, rec, out _) is not { } on)
      {
        continue;
      }
      foreach (var part in on.On)
      {
        if (RegionsFor(part, on.Maps, rec, out var why) == null && why == Working)
        {
          return false;
        }
      }
    }
    return true;
  }

  /// <summary>
  /// A record's paint on its model: per texel of its regions, the shape, pattern or flames there (layout u, v), its
  /// first colour's share (A) and second's (B: a fill's other squares take the whole zone under the pattern, the flames'
  /// core goes over them), through the zone, Protect (paint under the record), the technique's masks, stipple and
  /// chips, and its opacity. Null with the reason when it can't be made (no mesh, no masks).
  /// </summary>
  internal static Raster? Make(ModelPaint mp, StampRecord rec, out string why)
  {
    why = "";
    var watch = System.Diagnostics.Stopwatch.StartNew();
    if (PartsFor(mp, rec, out why) is not { } on)
    {
      return null;
    }
    var (p, maps, parts) = on;
    if (rec.Mask == "Low" && maps.Low.Length == 0 && p.Baker != null)
    {
      PrimerMap.Low(maps, p.Baker);
    }
    if (rec.FromCamera)
    {
      return MakeFlat(mp, rec, maps, parts, out why);
    }
    var regions = new List<Region>();
    foreach (var part in parts)
    {
      if (RegionsFor(part, maps, rec, out why) is not { } found)
      {
        return null;
      }
      regions.AddRange(found);
    }
    if (regions.Count == 0)
    {
      return null;
    }
    var size = mp.Size;
    var a = new byte[size * size];
    var b = rec.HasSecond ? new byte[size * size] : null;
    var c3 = rec.HasThird ? new byte[size * size] : null;
    var flags = new byte[size * size];
    var test = ZoneTest(rec.Zone, rec.ZoneKey);
    var Filter = FilterFor(mp, rec, maps);
    var sampler = SamplerFor(rec, regions, out var info, out var near);
    if (sampler == null)
    {
      why = info;
      return null;
    }
    int x0 = size, y0 = size, x1 = -1, y1 = -1, texels = 0;
    foreach (var r in regions)
    {
      var lay = r.Layout;
      var v = r.P.V;
      var uv = r.P.Uv;
      var tri = r.P.Tri;
      for (var s = 0; s < r.Tris.Length; s++)
      {
        if (near != null && !near(r, lay.PieceOf[s], lay.Corner[3 * s], lay.Corner[3 * s + 1], lay.Corner[3 * s + 2]))
        {
          continue;
        }
        var t = r.Tris[s];
        var pa = v[tri[3 * t]];
        var e1 = v[tri[3 * t + 1]] - pa;
        var e2 = v[tri[3 * t + 2]] - pa;
        var nrm = V3.Cross(e1, e2);
        var nl = nrm.Length();
        if (nl < 1e-12f)
        {
          continue;
        }
        nrm /= nl;
        var ua = uv[tri[3 * t]] * size;
        var f1 = uv[tri[3 * t + 1]] * size - ua;
        var f2 = uv[tri[3 * t + 2]] * size - ua;
        var detF = f1.X * f2.Y - f1.Y * f2.X;
        if (MathF.Abs(detF) < 1e-6f)
        {
          continue;
        }
        var ub = ua + f1;
        var uc = ua + f2;
        var bx0 = (int)MathF.Floor(MathF.Min(ua.X, MathF.Min(ub.X, uc.X))) - 1;
        var bx1 = (int)MathF.Ceiling(MathF.Max(ua.X, MathF.Max(ub.X, uc.X))) + 1;
        var by0 = (int)MathF.Floor(MathF.Min(ua.Y, MathF.Min(ub.Y, uc.Y))) - 1;
        var by1 = (int)MathF.Ceiling(MathF.Max(ua.Y, MathF.Max(ub.Y, uc.Y))) + 1;
        if ((long)(bx1 - bx0) * (by1 - by0) > 4_000_000)
        {
          continue;
        }
        var q0 = lay.Corner[3 * s];
        var qs = lay.Corner[3 * s + 1] - q0;
        var qt = lay.Corner[3 * s + 2] - q0;
        var piece = lay.PieceOf[s];
        var fw = MathF.Sqrt(nl / MathF.Abs(detF));
        var area = MathF.Abs(detF);
        var len0 = (uc - ub).Length();
        var len1 = f2.Length();
        var len2 = f1.Length();
        var invF = 1f / detF;
        for (var y = by0; y <= by1; y++)
        {
          for (var x = bx0; x <= bx1; x++)
          {
            var tx = Mesh3D.Texel(x, size, r.P.ClampU);
            var ty = Mesh3D.Texel(y, size, r.P.ClampV);
            var idx = ty * size + tx;
            if (!test(maps.Part[idx]))
            {
              continue;
            }
            var qx = x + 0.5f - ua.X;
            var qy = y + 0.5f - ua.Y;
            var bs = (qx * f2.Y - qy * f2.X) * invF;
            var bt = (f1.X * qy - f1.Y * qx) * invF;
            var w0 = 1 - bs - bt;
            if (w0 * area < -0.7f * len0 || bs * area < -0.7f * len1 || bt * area < -0.7f * len2)
            {
              continue;
            }
            var inside = bs >= 0 && bt >= 0 && w0 >= 0;
            var was = flags[idx];
            if (was == 2 || (was == 1 && !inside))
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
            var q = q0 + qs * sc + qt * tc;
            var (wa, wb, wc) = sampler(q.X, q.Y, fw, r, piece, pa + e1 * sc + e2 * tc, nrm);
            flags[idx] = (byte)(inside ? 2 : 1);
            var f = wa > 0 || wb > 0 || wc > 0 ? Filter(idx) : 0;
            var va = (byte)Math.Clamp(wa * f * 255 + 0.5f, 0, 255);
            a[idx] = va;
            if (b != null)
            {
              b[idx] = (byte)Math.Clamp(wb * f * 255 + 0.5f, 0, 255);
            }
            if (c3 != null)
            {
              c3[idx] = (byte)Math.Clamp(wc * f * 255 + 0.5f, 0, 255);
            }
            if (va > 0 || (b != null && b[idx] > 0) || (c3 != null && c3[idx] > 0))
            {
              x0 = Math.Min(x0, tx);
              y0 = Math.Min(y0, ty);
              x1 = Math.Max(x1, tx);
              y1 = Math.Max(y1, ty);
              texels++;
            }
          }
        }
      }
    }
    return new Raster(a, b, c3, x0, y0, x1, y1, texels, $"{info}, {texels} texels, {regions.Count} region(s): {string.Join(" | ", regions.Select(r => r.Layout.Describe()))} ({watch.Elapsed.TotalMilliseconds:0} ms)");
  }

  /// <summary>How much of a record's paint a texel takes: Protect, the technique's masks, stipple and chips, and the
  /// record's opacity.</summary>
  static Func<int, float> FilterFor(ModelPaint mp, StampRecord rec, ModelMaps maps)
  {
    var size = mp.Size;
    // Protect: texels the paint under the record already covers stay as they are.
    var first = mp.Layers.FindIndex(l => l.Record == rec.Id);
    var under = rec.Protect ? mp.Layers.Where((l, i) => l.Record != rec.Id && (first < 0 || i < first) && l.Kind == global::DoW4Painter.Freehand.LayerKind.Paint).Select(l => l.Cov).ToArray() : Array.Empty<byte[]>();
    var mask = Enum.TryParse<MaskKind>(rec.Mask, out var mk) ? mk : MaskKind.None;
    return idx =>
    {
      foreach (var cov in under)
      {
        if (cov[idx] > 40)
        {
          return 0;
        }
      }
      var f = Math.Clamp(rec.Opacity, 0f, 1f);
      if (mask != MaskKind.None)
      {
        var m = mask switch
        {
          MaskKind.Edges => maps.Edge[idx] / 255f,
          MaskKind.Recesses => maps.Cavity[idx] / 255f,
          _ => maps.Low.Length > idx ? maps.Low[idx] / 255f : 0f,
        };
        var t = Math.Clamp((m - rec.Lo) / MathF.Max(1e-4f, rec.Hi - rec.Lo), 0f, 1f);
        f *= rec.Floor + (1 - rec.Floor) * t * t * (3 - 2 * t);
      }
      if (rec.Stipple > 0 && ModelPaint.Hash(idx % size / 3, idx / size / 3, rec.StyleSeed) >= rec.Stipple)
      {
        return 0;
      }
      if (rec.Chips > 0 && ModelPaint.ChipNoise(idx % size, idx / size, rec.StyleSeed) < rec.Chips)
      {
        return 0;
      }
      return f;
    };
  }

  // --- Laid flat from the camera: no layout ---

  static V3 Vec(float[] a, int at) => new(a[at], a[at + 1], a[at + 2]);

  static FlatView ViewOf(StampRecord rec) =>
    new(Vec(rec.Plane!, 0), Vec(rec.Plane!, 3), Vec(rec.Plane!, 6), Vec(rec.Eye!, 0), Vec(rec.Origin!, 0), rec.Width, rec.Height, rec.Rot);

  /// <summary>The meshes by the names Stood knows them by: their own, a second one of the same name with its number.</summary>
  static List<(string Name, Part P)> Named(IEnumerable<Part> parts)
  {
    var seen = new Dictionary<string, int>();
    var list = new List<(string, Part)>();
    foreach (var p in parts)
    {
      var n = seen[p.Name] = seen.GetValueOrDefault(p.Name) + 1;
      list.Add((n == 1 ? p.Name : $"{p.Name}#{n}", p));
    }
    return list;
  }

  /// <summary>The same mesh, also after Mesh3D copied the model again in between.</summary>
  static bool Same(Part a, Part b) => a == b || (a.RendererId == b.RendererId && a.Name == b.Name);

  /// <summary>Every mesh on show where it stood when the record was placed (StampRecord.Stood, Held).</summary>
  static List<(string Name, Part P, FlatMesh M)> AsPlaced(ModelPaint mp, StampRecord rec)
  {
    float[]? back = null;
    if (rec.Held is { } was && rec.HeldBy is { } by && MeshOf(mp, rec.Mesh) is { } held)
    {
      back = FlatPaint.Back(held.V, by, was);
    }
    var list = new List<(string, Part, FlatMesh)>();
    foreach (var (name, p) in Named(Mesh3D.Current))
    {
      var v = rec.Stood != null && rec.Stood.TryGetValue(name, out var m) && m.Length == 12 && p.Rest is { } rest && rest.Length == p.V.Length ? FlatPaint.Moved(m, rest)
        : back != null ? FlatPaint.Moved(back, p.V) : p.V;
      list.Add((name, p, new FlatMesh { V = v, Uv = p.Uv, Tri = p.Tri, ClampU = p.ClampU, ClampV = p.ClampV }));
    }
    return list;
  }

  /// <summary>The first key of a mesh triangle's middle and three points towards its corners that a zone takes; -1 for a
  /// triangle outside it.</summary>
  static int KeyIn(Part p, ModelMaps maps, Func<ushort, bool> test, int t)
  {
    var size = maps.Size;
    V2 a = p.Uv[p.Tri[3 * t]], b = p.Uv[p.Tri[3 * t + 1]], c = p.Uv[p.Tri[3 * t + 2]];
    var mid = (a + b + c) / 3;
    for (var k = 0; k < 4; k++)
    {
      var q = k == 0 ? mid : mid + ((k == 1 ? a : k == 2 ? b : c) - mid) * 0.7f;
      int x = (int)((q.X - MathF.Floor(q.X)) * size), y = (int)((q.Y - MathF.Floor(q.Y)) * size);
      var key = maps.Part[Math.Clamp(y, 0, size - 1) * size + Math.Clamp(x, 0, size - 1)];
      if (test(key))
      {
        return key;
      }
    }
    return -1;
  }

  /// <summary>A flat stamp's or a flat or box fill's paint (Make): stamps on what shows from the placing camera
  /// (FlatPaint.Stamp), fills on every triangle of the zone, seen or not, as before.</summary>
  static Raster? MakeFlat(ModelPaint mp, StampRecord rec, ModelMaps maps, List<Part> on, out string why)
  {
    why = "";
    var watch = System.Diagnostics.Stopwatch.StartNew();
    var size = mp.Size;
    var a = new byte[size * size];
    var b = rec.HasSecond ? new byte[size * size] : null;
    var c = rec.HasThird ? new byte[size * size] : null;
    var flags = new byte[size * size];
    var test = ZoneTest(rec.Zone, rec.ZoneKey);
    var filter = FilterFor(mp, rec, maps);
    var placed = AsPlaced(mp, rec);
    var mine = placed.Where(x => on.Any(o => Same(o, x.P))).ToList();
    var info = rec.Title;
    if (rec.Kind == "fill")
    {
      if (FillSampler(rec, new List<Region>(), ref info) is not { } sampler)
      {
        why = info;
        return null;
      }
      foreach (var (_, p, m) in mine)
      {
        for (var t = 0; t < m.Tri.Length / 3; t++)
        {
          if (t != rec.Tri && KeyIn(p, maps, test, t) < 0)
          {
            continue;
          }
          var pa = m.V[m.Tri[3 * t]];
          var nrm = V3.Cross(m.V[m.Tri[3 * t + 1]] - pa, m.V[m.Tri[3 * t + 2]] - pa);
          var nl = nrm.Length();
          var ua = m.Uv[m.Tri[3 * t]];
          var f1 = (m.Uv[m.Tri[3 * t + 1]] - ua) * size;
          var f2 = (m.Uv[m.Tri[3 * t + 2]] - ua) * size;
          var det = MathF.Abs(f1.X * f2.Y - f1.Y * f2.X);
          if (nl < 1e-12f || det < 1e-6f)
          {
            continue;
          }
          nrm /= nl;
          var fw = MathF.Sqrt(nl / det);
          FlatPaint.Texels(m, t, size, (idx, inside, at) =>
          {
            var was = flags[idx];
            if (was == 2 || (was == 1 && !inside) || !test(maps.Part[idx]))
            {
              return;
            }
            var (wa, wb, _) = sampler(0, 0, fw, null!, 0, at, nrm);
            flags[idx] = (byte)(inside ? 2 : 1);
            a[idx] = (byte)Math.Clamp(wa * 255 + 0.5f, 0, 255);
            if (b != null)
            {
              b[idx] = (byte)Math.Clamp(wb * 255 + 0.5f, 0, 255);
            }
          });
        }
      }
    }
    else
    {
      var view = ViewOf(rec);
      var texel = FlatPaint.TexelSize(view, mine.Select(x => x.M), rec.Side, size);
      if (texel <= 0)
      {
        // Nothing of this model faces the camera under it.
        return new Raster(a, b, c, size, size, -1, -1, 0, $"{info} laid flat, nothing under it faces the camera");
      }
      if (ShapeBitmaps(rec, texel) is not { } bmp)
      {
        why = "no shape " + rec.Shape;
        return null;
      }
      var (o, core, third) = bmp;
      var depths = FlatPaint.Depths(view, placed.Select(x => x.M), (int)(MathF.Max(rec.Width, rec.Height) / texel * 1.5f));
      FlatPaint.Stamp(view, depths, mine.Select(x => x.M), rec.Side, size, idx => test(maps.Part[idx]), (x, y) =>
      {
        var px = (x + 1) / 2 * o.W;
        var py = (1 - y) / 2 * o.H;
        return (o.Sample(px, py), core?.Sample(px, py) ?? 0, third?.Sample(px, py) ?? 0);
      }, a, b, c, flags);
      info += " laid flat";
    }
    int x0 = size, y0 = size, x1 = -1, y1 = -1, texels = 0;
    for (var idx = 0; idx < a.Length; idx++)
    {
      if (a[idx] == 0 && (b == null || b[idx] == 0) && (c == null || c[idx] == 0))
      {
        continue;
      }
      var f = filter(idx);
      a[idx] = (byte)(a[idx] * f + 0.5f);
      if (b != null)
      {
        b[idx] = (byte)(b[idx] * f + 0.5f);
      }
      if (c != null)
      {
        c[idx] = (byte)(c[idx] * f + 0.5f);
      }
      if (a[idx] > 0 || (b != null && b[idx] > 0) || (c != null && c[idx] > 0))
      {
        int tx = idx % size, ty = idx / size;
        x0 = Math.Min(x0, tx);
        y0 = Math.Min(y0, ty);
        x1 = Math.Max(x1, tx);
        y1 = Math.Max(y1, ty);
        texels++;
      }
    }
    return new Raster(a, b, c, x0, y0, x1, y1, texels, $"{info}, {texels} texels, no layout, {(rec.Stood != null ? $"from the rest pose of {rec.Stood.Count} mesh(es)" : "from the pose")} ({watch.Elapsed.TotalMilliseconds:0} ms)");
  }

  /// <summary>Keeps with a record how the model stands now, relative to its camera (Held, and with
  /// <paramref name="rest"/> Stood). A record that already knows only gets what is missing.</summary>
  internal static void Hold(ModelPaint mp, StampRecord rec, bool rest = true)
  {
    if (!rec.FromCamera || MeshOf(mp, rec.Mesh) is not { } p)
    {
      return;
    }
    if (rec.Held == null)
    {
      rec.Stood = null;
      rec.HeldBy = null;
      var now = AsPlaced(mp, rec);
      if (now.FirstOrDefault(x => Same(x.P, p)).M is not { } mesh || !HoldBy(rec, mesh, now))
      {
        return;
      }
    }
    if (!rest || rec.Stood != null)
    {
      return;
    }
    var placed = AsPlaced(mp, rec);
    if (rec.Kind != "fill")
    {
      rec.Stood = FlatPaint.Standing(ViewOf(rec), placed.Select(x => (x.Name, x.P.Rest, x.M)).ToList());
      return;
    }
    // A fill: the meshes that aren't bent anywhere in its zone.
    if (PartsFor(mp, rec, out _) is not { } on)
    {
      return;
    }
    var test = ZoneTest(rec.Zone, rec.ZoneKey);
    var stood = new Dictionary<string, float[]>();
    foreach (var (name, q, m) in placed.Where(x => on.On.Any(o => Same(o, x.P))))
    {
      if (q.Rest is not { } own || own.Length != m.V.Length)
      {
        continue;
      }
      var points = Enumerable.Range(0, m.Tri.Length / 3).Where(t => KeyIn(q, on.Maps, test, t) >= 0).SelectMany(t => new[] { m.Tri[3 * t], m.Tri[3 * t + 1], m.Tri[3 * t + 2] }).Distinct().ToList();
      if (FlatPaint.Stood(own, m.V, points, 0.003f) is { } got)
      {
        stood[name] = got;
      }
    }
    rec.Stood = stood.Count > 0 ? stood : null;
  }

  /// <summary>A triangle to carry a record by: the one clicked, or when it is a sliver (under 2 mm high) or on another
  /// mesh the nearest one that isn't.</summary>
  static int HoldTri(V3[] v, int[] tri, int clicked, V3 at)
  {
    int best = -1;
    var far = float.MaxValue;
    for (var t = clicked >= 0 && clicked < tri.Length / 3 ? clicked : 0; t < tri.Length / 3; t++)
    {
      V3 a = v[tri[3 * t]], b = v[tri[3 * t + 1]], c = v[tri[3 * t + 2]];
      var side = MathF.Max(V3.Distance(a, b), MathF.Max(V3.Distance(b, c), V3.Distance(c, a)));
      if (side > 0 && V3.Cross(b - a, c - a).Length() / side >= 0.002f)
      {
        var d = t == clicked ? -1 : V3.DistanceSquared((a + b + c) / 3, at);
        if (d < far)
        {
          far = d;
          best = t;
        }
      }
      if (t == clicked)
      {
        if (best == clicked)
        {
          return clicked;
        }
        // From the start, over all of them.
        clicked = -1;
        t = -1;
      }
    }
    return best;
  }

  /// <summary>The points a record is carried by and where they are: a stamp's spread over what shows under it, else (a
  /// fill, or too few) a triangle's corners.</summary>
  static bool HoldBy(StampRecord rec, FlatMesh m, List<(string Name, Part P, FlatMesh M)> all)
  {
    var by = rec.Kind == "stamp" ? FlatPaint.Spread(ViewOf(rec), m, all.Select(x => x.M)) : Array.Empty<int>();
    if (by.Length == 0)
    {
      var t = HoldTri(m.V, m.Tri, rec.Tri, Vec(rec.Origin!, 0));
      if (t < 0)
      {
        rec.Held = null;
        rec.HeldBy = null;
        return false;
      }
      by = new[] { m.Tri[3 * t], m.Tri[3 * t + 1], m.Tri[3 * t + 2] };
    }
    rec.HeldBy = by;
    rec.Held = by.SelectMany(i => new[] { m.V[i].X, m.V[i].Y, m.V[i].Z }).ToArray();
    return true;
  }

  /// <summary>A flat stamp over the whole unit: records for the other models that show under it (their meshes from the
  /// same camera), those its group already has left out.</summary>
  internal static List<(ModelPaint Mp, StampRecord Rec)> Others(ModelPaint mp, StampRecord rec)
  {
    var list = new List<(ModelPaint, StampRecord)>();
    if (rec.Kind != "stamp" || rec.Zone != "unit" || !rec.FromCamera || MeshOf(mp, rec.Mesh) is not { } own)
    {
      return list;
    }
    var placed = AsPlaced(mp, rec);
    var map = FlatPaint.Depths(ViewOf(rec), placed.Select(x => x.M), 256);
    var had = rec.Id == 0 ? new HashSet<string>() : GroupOf(mp, rec).Select(x => x.Mp.Model).ToHashSet();
    had.Add(mp.Model);
    foreach (var g in map.Mesh.Where(k => k >= 0).GroupBy(k => k).OrderByDescending(g => g.Count()))
    {
      var (_, p, m) = placed[g.Key];
      if (p.Piece != own.Piece || p.Key == "" || p.AnyBaker == null || !had.Add(p.Key) || Prepare(p, out _) is not { } other)
      {
        continue;
      }
      var r = rec.Clone();
      r.Id = 0;
      r.Mesh = p.Name;
      r.Tri = -1;
      HoldBy(r, m, placed);
      list.Add((other, r));
    }
    return list;
  }

  // --- Auto ---

  static readonly Dictionary<string, (int Triangles, int Pieces)> Counted = new();

  /// <summary>Whether auto lays a stamp flat at a zone (the colour zone clicked, for the whole unit too; or the part), and
  /// how broken up it is: FlatPaint.TooBroken.</summary>
  internal static (bool Flat, int Triangles, int Pieces) AutoFlat(ModelPaint mp, Part p, string zone, int key)
  {
    if (mp.Maps is not { } maps)
    {
      return (false, 0, 0);
    }
    var id = $"{p.RendererId}|{p.Tri.Length}|{maps.Size}|{zone}|{key}";
    if (!Counted.TryGetValue(id, out var n))
    {
      if (Counted.Count > 200)
      {
        Counted.Clear();
      }
      var test = ZoneTest(zone, key);
      n = Counted[id] = FlatPaint.CountPieces(p.V, p.Tri, Enumerable.Range(0, p.Tri.Length / 3).Where(t => KeyIn(p, maps, test, t) >= 0).ToList());
    }
    return (FlatPaint.TooBroken(n.Triangles, n.Pieces, Mesh3D.Current.Sum(x => x.Tri.Length / 3)), n.Triangles, n.Pieces);
  }

  /// <summary>Per texel: (u, v) in the layout, a texel's size in the world, its region and piece, its surface point and
  /// normal; returns the first, second and third colour's shares.</summary>
  delegate (float A, float B, float C) Sampler(float u, float v, float fw, Region r, int piece, V3 pos, V3 nrm);

  /// <summary>Whether a triangle of a region's piece (its three layout corners) can take any of the record's paint;
  /// the others are skipped whole.</summary>
  delegate bool Near(Region r, int piece, V2 a, V2 b, V2 c);

  static Sampler? SamplerFor(StampRecord rec, List<Region> regions, out string info, out Near? near)
  {
    info = rec.Title;
    near = null;
    switch (rec.Kind)
    {
      case "fill":
        return FillSampler(rec, regions, ref info);
      case "band":
        return BandSampler(rec, regions, ref info);
      default:
        return StampSampler(rec, regions, ref info, out near);
    }
  }

  static List<Part> MeshesOf(ModelPaint mp)
  {
    Mesh3D.Build();
    return Mesh3D.Current.Where(p => p.Key == mp.Model && p.AnyBaker != null).ToList();
  }

  static Sampler? FillSampler(StampRecord rec, List<Region> regions, ref string info)
  {
    if (!Enum.TryParse<PatternKind>(rec.Pattern, out var kind))
    {
      info = "no pattern " + rec.Pattern;
      return null;
    }
    var second = rec.HasSecond ? 1f : 0f;
    var a = rec.Angle * MathF.PI / 180f;
    float ca = MathF.Cos(a), sa = MathF.Sin(a);
    if (rec.Laid != "surface" && rec.Plane is { Length: 9 } pl && rec.Origin is { Length: 3 } og)
    {
      // From the placing camera (flat), or its three sides (box), as Fill did before the surface layout.
      var right = new V3(pl[0], pl[1], pl[2]);
      var up = new V3(pl[3], pl[4], pl[5]);
      var fwd = new V3(pl[6], pl[7], pl[8]);
      var origin = new V3(og[0], og[1], og[2]);
      (V3 X, V3 Y) Turned(V3 ax, V3 ay) => (ax * ca + ay * sa, -ax * sa + ay * ca);
      var planes = new[] { Turned(right, up), Turned(fwd, up), Turned(right, fwd) };
      var box = rec.Laid == "box";
      var inv = 1f / MathF.Max(1e-4f, rec.Cell);
      info = $"{rec.Title} laid {rec.Laid}";
      return (u, v, fw, r, piece, pos, nrm) =>
      {
        var plane = planes[0];
        if (box)
        {
          float onF = MathF.Abs(V3.Dot(nrm, fwd)), onR = MathF.Abs(V3.Dot(nrm, right)), onU = MathF.Abs(V3.Dot(nrm, up));
          plane = onF >= onR && onF >= onU ? planes[0] : onR >= onU ? planes[1] : planes[2];
        }
        var rel = pos - origin;
        var c = Shapes.Pattern(kind, V3.Dot(rel, plane.X) * inv + rec.OffX, V3.Dot(rel, plane.Y) * inv + rec.OffY, fw * inv);
        return (c, second, 0);
      };
    }
    // On the surface: per piece its own cell (a band's rounded so the pattern meets itself all round).
    var cells = new Dictionary<(Region, int), float>();
    var seams = 0;
    foreach (var r in regions)
    {
      for (var pi = 0; pi < r.Layout.Pieces.Count; pi++)
      {
        var pc = r.Layout.Pieces[pi];
        var cell = rec.Cell;
        if (pc.Kind == SurfaceLayout.Kind.Band && pc.Wrap > 0)
        {
          if (PeriodAlongU(kind, rec.Angle) is { } period)
          {
            var turns = MathF.Max(1, MathF.Round(pc.Wrap / (period * rec.Cell)));
            cell = pc.Wrap / (turns * period);
          }
          else
          {
            seams++;
          }
        }
        cells[(r, pi)] = MathF.Max(1e-4f, cell);
      }
    }
    if (seams > 0)
    {
      info += $" ({seams} band(s) with a seam: this angle doesn't repeat round)";
    }
    return (u, v, fw, r, piece, pos, nrm) =>
    {
      var cell = cells[(r, piece)];
      var x = (ca * u + sa * v) / cell + rec.OffX;
      var y = (-sa * u + ca * v) / cell + rec.OffY;
      return (Shapes.Pattern(kind, x, y, fw / cell), second, 0);
    };
  }

  /// <summary>How far along u (in cells) the pattern turned by <paramref name="degrees"/> repeats, so a band's length
  /// round can hold a whole number of repeats; null when it never does.</summary>
  internal static float? PeriodAlongU(PatternKind kind, float degrees)
  {
    var a = degrees * MathF.PI / 180f;
    // u in the pattern's own coordinates.
    float dx = MathF.Cos(a), dy = -MathF.Sin(a);
    switch (kind)
    {
      case PatternKind.Stripes:
        // Wave(y), period 2.
        return MathF.Abs(dy) < 1e-4f ? 1f : 2f / MathF.Abs(dy);
      case PatternKind.Hazard:
      {
        var w = MathF.Abs(dy - dx) * 0.70710678f;
        return w < 1e-4f ? 1f : 2f / w;
      }
    }
    // Lattices: (p, q) = M (x, y); a shift repeats it when both change by whole numbers of the same parity.
    float m00, m01, m10, m11;
    switch (kind)
    {
      case PatternKind.Checks:
        (m00, m01, m10, m11) = (1, 0, 0, 1);
        break;
      case PatternKind.DiagonalChecks:
        (m00, m01, m10, m11) = (0.70710678f, 0.70710678f, 0.70710678f, -0.70710678f);
        break;
      default:
        (m00, m01, m10, m11) = (1, 1 / Shapes.HarlequinTall, 1, -1 / Shapes.HarlequinTall);
        break;
    }
    float pp = m00 * dx + m01 * dy, qq = m10 * dx + m11 * dy;
    float? best = null;
    for (var m = -12; m <= 12; m++)
    {
      for (var n = -12; n <= 12; n++)
      {
        if ((m == 0 && n == 0) || ((m - n) & 1) != 0)
        {
          continue;
        }
        // (m, n) = P (pp, qq) for some P > 0.
        var cross = m * qq - n * pp;
        if (MathF.Abs(cross) > 1e-3f * MathF.Sqrt(m * m + n * n))
        {
          continue;
        }
        var dot = m * pp + n * qq;
        if (dot <= 0)
        {
          continue;
        }
        var p = dot / (pp * pp + qq * qq);
        if (best == null || p < best)
        {
          best = p;
        }
      }
    }
    return best;
  }

  static readonly Dictionary<string, (TextBitmap Outer, TextBitmap Core)> Strips = new();

  static Sampler? BandSampler(StampRecord rec, List<Region> regions, ref string info)
  {
    var n = Math.Max(1, rec.Count);
    // The piece clicked (a greave's shell, a pad's dome), when known; else every piece of the zone.
    var only = Locate(regions, rec.Tri, rec.B1, rec.B2);
    var bits = new Dictionary<(Region, int), (TextBitmap O, TextBitmap C, float W, float H, float U0)>();
    var second = rec.HasSecond;
    info = $"flame band x{n}, {rec.FlameHeight * 100:0}% high";
    return (u, v, fw, r, piece, pos, nrm) =>
    {
      if (only is { } o && (o.R != r || o.Piece != piece))
      {
        return (0, 0, 0);
      }
      if (!bits.TryGetValue((r, piece), out var s))
      {
        var pc = r.Layout.Pieces[piece];
        var span = pc.Kind == SurfaceLayout.Kind.Band && pc.Wrap > 0 ? pc.Wrap : MathF.Max(1e-4f, pc.UMax - pc.UMin);
        var tongue = span / n;
        var height = MathF.Max(1e-4f, rec.FlameHeight * (pc.VMax - pc.VMin));
        var tall = Math.Clamp(height / tongue, 0.3f, 12f);
        var key = $"{rec.Look}|{tall:0.00}";
        if (!Strips.TryGetValue(key, out var strip))
        {
          if (Strips.Count > 16)
          {
            Strips.Clear();
          }
          strip = Shapes.FlameStrip(rec.Look, tall, 96);
          Strips[key] = strip;
        }
        s = (strip.Outer, strip.Core, tongue, tall * tongue, pc.Kind == SurfaceLayout.Kind.Band ? 0 : pc.UMin);
        bits[(r, piece)] = s;
      }
      var h = v - r.Layout.BottomAt(piece, u);
      var y = h / s.H;
      if (y > 1.05f)
      {
        return (0, 0, 0);
      }
      var xs = (u - s.U0) / s.W;
      xs -= MathF.Floor(xs / n) * n;
      var px = xs / n * s.O.W;
      var py = (1 - Math.Clamp(y, 0f, 1f)) * s.O.H;
      return (s.O.Sample(px, py), second ? s.C.Sample(px, py) : 0, 0);
    };
  }

  static readonly Dictionary<string, (TextBitmap Outer, TextBitmap? Core, TextBitmap? Third)> Bitmaps = new();

  /// <summary>The shape's coverage (and a flame's core; a game decal's second and third colour zones when they have
  /// colours of their own) at a resolution fitting its size on the paint.</summary>
  static (TextBitmap Outer, TextBitmap? Core, TextBitmap? Third)? ShapeBitmaps(StampRecord rec, float texelWorld)
  {
    var shape = Shapes.Find(rec.Shape);
    if (shape == null)
    {
      return null;
    }
    var px = Math.Clamp((int)(MathF.Max(rec.Width, rec.Height) / MathF.Max(1e-5f, texelWorld) * 1.5f), 48, 1024);
    var aspect = rec.Width / MathF.Max(1e-5f, rec.Height);
    int w = aspect >= 1 ? px : Math.Max(8, (int)(px * aspect)), h = aspect >= 1 ? Math.Max(8, (int)(px / aspect)) : px;
    var key = $"{shape.Id}|{rec.Decal}|{(shape.Decal ? GameDecals.SourceMode : "")}|{rec.Count}|{rec.Variation}|{rec.Curl}|{rec.Seed}|{w}|{h}|{rec.HasSecond}|{rec.HasThird}";
    if (Bitmaps.TryGetValue(key, out var made))
    {
      return made;
    }
    if (Bitmaps.Count > 24)
    {
      Bitmaps.Clear();
    }
    if (shape.Flame)
    {
      var (o, c) = Shapes.FlameBox(rec.Look, w, h, rec.HasSecond);
      made = (o, rec.HasSecond ? c : null, null);
    }
    else if (shape.Decal)
    {
      if (GameDecals.Bitmap(rec.Decal, rec.Count, w, h) is not { } d)
      {
        return null;
      }
      // All its zones (part 1) in the first colour, its second and third zones over them in theirs.
      var all = rec.Count <= 1;
      made = (d, all && rec.HasSecond ? GameDecals.Bitmap(rec.Decal, 3, w, h) : null, all && rec.HasThird ? GameDecals.Bitmap(rec.Decal, 4, w, h) : null);
    }
    else if (shape.Core is { } core)
    {
      made = (Shapes.Rasterize(shape.Outline(rec.Count), w, h), rec.HasSecond ? Shapes.Rasterize(core(rec.Count), w, h) : null, null);
    }
    else
    {
      made = (Shapes.Rasterize(shape.Outline(rec.Count), w, h), null, null);
    }
    Bitmaps[key] = made;
    return made;
  }

  static Sampler? StampSampler(StampRecord rec, List<Region> regions, ref string info, out Near? near)
  {
    near = null;
    if (Locate(regions, rec.Tri, rec.B1, rec.B2) is not { } at)
    {
      info = "its place isn't in the zone any more";
      return null;
    }
    if (ShapeBitmaps(rec, at.R.TexelWorld) is not { } bmp)
    {
      info = "no shape " + rec.Shape;
      return null;
    }
    var pc = at.R.Layout.Pieces[at.Piece];
    var wrap = pc.Kind == SurfaceLayout.Kind.Band ? pc.Wrap : 0;
    var copies = Copies(rec, regions, at, pc);
    info = $"{rec.Title}: {copies.Count} on a {pc.How}";
    float hw = rec.Width / 2, hh = rec.Height / 2;
    var reach = MathF.Sqrt(hw * hw + hh * hh);
    var place = copies.Select(c => (c.U, c.V, Cos: MathF.Cos(c.Rot), Sin: MathF.Sin(c.Rot))).ToArray();
    var region = at.R;
    var piece = at.Piece;
    var o = bmp.Outer;
    var core = bmp.Core;
    var third = bmp.Third;
    var flip = rec.Flip;
    near = (r, pi, a, b, c) =>
    {
      if (r != region || pi != piece)
      {
        return false;
      }
      var lo = V2.Min(a, V2.Min(b, c));
      var hi = V2.Max(a, V2.Max(b, c));
      foreach (var (cu, cv, _, _) in place)
      {
        var cx = cu;
        if (wrap > 0)
        {
          var mid = (lo.X + hi.X) / 2;
          cx -= MathF.Round((cx - mid) / wrap) * wrap;
        }
        if (cx + reach >= lo.X && cx - reach <= hi.X && cv + reach >= lo.Y && cv - reach <= hi.Y)
        {
          return true;
        }
      }
      return false;
    };
    return (u, v, fw, r, pi, pos, nrm) =>
    {
      if (r != region || pi != piece)
      {
        return (0, 0, 0);
      }
      float best = 0, bestCore = 0, bestThird = 0;
      foreach (var (cu, cv, cs, sn) in place)
      {
        var dx = u - cu;
        if (wrap > 0)
        {
          dx -= MathF.Round(dx / wrap) * wrap;
        }
        var dy = v - cv;
        if (MathF.Abs(dx) > reach || MathF.Abs(dy) > reach)
        {
          continue;
        }
        var lx = cs * dx + sn * dy;
        var ly = -sn * dx + cs * dy;
        var bx = flip ? -lx / hw : lx / hw;
        var by = ly / hh;
        if (MathF.Abs(bx) > 1.02f || MathF.Abs(by) > 1.02f)
        {
          continue;
        }
        var px = (bx + 1) / 2 * o.W;
        var py = (1 - by) / 2 * o.H;
        best = MathF.Max(best, o.Sample(px, py));
        if (core != null)
        {
          bestCore = MathF.Max(bestCore, core.Sample(px, py));
        }
        if (third != null)
        {
          bestThird = MathF.Max(bestThird, third.Sample(px, py));
        }
      }
      return (best, bestCore, bestThird);
    };
  }

  /// <summary>Where the copies of a stamp go in its piece's layout (u, v, turn in radians): one at its point; Repeat
  /// round the piece (a band: along its length round; else on a circle round the piece's middle through the point, each
  /// turned with it), along its longer side, or in a row to the end point, a shape's extent apart.</summary>
  static List<(float U, float V, float Rot)> Copies(StampRecord rec, List<Region> regions, (Region R, int Piece, V2 At) at, SurfaceLayout.Piece pc)
  {
    var rot = rec.Rot * MathF.PI / 180f;
    var list = new List<(float, float, float)>();
    var n = Math.Clamp(rec.Copies, 1, 60);
    var a = at.At;
    float ExtentAlong(V2 dir)
    {
      // The turned box's extent along a direction of the layout.
      var ax = new V2(MathF.Cos(rot), MathF.Sin(rot));
      var ay = new V2(-MathF.Sin(rot), MathF.Cos(rot));
      return MathF.Abs(V2.Dot(dir, ax)) * rec.Width + MathF.Abs(V2.Dot(dir, ay)) * rec.Height;
    }
    switch (rec.Repeat)
    {
      case "around":
        if (pc.Kind == SurfaceLayout.Kind.Band && pc.Wrap > 0)
        {
          var step = rec.Spacing is { } g ? ExtentAlong(V2.UnitX) * (1 + g) : pc.Wrap / n;
          for (var k = 0; k < n; k++)
          {
            list.Add((a.X + (rec.Spacing == null ? k : k - (n - 1) / 2f) * step, a.Y, rot));
          }
        }
        else
        {
          var radius = a.Length();
          if (radius < 1e-4f)
          {
            list.Add((a.X, a.Y, rot));
            break;
          }
          var a0 = MathF.Atan2(a.Y, a.X);
          var step = rec.Spacing is { } g ? ExtentAlong(new V2(-MathF.Sin(a0), MathF.Cos(a0))) * (1 + g) / radius : 2 * MathF.PI / n;
          if (n * step > 2 * MathF.PI + 1e-4f)
          {
            step = 2 * MathF.PI / n;
          }
          for (var k = 0; k < n; k++)
          {
            var d = (rec.Spacing == null ? k : k - (n - 1) / 2f) * step;
            list.Add((radius * MathF.Cos(a0 + d), radius * MathF.Sin(a0 + d), rot + d));
          }
        }
        break;
      case "along":
      {
        var alongU = pc.UMax - pc.UMin >= pc.VMax - pc.VMin;
        var dir = alongU ? V2.UnitX : V2.UnitY;
        float lo = alongU ? pc.UMin : pc.VMin, hi = alongU ? pc.UMax : pc.VMax;
        var step = rec.Spacing is { } g ? ExtentAlong(dir) * (1 + g) : (hi - lo) / n;
        for (var k = 0; k < n; k++)
        {
          var t = rec.Spacing == null ? lo + (k + 0.5f) * step : (alongU ? a.X : a.Y) + (k - (n - 1) / 2f) * step;
          list.Add(alongU ? (t, a.Y, rot) : (a.X, t, rot));
        }
        break;
      }
      case "row":
      {
        if (Locate(regions, rec.EndTri, rec.EndB1, rec.EndB2) is { } end && end.R == at.R && end.Piece == at.Piece)
        {
          var d = end.At - a;
          if (pc.Kind == SurfaceLayout.Kind.Band && pc.Wrap > 0)
          {
            d.X -= MathF.Round(d.X / pc.Wrap) * pc.Wrap;
          }
          var len = d.Length();
          var dir = len > 1e-6f ? d / len : V2.UnitX;
          var along = MathF.Max(1e-4f, ExtentAlong(dir) * 0.98f);
          var m = Math.Clamp((int)MathF.Round(len / along), 1, 40);
          for (var i = 0; i <= m; i++)
          {
            var q = a + d * (i / (float)m);
            list.Add((q.X, q.Y, rot));
          }
        }
        else
        {
          list.Add((a.X, a.Y, rot));
        }
        break;
      }
      default:
        list.Add((a.X, a.Y, rot));
        break;
    }
    return list;
  }

  // --- Changing records (each one undo step) ---

  static (byte R, byte G, byte B) Rgb(string hex)
  {
    var c = Store.ParseHex(hex);
    return (c.r, c.g, c.b);
  }

  static LayerKind KindOf(StampRecord rec) => rec.LayerKind == "tint" ? global::DoW4Painter.Freehand.LayerKind.Tint : rec.LayerKind == "gloss" ? global::DoW4Painter.Freehand.LayerKind.Gloss : global::DoW4Painter.Freehand.LayerKind.Paint;

  /// <summary>A layer's colour and kind from its record (part 0: the first colour, 1: the second, 2: the third).</summary>
  static void Dress(PaintLayer l, StampRecord rec, int part)
  {
    var (r, g, b) = Rgb(part == 0 ? rec.ColourA : part == 1 ? rec.ColourB ?? "#FFFFFF" : rec.ColourC ?? "#FFFFFF");
    l.R = r;
    l.G = g;
    l.B = b;
    l.Metal = part == 0 ? rec.MetalA : part == 1 ? rec.MetalB : rec.MetalC;
    l.Name = part == 0 ? rec.NameA : part == 1 ? rec.NameB : rec.NameC;
    l.Kind = KindOf(rec);
    l.Smooth = rec.Smooth;
    l.Techniques = rec.Kind == "stamp" ? "Stencil" + (rec.Preset != "" ? ", " + rec.Preset : "") : rec.Kind == "band" ? "Flame band" : "Pattern fill" + (rec.Preset != "" ? ", " + rec.Preset : "");
    l.Record = rec.Id;
    l.RecordPart = part;
    l.Dirty = true;
  }

  /// <summary>The record's layers in drawing order: a fill's second colour under its first (it takes the whole zone
  /// under the pattern); a stamp's or band's core over its flame; a game decal's second and third zones over the whole
  /// decal in the first colour (so their edges blend into it as in the game's own decals).</summary>
  static List<(int Part, byte[] Cov)> Order(StampRecord rec, Raster made)
  {
    if (rec.Kind == "fill" && made.B != null)
    {
      return new() { (1, made.B), (0, made.A) };
    }
    var list = new List<(int, byte[])> { (0, made.A) };
    if (made.B != null)
    {
      list.Add((1, made.B));
    }
    if (made.C != null)
    {
      list.Add((2, made.C));
    }
    return list;
  }

  static void Done(List<(ModelPaint Mp, Store.RecordStep Before)> steps)
  {
    Store.PushUndo(steps.Select(x => new Store.UndoPart(x.Mp, Array.Empty<byte[]?>(), x.Mp.Layers.Count, x.Before)).ToList());
    foreach (var (mp, _) in steps)
    {
      Saved(mp);
    }
  }

  /// <summary>A model's paint changed by a record: marked, saved (AutoSave), shown, baked again.</summary>
  static void Saved(ModelPaint mp, bool save = true)
  {
    mp.MarkDirty();
    if (save && Plugin.Cfg.AutoSave.Value)
    {
      Store.Save(mp);
    }
    if (!BakeHook.Show)
    {
      BakeHook.Show = true;
    }
    Brush.RequestBake();
  }

  /// <summary>Only in the scheme edit (EditGuard), as brush strokes.</summary>
  internal static bool MayChange(out string why) => EditGuard.MayPaint(out why);

  /// <summary>The paint of the model a mesh belongs to, ready for a record: made when new, at the fine size stamps and
  /// lettering use (TextPaintSize), with its masks.</summary>
  internal static ModelPaint? Prepare(Part p, out string why)
  {
    why = "";
    if (string.IsNullOrEmpty(p.Key) || p.AnyBaker is not { } baker || baker._modelData is not { } md)
    {
      why = "the Armoury piece isn't painted by the Painter yet (no bake of it seen)";
      return null;
    }
    var mp = Store.Get(Game.SchemeId, p.Key, true);
    if (mp == null || mp.Current != null)
    {
      why = mp == null ? "no paint for this model" : "a stroke is under way";
      return null;
    }
    if (mp.ModelName == "")
    {
      mp.ModelName = md.name ?? "";
      mp.VertexCount = baker.Mesh?.vertexCount ?? 0;
    }
    var fine = Math.Clamp(Plugin.Cfg.TextPaintSize.Value, 256, 4096);
    if (mp.Size < fine)
    {
      var was = mp.Size;
      if (mp.Resize(fine))
      {
        Plugin.Logger.LogInfo($"Freehand: paint of {mp.ModelName} ({mp.Scheme}) made finer for a stencil: {was} -> {fine} texels per side");
      }
    }
    mp.Maps ??= ModelMaps.For(p.Key, md, mp.Size);
    if (mp.Maps == null)
    {
      why = "the model's masks aren't known";
      return null;
    }
    return mp;
  }

  /// <summary>A new record on a model: its paint made, its layers put on top of everything, one undo step.</summary>
  internal static string Place(ModelPaint mp, StampRecord rec) => Place(new List<(ModelPaint, StampRecord)> { (mp, rec) });

  /// <summary>New records (a fill over the whole unit: one per model, one group), one undo step. Says Working, with
  /// nothing placed, while a layout one of them needs is worked out.</summary>
  internal static string Place(List<(ModelPaint Mp, StampRecord Rec)> list)
  {
    if (!MayChange(out var guard))
    {
      return guard;
    }
    if (!Ready(list))
    {
      return Working;
    }
    var steps = new List<(ModelPaint, Store.RecordStep)>();
    var said = new List<string>();
    var group = list.Count > 1 ? NewGroup() : 0;
    StampRecord? last = null;
    ModelPaint? lastMp = null;
    foreach (var (mp, rec) in list)
    {
      rec.Id = mp.Records.Count == 0 ? 1 : mp.Records.Max(r => r.Id) + 1;
      rec.Group = group != 0 ? group : NewGroup();
      if (Make(mp, rec, out var why) is not { } made)
      {
        said.Add($"{mp.ModelName}: {why}");
        continue;
      }
      if (made.Texels == 0)
      {
        said.Add($"{mp.ModelName}: no texel of the zone takes it");
        continue;
      }
      var before = Store.Capture(mp, Array.Empty<PaintLayer>());
      Add(mp, rec, made);
      steps.Add((mp, before));
      said.Add($"#{rec.Id} on {mp.ModelName}: {made.Info}");
      last = rec;
      lastMp = mp;
    }
    if (steps.Count == 0)
    {
      return $"{list.FirstOrDefault().Rec?.Title}: " + string.Join("; ", said);
    }
    Done(steps);
    LastPlaced = (lastMp, last?.Id ?? 0);
    return $"{list[0].Rec.Title} placed{(steps.Count > 1 ? $" on {steps.Count} models" : "")}: {string.Join("; ", said)}";
  }

  /// <summary>The record placed last (Shift+click makes it a row).</summary>
  internal static (ModelPaint? Mp, int Id) LastPlaced;

  static int NewGroup() => System.Random.Shared.Next(1, int.MaxValue);

  /// <summary>The records of a group, on every model of the scheme in memory (a fill over the whole unit is one per
  /// model); a lone record is its own group.</summary>
  internal static List<(ModelPaint Mp, StampRecord Rec)> GroupOf(ModelPaint mp, StampRecord rec)
  {
    if (rec.Group == 0)
    {
      return new() { (mp, rec) };
    }
    var list = Store.InMemory.Where(m => m.Scheme == mp.Scheme)
      .SelectMany(m => m.Records.Where(r => r.Group == rec.Group).Select(r => (m, r))).ToList();
    return list.Count == 0 ? new() { (mp, rec) } : list;
  }

  /// <summary>Whether two versions of a record make the same paint (only colours or names differ).</summary>
  static bool SamePaint(StampRecord a, StampRecord b)
  {
    if (a.HasSecond != b.HasSecond || a.HasThird != b.HasThird)
    {
      return false;
    }
    var x = a.Clone();
    var y = b.Clone();
    foreach (var r in new[] { x, y })
    {
      r.ColourA = r.ColourB = r.ColourC = "";
      r.NameA = r.NameB = r.NameC = "";
      r.MetalA = r.MetalB = r.MetalC = false;
    }
    return System.Text.Json.JsonSerializer.Serialize(x) == System.Text.Json.JsonSerializer.Serialize(y);
  }

  /// <summary>The record changed to <paramref name="rec"/> without an undo step: its paint made again (unless only its
  /// colours changed), the share brush paint had covered still covered, its layers where they were. Null when done, else
  /// why not.</summary>
  static string? Apply(ModelPaint mp, StampRecord rec, out string info)
  {
    info = "";
    var at = mp.Records.FindIndex(r => r.Id == rec.Id);
    if (at < 0)
    {
      return "no stamp or fill #" + rec.Id;
    }
    var old = mp.Records[at];
    var id = rec.Id;
    var own = mp.Layers.Where(l => l.Record == id).ToList();
    if (SamePaint(old, rec))
    {
      mp.Records[at] = rec;
      foreach (var l in own)
      {
        Dress(l, rec, l.RecordPart);
      }
      info = "recoloured";
      return null;
    }
    if (Make(mp, rec, out var why) is not { } made)
    {
      return why;
    }
    if (made.Texels == 0 && rec.Kind == "stamp" && rec.FromCamera && GroupOf(mp, old).Count == 1)
    {
      return "nothing of its zone shows under it there";
    }
    // Brush paint over it: the share it covered stays covered (against the record's paint as it was made before).
    if (own.Any(l => l.Eroded) && Make(mp, old, out _) is { } was)
    {
      foreach (var l in own.Where(l => l.Eroded))
      {
        var raster = l.RecordPart == 0 ? was.A : l.RecordPart == 1 ? was.B : was.C;
        var fresh = l.RecordPart == 0 ? made.A : l.RecordPart == 1 ? made.B : made.C;
        if (raster == null || fresh == null)
        {
          continue;
        }
        for (var i = 0; i < fresh.Length; i++)
        {
          if (raster[i] > 8 && fresh[i] > 0)
          {
            fresh[i] = (byte)(fresh[i] * Math.Min(1f, l.Cov[i] / (float)raster[i]) + 0.5f);
          }
        }
      }
    }
    // The layers: kept where they are (the first's place), a second colour added or dropped as needed; new arrays, so
    // the undo step's copies stay as they were.
    var start = mp.Layers.FindIndex(l => l.Record == id);
    mp.Layers.RemoveAll(l => l.Record == id);
    var insert = start < 0 ? mp.Layers.Count : Math.Min(start, mp.Layers.Count);
    foreach (var (part, cov) in Order(rec, made))
    {
      var l = own.FirstOrDefault(x => x.RecordPart == part) ?? new PaintLayer(0, 0, 0, mp.Size);
      l.Cov = cov;
      Dress(l, rec, part);
      mp.Layers.Insert(insert++, l);
    }
    mp.Records[at] = rec;
    info = made.Info;
    return null;
  }

  /// <summary>A record (with the rest of its group) as <paramref name="edit"/> makes it, on copies, for Change; a change
  /// to it that still waits for its layout is in them. Null with the reason when it can't be changed.</summary>
  internal static List<(ModelPaint Mp, StampRecord Rec)>? Edited(ModelPaint mp, int id, Action<StampRecord> edit, out string why)
  {
    if (!MayChange(out why))
    {
      return null;
    }
    if (mp.Records.FirstOrDefault(r => r.Id == id) is not { } first)
    {
      why = "no stamp or fill #" + id;
      return null;
    }
    var list = new List<(ModelPaint, StampRecord)>();
    foreach (var (m, r) in GroupOf(mp, first))
    {
      var rec = (_waitingEdit?.FirstOrDefault(w => w.Mp == m && w.Rec.Id == r.Id).Rec ?? r).Clone();
      edit(rec);
      // Newly laid from the camera, or an old fill about to be made again (not when only its colours change).
      if (rec.Held == null && rec.FromCamera && !SamePaint(r, rec))
      {
        Hold(m, rec);
      }
      list.Add((m, rec));
    }
    return list;
  }

  /// <summary>The records whose layouts a change needs: as it is to be, and as it was when brush paint covers some of it
  /// (Apply); none when only colours change.</summary>
  static IEnumerable<(ModelPaint Mp, StampRecord Rec)> Needs(ModelPaint mp, StampRecord rec)
  {
    if (mp.Records.FirstOrDefault(r => r.Id == rec.Id) is not { } old || SamePaint(old, rec))
    {
      yield break;
    }
    yield return (mp, rec);
    if (mp.Layers.Any(l => l.Record == rec.Id && l.Eroded))
    {
      yield return (mp, old);
    }
  }

  /// <summary>Records changed to those given (Edited); one undo step. Says Working, with nothing changed, while a layout
  /// one of them needs is worked out.</summary>
  internal static string Change(int id, List<(ModelPaint Mp, StampRecord Rec)> list)
  {
    if (!MayChange(out var guard))
    {
      return guard;
    }
    if (!Ready(list.SelectMany(x => Needs(x.Mp, x.Rec))))
    {
      _waitingEdit = list;
      return Working;
    }
    var steps = new List<(ModelPaint, Store.RecordStep)>();
    var said = new List<string>();
    var title = "";
    foreach (var (m, rec) in list)
    {
      title = rec.Title;
      var before = Store.Capture(m, m.Layers.Where(l => l.Record == rec.Id));
      if (Apply(m, rec, out var info) is { } why)
      {
        said.Add($"{m.ModelName}: {why}");
        continue;
      }
      steps.Add((m, before));
      said.Add(info);
    }
    if (steps.Count > 0)
    {
      AddOthers(steps, list[0].Mp, list[0].Rec);
      Done(steps);
    }
    return $"{title} (#{id}{(steps.Count > 1 ? $" and {steps.Count - 1} more" : "")}) {(steps.Count > 0 ? "changed" : "not changed")}: {string.Join("; ", said)}";
  }

  /// <summary>A flat stamp over the whole unit that now shows on models it had no record on: records for them, in the
  /// same undo step.</summary>
  static void AddOthers(List<(ModelPaint, Store.RecordStep)> steps, ModelPaint mp, StampRecord rec)
  {
    foreach (var (m, r) in Others(mp, rec))
    {
      r.Id = m.Records.Count == 0 ? 1 : m.Records.Max(x => x.Id) + 1;
      r.Group = rec.Group;
      if (Make(m, r, out _) is not { Texels: > 0 } made)
      {
        continue;
      }
      steps.Add((m, Store.Capture(m, Array.Empty<PaintLayer>())));
      Add(m, r, made);
    }
  }

  /// <summary>A new record's layers on top of everything.</summary>
  static void Add(ModelPaint mp, StampRecord rec, Raster made)
  {
    foreach (var (part, cov) in Order(rec, made))
    {
      var l = new PaintLayer(0, 0, 0, mp.Size) { Cov = cov };
      Dress(l, rec, part);
      mp.Layers.Add(l);
    }
    mp.Records.Add(rec);
  }

  // A stamp being dragged, with the rest of its group (a flat one over the whole unit): how the models were when the drag
  // began (one undo step when it ends).
  static (ModelPaint Mp, int Id, List<(ModelPaint Mp, int Id, Store.RecordStep Before)> All, bool Moved)? _drag;

  // The drag's last step, when its layout wasn't ready by then.
  static Action<StampRecord>? _dragLate;

  internal static bool Dragging => _drag != null;

  internal static string BeginDrag(ModelPaint mp, int id)
  {
    if (!MayChange(out var why))
    {
      return why;
    }
    _dragLate = null;
    if (mp.Records.FirstOrDefault(r => r.Id == id) is not { } rec)
    {
      return "no stamp or fill #" + id;
    }
    _drag = (mp, id, GroupOf(mp, rec).Select(x => (x.Mp, x.Rec.Id, Store.Capture(x.Mp, x.Mp.Layers.Where(l => l.Record == x.Rec.Id)))).ToList(), false);
    return "";
  }

  /// <summary>The dragged stamp at a new place (no undo step yet; the end of the drag makes one). While the layout there is
  /// worked out it stays where it is; the last place is kept for the drag's end.</summary>
  internal static string DragTo(Action<StampRecord> edit)
  {
    if (_drag is not { } d || d.Mp.Records.All(r => r.Id != d.Id))
    {
      return "no stamp dragged";
    }
    var next = new List<(ModelPaint Mp, StampRecord Rec)>();
    foreach (var (m, id, _) in d.All)
    {
      if (m.Records.FirstOrDefault(r => r.Id == id)?.Clone() is { } r)
      {
        edit(r);
        // How the meshes stand from their rest poses is found at the drag's end.
        Hold(m, r, false);
        next.Add((m, r));
      }
    }
    if (!Ready(next.SelectMany(x => Needs(x.Mp, x.Rec))))
    {
      _dragLate = edit;
      return Working;
    }
    _dragLate = null;
    var said = "";
    foreach (var (m, r) in next)
    {
      if (Apply(m, r, out var info) is { } why)
      {
        return why;
      }
      said = m == d.Mp ? info : said;
      _drag = d with { Moved = true };
      Saved(m, false);
    }
    return said;
  }

  /// <summary>The drag's end; <paramref name="late"/>: the last step, still to be made (its layout wasn't ready).</summary>
  internal static string EndDrag(out (ModelPaint Mp, int Id, Action<StampRecord> Edit)? late)
  {
    late = null;
    if (_drag is not { } d)
    {
      return "";
    }
    _drag = null;
    if (_dragLate is { } edit)
    {
      late = (d.Mp, d.Id, edit);
      _dragLate = null;
    }
    if (!d.Moved)
    {
      return "";
    }
    var steps = d.All.Select(x => (x.Mp, x.Before)).ToList();
    foreach (var (m, id, _) in d.All)
    {
      if (m.Records.FirstOrDefault(r => r.Id == id) is { } r)
      {
        Hold(m, r);
      }
    }
    if (d.Mp.Records.FirstOrDefault(r => r.Id == d.Id) is { } rec)
    {
      AddOthers(steps, d.Mp, rec);
    }
    Done(steps);
    return $"#{d.Id} moved";
  }

  internal static string Delete(ModelPaint mp, int id)
  {
    if (!MayChange(out var guard))
    {
      return guard;
    }
    if (mp.Records.FirstOrDefault(r => r.Id == id) is not { } first)
    {
      return "no stamp or fill #" + id;
    }
    var steps = new List<(ModelPaint, Store.RecordStep)>();
    foreach (var (m, rec) in GroupOf(mp, first))
    {
      var before = Store.Capture(m, m.Layers.Where(l => l.Record == rec.Id));
      m.Layers.RemoveAll(l => l.Record == rec.Id);
      m.Records.Remove(rec);
      steps.Add((m, before));
    }
    if (Selected == null)
    {
      Deselect();
    }
    Done(steps);
    return $"{first.Title} (#{id}{(steps.Count > 1 ? $" and {steps.Count - 1} more" : "")}) deleted";
  }

  /// <summary>The record (with the rest of its group) drawn over the next record above it (+1) or under the next below
  /// (-1); one undo step. Brush paint between stays where it is.</summary>
  internal static string Reorder(ModelPaint mp, int id, int by)
  {
    if (!MayChange(out var guard))
    {
      return guard;
    }
    if (mp.Records.FirstOrDefault(r => r.Id == id) is not { } first)
    {
      return "no stamp or fill #" + id;
    }
    var steps = new List<(ModelPaint, Store.RecordStep)>();
    string? said = null, why = null;
    foreach (var (m, rec) in GroupOf(mp, first))
    {
      var before = Store.Capture(m, m.Layers.Where(l => l.Record == rec.Id));
      if (ReorderOn(m, rec.Id, by, out var msg))
      {
        steps.Add((m, before));
        said ??= msg;
      }
      else
      {
        why ??= msg;
      }
    }
    if (steps.Count == 0)
    {
      return why ?? "not moved";
    }
    Done(steps);
    return said + (steps.Count > 1 ? $" (and on {steps.Count - 1} more model(s))" : "");
  }

  static bool ReorderOn(ModelPaint mp, int id, int by, out string msg)
  {
    var own = mp.Layers.Where(l => l.Record == id).ToList();
    if (own.Count == 0)
    {
      msg = "no stamp or fill #" + id;
      return false;
    }
    var first = mp.Layers.IndexOf(own[0]);
    var last = mp.Layers.IndexOf(own[^1]);
    int to, other;
    if (by > 0)
    {
      var next = mp.Layers.FindIndex(last + 1, l => l.Record != 0 && l.Record != id);
      if (next < 0)
      {
        msg = "already over the other stamps and fills";
        return false;
      }
      other = mp.Layers[next].Record;
      to = mp.Layers.FindLastIndex(l => l.Record == other);
      mp.Layers.RemoveAll(l => l.Record == id);
      to -= own.Count;
      mp.Layers.InsertRange(to + 1, own);
    }
    else
    {
      var prev = first == 0 ? -1 : mp.Layers.FindLastIndex(first - 1, l => l.Record != 0 && l.Record != id);
      if (prev < 0)
      {
        msg = "already under the other stamps and fills";
        return false;
      }
      other = mp.Layers[prev].Record;
      to = mp.Layers.FindIndex(l => l.Record == other);
      mp.Layers.RemoveAll(l => l.Record == id);
      mp.Layers.InsertRange(to, own);
    }
    msg = $"#{id} drawn {(by > 0 ? "over" : "under")} #{other}";
    return true;
  }

  /// <summary>The record on top at a hit (its paint at the texel there or right next to it), or null.</summary>
  internal static (ModelPaint Mp, StampRecord Rec)? PickAt(Hit h)
  {
    var p = h.Part;
    if (string.IsNullOrEmpty(p.Key) || Store.Get(Game.SchemeId, p.Key, false) is not { } mp || mp.Records.Count == 0)
    {
      return null;
    }
    var size = mp.Size;
    int cx = (int)((h.Uv.X - MathF.Floor(h.Uv.X)) * size), cy = (int)((h.Uv.Y - MathF.Floor(h.Uv.Y)) * size);
    var reach = Math.Max(1, size / 1024);
    for (var k = mp.Layers.Count - 1; k >= 0; k--)
    {
      var l = mp.Layers[k];
      if (l.Record == 0)
      {
        continue;
      }
      for (var dy = -reach; dy <= reach; dy++)
      {
        for (var dx = -reach; dx <= reach; dx++)
        {
          int x = Math.Clamp(cx + dx, 0, size - 1), y = Math.Clamp(cy + dy, 0, size - 1);
          if (l.Cov[y * size + x] > 24 && mp.Records.FirstOrDefault(r => r.Id == l.Record) is { } rec)
          {
            return (mp, rec);
          }
        }
      }
    }
    return null;
  }

  /// <summary>A point of the surface as a record keeps it: the mesh, the triangle and the weights of its corners 1, 2.</summary>
  internal static (string Mesh, int Tri, float B1, float B2) PlaceOf(Hit h)
  {
    var p = h.Part;
    int i0 = p.Tri[3 * h.Tri], i1 = p.Tri[3 * h.Tri + 1], i2 = p.Tri[3 * h.Tri + 2];
    V3 a = p.V[i0], e1 = p.V[i1] - a, e2 = p.V[i2] - a, d = h.Pos - a;
    float g11 = V3.Dot(e1, e1), g12 = V3.Dot(e1, e2), g22 = V3.Dot(e2, e2);
    var det = g11 * g22 - g12 * g12;
    if (det < 1e-30f)
    {
      return (p.Name, h.Tri, 1 / 3f, 1 / 3f);
    }
    float r1 = V3.Dot(e1, d), r2 = V3.Dot(e2, d);
    var s = (g22 * r1 - g12 * r2) / det;
    var t = (g11 * r2 - g12 * r1) / det;
    return (p.Name, h.Tri, Math.Clamp(s, 0f, 1f), Math.Clamp(t, 0f, 1f));
  }

  /// <summary>How much a screen direction at a hit is turned in the record's layout there: the angle (radians) of the
  /// camera's up on the surface, measured in the layout from its +u; null when unknown.</summary>
  internal static float? LayoutAngleOf(ModelPaint mp, StampRecord rec, V3 dir)
  {
    if (rec.FromCamera)
    {
      return null;
    }
    if (MeshOf(mp, rec.Mesh) is not { } p || p.AnyBaker?._modelData is not { } md)
    {
      return null;
    }
    var maps = mp.Maps ??= ModelMaps.For(p.Key, md, mp.Size);
    if (maps == null)
    {
      return null;
    }
    foreach (var r in RegionsFor(p, maps, rec, out _) ?? new List<Region>())
    {
      if (!r.Slot.TryGetValue(rec.Tri, out var s))
      {
        continue;
      }
      int ia = p.Tri[3 * rec.Tri], ib = p.Tri[3 * rec.Tri + 1], ic = p.Tri[3 * rec.Tri + 2];
      V3 a = p.V[ia], e1 = p.V[ib] - a, e2 = p.V[ic] - a;
      float g11 = V3.Dot(e1, e1), g12 = V3.Dot(e1, e2), g22 = V3.Dot(e2, e2);
      var det = g11 * g22 - g12 * g12;
      if (det < 1e-30f)
      {
        return null;
      }
      float r1 = V3.Dot(e1, dir), r2 = V3.Dot(e2, dir);
      var ws = (g22 * r1 - g12 * r2) / det;
      var wt = (g11 * r2 - g12 * r1) / det;
      var c = r.Layout.Corner;
      var q = (c[3 * s + 1] - c[3 * s]) * ws + (c[3 * s + 2] - c[3 * s]) * wt;
      return q.Length() < 1e-12f ? null : MathF.Atan2(q.Y, q.X);
    }
    return null;
  }

  /// <summary>The layout's description at a record's place (dev bridge).</summary>
  internal static string LayoutInfo(ModelPaint mp, StampRecord rec)
  {
    if (MeshOf(mp, rec.Mesh) is not { } p || p.AnyBaker?._modelData is not { } md || (mp.Maps ??= ModelMaps.For(p.Key, md, mp.Size)) is not { } maps)
    {
      return "no mesh";
    }
    if (rec.FromCamera)
    {
      return $"laid {rec.Laid} from the camera: no layout; {(rec.Stood is { } st ? "made from the rest pose of " + string.Join(", ", st.Keys) : $"made from the pose, carried by {rec.HeldBy?.Length ?? 0} points of {rec.Mesh}")}";
    }
    var regions = RegionsFor(p, maps, rec, out var why);
    return regions == null || regions.Count == 0 ? why : string.Join("\n", regions.Select(r => $"{r.Tris.Length} triangles, texel {r.TexelWorld * 1000:0.###} mm: {r.Layout.Describe()}"));
  }

  /// <summary>Dev: the layout at a record's place as JSON (layout-dump.json in the Freehand folder), per triangle its
  /// mesh corners (ids), the shape laid out and the pose (3 x 3 numbers each), its layout corners (3 x 2) and piece, for
  /// checking offline how a part unfolds.</summary>
  internal static string LayoutDump(ModelPaint mp, StampRecord rec)
  {
    if (MeshOf(mp, rec.Mesh) is not { } p || p.AnyBaker?._modelData is not { } md || (mp.Maps ??= ModelMaps.For(p.Key, md, mp.Size)) is not { } maps)
    {
      return "no mesh";
    }
    if (rec.FromCamera)
    {
      return LayoutInfo(mp, rec);
    }
    var regions = RegionsFor(p, maps, rec, out var why);
    if (regions == null || regions.Count == 0)
    {
      return why;
    }
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    var sb = new System.Text.StringBuilder();
    sb.Append("{\"mesh\":\"").Append(p.Name).Append("\",\"regions\":[");
    for (var ri = 0; ri < regions.Count; ri++)
    {
      var r = regions[ri];
      var shape = RestFits(p, r.Tris.ToList()) ? p.Rest! : p.V;
      sb.Append(ri > 0 ? "," : "").Append("{\"describe\":\"").Append(r.Layout.Describe().Replace("\"", "'")).Append("\",\"tris\":[");
      for (var s = 0; s < r.Tris.Length; s++)
      {
        var t = r.Tris[s];
        var nums = new List<float>();
        for (var k = 0; k < 3; k++)
        {
          nums.Add(p.Tri[3 * t + k]);
        }
        foreach (var src in new[] { shape, p.V })
        {
          for (var k = 0; k < 3; k++)
          {
            var q = src[p.Tri[3 * t + k]];
            nums.Add(q.X);
            nums.Add(q.Y);
            nums.Add(q.Z);
          }
        }
        for (var k = 0; k < 3; k++)
        {
          nums.Add(r.Layout.Corner[3 * s + k].X);
          nums.Add(r.Layout.Corner[3 * s + k].Y);
        }
        nums.Add(r.Layout.PieceOf[s]);
        sb.Append(s > 0 ? "," : "").Append('[').Append(string.Join(",", nums.Select(x => x.ToString("R", inv)))).Append(']');
      }
      sb.Append("]}");
    }
    sb.Append("]}");
    var path = Path.Combine(Plugin.Folder, "layout-dump.json");
    File.WriteAllText(path, sb.ToString());
    return $"layout of {p.Name} ({regions.Sum(r => r.Tris.Length)} triangles) written to {path}";
  }

  // --- The selected record's outline (drawn in the bake) ---

  static readonly Dictionary<ModelPaint, (string Key, PaintLayer L)> Outlines = new();
  internal static readonly Color32 OutlineColour = new(255, 196, 40, 255);

  /// <summary>The selected record's records on a model: itself on its model, the rest of its group on the others.</summary>
  static List<StampRecord> SelectedOn(ModelPaint mp)
  {
    if (Selected is not { } sel || SelPaint is not { } sp)
    {
      return new();
    }
    if (mp == sp)
    {
      return new() { sel };
    }
    return mp.Scheme == sp.Scheme && sel.Group != 0 ? mp.Records.Where(r => r.Group == sel.Group).ToList() : new();
  }

  /// <summary>The outline of the selected record on this model (a band of texels just inside its edge: a fill's zone,
  /// a stamp's shape), or null. Drawn over everything in the bake, never saved.</summary>
  internal static PaintLayer? OutlineFor(ModelPaint mp)
  {
    var recs = SelectedOn(mp);
    if (recs.Count == 0)
    {
      if (Outlines.Remove(mp, out var gone))
      {
        gone.L.Dispose();
      }
      return null;
    }
    var key = $"{string.Join(",", recs.Select(r => r.Id))}|{mp.Revision}|{mp.Size}";
    if (Outlines.TryGetValue(mp, out var had) && had.Key == key)
    {
      return had.L;
    }
    var size = mp.Size;
    var hl = had.L != null && had.L.Cov.Length == size * size ? had.L : new PaintLayer(OutlineColour.r, OutlineColour.g, OutlineColour.b, size);
    Array.Clear(hl.Cov);
    var inside = new bool[size * size];
    foreach (var rec in recs)
    {
      if (rec.Kind == "fill" && mp.Maps is { } maps && maps.Size == size)
      {
        var test = ZoneTest(rec.Zone, rec.ZoneKey);
        for (var i = 0; i < inside.Length; i++)
        {
          inside[i] |= test(maps.Part[i]);
        }
        continue;
      }
      foreach (var l in mp.Layers.Where(l => l.Record == rec.Id))
      {
        var c = l.Cov;
        for (var i = 0; i < inside.Length; i++)
        {
          inside[i] |= c[i] >= 100;
        }
      }
    }
    // Texels inside within r of the edge (outside it lie other parts' texels in the texture's layout).
    var r = Math.Max(2, size / 1024);
    for (var y = 0; y < size; y++)
    {
      var row = y * size;
      for (var x = 0; x < size; x++)
      {
        var i = row + x;
        if (!inside[i])
        {
          continue;
        }
        var edge = x == 0 || x == size - 1 || y == 0 || y == size - 1 || !inside[i - 1] || !inside[i + 1] || !inside[i - size] || !inside[i + size];
        if (!edge)
        {
          continue;
        }
        for (var dy = -r; dy <= r; dy++)
        {
          var yy = y + dy;
          if (yy < 0 || yy >= size)
          {
            continue;
          }
          for (var dx = -r; dx <= r; dx++)
          {
            var xx = x + dx;
            if (xx >= 0 && xx < size && dx * dx + dy * dy <= r * r && inside[yy * size + xx])
            {
              hl.Cov[yy * size + xx] = 255;
            }
          }
        }
      }
    }
    hl.Dirty = true;
    Outlines[mp] = (key, hl);
    return hl;
  }

  /// <summary>The selected record's area (its paint's coverage) for the brush to keep to, on its own model.</summary>
  internal static byte[]? AreaOfSelected()
  {
    if (Selected is not { } rec || SelPaint is not { } mp)
    {
      return null;
    }
    var size = mp.Size;
    var area = new byte[size * size];
    foreach (var l in mp.Layers.Where(l => l.Record == rec.Id))
    {
      var c = l.Cov;
      for (var i = 0; i < area.Length; i++)
      {
        if (c[i] > area[i])
        {
          area[i] = c[i];
        }
      }
    }
    return area;
  }

  internal static string Describe(ModelPaint mp) =>
    mp.Records.Count == 0 ? "no stamps or fills"
    : string.Join("\n", mp.Records.Select(r =>
    {
      var layers = mp.Layers.Select((l, i) => (l, i)).Where(x => x.l.Record == r.Id).ToList();
      return $"#{r.Id} {r.Title}: {r.ColourA}{(r.HasSecond ? " + " + r.ColourB : "")}{(r.HasThird ? " + " + r.ColourC : "")}, zone {r.Zone} {(r.ZoneKey >= 0 ? $"{r.ZoneKey / 32}:{r.ZoneKey % 32}" : "-")}, layers {string.Join(",", layers.Select(x => $"{x.i}{(x.l.Eroded ? "*" : "")}"))}{(SelPaint == mp && SelId == r.Id ? " (selected)" : "")}";
    }));
}
