using UnityEngine;

namespace DoW4Painter.Freehand;

/// <summary>Per-frame work on Unity's main thread: the dev bridge, the brush, and a re-bake when the scheme or unit
/// on show changes to one with paint (the Painter may bake before it knows the scheme).</summary>
internal class Driver : MonoBehaviour
{
  public Driver(IntPtr ptr) : base(ptr) { }

  string _lastKey = "";
  float _nextWatch;
  bool _wasOpen;
  string _lastError = "";

  void Awake() => Brush.Init();

  void Update()
  {
    Perf.Resolve();
    using var perf = Perf.Measure(Perf.FrameWork);
    // First: the frame time measured now belongs to what the last frame did after this point (dev bridge "frames").
    FrameLog.Tick();
    Guard(DevBridge.Tick);
    Guard(SelfTest.Tick);
    // Before the brush: whether the Text tool's box has the keyboard.
    Guard(TextTool.Tick);
    // Big zones' surface layouts from the worker thread, and the stamps that waited for them.
    Guard(StampRecords.Tick);
    Guard(Brush.Tick);
    Guard(EditGuard.Tick);
    if (Time.unscaledTime >= _nextWatch)
    {
      _nextWatch = Time.unscaledTime + 0.5f;
      Guard(Watch);
    }
  }

  void OnApplicationQuit() => StampRecords.StopLayouts();

  void LateUpdate()
  {
    using var perf = Perf.Measure(Perf.FrameWork);
    Guard(Hud.Tick);
  }

  void Watch()
  {
    var open = Game.PainterOpen;
    if (_wasOpen && !open)
    {
      // The Painter closed: nothing is lost.
      Store.SaveAll();
    }
    _wasOpen = open;
    if (!open)
    {
      _lastKey = "";
      return;
    }
    var scheme = Game.SchemeId;
    var guids = Game.Bakers().Select(b => b.AssetGUID ?? "").ToList();
    var key = scheme + "|" + string.Join(",", guids);
    if (key == _lastKey)
    {
      return;
    }
    _lastKey = key;
    if (guids.Any(g => Store.Get(scheme, g, false) is { Empty: false }))
    {
      Plugin.Logger.LogInfo($"Freehand: scheme {scheme} / {string.Join(",", guids)} has paint: re-bake");
      Brush.RequestBake();
      if (Plugin.Cfg.BattlePaint.Value)
      {
        // Battles need the painted model's LOD0 surface positions (LodMap); made once per model, here, where it is loaded.
        foreach (var b in Game.Bakers().Where(b => Store.Get(scheme, b.AssetGUID ?? "", false) is { Empty: false }))
        {
          LodMap.EnsureLod0(b);
        }
      }
    }
  }

  void Guard(Action a)
  {
    try
    {
      a();
    }
    catch (Exception e)
    {
      var msg = e.GetType().Name + ": " + e.Message;
      if (msg != _lastError)
      {
        _lastError = msg;
        Plugin.Logger.LogError(e);
      }
    }
  }
}
