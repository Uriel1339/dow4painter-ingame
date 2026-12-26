using V2 = System.Numerics.Vector2;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.Freehand;

/// <summary>
/// A zone's own surface laid flat, in world units, for Fill with pattern and flame bands (Andreas, Dec 22: checks laid
/// from the camera "still distort" over a pad's dome, change with "the perspective how you look at it", and break where
/// the box projection's faces meet). The zone's triangles are welded into connected pieces and each piece is unfolded
/// on its own, from the mesh alone (never the camera):
/// - Disc (a pad's face, a knee, a plate): least-squares conformal unfolding (LSCM) refined as-rigid-as-possible
///   (ARAP), so squares stay square and keep their size over a dome, with no seam across it.
/// - Band (a closed ring: a greave all round, a pad's rim, a belt): unrolled round its axis, so a pattern or a row of
///   flames goes all the way round; Wrap is its length once round.
/// - Bit (a few triangles): laid flat on its own plane.
/// Each piece is turned so the model's up (on the surface) points up in the layout, not mirrored as seen from outside,
/// with its middle at 0,0. Bottom is the piece's lower edge (v over u), where flame bands rise from.
/// </summary>
internal sealed class SurfaceLayout
{
  internal enum Kind { Disc, Band, Bit }

  internal sealed class Piece
  {
    public Kind Kind;
    public int Triangles;
    public float Area;
    /// <summary>Band: its length once round (u repeats after it); 0 for the others.</summary>
    public float Wrap;
    public float UMin, UMax, VMin, VMax;
    /// <summary>The lower edge's height (v) over u, Bottom.Length bins from UMin to UMax (band: 0 to Wrap, round).</summary>
    public float[] Bottom = Array.Empty<float>();
    /// <summary>How far squares stretch: the mean and the worst 5% (1: not at all).</summary>
    public float Stretch = 1, Worst = 1;
    public string How = "";
  }

  /// <summary>Per corner of each triangle given (3 per triangle, in the order given): where it lies, world units.</summary>
  public V2[] Corner = Array.Empty<V2>();
  /// <summary>Per triangle given: its piece.</summary>
  public int[] PieceOf = Array.Empty<int>();
  public readonly List<Piece> Pieces = new();
  public double Ms;
  internal static int ArapRounds = 8, CgSteps = 80;
  /// <summary>A piece or panel of more triangles than this isn't unfolded before it is cut at every crease: each try takes
  /// seconds and never came out even (God Machines' Gargant's leg, Dec 26: pieces of 26311 and 24071 triangles).</summary>
  internal static int HugeTriangles = 10000;
  /// <summary>Layouts of more triangles than this are worked out on several threads.</summary>
  const int ManyTriangles = 2000;
  /// <summary>Solvers of more rows than this multiply on several threads.</summary>
  const int ManyRows = 20000;

  /// <summary>How one layout is worked out: how long it may take, on how many threads, and when to stop.</summary>
  internal sealed class Run
  {
    public double LimitMs = 15000;
    public int Threads = Math.Max(1, Environment.ProcessorCount - 1);
    /// <summary>Its threads give way to the game's.</summary>
    public bool Background;
    public CancellationToken Stop;
    public readonly System.Diagnostics.Stopwatch Watch = System.Diagnostics.Stopwatch.StartNew();

    public void Check()
    {
      Stop.ThrowIfCancellationRequested();
      if (Watch.Elapsed.TotalMilliseconds > LimitMs)
      {
        throw new TooLongException($"not laid flat within {LimitMs / 1000:0.#} s");
      }
    }
  }

  /// <summary>A layout given up after Run.LimitMs.</summary>
  internal sealed class TooLongException : Exception
  {
    public TooLongException(string message) : base(message) { }
  }

  /// <summary>Unfolded from the rest pose (the same in every pose) rather than the pose on show.</summary>
  public bool FromRest;

  /// <summary>The lower edge's height at u (band: u round its length).</summary>
  public float BottomAt(int piece, float u)
  {
    var p = Pieces[piece];
    var b = p.Bottom;
    if (b.Length == 0)
    {
      return p.VMin;
    }
    float t;
    if (p.Kind == Kind.Band && p.Wrap > 0)
    {
      t = (u / p.Wrap - MathF.Floor(u / p.Wrap)) * b.Length - 0.5f;
      var i0 = (int)MathF.Floor(t);
      var f = t - i0;
      return b[((i0 % b.Length) + b.Length) % b.Length] * (1 - f) + b[(((i0 + 1) % b.Length) + b.Length) % b.Length] * f;
    }
    t = (u - p.UMin) / MathF.Max(1e-9f, p.UMax - p.UMin) * b.Length - 0.5f;
    var j0 = Math.Clamp((int)MathF.Floor(t), 0, b.Length - 1);
    var j1 = Math.Min(j0 + 1, b.Length - 1);
    var g = Math.Clamp(t - j0, 0f, 1f);
    return b[j0] * (1 - g) + b[j1] * g;
  }

  public string Describe() =>
    $"{Pieces.Count} piece(s): " + string.Join("; ", Pieces.Select(p => $"{p.How} ({p.Triangles} tris, {p.UMax - p.UMin:0.###} x {p.VMax - p.VMin:0.###} m{(p.Wrap > 0 ? $", {p.Wrap * 100:0.#} cm round" : "")}, stretch {p.Stretch:0.00}/{p.Worst:0.00})"))
    + $"{(FromRest ? ", from the rest pose" : "")} ({Ms:0} ms)";

  /// <summary>
  /// Lays out the triangles <paramref name="tris"/> (vertex indices, 3 per triangle). <paramref name="shape"/>: the
  /// positions unfolded (the rest pose when known, else the pose on show); <paramref name="posed"/>: the pose on show
  /// (the size in the world, and which way is up and out); <paramref name="up"/>: the model's up there. Throws
  /// TooLongException after the run's LimitMs, OperationCanceledException when it is stopped. Works on any thread.
  /// </summary>
  internal static SurfaceLayout Build(V3[] shape, V3[] posed, int[] tris, V3 up, Run? run = null)
  {
    run ??= new Run();
    var began = run.Watch.Elapsed;
    var lay = new SurfaceLayout { Corner = new V2[tris.Length], PieceOf = new int[tris.Length / 3], FromRest = !ReferenceEquals(shape, posed) };
    var nt = tris.Length / 3;
    if (nt == 0)
    {
      return lay;
    }
    // Welded vertices: copies at the same place (UV seams) are one.
    var min = new V3(float.MaxValue);
    var max = new V3(float.MinValue);
    foreach (var i in tris)
    {
      min = V3.Min(min, shape[i]);
      max = V3.Max(max, shape[i]);
    }
    var eps = MathF.Max(1e-9f, (max - min).Length() * 2e-6f);
    var weldOf = new Dictionary<int, int>();
    var cellOf = new Dictionary<(long, long, long), int>();
    var weldPos = new List<int>();
    int Weld(int i)
    {
      if (weldOf.TryGetValue(i, out var w))
      {
        return w;
      }
      var p = shape[i];
      var key = ((long)MathF.Round(p.X / eps), (long)MathF.Round(p.Y / eps), (long)MathF.Round(p.Z / eps));
      if (!cellOf.TryGetValue(key, out w))
      {
        w = weldPos.Count;
        cellOf[key] = w;
        weldPos.Add(i);
      }
      weldOf[i] = w;
      return w;
    }
    var tw = new int[tris.Length];
    for (var k = 0; k < tris.Length; k++)
    {
      tw[k] = Weld(tris[k]);
    }
    // Pieces: triangles joined by shared (welded) vertices.
    var parent = Enumerable.Range(0, weldPos.Count).ToArray();
    int Find(int x)
    {
      while (parent[x] != x)
      {
        parent[x] = parent[parent[x]];
        x = parent[x];
      }
      return x;
    }
    for (var t = 0; t < nt; t++)
    {
      int a = Find(tw[3 * t]), b = Find(tw[3 * t + 1]), c = Find(tw[3 * t + 2]);
      parent[b] = a;
      parent[Find(c)] = Find(a);
    }
    var groups = new Dictionary<int, List<int>>();
    for (var t = 0; t < nt; t++)
    {
      var r = Find(tw[3 * t]);
      if (!groups.TryGetValue(r, out var list))
      {
        groups[r] = list = new List<int>();
      }
      list.Add(t);
    }
    // Biggest pieces first (their numbers stay the same from one fill to the next).
    var ordered = groups.Values.OrderByDescending(g => g.Count).ThenBy(g => g[0]).ToList();
    var pieces = new Piece[ordered.Count];
    void One(int pi)
    {
      run.Check();
      pieces[pi] = LayPiece(run, ordered[pi], tris, tw, weldPos, shape, posed, up, lay.Corner);
      foreach (var t in ordered[pi])
      {
        lay.PieceOf[t] = pi;
      }
    }
    // Many triangles: several pieces at a time (each writes its own triangles only; nothing of the game's is touched).
    if (nt > ManyTriangles)
    {
      InParallel(run, ordered.Count, One);
    }
    else
    {
      for (var pi = 0; pi < ordered.Count; pi++)
      {
        One(pi);
      }
    }
    lay.Pieces.AddRange(pieces);
    lay.Ms = (run.Watch.Elapsed - began).TotalMilliseconds;
    return lay;
  }

  /// <summary><paramref name="one"/> for 0 to count - 1 on the run's threads, the first ones first; its first exception is
  /// thrown as it was.</summary>
  static void InParallel(Run run, int count, Action<int> one)
  {
    var next = -1;
    Exception? failed = null;
    void Work()
    {
      while (failed == null && Interlocked.Increment(ref next) is var i && i < count)
      {
        try
        {
          one(i);
        }
        catch (Exception e)
        {
          Interlocked.CompareExchange(ref failed, e, null);
        }
      }
    }
    var others = new Task[Math.Clamp(run.Threads - 1, 0, count - 1)];
    for (var k = 0; k < others.Length; k++)
    {
      others[k] = Task.Run(run.Background ? () => GivingWay(Work) : Work);
    }
    Work();
    Task.WaitAll(others);
    if (failed != null)
    {
      System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
    }
  }

  /// <summary>Work on this pool thread at a lower priority than the game's threads.</summary>
  internal static void GivingWay(Action work)
  {
    var thread = Thread.CurrentThread;
    var was = thread.Priority;
    thread.Priority = ThreadPriority.BelowNormal;
    try
    {
      work();
    }
    finally
    {
      thread.Priority = was;
    }
  }

  /// <summary>0 to <paramref name="n"/> in one go, or (over ManyRows) in blocks on several threads; each number's work must
  /// stand on its own, so the result is the same either way.</summary>
  static void InBlocks(Run run, int n, Action<int, int> block)
  {
    if (n <= ManyRows)
    {
      block(0, n);
      return;
    }
    const int blocks = 64;
    InParallel(run, blocks, b => block((int)((long)n * b / blocks), (int)((long)n * (b + 1) / blocks)));
  }

  /// <summary>Hashes an edge's key (one vertex in each half). A long's own hash is one half XOR the other, nearly the same
  /// for all edges between vertices numbered close together: the Gargant's hull (263354 triangles in one piece) spent over
  /// 40 s looking edges up.</summary>
  sealed class EdgeHash : IEqualityComparer<long>
  {
    public static readonly EdgeHash It = new();
    public bool Equals(long a, long b) => a == b;
    public int GetHashCode(long key) => (int)(((ulong)key * 0x9E3779B97F4A7C15UL) >> 32);
  }

  static float Area(V3 a, V3 b, V3 c) => V3.Cross(b - a, c - a).Length() / 2;

  /// <summary>One piece: unfolded (disc, band or bit), turned upright, centred, its lower edge found; its corners go
  /// into <paramref name="corner"/>.</summary>
  static Piece LayPiece(Run run, List<int> group, int[] tris, int[] tw, List<int> weldPos, V3[] shape, V3[] posed, V3 up, V2[] corner)
  {
    var piece = new Piece { Triangles = group.Count };
    // Local vertices (welded) of the piece.
    var local = new Dictionary<int, int>();
    var verts = new List<int>();
    var lt = new int[group.Count * 3];
    for (var g = 0; g < group.Count; g++)
    {
      for (var k = 0; k < 3; k++)
      {
        var w = tw[3 * group[g] + k];
        if (!local.TryGetValue(w, out var li))
        {
          li = verts.Count;
          local[w] = li;
          verts.Add(weldPos[w]);
        }
        lt[3 * g + k] = li;
      }
    }
    var n = verts.Count;
    var sp = new V3[n];
    var pp = new V3[n];
    for (var i = 0; i < n; i++)
    {
      sp[i] = shape[verts[i]];
      pp[i] = posed[verts[i]];
    }
    // The pose's size against the shape's (the rest pose may be in other units).
    double aShape = 0, aPosed = 0;
    for (var g = 0; g < group.Count; g++)
    {
      aShape += Area(sp[lt[3 * g]], sp[lt[3 * g + 1]], sp[lt[3 * g + 2]]);
      aPosed += Area(pp[lt[3 * g]], pp[lt[3 * g + 1]], pp[lt[3 * g + 2]]);
    }
    piece.Area = (float)aPosed;
    var scale = aShape > 1e-20 ? (float)Math.Sqrt(aPosed / aShape) : 1f;
    // Edges: boundary edges (used once) make the piece's rims.
    var edgeUse = new Dictionary<long, int>(EdgeHash.It);
    long EdgeKey(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
    for (var g = 0; g < group.Count; g++)
    {
      for (var k = 0; k < 3; k++)
      {
        var key = EdgeKey(lt[3 * g + k], lt[3 * g + (k + 1) % 3]);
        edgeUse[key] = edgeUse.TryGetValue(key, out var c) ? c + 1 : 1;
      }
    }
    var loops = Loops(edgeUse, n);
    var uv = new V2[n];
    // Per triangle corner (bands unroll each triangle on its own, so one across the seam stays whole).
    var tc = new V2[group.Count * 3];
    var kind = Kind.Disc;
    var how = "";
    var bandFailed = "";
    if (group.Count < 6)
    {
      kind = Kind.Bit;
    }
    else if (BandAxis(loops, sp, lt, out var axis, out var centre, out var bandHow))
    {
      kind = Kind.Band;
      how = bandHow;
      Unroll(piece, sp, pp, lt, axis, centre, up, scale, tc);
      // A piece with two rims round an axis that isn't round (God Machines' Titan's thigh plates, Dec 23: unrolled at
      // stretch 23 to 2433, checks became blotches) is unfolded as a disc instead, cut at its creases.
      Stretch(piece, tc, pp, lt);
      if (piece.Stretch > 1.5f || piece.Worst > 3f)
      {
        bandFailed = $"not round enough to unroll (stretch {piece.Stretch:0.0}/{piece.Worst:0.0}), ";
        kind = Kind.Disc;
        Array.Clear(tc);
        piece.Stretch = piece.Worst = 1;
      }
    }
    if (kind == Kind.Bit)
    {
      Planar(sp, uv);
      how = "laid flat (a small piece)";
    }
    var charted = false;
    var huge = CreaseDegrees > 0 && group.Count > HugeTriangles;
    if (kind == Kind.Disc)
    {
      if (loops.Count == 0)
      {
        // Closed all round: no rim to unfold from; laid flat on its own plane (unless it can be cut at creases below).
        Planar(sp, uv);
        how = "laid flat (closed piece)";
      }
      else if (!huge)
      {
        Planar(sp, uv);
        var lscm = Lscm(run, sp, lt, uv);
        Arap(run, sp, lt, uv, ArapRounds);
        how = $"unfolded ({lscm})";
      }
      // Folds (Dec 23: checks smeared where a greave's shell turns into its knee plate and round its rims, stretch
      // 1.38 mean, 2.09 worst): a piece that doesn't unfold evenly is cut at its sharpest creases first, then at
      // gentler ones only where a panel still doesn't; each panel is unfolded on its own and set beside the panels
      // laid already along the creases they share, so squares stay square on every panel and the rows run on over
      // the creases.
      if (CreaseDegrees > 0 && group.Count >= 6 && (huge || loops.Count == 0 || !Even(Distortion(sp, lt, uv))))
      {
        var charts = SplitCharts(run, sp, lt, Enumerable.Range(0, group.Count).ToList(), 0);
        if (charts.Count > 1 || huge)
        {
          how = UnfoldCharts(run, sp, lt, charts, tc);
          for (var k = 0; k < tc.Length; k++)
          {
            tc[k] *= scale;
          }
          Upright(piece, tc, pp, lt, up);
          charted = true;
        }
      }
    }
    if (kind != Kind.Band && !charted)
    {
      for (var g = 0; g < group.Count; g++)
      {
        for (var k = 0; k < 3; k++)
        {
          tc[3 * g + k] = uv[lt[3 * g + k]] * scale;
        }
      }
      Upright(piece, tc, pp, lt, up);
    }
    piece.Kind = kind;
    piece.How = bandFailed + how;
    // Stretch: per triangle, the layout's singular values against the posed surface.
    Stretch(piece, tc, pp, lt);
    // The range, and the lower edge from the rim edges.
    float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
    foreach (var q in tc)
    {
      u0 = MathF.Min(u0, q.X);
      u1 = MathF.Max(u1, q.X);
      v0 = MathF.Min(v0, q.Y);
      v1 = MathF.Max(v1, q.Y);
    }
    piece.UMin = kind == Kind.Band ? 0 : u0;
    piece.UMax = kind == Kind.Band ? piece.Wrap : u1;
    piece.VMin = v0;
    piece.VMax = v1;
    LowerEdge(piece, tc, lt, edgeUse, EdgeKey);
    for (var g = 0; g < group.Count; g++)
    {
      for (var k = 0; k < 3; k++)
      {
        corner[3 * group[g] + k] = tc[3 * g + k];
      }
    }
    return piece;
  }

  /// <summary>The gentlest crease (degrees between two triangles' faces) a piece is cut at into panels unfolded on
  /// their own, when it doesn't unfold evenly whole; 0: never cut.</summary>
  internal static float CreaseDegrees = 30f;

  /// <summary>How hard the panels' copies of a vertex on a gentle crease are held together, against the cotangent weights
  /// of the triangles (0: not at all, each panel keeps its own shape).</summary>
  internal static float TieStrength = 0.5f;

  /// <summary>The creases tried, sharpest first: a panel that still doesn't unfold evenly is cut at the next.</summary>
  static readonly float[] Creases = { 90f, 75f, 60f, 45f, 30f, 20f };

  /// <summary>Unfolded evenly enough: squares stretch under 12% on the whole and under 40% almost everywhere.</summary>
  static bool Even((float Mean, float Worst) d) => d.Mean <= 1.12f && d.Worst <= 1.4f;

  /// <summary>How far a layout (per vertex) stretches squares against the surface <paramref name="p"/>: the mean and the
  /// worst 5% (as Stretch).</summary>
  static (float Mean, float Worst) Distortion(V3[] p, int[] lt, V2[] uv)
  {
    var list = new List<(float S, float A)>();
    for (var t = 0; t < lt.Length; t += 3)
    {
      var (z0, z1, z2) = Flat(p[lt[t]], p[lt[t + 1]], p[lt[t + 2]]);
      var area = MathF.Abs(z1.X * z2.Y) / 2;
      if (area < 1e-20f)
      {
        continue;
      }
      list.Add((Bad(z1, z2, uv[lt[t]], uv[lt[t + 1]], uv[lt[t + 2]]), area));
    }
    if (list.Count == 0)
    {
      return (1, 1);
    }
    var total = list.Sum(x => x.A);
    var mean = list.Sum(x => x.S * x.A) / MathF.Max(total, 1e-30f);
    var acc = 0f;
    foreach (var (s, a) in list.OrderBy(x => x.S))
    {
      acc += a;
      if (acc >= 0.95f * total)
      {
        return (mean, s);
      }
    }
    return (mean, list.Max(x => x.S));
  }

  /// <summary>A triangle's stretch: its own flat corners (0 at the origin, <paramref name="z1"/>,
  /// <paramref name="z2"/>) against its layout corners; how far from a square of the same size (1: not at all), and its
  /// size against the surface's, the worse of the two.</summary>
  static float Bad(V2 z1, V2 z2, V2 q0, V2 q1, V2 q2)
  {
    var f1 = q1 - q0;
    var f2 = q2 - q0;
    float i00 = 1 / z1.X, i01 = -z2.X / (z1.X * z2.Y), i11 = 1 / z2.Y;
    float j00 = f1.X * i00, j01 = f1.X * i01 + f2.X * i11, j10 = f1.Y * i00, j11 = f1.Y * i01 + f2.Y * i11;
    var e = (j00 * j00 + j01 * j01 + j10 * j10 + j11 * j11) / 2;
    var d = MathF.Abs(j00 * j11 - j01 * j10);
    var disc = MathF.Sqrt(MathF.Max(0, e * e - d * d));
    var s1 = MathF.Sqrt(e + disc);
    var s2 = MathF.Sqrt(MathF.Max(0, e - disc));
    var ratio = s2 > 1e-9f ? s1 / s2 : 99f;
    var size = MathF.Sqrt(s1 * s2);
    return MathF.Max(ratio, MathF.Max(size, 1 / MathF.Max(size, 1e-6f)));
  }

  /// <summary>A panel: its triangles (numbers in the piece) and where each of its vertices lies, unfolded on its own.</summary>
  sealed class Chart
  {
    public List<int> Tris = new();
    public Dictionary<int, V2> At = new();
    public double Area;
    public int Steps;
  }

  /// <summary>
  /// The triangles <paramref name="tris"/> cut into panels at creases over Creases[level] (joined across every shared
  /// edge whose crease is gentler); a panel that doesn't unfold evenly on its own is cut again at the next crease, down
  /// to CreaseDegrees. Panels of under 6 triangles are kept whole; those over HugeTriangles are cut again untried.
  /// </summary>
  static List<Chart> SplitCharts(Run run, V3[] p, int[] lt, List<int> tris, int level)
  {
    run.Check();
    var result = new List<Chart>();
    var limit = MathF.Cos(Creases[level] * MathF.PI / 180f);
    var inSet = new HashSet<int>(tris);
    var nrm = new Dictionary<int, V3>();
    foreach (var t in tris)
    {
      var n = V3.Cross(p[lt[3 * t + 1]] - p[lt[3 * t]], p[lt[3 * t + 2]] - p[lt[3 * t]]);
      var len = n.Length();
      nrm[t] = len > 1e-30f ? n / len : V3.Zero;
    }
    var parent = tris.ToDictionary(t => t, t => t);
    int Find(int x)
    {
      while (parent[x] != x)
      {
        parent[x] = parent[parent[x]];
        x = parent[x];
      }
      return x;
    }
    foreach (var (a, b) in EdgeTriangles(lt, tris).Values)
    {
      // Two triangles on an edge; one without an area (a sliver) goes with its neighbour.
      if (b >= 0 && inSet.Contains(a) && inSet.Contains(b) && (nrm[a] == V3.Zero || nrm[b] == V3.Zero || V3.Dot(nrm[a], nrm[b]) >= limit))
      {
        parent[Find(a)] = Find(b);
      }
    }
    var parts = tris.GroupBy(Find).Select(g => g.ToList()).ToList();
    var deeper = level + 1 < Creases.Length && Creases[level + 1] >= CreaseDegrees;
    if (parts.Count == 1 && deeper)
    {
      // No crease this sharp: unfolded as it was, so straight on to the next.
      return SplitCharts(run, p, lt, tris, level + 1);
    }
    foreach (var part in parts)
    {
      if (deeper && part.Count > HugeTriangles)
      {
        result.AddRange(SplitCharts(run, p, lt, part, level + 1));
        continue;
      }
      run.Check();
      var chart = UnfoldChart(run, p, lt, part, out var dist);
      if (part.Count < 6 || !deeper || Even(dist))
      {
        result.Add(chart);
      }
      else
      {
        result.AddRange(SplitCharts(run, p, lt, part, level + 1));
      }
    }
    return result;
  }

  /// <summary>Each edge (by its two vertices) of the triangles given and the triangles on it: the first, and the second
  /// or -1.</summary>
  static Dictionary<long, (int A, int B)> EdgeTriangles(int[] lt, IEnumerable<int> tris)
  {
    var edges = new Dictionary<long, (int, int)>(EdgeHash.It);
    foreach (var t in tris)
    {
      for (var k = 0; k < 3; k++)
      {
        int a = lt[3 * t + k], b = lt[3 * t + (k + 1) % 3];
        var key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        edges[key] = edges.TryGetValue(key, out var had) ? (had.Item1, had.Item2 < 0 ? t : had.Item2) : (t, -1);
      }
    }
    return edges;
  }

  /// <summary>A panel unfolded on its own (LSCM + ARAP; one or two triangles: laid flat), as seen from the side its
  /// triangles face, and how evenly.</summary>
  static Chart UnfoldChart(Run run, V3[] p, int[] lt, List<int> tris, out (float Mean, float Worst) dist)
  {
    var chart = new Chart { Tris = tris };
    var local = new Dictionary<int, int>();
    var verts = new List<int>();
    var clt = new int[tris.Count * 3];
    for (var i = 0; i < tris.Count; i++)
    {
      for (var k = 0; k < 3; k++)
      {
        var v = lt[3 * tris[i] + k];
        if (!local.TryGetValue(v, out var li))
        {
          li = verts.Count;
          local[v] = li;
          verts.Add(v);
        }
        clt[3 * i + k] = li;
      }
      chart.Area += Area(p[lt[3 * tris[i]]], p[lt[3 * tris[i] + 1]], p[lt[3 * tris[i] + 2]]);
    }
    var cp = verts.Select(v => p[v]).ToArray();
    var cuv = new V2[cp.Length];
    if (tris.Count == 1)
    {
      var (z0, z1, z2) = Flat(cp[clt[0]], cp[clt[1]], cp[clt[2]]);
      cuv[clt[0]] = z0;
      cuv[clt[1]] = z1;
      cuv[clt[2]] = z2;
    }
    else
    {
      Planar(cp, cuv);
      if (tris.Count > 2)
      {
        var said = Lscm(run, cp, clt, cuv);
        if (said.StartsWith("LSCM ") && int.TryParse(said.Split(' ')[1], out var n))
        {
          chart.Steps = n;
        }
        Arap(run, cp, clt, cuv, ArapRounds);
      }
    }
    // Counter-clockwise as the triangles face: a panel laid mirrored is turned over.
    double signed = 0;
    for (var i = 0; i < tris.Count; i++)
    {
      var e1 = cuv[clt[3 * i + 1]] - cuv[clt[3 * i]];
      var e2 = cuv[clt[3 * i + 2]] - cuv[clt[3 * i]];
      signed += e1.X * e2.Y - e1.Y * e2.X;
    }
    if (signed < 0)
    {
      for (var i = 0; i < cuv.Length; i++)
      {
        cuv[i].X = -cuv[i].X;
      }
    }
    dist = Distortion(cp, clt, cuv);
    for (var i = 0; i < verts.Count; i++)
    {
      chart.At[verts[i]] = cuv[i];
    }
    return chart;
  }

  /// <summary>
  /// The panels set out into <paramref name="tc"/> (per triangle corner) from the biggest: each next panel is the one
  /// sharing the most crease length with those laid already, turned and moved so its corners on those creases fit
  /// theirs best (never mirrored). Returns how it went.
  /// </summary>
  static string UnfoldCharts(Run run, V3[] p, int[] lt, List<Chart> charts, V2[] tc)
  {
    var nt = lt.Length / 3;
    var count = charts.Count;
    var chartOf = new int[nt];
    for (var c = 0; c < count; c++)
    {
      foreach (var t in charts[c].Tris)
      {
        chartOf[t] = c;
      }
    }
    // The creases between panels: per pair of panels, the length they share.
    // (One panel at a time was compared with every pair and every panel before: 33 s for 3198 panels, Dec 26.)
    var shared = new Dictionary<(int, int), float>();
    foreach (var (a, b) in EdgeTriangles(lt, Enumerable.Range(0, nt)).Values)
    {
      if (b < 0 || chartOf[a] == chartOf[b])
      {
        continue;
      }
      var common = new List<int>();
      for (var k = 0; k < 3; k++)
      {
        var v = lt[3 * a + k];
        if (v == lt[3 * b] || v == lt[3 * b + 1] || v == lt[3 * b + 2])
        {
          common.Add(v);
        }
      }
      if (common.Count != 2)
      {
        continue;
      }
      var len = V3.Distance(p[common[0]], p[common[1]]);
      int ca = Math.Min(chartOf[a], chartOf[b]), cb = Math.Max(chartOf[a], chartOf[b]);
      shared[(ca, cb)] = shared.TryGetValue((ca, cb), out var had) ? had + len : len;
    }
    // Per panel its neighbours over creases, and per vertex the panels that have it (both in the order found, so sums
    // come out the same each time).
    var beside = new List<(int Other, float Len)>[count];
    var having = new Dictionary<int, List<int>>();
    for (var c = 0; c < count; c++)
    {
      beside[c] = new List<(int, float)>();
      foreach (var v in charts[c].At.Keys)
      {
        (having.TryGetValue(v, out var l) ? l : having[v] = new List<int>()).Add(c);
      }
    }
    foreach (var ((a, b), len) in shared)
    {
      beside[a].Add((b, len));
      beside[b].Add((a, len));
    }
    var laid = new bool[count];
    // Per panel the crease length it shares with those laid, kept up as each is laid.
    var withLaid = new float[count];
    void Lay(int c)
    {
      laid[c] = true;
      foreach (var (other, _) in beside[c])
      {
        var s = 0f;
        foreach (var (o, len) in beside[other])
        {
          if (laid[o])
          {
            s += len;
          }
        }
        withLaid[other] = s;
      }
    }
    var first = Enumerable.Range(0, count).OrderByDescending(c => charts[c].Area).First();
    Lay(first);
    var joined = 0;
    for (var round = 1; round < count; round++)
    {
      run.Check();
      // The panel with the most crease length on those laid (else the biggest left: it keeps its own place).
      var next = -1;
      var best = 0f;
      for (var c = 0; c < count; c++)
      {
        if (!laid[c] && withLaid[c] > best)
        {
          best = withLaid[c];
          next = c;
        }
      }
      if (next < 0)
      {
        next = Enumerable.Range(0, count).Where(c => !laid[c]).OrderByDescending(c => charts[c].Area).First();
        Lay(next);
        continue;
      }
      // Its corners on those creases, where it has them and where the panels laid have them.
      var src = new List<V2>();
      var dst = new List<V2>();
      var at = charts[next].At;
      foreach (var (v, q) in at)
      {
        var sum = V2.Zero;
        var n = 0;
        foreach (var c in having[v])
        {
          if (laid[c])
          {
            sum += charts[c].At[v];
            n++;
          }
        }
        if (n > 0)
        {
          src.Add(q);
          dst.Add(sum / n);
        }
      }
      if (src.Count > 0)
      {
        var cs = src.Aggregate(V2.Zero, (s, q) => s + q) / src.Count;
        var cd = dst.Aggregate(V2.Zero, (s, q) => s + q) / dst.Count;
        double dotSum = 0, crossSum = 0;
        for (var i = 0; i < src.Count; i++)
        {
          var s = src[i] - cs;
          var d = dst[i] - cd;
          dotSum += s.X * d.X + s.Y * d.Y;
          crossSum += s.X * d.Y - s.Y * d.X;
        }
        var ang = src.Count > 1 ? Math.Atan2(crossSum, dotSum) : 0;
        float co = (float)Math.Cos(ang), si = (float)Math.Sin(ang);
        foreach (var v in at.Keys.ToList())
        {
          var q = at[v] - cs;
          at[v] = new V2(co * q.X - si * q.Y, si * q.X + co * q.Y) + cd;
        }
        joined++;
      }
      Lay(next);
    }
    // The panels as one mesh again, each with its own copies of the vertices on its creases, and those copies tied
    // together: the stronger the gentler the crease. One pass of ARAP then shares out what the cuts left: a little
    // stretch near a crease instead of a step in the pattern across it.
    var copy = new Dictionary<(int Chart, int V), int>();
    var cp = new List<V3>();
    var cuv = new List<V2>();
    var clt = new int[lt.Length];
    for (var t = 0; t < nt; t++)
    {
      for (var k = 0; k < 3; k++)
      {
        var key = (chartOf[t], lt[3 * t + k]);
        if (!copy.TryGetValue(key, out var ci))
        {
          ci = cp.Count;
          copy[key] = ci;
          cp.Add(p[key.Item2]);
          cuv.Add(charts[key.Item1].At[key.Item2]);
        }
        clt[3 * t + k] = ci;
      }
    }
    var ties = new Dictionary<(int, int), float>();
    if (TieStrength > 0)
    {
      foreach (var (a, b) in EdgeTriangles(lt, Enumerable.Range(0, nt)).Values)
      {
        if (b < 0 || chartOf[a] == chartOf[b])
        {
          continue;
        }
        var na = V3.Normalize(V3.Cross(p[lt[3 * a + 1]] - p[lt[3 * a]], p[lt[3 * a + 2]] - p[lt[3 * a]]));
        var nb2 = V3.Normalize(V3.Cross(p[lt[3 * b + 1]] - p[lt[3 * b]], p[lt[3 * b + 2]] - p[lt[3 * b]]));
        var crease = MathF.Acos(Math.Clamp(V3.Dot(na, nb2), -1f, 1f)) * 180f / MathF.PI;
        // Full strength up to 45 degrees, none from 100.
        var w = TieStrength * Math.Clamp((100f - crease) / 55f, 0f, 1f);
        if (!(w > 0))
        {
          continue;
        }
        for (var k = 0; k < 3; k++)
        {
          var v = lt[3 * a + k];
          if (v != lt[3 * b] && v != lt[3 * b + 1] && v != lt[3 * b + 2])
          {
            continue;
          }
          int i = copy[(chartOf[a], v)], j = copy[(chartOf[b], v)];
          var key = i < j ? (i, j) : (j, i);
          ties[key] = MathF.Max(ties.TryGetValue(key, out var had) ? had : 0, w);
        }
      }
    }
    var tied = cuv.ToArray();
    if (ties.Count > 0)
    {
      Arap(run, cp.ToArray(), clt, tied, ArapRounds, ties.Select(x => (x.Key.Item1, x.Key.Item2, x.Value)).ToList());
    }
    for (var k = 0; k < lt.Length; k++)
    {
      tc[k] = tied[clt[k]];
    }
    return $"unfolded in {count} panels cut at creases, {joined} set along them (LSCM {charts.Sum(c => c.Steps)} steps)";
  }

  /// <summary>The rims: loops of edges used by one triangle, as vertex lists.</summary>
  static List<List<int>> Loops(Dictionary<long, int> edgeUse, int n)
  {
    var next = new Dictionary<int, List<int>>();
    foreach (var (key, count) in edgeUse)
    {
      if (count != 1)
      {
        continue;
      }
      int a = (int)(key >> 32), b = (int)(key & 0xffffffff);
      (next.TryGetValue(a, out var la) ? la : next[a] = new List<int>()).Add(b);
      (next.TryGetValue(b, out var lb) ? lb : next[b] = new List<int>()).Add(a);
    }
    var used = new HashSet<long>(EdgeHash.It);
    var loops = new List<List<int>>();
    foreach (var start in next.Keys.OrderBy(k => k))
    {
      foreach (var first in next[start])
      {
        var key = start < first ? ((long)start << 32) | (uint)first : ((long)first << 32) | (uint)start;
        if (used.Contains(key))
        {
          continue;
        }
        var loop = new List<int> { start };
        int prev = start, at = first;
        used.Add(key);
        while (at != start && loop.Count <= n)
        {
          loop.Add(at);
          var moved = false;
          foreach (var to in next[at])
          {
            var k2 = at < to ? ((long)at << 32) | (uint)to : ((long)to << 32) | (uint)at;
            if (to == prev || used.Contains(k2))
            {
              continue;
            }
            used.Add(k2);
            prev = at;
            at = to;
            moved = true;
            break;
          }
          if (!moved)
          {
            break;
          }
        }
        if (loop.Count >= 3)
        {
          loops.Add(loop);
        }
      }
    }
    return loops;
  }

  static float LoopLength(List<int> loop, V3[] p)
  {
    var len = 0f;
    for (var i = 0; i < loop.Count; i++)
    {
      len += V3.Distance(p[loop[i]], p[loop[(i + 1) % loop.Count]]);
    }
    return len;
  }

  static V3 Mean(IEnumerable<int> ids, V3[] p)
  {
    var s = V3.Zero;
    var c = 0;
    foreach (var i in ids)
    {
      s += p[i];
      c++;
    }
    return c > 0 ? s / c : s;
  }

  /// <summary>A closed band: two rims of like length round a common axis (a tube's ends, or a ring's inner and outer
  /// rims) with the surface all round it. The axis runs from one rim's middle to the other's, or (rims about the same
  /// middle) along the bigger rim's normal.</summary>
  static bool BandAxis(List<List<int>> loops, V3[] p, int[] lt, out V3 axis, out V3 centre, out string how)
  {
    axis = V3.UnitY;
    centre = V3.Zero;
    how = "";
    if (loops.Count < 2)
    {
      return false;
    }
    var byLength = loops.Select(l => (Loop: l, Len: LoopLength(l, p))).OrderByDescending(x => x.Len).ToList();
    var (l0, len0) = byLength[0];
    var (l1, len1) = byLength[1];
    if (len1 < 0.4f * len0)
    {
      return false;
    }
    V3 c0 = Mean(l0, p), c1 = Mean(l1, p);
    var r0 = l0.Average(i => V3.Distance(p[i], c0));
    var gap = c1 - c0;
    if (gap.Length() > 0.25f * r0)
    {
      axis = V3.Normalize(gap);
      how = "unrolled round it (a tube)";
    }
    else
    {
      // A ring: the bigger rim's plane.
      var cov = new double[3, 3];
      foreach (var i in l0)
      {
        var d = p[i] - c0;
        var e = new double[] { d.X, d.Y, d.Z };
        for (var r = 0; r < 3; r++)
        {
          for (var c = 0; c < 3; c++)
          {
            cov[r, c] += e[r] * e[c];
          }
        }
      }
      var (_, vecs) = Eigen3(cov);
      axis = V3.Normalize(new V3((float)vecs[0, 2], (float)vecs[1, 2], (float)vecs[2, 2]));
      how = "unrolled round it (a ring)";
    }
    centre = (c0 + c1) / 2;
    // The surface has to go all the way round the axis.
    var q1 = MathF.Abs(axis.X) < 0.9f ? V3.Normalize(V3.Cross(axis, V3.UnitX)) : V3.Normalize(V3.Cross(axis, V3.UnitY));
    var q2 = V3.Cross(axis, q1);
    var bins = new bool[36];
    for (var t = 0; t < lt.Length; t += 3)
    {
      var m = (p[lt[t]] + p[lt[t + 1]] + p[lt[t + 2]]) / 3 - centre;
      var a = MathF.Atan2(V3.Dot(m, q2), V3.Dot(m, q1));
      bins[Math.Clamp((int)((a + MathF.PI) / (2 * MathF.PI) * 36), 0, 35)] = true;
    }
    return bins.Count(b => b) >= 34;
  }

  /// <summary>A band unrolled round its axis: u across (to the right as seen from outside), v along the band's profile
  /// (up the axis for a tube, outwards for a flat ring), the length once round its Wrap. Each triangle's corners are
  /// unrolled next to each other, so one across the seam stays whole (u then runs past Wrap).</summary>
  static void Unroll(Piece piece, V3[] sp, V3[] pp, int[] lt, V3 axis, V3 centre, V3 up, float scale, V2[] tc)
  {
    // The axis as it points up in the pose (else along +x); the rest pose and the pose share it per piece by the
    // first triangle's turn, so the pose's up is taken through a triangle-wise map below.
    var n = sp.Length;
    // Up in the shape's space: the pose's up carried over by the piece's best rotation (rest to pose).
    var upShape = CarryBack(sp, pp, up);
    if (V3.Dot(axis, upShape) < 0 || (MathF.Abs(V3.Dot(axis, upShape)) < 1e-3f && axis.X < 0))
    {
      axis = -axis;
    }
    // u = 0 towards +z (else +x), carried into the shape's space likewise.
    var refShape = CarryBack(sp, pp, V3.UnitZ);
    var q1 = refShape - axis * V3.Dot(refShape, axis);
    if (q1.Length() < 0.3f)
    {
      var rx = CarryBack(sp, pp, V3.UnitX);
      q1 = rx - axis * V3.Dot(rx, axis);
    }
    q1 = V3.Normalize(q1);
    var q2 = V3.Cross(axis, q1);
    // Radius, height and their spread (the profile's direction in the r-h plane).
    var r = new float[n];
    var h = new float[n];
    var th = new float[n];
    double sw = 0, sr = 0, sh = 0;
    for (var i = 0; i < n; i++)
    {
      var d = sp[i] - centre;
      h[i] = V3.Dot(d, axis);
      var rad = d - axis * h[i];
      r[i] = rad.Length();
      th[i] = MathF.Atan2(V3.Dot(rad, q2), V3.Dot(rad, q1));
      sw += 1;
      sr += r[i];
      sh += h[i];
    }
    var rm = (float)(sr / sw);
    var hm = (float)(sh / sw);
    double crr = 0, chh = 0, crh = 0;
    for (var i = 0; i < n; i++)
    {
      double dr = r[i] - rm, dh = h[i] - hm;
      crr += dr * dr;
      chh += dh * dh;
      crh += dr * dh;
    }
    // The main direction of the (r, h) spread.
    var ang = 0.5 * Math.Atan2(2 * crh, crr - chh);
    float pr = (float)Math.Cos(ang), ph = (float)Math.Sin(ang);
    if (ph < -1e-3f || (MathF.Abs(ph) <= 1e-3f && pr < 0))
    {
      pr = -pr;
      ph = -ph;
    }
    // Outside: where the triangles face (normals out from the axis), so u runs to the right as seen from there.
    double outSum = 0;
    for (var t = 0; t < lt.Length; t += 3)
    {
      var a = sp[lt[t]];
      var nrm = V3.Cross(sp[lt[t + 1]] - a, sp[lt[t + 2]] - a);
      var m = (a + sp[lt[t + 1]] + sp[lt[t + 2]]) / 3 - centre;
      var radial = m - axis * V3.Dot(m, axis);
      // A flat ring faces along the axis: out is then the side the axis points to.
      outSum += V3.Dot(nrm, MathF.Abs(ph) > 0.5f ? radial : axis * MathF.Sign(pr == 0 ? 1 : pr));
    }
    // Right as seen from outside, for a tube: cross(out, up) = -(d/d theta), so u = -theta * r.
    var sign = outSum >= 0 ? -1f : 1f;
    var radius = rm;
    piece.Wrap = 2 * MathF.PI * radius * scale;
    for (var t = 0; t < lt.Length; t += 3)
    {
      var t0 = th[lt[t]];
      for (var k = 0; k < 3; k++)
      {
        var i = lt[t + k];
        var a = th[i];
        if (a - t0 > MathF.PI)
        {
          a -= 2 * MathF.PI;
        }
        else if (a - t0 < -MathF.PI)
        {
          a += 2 * MathF.PI;
        }
        var u = sign * a * radius;
        var v = (r[i] - rm) * pr + (h[i] - hm) * ph;
        tc[t + k] = new V2(u, v) * scale;
      }
    }
    // u from 0 (the seam opposite the reference) to Wrap: shift by half a turn so the seam lies behind.
    for (var k = 0; k < tc.Length; k++)
    {
      tc[k].X += piece.Wrap / 2;
    }
    // The middle of the height at v = 0.
    var vMid = tc.Average(q => q.Y);
    for (var k = 0; k < tc.Length; k++)
    {
      tc[k].Y -= vMid;
    }
  }

  /// <summary>A direction of the pose carried into the shape's space by the piece's best fitting turn (rest to pose,
  /// Kabsch); the direction itself when shape and pose are the same.</summary>
  static V3 CarryBack(V3[] sp, V3[] pp, V3 dir)
  {
    if (ReferenceEquals(sp, pp))
    {
      return dir;
    }
    var n = sp.Length;
    V3 cs = Mean(Enumerable.Range(0, n), sp), cp = Mean(Enumerable.Range(0, n), pp);
    var h = new double[3, 3];
    for (var i = 0; i < n; i++)
    {
      var a = sp[i] - cs;
      var b = pp[i] - cp;
      var av = new double[] { a.X, a.Y, a.Z };
      var bv = new double[] { b.X, b.Y, b.Z };
      for (var r = 0; r < 3; r++)
      {
        for (var c = 0; c < 3; c++)
        {
          h[r, c] += av[r] * bv[c];
        }
      }
    }
    // The rotation R (shape to pose) maximising tr(R H^T)... via the polar part of H: R^T = V U^T where H = U S V^T.
    var rot = PolarRotation(h);
    // R maps shape to pose: pose = R shape, so a pose direction goes back by R^T.
    var d = new double[] { dir.X, dir.Y, dir.Z };
    var back = new double[3];
    for (var r = 0; r < 3; r++)
    {
      for (var c = 0; c < 3; c++)
      {
        back[r] += rot[c, r] * d[c];
      }
    }
    var v = new V3((float)back[0], (float)back[1], (float)back[2]);
    return v.Length() > 1e-6f ? V3.Normalize(v) : dir;
  }

  /// <summary>The rotation R with pose = R shape for the cross-covariance H = sum shape pose^T (Kabsch: R = V U^T for
  /// H = U S V^T), from the eigen decomposition of H^T H.</summary>
  static double[,] PolarRotation(double[,] h)
  {
    // H^T H = V S^2 V^T.
    var hth = new double[3, 3];
    for (var r = 0; r < 3; r++)
    {
      for (var c = 0; c < 3; c++)
      {
        for (var k = 0; k < 3; k++)
        {
          hth[r, c] += h[k, r] * h[k, c];
        }
      }
    }
    var (vals, v) = Eigen3(hth);
    // U = H V S^-1.
    var u = new double[3, 3];
    for (var c = 0; c < 3; c++)
    {
      var s = Math.Sqrt(Math.Max(vals[c], 1e-30));
      for (var r = 0; r < 3; r++)
      {
        double sum = 0;
        for (var k = 0; k < 3; k++)
        {
          sum += h[r, k] * v[k, c];
        }
        u[r, c] = sum / s;
      }
    }
    // R = V U^T, the last axis flipped if it mirrors.
    var rot = new double[3, 3];
    for (var r = 0; r < 3; r++)
    {
      for (var c = 0; c < 3; c++)
      {
        for (var k = 0; k < 3; k++)
        {
          rot[r, c] += v[r, k] * u[c, k];
        }
      }
    }
    var det = rot[0, 0] * (rot[1, 1] * rot[2, 2] - rot[1, 2] * rot[2, 1]) - rot[0, 1] * (rot[1, 0] * rot[2, 2] - rot[1, 2] * rot[2, 0]) + rot[0, 2] * (rot[1, 0] * rot[2, 1] - rot[1, 1] * rot[2, 0]);
    if (det < 0)
    {
      for (var r = 0; r < 3; r++)
      {
        for (var c = 0; c < 3; c++)
        {
          rot[r, c] -= 2 * v[r, 2] * u[c, 2];
        }
      }
    }
    return rot;
  }

  /// <summary>Points laid on their own best plane (the two widest axes of their spread).</summary>
  static void Planar(V3[] p, V2[] uv)
  {
    var c = Mean(Enumerable.Range(0, p.Length), p);
    var cov = new double[3, 3];
    foreach (var q in p)
    {
      var d = q - c;
      var e = new double[] { d.X, d.Y, d.Z };
      for (var r = 0; r < 3; r++)
      {
        for (var k = 0; k < 3; k++)
        {
          cov[r, k] += e[r] * e[k];
        }
      }
    }
    var (_, vecs) = Eigen3(cov);
    var a0 = new V3((float)vecs[0, 0], (float)vecs[1, 0], (float)vecs[2, 0]);
    var a1 = new V3((float)vecs[0, 1], (float)vecs[1, 1], (float)vecs[2, 1]);
    for (var i = 0; i < p.Length; i++)
    {
      var d = p[i] - c;
      uv[i] = new V2(V3.Dot(d, a0), V3.Dot(d, a1));
    }
  }

  /// <summary>A triangle in its own plane: corners 0 at the origin, 1 along +x, 2 above (counter-clockwise), and
  /// twice its area.</summary>
  static (V2 Z0, V2 Z1, V2 Z2) Flat(V3 a, V3 b, V3 c)
  {
    var e1 = b - a;
    var l1 = e1.Length();
    if (l1 < 1e-20f)
    {
      return (V2.Zero, V2.Zero, V2.Zero);
    }
    var x = e1 / l1;
    var nrm = V3.Cross(e1, c - a);
    var nl = nrm.Length();
    if (nl < 1e-30f)
    {
      return (V2.Zero, new V2(l1, 0), new V2(V3.Dot(c - a, x), 0));
    }
    var y = V3.Normalize(V3.Cross(nrm / nl, x));
    return (V2.Zero, new V2(l1, 0), new V2(V3.Dot(c - a, x), V3.Dot(c - a, y)));
  }

  /// <summary>
  /// Least-squares conformal unfolding (Levy et al. 2002): per triangle the layout's map should be a turn and a scale
  /// (Cauchy-Riemann), two corners far apart pinned; solved by conjugate gradients on the least squares (CGLS) from
  /// the start given in <paramref name="uv"/>. Returns a line on how it went.
  /// </summary>
  static string Lscm(Run run, V3[] p, int[] lt, V2[] uv)
  {
    var n = p.Length;
    var nt = lt.Length / 3;
    // The pins: the corner farthest from the middle, and the one farthest from it.
    var c = Mean(Enumerable.Range(0, n), p);
    var pin0 = 0;
    for (var i = 1; i < n; i++)
    {
      if (V3.DistanceSquared(p[i], c) > V3.DistanceSquared(p[pin0], c))
      {
        pin0 = i;
      }
    }
    var pin1 = pin0 == 0 ? 1 : 0;
    for (var i = 0; i < n; i++)
    {
      if (V3.DistanceSquared(p[i], p[pin0]) > V3.DistanceSquared(p[pin1], p[pin0]))
      {
        pin1 = i;
      }
    }
    // The pins where the start has them (the plane keeps their distance nearly).
    var idx = new int[n];
    var free = 0;
    for (var i = 0; i < n; i++)
    {
      idx[i] = i == pin0 || i == pin1 ? -1 : free++;
    }
    if (free == 0)
    {
      return "nothing to solve";
    }
    // Rows: two per triangle (real and imaginary part of sum W_j U_j), / sqrt(twice the area).
    var rows = 2 * nt;
    var colIdx = new int[rows * 6];
    var val = new double[rows * 6];
    var cnt = new int[rows];
    var rhs = new double[rows];
    for (var t = 0; t < nt; t++)
    {
      var (z0, z1, z2) = Flat(p[lt[3 * t]], p[lt[3 * t + 1]], p[lt[3 * t + 2]]);
      var dt = MathF.Abs(z1.X * z2.Y);
      if (dt < 1e-24f)
      {
        continue;
      }
      var s = 1.0 / Math.Sqrt(dt);
      var w = new[] { z2 - z1, z0 - z2, z1 - z0 };
      int re = 2 * t, im = 2 * t + 1;
      for (var j = 0; j < 3; j++)
      {
        var vtx = lt[3 * t + j];
        double wx = w[j].X * s, wy = w[j].Y * s;
        // Re: wx u - wy v; Im: wy u + wx v.
        if (idx[vtx] < 0)
        {
          rhs[re] -= wx * uv[vtx].X - wy * uv[vtx].Y;
          rhs[im] -= wy * uv[vtx].X + wx * uv[vtx].Y;
          continue;
        }
        var cu = idx[vtx];
        var cv = idx[vtx] + free;
        colIdx[re * 6 + cnt[re]] = cu;
        val[re * 6 + cnt[re]++] = wx;
        colIdx[re * 6 + cnt[re]] = cv;
        val[re * 6 + cnt[re]++] = -wy;
        colIdx[im * 6 + cnt[im]] = cu;
        val[im * 6 + cnt[im]++] = wy;
        colIdx[im * 6 + cnt[im]] = cv;
        val[im * 6 + cnt[im]++] = wx;
      }
    }
    var m = 2 * free;
    // Columns scaled to unit length (a Jacobi preconditioner for the normal equations).
    var colNorm = new double[m];
    for (var r = 0; r < rows; r++)
    {
      for (var k = 0; k < cnt[r]; k++)
      {
        colNorm[colIdx[r * 6 + k]] += val[r * 6 + k] * val[r * 6 + k];
      }
    }
    for (var j = 0; j < m; j++)
    {
      colNorm[j] = colNorm[j] > 1e-30 ? 1 / Math.Sqrt(colNorm[j]) : 0;
    }
    void Mul(double[] x, double[] y) => InBlocks(run, rows, (from, to) =>
    {
      for (var r = from; r < to; r++)
      {
        double sum = 0;
        for (var k = 0; k < cnt[r]; k++)
        {
          var j = colIdx[r * 6 + k];
          sum += val[r * 6 + k] * colNorm[j] * x[j];
        }
        y[r] = sum;
      }
    });
    // Many rows: the entries by column too (each column's in row order, so its sum comes out the same), for MulT on
    // several threads.
    var colStart = Array.Empty<int>();
    var colRow = Array.Empty<int>();
    var colVal = Array.Empty<double>();
    if (rows > ManyRows)
    {
      colStart = new int[m + 1];
      for (var r = 0; r < rows; r++)
      {
        for (var k = 0; k < cnt[r]; k++)
        {
          colStart[colIdx[r * 6 + k] + 1]++;
        }
      }
      for (var j = 0; j < m; j++)
      {
        colStart[j + 1] += colStart[j];
      }
      var fill = (int[])colStart.Clone();
      colRow = new int[colStart[m]];
      colVal = new double[colStart[m]];
      for (var r = 0; r < rows; r++)
      {
        for (var k = 0; k < cnt[r]; k++)
        {
          var j = colIdx[r * 6 + k];
          colRow[fill[j]] = r;
          colVal[fill[j]++] = val[r * 6 + k] * colNorm[j];
        }
      }
    }
    void MulT(double[] y, double[] x)
    {
      if (colStart.Length > 0)
      {
        InBlocks(run, m, (from, to) =>
        {
          for (var j = from; j < to; j++)
          {
            double sum = 0;
            for (var k = colStart[j]; k < colStart[j + 1]; k++)
            {
              sum += colVal[k] * y[colRow[k]];
            }
            x[j] = sum;
          }
        });
        return;
      }
      Array.Clear(x);
      for (var r = 0; r < rows; r++)
      {
        var yr = y[r];
        if (yr == 0)
        {
          continue;
        }
        for (var k = 0; k < cnt[r]; k++)
        {
          var j = colIdx[r * 6 + k];
          x[j] += val[r * 6 + k] * colNorm[j] * yr;
        }
      }
    }
    // Start: the plane's layout (scaled columns: x = z / colNorm).
    var z = new double[m];
    for (var i = 0; i < n; i++)
    {
      if (idx[i] >= 0)
      {
        z[idx[i]] = colNorm[idx[i]] > 0 ? uv[i].X / colNorm[idx[i]] : 0;
        z[idx[i] + free] = colNorm[idx[i] + free] > 0 ? uv[i].Y / colNorm[idx[i] + free] : 0;
      }
    }
    var res = new double[rows];
    Mul(z, res);
    for (var r = 0; r < rows; r++)
    {
      res[r] = rhs[r] - res[r];
    }
    var sv = new double[m];
    MulT(res, sv);
    var pv = (double[])sv.Clone();
    var q = new double[rows];
    var gamma = Dot(sv, sv);
    var gamma0 = gamma;
    var it = 0;
    var maxIt = Math.Clamp(4 * (int)Math.Sqrt(n) * 10, 200, 3000);
    for (; it < maxIt && gamma > gamma0 * 1e-14 && gamma > 1e-40; it++)
    {
      if ((it & 15) == 0)
      {
        run.Check();
      }
      Mul(pv, q);
      var qq = Dot(q, q);
      if (qq <= 1e-60)
      {
        break;
      }
      var alpha = gamma / qq;
      for (var j = 0; j < m; j++)
      {
        z[j] += alpha * pv[j];
      }
      for (var r = 0; r < rows; r++)
      {
        res[r] -= alpha * q[r];
      }
      MulT(res, sv);
      var g2 = Dot(sv, sv);
      var beta = g2 / gamma;
      gamma = g2;
      for (var j = 0; j < m; j++)
      {
        pv[j] = sv[j] + beta * pv[j];
      }
    }
    for (var i = 0; i < n; i++)
    {
      if (idx[i] >= 0)
      {
        uv[i] = new V2((float)(z[idx[i]] * colNorm[idx[i]]), (float)(z[idx[i] + free] * colNorm[idx[i] + free]));
      }
    }
    // The layout's area as the surface's (LSCM keeps shapes, not quite sizes).
    double a3 = 0, a2 = 0;
    for (var t = 0; t < nt; t++)
    {
      a3 += Area(p[lt[3 * t]], p[lt[3 * t + 1]], p[lt[3 * t + 2]]);
      var e1 = uv[lt[3 * t + 1]] - uv[lt[3 * t]];
      var e2 = uv[lt[3 * t + 2]] - uv[lt[3 * t]];
      a2 += Math.Abs(e1.X * e2.Y - e1.Y * e2.X) / 2;
    }
    if (a2 > 1e-30)
    {
      var k = (float)Math.Sqrt(a3 / a2);
      for (var i = 0; i < n; i++)
      {
        uv[i] *= k;
      }
    }
    return $"LSCM {it} steps";
  }

  static double Dot(double[] a, double[] b)
  {
    double s = 0;
    for (var i = 0; i < a.Length; i++)
    {
      s += a[i] * b[i];
    }
    return s;
  }

  /// <summary>
  /// As-rigid-as-possible refinement (Liu et al. 2008, local/global): each triangle's best turn of its own flat shape
  /// onto the layout, then the layout that fits all those turns best (cotangent weights, conjugate gradients from the
  /// layout so far). Squares on a dome then keep their size better than conformal alone.
  /// </summary>
  static void Arap(Run run, V3[] p, int[] lt, V2[] uv, int rounds, List<(int I, int J, float W)>? ties = null)
  {
    var n = p.Length;
    var nt = lt.Length / 3;
    var flat = new (V2 Z0, V2 Z1, V2 Z2)[nt];
    var cot = new float[nt * 3];
    // Laplacian (cotangent weights, kept positive) as per-vertex neighbour lists.
    var nb = new Dictionary<int, double>[n];
    for (var i = 0; i < n; i++)
    {
      nb[i] = new Dictionary<int, double>();
    }
    var diag = new double[n];
    for (var t = 0; t < nt; t++)
    {
      flat[t] = Flat(p[lt[3 * t]], p[lt[3 * t + 1]], p[lt[3 * t + 2]]);
      var z = new[] { flat[t].Z0, flat[t].Z1, flat[t].Z2 };
      for (var k = 0; k < 3; k++)
      {
        // The edge (k, k+1) and the angle at k+2 across it.
        var o = z[(k + 2) % 3];
        var a = z[k] - o;
        var b = z[(k + 1) % 3] - o;
        var cross = MathF.Abs(a.X * b.Y - a.Y * b.X);
        var w = cross > 1e-30f ? V2.Dot(a, b) / cross : 0f;
        w = Math.Clamp(w, 0.01f, 100f);
        cot[3 * t + k] = w;
        int i = lt[3 * t + k], j = lt[3 * t + (k + 1) % 3];
        nb[i][j] = nb[i].TryGetValue(j, out var x) ? x + w : w;
        nb[j][i] = nb[j].TryGetValue(i, out var y) ? y + w : w;
        diag[i] += w;
        diag[j] += w;
      }
    }
    // Ties: springs holding two vertices together (the copies of one vertex in two panels), no shape of their own.
    foreach (var (i, j, w) in ties ?? new List<(int, int, float)>())
    {
      nb[i][j] = nb[i].TryGetValue(j, out var x) ? x + w : w;
      nb[j][i] = nb[j].TryGetValue(i, out var y) ? y + w : w;
      diag[i] += w;
      diag[j] += w;
    }
    var nbIdx = nb.Select(d => d.Keys.ToArray()).ToArray();
    var nbVal = nb.Select(d => d.Values.ToArray()).ToArray();
    var rot = new (float C, float S)[nt];
    var bx = new double[n];
    var by = new double[n];
    var xu = new double[n];
    var xv = new double[n];
    for (var i = 0; i < n; i++)
    {
      xu[i] = uv[i].X;
      xv[i] = uv[i].Y;
    }
    for (var round = 0; round < rounds; round++)
    {
      run.Check();
      // Local: the best turn per triangle.
      for (var t = 0; t < nt; t++)
      {
        var z = new[] { flat[t].Z0, flat[t].Z1, flat[t].Z2 };
        double s00 = 0, s01 = 0, s10 = 0, s11 = 0;
        for (var k = 0; k < 3; k++)
        {
          int i = lt[3 * t + k], j = lt[3 * t + (k + 1) % 3];
          var du = new V2((float)(xu[i] - xu[j]), (float)(xv[i] - xv[j]));
          var dx = z[k] - z[(k + 1) % 3];
          var w = cot[3 * t + k];
          s00 += w * du.X * dx.X;
          s01 += w * du.X * dx.Y;
          s10 += w * du.Y * dx.X;
          s11 += w * du.Y * dx.Y;
        }
        var ang = Math.Atan2(s10 - s01, s00 + s11);
        rot[t] = ((float)Math.Cos(ang), (float)Math.Sin(ang));
      }
      // Global: L x = b.
      Array.Clear(bx);
      Array.Clear(by);
      for (var t = 0; t < nt; t++)
      {
        var z = new[] { flat[t].Z0, flat[t].Z1, flat[t].Z2 };
        var (cs, sn) = rot[t];
        for (var k = 0; k < 3; k++)
        {
          int i = lt[3 * t + k], j = lt[3 * t + (k + 1) % 3];
          var dx = z[k] - z[(k + 1) % 3];
          var w = cot[3 * t + k];
          double rx = cs * dx.X - sn * dx.Y, ry = sn * dx.X + cs * dx.Y;
          bx[i] += w * rx;
          by[i] += w * ry;
          bx[j] -= w * rx;
          by[j] -= w * ry;
        }
      }
      Cg(run, diag, nbIdx, nbVal, bx, xu, CgSteps);
      Cg(run, diag, nbIdx, nbVal, by, xv, CgSteps);
    }
    for (var i = 0; i < n; i++)
    {
      uv[i] = new V2((float)xu[i], (float)xv[i]);
    }
  }

  /// <summary>Conjugate gradients (Jacobi preconditioned) on the Laplacian L x = b from x as it is.</summary>
  static void Cg(Run run, double[] diag, int[][] nbIdx, double[][] nbVal, double[] b, double[] x, int maxIt)
  {
    var n = x.Length;
    var r = new double[n];
    var zv = new double[n];
    var pv = new double[n];
    var ap = new double[n];
    void Lx(double[] v, double[] o) => InBlocks(run, n, (from, to) =>
    {
      for (var i = from; i < to; i++)
      {
        var s = diag[i] * v[i];
        var ix = nbIdx[i];
        var vx = nbVal[i];
        for (var k = 0; k < ix.Length; k++)
        {
          s -= vx[k] * v[ix[k]];
        }
        o[i] = s;
      }
    });
    Lx(x, r);
    for (var i = 0; i < n; i++)
    {
      r[i] = b[i] - r[i];
      zv[i] = diag[i] > 0 ? r[i] / diag[i] : r[i];
      pv[i] = zv[i];
    }
    var rz = Dot(r, zv);
    var r0 = Dot(b, b);
    for (var it = 0; it < maxIt && Dot(r, r) > 1e-20 * Math.Max(r0, 1e-30); it++)
    {
      Lx(pv, ap);
      var pap = Dot(pv, ap);
      if (pap <= 1e-60)
      {
        break;
      }
      var alpha = rz / pap;
      for (var i = 0; i < n; i++)
      {
        x[i] += alpha * pv[i];
        r[i] -= alpha * ap[i];
        zv[i] = diag[i] > 0 ? r[i] / diag[i] : r[i];
      }
      var rz2 = Dot(r, zv);
      var beta = rz2 / rz;
      rz = rz2;
      for (var i = 0; i < n; i++)
      {
        pv[i] = zv[i] + beta * pv[i];
      }
    }
  }

  /// <summary>The surface's direction <paramref name="d"/> (3D, taken onto the triangle) in the layout, for a triangle
  /// with posed corners a, b, c and layout corners qa, qb, qc.</summary>
  static V2 Carry(V3 a, V3 b, V3 c, V2 qa, V2 qb, V2 qc, V3 d)
  {
    var e1 = b - a;
    var e2 = c - a;
    float g11 = V3.Dot(e1, e1), g12 = V3.Dot(e1, e2), g22 = V3.Dot(e2, e2);
    var det = g11 * g22 - g12 * g12;
    if (det < 1e-30f)
    {
      return V2.Zero;
    }
    float r1 = V3.Dot(e1, d), r2 = V3.Dot(e2, d);
    var s = (g22 * r1 - g12 * r2) / det;
    var t = (g11 * r2 - g12 * r1) / det;
    return (qb - qa) * s + (qc - qa) * t;
  }

  /// <summary>A disc or bit turned so the model's up (on its surface) points to +v, mirrored if it reads backwards from
  /// outside (u to the right), and centred on its middle. A piece facing straight up or down takes the pose's +z as
  /// its up.</summary>
  static void Upright(Piece piece, V2[] tc, V3[] pp, int[] lt, V3 up)
  {
    V2 Sum(V3 dir, out double handed)
    {
      var s = V2.Zero;
      handed = 0;
      for (var t = 0; t < lt.Length; t += 3)
      {
        V3 a = pp[lt[t]], b = pp[lt[t + 1]], c = pp[lt[t + 2]];
        var nrm = V3.Cross(b - a, c - a);
        var area = nrm.Length() / 2;
        if (area < 1e-30f)
        {
          continue;
        }
        var nu = nrm / (2 * area);
        var u2 = Carry(a, b, c, tc[t], tc[t + 1], tc[t + 2], dir);
        // Right as seen from outside (the side the triangle faces): cross(out, up).
        var r2 = Carry(a, b, c, tc[t], tc[t + 1], tc[t + 2], V3.Cross(nu, dir));
        s += u2 * area;
        handed += (r2.X * u2.Y - r2.Y * u2.X) * area;
      }
      return s;
    }
    var upSum = Sum(up, out var hand);
    if (upSum.Length() < 0.15f * piece.Area)
    {
      // Facing up or down: +z of the pose as its up.
      upSum = Sum(V3.UnitZ, out hand);
    }
    if (hand < 0)
    {
      for (var k = 0; k < tc.Length; k++)
      {
        tc[k].X = -tc[k].X;
      }
      upSum.X = -upSum.X;
    }
    if (upSum.Length() > 1e-20f)
    {
      // Turn upSum onto +v.
      var ang = MathF.PI / 2 - MathF.Atan2(upSum.Y, upSum.X);
      float cs = MathF.Cos(ang), sn = MathF.Sin(ang);
      for (var k = 0; k < tc.Length; k++)
      {
        var q = tc[k];
        tc[k] = new V2(cs * q.X - sn * q.Y, sn * q.X + cs * q.Y);
      }
    }
    // Centred: the area-weighted middle at 0,0.
    var mid = V2.Zero;
    double total = 0;
    for (var t = 0; t < lt.Length; t += 3)
    {
      var area = Area(pp[lt[t]], pp[lt[t + 1]], pp[lt[t + 2]]);
      mid += (tc[t] + tc[t + 1] + tc[t + 2]) / 3 * area;
      total += area;
    }
    if (total > 0)
    {
      mid /= (float)total;
      for (var k = 0; k < tc.Length; k++)
      {
        tc[k] -= mid;
      }
    }
  }

  /// <summary>How much the layout stretches squares: per triangle the ratio of its singular values (1: none), the
  /// area-weighted mean and the worst 5%.</summary>
  static void Stretch(Piece piece, V2[] tc, V3[] pp, int[] lt)
  {
    var list = new List<(float S, float A)>();
    for (var t = 0; t < lt.Length; t += 3)
    {
      V3 a = pp[lt[t]], b = pp[lt[t + 1]], c = pp[lt[t + 2]];
      var (z0, z1, z2) = Flat(a, b, c);
      var area = MathF.Abs(z1.X * z2.Y) / 2;
      if (area < 1e-20f)
      {
        continue;
      }
      // The map from the triangle's own plane to the layout: J = [q1-q0, q2-q0] [z1-z0, z2-z0]^-1.
      var q0 = tc[t];
      var f1 = tc[t + 1] - q0;
      var f2 = tc[t + 2] - q0;
      // [z1 z2] = [[z1.x, z2.x], [0, z2.y]]; its inverse.
      float i00 = 1 / z1.X, i01 = -z2.X / (z1.X * z2.Y), i11 = 1 / z2.Y;
      float j00 = f1.X * i00, j01 = f1.X * i01 + f2.X * i11, j10 = f1.Y * i00, j11 = f1.Y * i01 + f2.Y * i11;
      // Singular values of J.
      var e = (j00 * j00 + j01 * j01 + j10 * j10 + j11 * j11) / 2;
      var d = MathF.Abs(j00 * j11 - j01 * j10);
      var disc = MathF.Sqrt(MathF.Max(0, e * e - d * d));
      var s1 = MathF.Sqrt(e + disc);
      var s2 = MathF.Sqrt(MathF.Max(0, e - disc));
      // Stretch: how far from a square of the same area (shape), and size against the surface (scale), both.
      var ratio = s2 > 1e-9f ? s1 / s2 : 99f;
      var size = MathF.Sqrt(s1 * s2);
      var bad = MathF.Max(ratio, MathF.Max(size, 1 / MathF.Max(size, 1e-6f)));
      list.Add((bad, area));
    }
    if (list.Count == 0)
    {
      return;
    }
    var total = list.Sum(x => x.A);
    piece.Stretch = list.Sum(x => x.S * x.A) / MathF.Max(total, 1e-30f);
    var sorted = list.OrderBy(x => x.S).ToList();
    var acc = 0f;
    foreach (var (s, a) in sorted)
    {
      acc += a;
      if (acc >= 0.95f * total)
      {
        piece.Worst = s;
        break;
      }
    }
  }

  /// <summary>The lower edge: per bin across u the lowest v of the piece's rim edges (a band's lower rim, a disc's
  /// lower outline), gaps filled between neighbours, lightly smoothed.</summary>
  static void LowerEdge(Piece piece, V2[] tc, int[] lt, Dictionary<long, int> edgeUse, Func<int, int, long> edgeKey)
  {
    const int bins = 512;
    var b = new float[bins];
    Array.Fill(b, float.MaxValue);
    var band = piece.Kind == Kind.Band && piece.Wrap > 0;
    var span = band ? piece.Wrap : MathF.Max(1e-9f, piece.UMax - piece.UMin);
    for (var t = 0; t < lt.Length; t += 3)
    {
      for (var k = 0; k < 3; k++)
      {
        if (edgeUse[edgeKey(lt[t + k], lt[t + (k + 1) % 3])] != 1)
        {
          continue;
        }
        var qa = tc[t + k];
        var qb = tc[t + (k + 1) % 3];
        // Edges facing down only (away from their triangle, within 60 degrees of straight down): a tapered plate's
        // slanted sides are no lower edge, flames rise from its foot.
        var along = qb - qa;
        var len = along.Length();
        if (len < 1e-12f)
        {
          continue;
        }
        var outward = new V2(along.Y, -along.X) / len;
        if (V2.Dot(outward, tc[t + (k + 2) % 3] - qa) > 0)
        {
          outward = -outward;
        }
        if (outward.Y > -0.5f)
        {
          continue;
        }
        var steps = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(qb.X - qa.X) / span * bins * 3));
        for (var s = 0; s <= steps; s++)
        {
          var q = V2.Lerp(qa, qb, s / (float)steps);
          var f = band ? (q.X / span - MathF.Floor(q.X / span)) : (q.X - piece.UMin) / span;
          var i = Math.Clamp((int)(f * bins), 0, bins - 1);
          b[i] = MathF.Min(b[i], q.Y);
        }
      }
    }
    var filled = Enumerable.Range(0, bins).Where(i => b[i] < float.MaxValue).ToArray();
    if (filled.Length == 0)
    {
      piece.Bottom = Enumerable.Repeat(piece.VMin, bins).ToArray();
      return;
    }
    var outB = new float[bins];
    for (var i = 0; i < bins; i++)
    {
      if (b[i] < float.MaxValue)
      {
        outB[i] = b[i];
        continue;
      }
      // Nearest filled bins either side (round for a band).
      int lo = -1, hi = -1;
      for (var d = 1; d < bins && (lo < 0 || hi < 0); d++)
      {
        var il = band ? ((i - d) % bins + bins) % bins : i - d;
        var ih = band ? (i + d) % bins : i + d;
        if (lo < 0 && il >= 0 && b[il] < float.MaxValue)
        {
          lo = d;
        }
        if (hi < 0 && ih < bins && b[ih] < float.MaxValue)
        {
          hi = d;
        }
      }
      if (lo < 0)
      {
        outB[i] = b[band ? (i + hi) % bins : i + hi];
      }
      else if (hi < 0)
      {
        outB[i] = b[band ? ((i - lo) % bins + bins) % bins : i - lo];
      }
      else
      {
        var vl = b[band ? ((i - lo) % bins + bins) % bins : i - lo];
        var vh = b[band ? (i + hi) % bins : i + hi];
        outB[i] = vl + (vh - vl) * lo / (lo + hi);
      }
    }
    // Light smoothing (3 bins).
    var sm = new float[bins];
    for (var i = 0; i < bins; i++)
    {
      int a = band ? (i - 1 + bins) % bins : Math.Max(0, i - 1), c = band ? (i + 1) % bins : Math.Min(bins - 1, i + 1);
      sm[i] = (outB[a] + 2 * outB[i] + outB[c]) / 4;
    }
    piece.Bottom = sm;
  }

  /// <summary>Eigenvalues (largest first) and eigenvectors (columns) of a symmetric 3x3 matrix (Jacobi).</summary>
  internal static (double[] Values, double[,] Vectors) Eigen3(double[,] m)
  {
    var a = (double[,])m.Clone();
    var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
    for (var sweep = 0; sweep < 50; sweep++)
    {
      var off = Math.Abs(a[0, 1]) + Math.Abs(a[0, 2]) + Math.Abs(a[1, 2]);
      if (off < 1e-30)
      {
        break;
      }
      for (var p = 0; p < 2; p++)
      {
        for (var q = p + 1; q < 3; q++)
        {
          if (Math.Abs(a[p, q]) < 1e-300)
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
}
