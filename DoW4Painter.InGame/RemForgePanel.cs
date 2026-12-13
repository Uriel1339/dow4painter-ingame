using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Rem-Forge Mark VII's helmet panel ("RemForge.HelmetPicker": the "Helmet for this scheme" dock and its "Mark VII models"
/// window) sits at the bottom right, under the Studio panel (Andreas, Dec 13: "its kinda in the way of studio on
/// marines"). While the two would overlap, both move to the left of the Studio panel; Hide switches its canvas off.
/// Only positions and the canvas switch change, at runtime: Rem-Forge's files are never touched, and its own settings
/// go on working. Rem-Forge sets the positions once, when it builds the panel.
/// </summary>
internal static class RemForgePanel
{
  const string PluginId = "remforge.dow4.markvii";
  const float Gap = 12f;

  static bool? _loaded;
  static GameObject? _root;
  static Canvas? _canvas;
  static RectTransform? _dock, _window;
  static Vector2 _dockHome, _windowHome;
  static bool _moved;
  static int _nextLook;

  /// <summary>The player hid the panel with the Studio's button (until the game restarts).</summary>
  internal static bool Hidden { get; private set; }

  /// <summary>Rem-Forge's panel is on screen now (a Space Marine scheme in the Painter).</summary>
  internal static bool Showing => Alive && _root!.activeInHierarchy;

  internal static string Label => Hidden ? "Rem-Forge helmet panel: hidden" : "Rem-Forge helmet panel: shown";

  static bool Alive => _root != null && !_root.WasCollected;

  internal static void ToggleHidden()
  {
    Hidden = !Hidden;
    Apply();
  }

  /// <summary>Each frame with the Painter open (Driver.LateUpdate).</summary>
  internal static void Tick()
  {
    _loaded ??= BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins.ContainsKey(PluginId);
    if (_loaded != true)
    {
      return;
    }
    if (!Alive)
    {
      // GameObject.Find sees active objects only: the panel is found the first time Rem-Forge shows it.
      if (Time.frameCount < _nextLook)
      {
        return;
      }
      _nextLook = Time.frameCount + 30;
      if (!Find())
      {
        return;
      }
    }
    Apply();
  }

  /// <summary>The Painter closed: Rem-Forge's panel goes back where Rem-Forge put it.</summary>
  internal static void Home()
  {
    if (!Alive)
    {
      return;
    }
    if (_moved)
    {
      Place(false, 0, 0);
    }
    if (_canvas != null && !_canvas.WasCollected && !_canvas.enabled)
    {
      _canvas.enabled = true;
    }
  }

  static bool Find()
  {
    var root = GameObject.Find("RemForge.HelmetPicker");
    if (root == null)
    {
      return false;
    }
    var dock = root.transform.Find("Helmet for this scheme")?.TryCast<RectTransform>();
    var window = root.transform.Find("Mark VII models")?.TryCast<RectTransform>();
    var canvas = root.GetComponent<Canvas>();
    if (dock == null || canvas == null)
    {
      return false;
    }
    (_root, _canvas, _dock, _window, _moved) = (root, canvas, dock, window, false);
    _dockHome = dock.anchoredPosition;
    _windowHome = window != null ? window.anchoredPosition : _dockHome;
    Plugin.Logger.LogInfo($"Rem-Forge: helmet panel found (dock at {_dockHome}, models window {(window != null ? "found" : "missing")})");
    return true;
  }

  static void Apply()
  {
    if (!Alive || _canvas == null || _canvas.WasCollected)
    {
      return;
    }
    var hide = Hidden;
    if (_canvas.enabled == hide)
    {
      _canvas.enabled = !hide;
    }
    var studio = Plugin.Cfg.MoveRemForgePanel.Value ? StudioPanel.ScreenRect() : null;
    if (studio is not { } panel || !_root!.activeInHierarchy)
    {
      if (_moved)
      {
        Place(false, 0, 0);
      }
      return;
    }
    var scale = _canvas.scaleFactor;
    var overlap = Overlaps(_dock!, _dockHome, scale, panel) || (_window != null && !_window.WasCollected && Overlaps(_window, _windowHome, scale, panel));
    if (!overlap)
    {
      if (_moved)
      {
        Place(false, 0, 0);
      }
      return;
    }
    // Right edges just left of the Studio panel (anchor and pivot are the bottom right corner). There it can meet the
    // Freehand bar (first test: it covered the bar's fold button): then it goes up above the bar.
    var x = -((Screen.width - panel.xMin) / scale + Gap);
    var y = _dockHome.y;
    if (FreehandBar() is { } bar
      && (Overlaps(_dock!, new Vector2(x, y), scale, bar) || (_window != null && !_window.WasCollected && Overlaps(_window, new Vector2(x, y), scale, bar))))
    {
      y = (bar.yMax + Gap * scale) / scale;
    }
    Place(true, x, y);
  }

  static RectTransform? _bar;
  static int _nextBarLook;

  /// <summary>
  /// DoW4 Painter Freehand's brush bar in screen pixels, with the room its fold button takes above it (34 of the bar's
  /// 1440 canvas units), or null while it's folded or not there.
  /// </summary>
  static Rect? FreehandBar()
  {
    if ((_bar == null || _bar.WasCollected) && Time.frameCount >= _nextBarLook)
    {
      _nextBarLook = Time.frameCount + 60;
      _bar = GameObject.Find("DoW4Freehand_Hud")?.transform.Find("Bar")?.TryCast<RectTransform>();
    }
    if (_bar == null || _bar.WasCollected || !_bar.gameObject.activeInHierarchy)
    {
      return null;
    }
    var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
    _bar.GetWorldCorners(corners);
    return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y + 40f * Screen.height / 1440f);
  }

  /// <summary>The block at its home position (canvas units, bottom right anchor) overlaps the Studio panel (screen pixels).</summary>
  static bool Overlaps(RectTransform block, Vector2 home, float scale, Rect panel)
  {
    var size = block.sizeDelta * scale;
    var right = Screen.width + home.x * scale;
    var bottom = home.y * scale;
    var rect = new Rect(right - size.x, bottom, size.x, size.y);
    return rect.Overlaps(panel);
  }

  static void Place(bool moved, float x, float y)
  {
    var dock = moved ? new Vector2(x, y) : _dockHome;
    if (_dock != null && !_dock.WasCollected && _dock.anchoredPosition != dock)
    {
      _dock.anchoredPosition = dock;
    }
    var window = moved ? new Vector2(x, y + _windowHome.y - _dockHome.y) : _windowHome;
    if (_window != null && !_window.WasCollected && _window.anchoredPosition != window)
    {
      _window.anchoredPosition = window;
    }
    if (_moved != moved)
    {
      _moved = moved;
      Plugin.Logger.LogInfo(moved ? $"Rem-Forge: helmet panel moved left of the Studio panel ({x:0}, {y:0})" : "Rem-Forge: helmet panel back at its own place");
    }
  }

  /// <summary>For the bridge: where the panel is and why.</summary>
  internal static string Describe()
  {
    if (_loaded != true)
    {
      return "Rem-Forge isn't loaded";
    }
    if (!Alive)
    {
      return "Rem-Forge's helmet panel hasn't shown yet";
    }
    var studio = StudioPanel.ScreenRect();
    return $"active {_root!.activeInHierarchy}, canvas {_canvas?.enabled}, scale {_canvas?.scaleFactor:0.###}, dock {_dock?.anchoredPosition} size {_dock?.sizeDelta} (home {_dockHome}), window {_window?.anchoredPosition} (home {_windowHome}), moved {_moved}, hidden {Hidden}, studio panel {(studio is { } r ? r.ToString() : "hidden")}";
  }
}
