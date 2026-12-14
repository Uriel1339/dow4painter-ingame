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
