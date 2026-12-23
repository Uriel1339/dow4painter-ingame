namespace DoW4Painter.Freehand;

/// <summary>
/// Measures for the In-Game plugin's performance report (BepInEx/DoW4Painter-performance.txt): its Perf is found
/// through the AppDomain once both plugins are loaded (Resolve, from the driver), so neither plugin references the
/// other. Without the In-Game plugin nothing is measured.
/// </summary>
internal static class Perf
{
  static Func<long>? _begin;
  static Action<int, long>? _end;

  internal static int FrameWork = -1;
  internal static int Bakes = -1;
  internal static int BattlePaint = -1;
  internal static int PainterView = -1;
  internal static int SceneUpdate = -1;

  /// <summary>The settings line in the report, also with Freehand off (Plugin.Load).</summary>
  internal static void PublishSettings() => AppDomain.CurrentDomain.SetData("DoW4Painter.Freehand.Settings",
    new Func<string>(() => $"Freehand {Plugin.Version}, Enabled {Plugin.Cfg.Enabled.Value}, Battle Paint {Plugin.Cfg.BattlePaint.Value}"));

  internal static void Resolve()
  {
    if (_end != null)
    {
      return;
    }
    var d = AppDomain.CurrentDomain;
    if (d.GetData("DoW4Painter.Perf.Id") is not Func<string, int> id || d.GetData("DoW4Painter.Perf.Begin") is not Func<long> begin
      || d.GetData("DoW4Painter.Perf.End") is not Action<int, long> end)
    {
      return;
    }
    FrameWork = id("Per frame (Freehand): brush, HUD, Painter watch");
    Bakes = id("Hook (Freehand): texture bakes (ArmyPainterModelBaker, brush layers)");
    BattlePaint = id("Hook (Freehand): battle paint, a model's texture steps (ModelLODFactory.GetSchemeModifiers)");
    PainterView = id("Hook (Freehand): Painter view (ArmyPainterViewModel)");
    SceneUpdate = id("Hook (Freehand): Painter scene update (ArmyPainterSceneManager.Update)");
    _begin = begin;
    _end = end;
  }

  internal static Scope Measure(int id) => _begin != null && id >= 0 ? new Scope(id, _begin()) : default;

  internal readonly struct Scope : IDisposable
  {
    readonly int _id;
    readonly long _t0;
    readonly bool _on;
    internal Scope(int id, long t0)
    {
      _id = id;
      _t0 = t0;
      _on = true;
    }
    public void Dispose()
    {
      if (_on)
      {
        _end!(_id, _t0);
      }
    }
  }
}

/// <summary>Dev bridge "frames": frame times over a few seconds, each with what Freehand did in the frame before it
/// (dabs, bakes, a stroke's end), to tell which work makes a slow frame. Only while measuring.</summary>
internal static class FrameLog
{
  static readonly List<(float At, float Ms, string Tags)> Samples = new();
  static readonly Dictionary<string, (int N, double Ms)> Now = new();
  static float _until;

  internal static bool On => UnityEngine.Time.unscaledTime < _until;

  internal static void Start(float seconds)
  {
    Samples.Clear();
    Now.Clear();
    _until = UnityEngine.Time.unscaledTime + seconds;
  }

  /// <summary>Something Freehand did this frame (and how long it took on the CPU, when known).</summary>
  internal static void Add(string what, double ms = 0)
  {
    if (!On)
    {
      return;
    }
    var x = Now.GetValueOrDefault(what);
    Now[what] = (x.N + 1, x.Ms + ms);
  }

  internal static void Tick()
  {
    if (!On)
    {
      return;
    }
    var tags = string.Join(", ", Now.Select(kv => kv.Value.N > 1 ? $"{kv.Key} x{kv.Value.N} {kv.Value.Ms:0.0} ms" : kv.Value.Ms > 0 ? $"{kv.Key} {kv.Value.Ms:0.0} ms" : kv.Key));
    Samples.Add((UnityEngine.Time.unscaledTime, UnityEngine.Time.unscaledDeltaTime * 1000f, tags));
    Now.Clear();
  }

  internal static string Report()
  {
    if (Samples.Count < 10)
    {
      return On ? "still measuring" : "no samples (frames <seconds> first)";
    }
    var ms = Samples.Select(s => s.Ms).OrderBy(x => x).ToList();
    var median = ms[ms.Count / 2];
    var p95 = ms[(int)(ms.Count * 0.95)];
    var slow = Samples.Select((s, i) => (s, i)).Where(t => t.s.Ms > 33.4f).ToList();
    var lines = new List<string>
    {
      $"{Samples.Count} frames{(On ? " (still measuring)" : "")}: median {median:0.0} ms, p95 {p95:0.0} ms, max {ms[^1]:0.0} ms; {slow.Count} over 33 ms"
        + $"; bakes: whole {Samples.Count(s => s.Tags.Contains("whole bake"))}, parts while stroking {Samples.Count(s => s.Tags.Contains("part bake") && !s.Tags.Contains("end part"))}, parts at the end {Samples.Count(s => s.Tags.Contains("end part bake"))}",
    };
    foreach (var (s, i) in slow.OrderByDescending(t => t.s.Ms).Take(12))
    {
      lines.Add($"  {s.Ms:0} ms at {s.At:0.00}: {(s.Tags == "" ? "-" : s.Tags)}{(i > 0 && Samples[i - 1].Tags != "" ? $" | frame before: {Samples[i - 1].Tags}" : "")}");
    }
    return string.Join("\n", lines);
  }
}
