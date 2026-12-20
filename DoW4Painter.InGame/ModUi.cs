using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static DoW4Painter.InGame.Ui;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// Mod UI off and on (Andreas, Dec 18: "some users want all that UI to be gone temporarily"): an eye button right of the
/// Painter's screenshot and animation buttons hides the mods' panels in the Painter: the Studio, DoW4 Painter Freehand's
/// brush bar, the Armoury's panel and bone view, and Rem-Forge's helmet panel. The choice is saved ([Studio] HideModUi)
/// and holds after a restart. The panels move to display 8 (as F6 does), so they neither draw nor take clicks, and come
/// back where they were; the other plugins are not changed. Unity thread only.
/// </summary>
internal static class ModUi
{
  /// <summary>The mods' panels: root objects with their own canvas (Rem-Forge's goes through RemForgePanel).</summary>
  static readonly string[] Roots = { "DoW4Painter_Studio", "DoW4Painter_Desk", "DoW4Freehand_Hud", "DoW4Armoury_Panel", "DoW4Armoury_BoneView" };
  const int Away = 7;

  static readonly Dictionary<IntPtr, (Canvas Canvas, int Display)> Moved = new();
  static readonly List<Canvas> Found = new();
  static float _lookAgain;

  static GameObject? _root;
  static RectTransform? _button;
  static Image? _icon;
  static GameObject? _tip;
  static TextMeshProUGUI? _tipText;
  static Sprite? _eye, _eyeOff;
  // The Painter's screenshot button and its pause / play button (one of the two shows): the eye goes right of them, at
  // the same spacing.
  static RectTransform? _shot, _pause, _play;
  static float _findAgain;
  // The game canvas the buttons are on, and whether its menus show them (read four times a second, not every frame).
  static Canvas? _gameCanvas;
  static bool _faded;
  static float _fadeAgain;

  internal static bool Hidden => Plugin.Cfg.HideModUi.Value;

  internal static void Toggle()
  {
    Plugin.Cfg.HideModUi.Value = !Hidden;
    var panels = Moved.Count;
    if (Hidden)
    {
      _lookAgain = 0;
      Hold();
      panels = Moved.Count;
    }
    else
    {
      Show();
    }
    Look(false);
    Plugin.Logger.LogInfo($"Mod UI {(Hidden ? "hidden" : "shown")} ({panels} panels)");
  }

  /// <summary>Every frame in the Painter while hidden: the panels' canvases stay on display 8 (the panels come and go,
  /// so the list is looked up again four times a second).</summary>
  internal static void Hold()
  {
    if (!Hidden)
    {
      return;
    }
    if (Time.unscaledTime >= _lookAgain)
    {
      _lookAgain = Time.unscaledTime + 0.25f;
      Found.Clear();
      foreach (var name in Roots)
      {
        var go = GameObject.Find(name);
        var canvas = go == null ? null : go.GetComponent<Canvas>();
        if (canvas != null)
        {
          Found.Add(canvas);
        }
      }
    }
    foreach (var c in Found)
    {
      if (c == null || c.WasCollected || c.targetDisplay == Away)
      {
        continue;
      }
      // Never "display 8" as the way back: F6 may have moved it there first.
      Moved.TryAdd(c.Pointer, (c, c.targetDisplay));
      c.targetDisplay = Away;
    }
  }

  static void Show()
  {
    foreach (var (c, display) in Moved.Values)
    {
      if (c != null && !c.WasCollected && c.targetDisplay == Away)
      {
        c.targetDisplay = display;
      }
    }
    Moved.Clear();
    Found.Clear();
  }

  /// <summary>Twice a second in the Painter: the eye button, built once, shown while the game's buttons are.</summary>
  internal static void Tick()
  {
    if (_root == null || _root.WasCollected)
    {
      Build();
    }
    if ((_shot == null || _shot.WasCollected || _pause == null || _pause.WasCollected) && Time.unscaledTime >= _findAgain)
    {
      _findAgain = Time.unscaledTime + 2f;
      (_shot, _pause, _play) = FindButtons();
    }
  }

  /// <summary>The Painter closed: the button goes (the panels stay as the player left them).</summary>
  internal static void HideButton()
  {
    if (_root != null && !_root.WasCollected && _root.activeSelf)
    {
      _root.SetActive(false);
    }
  }

  /// <summary>Every frame in the Painter: follows the game's buttons; the hover look and label.</summary>
  internal static void Place(Vector2 cursor)
  {
    if (_root == null || _root.WasCollected || _button == null)
    {
      return;
    }
    var last = Alive(_pause) ? _pause : Alive(_play) ? _play : null;
    Rect? p = null, s = null;
    if (Time.unscaledTime >= _fadeAgain && Alive(_shot))
    {
      _fadeAgain = Time.unscaledTime + 0.25f;
      _faded = Alpha(_shot!) < 0.5f;
    }
    var on = last != null && Alive(_shot) && !_faded && (p = ScreenRect(last)) != null && (s = ScreenRect(_shot!)) != null;
    if (_root.activeSelf != on)
    {
      _root.SetActive(on);
    }
    if (!on)
    {
      return;
    }
    // The game's icons fill about three quarters of their buttons' width (the buttons are taller than wide).
    var size = s!.Value.width * 0.8f;
    var step = Mathf.Max(p!.Value.center.x - s.Value.center.x, size);
    _button.anchoredPosition = new Vector2(p.Value.center.x + step, p.Value.center.y);
    _button.sizeDelta = new Vector2(size, size);
    var over = RectTransformUtility.RectangleContainsScreenPoint(_button, cursor, null);
    Look(over);
  }

  static bool Alive(RectTransform? rt) => rt != null && !rt.WasCollected && rt.gameObject.activeInHierarchy;

  static void Look(bool over)
  {
    if (_icon == null || _eye == null || _eyeOff == null)
    {
      return;
    }
    _icon.sprite = Hidden ? _eyeOff : _eye;
    _icon.color = over ? Color.white : Hidden ? Gold : new Color(0.78f, 0.78f, 0.78f, 1f);
    if (_tip != null && _tip.activeSelf != over)
    {
      _tip.SetActive(over);
    }
    if (over && _tipText != null)
    {
      _tipText.text = Hidden ? "Show mod UI" : "Hide mod UI (Studio, Freehand, Armoury)";
    }
  }

  static void Build()
  {
    Font ??= GameFont();
    _eye ??= EyeSprite(false);
    _eyeOff ??= EyeSprite(true);
    _root = new GameObject("DoW4Painter_ModUiButton");
    Object.DontDestroyOnLoad(_root);
    var canvas = Add<Canvas>(_root);
    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    // Under every mod panel (Studio 4990, Freehand and campaign box 4980, drag cover 4975): a panel dragged over the eye
    // hides it (Andreas, Dec 20: the eye drew on top of a moved Studio), still above the game's own menus.
    canvas.sortingOrder = 4970;
    Add<GraphicRaycaster>(_root);
    // No scaler: one unit is one screen pixel, as the game buttons' rectangles are read.
    _button = Node("Eye", _root.transform);
    _button.anchorMin = Vector2.zero;
    _button.anchorMax = Vector2.zero;
    _button.pivot = new Vector2(0.5f, 0.5f);
    _icon = Add<Image>(_button.gameObject);
    _icon.preserveAspect = true;
    // A button of its own: the click doesn't reach the Painter under it.
    var b = Add<Button>(_button.gameObject);
    b.targetGraphic = _icon;
    b.transition = Selectable.Transition.None;
    b.onClick.AddListener((UnityEngine.Events.UnityAction)Toggle);
    // The game's icons have a dark outline.
    var outline = Add<Outline>(_button.gameObject);
    outline.effectColor = new Color(0, 0, 0, 0.6f);
    outline.effectDistance = new Vector2(1, -1);
    var tip = Node("Tip", _button);
    tip.anchorMin = new Vector2(0.5f, 1f);
    tip.anchorMax = new Vector2(0.5f, 1f);
    tip.pivot = new Vector2(0.5f, 0f);
    tip.anchoredPosition = new Vector2(0, 6);
    Add<Image>(tip.gameObject).color = PanelColor;
    Frame(tip.gameObject, FrameColor);
    var row = Add<HorizontalLayoutGroup>(tip.gameObject);
    row.padding = new RectOffset(8, 8, 4, 4);
    row.childControlWidth = true;
    row.childControlHeight = true;
    var fit = Add<ContentSizeFitter>(tip.gameObject);
    fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
    fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    _tipText = Label(tip, "", Mathf.Round(15f * Screen.height / 1080f), TextColor, TextAlignmentOptions.Center);
    _tip = tip.gameObject;
    _tip.SetActive(false);
    _root.SetActive(false);
    Look(false);
  }

  /// <summary>The Painter's screenshot and animation buttons under the unit list (the game's
  /// WindowContainer/ArmyPainter/ArmyPainter/ScreenshotPauseTools/LayoutGroup: PhotomodeButton, then PauseButton or
  /// PlayButton).</summary>
  static (RectTransform? Shot, RectTransform? Pause, RectTransform? Play) FindButtons()
  {
    _gameCanvas = null;
    var tools = GameObject.Find("ScreenshotPauseTools");
    var row = tools == null ? null : tools.transform.Find("LayoutGroup");
    RectTransform? Child(string name) => row == null ? null : row.Find(name)?.TryCast<RectTransform>();
    return (Child("PhotomodeButton"), Child("PauseButton"), Child("PlayButton"));
  }

  /// <summary>A UI element's rectangle in screen pixels (from the bottom left), or null.</summary>
  static Rect? ScreenRect(RectTransform rt)
  {
    if (_gameCanvas == null || _gameCanvas.WasCollected)
    {
      var canvas = rt.GetComponentInParent<Canvas>();
      _gameCanvas = canvas == null ? null : canvas.rootCanvas;
    }
    var root = _gameCanvas;
    if (root == null)
    {
      return null;
    }
    var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
    var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
    rt.GetWorldCorners(corners);
    var a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
    var b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
    return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
  }

  /// <summary>The element's alpha through the canvas groups above it (the game fades its menus).</summary>
  static float Alpha(Transform t)
  {
    var a = 1f;
    for (var p = t; p != null; p = p.parent)
    {
      var g = p.GetComponent<CanvasGroup>();
      if (g != null)
      {
        a *= g.alpha;
        if (g.ignoreParentGroups)
        {
          break;
        }
      }
    }
    return a;
  }

  /// <summary>An eye (lens outline and pupil), or the same eye struck through, white on clear.</summary>
  static Sprite EyeSprite(bool off)
  {
    const int n = 64;
    const float c = 31.5f, w = 27f, h = 15f;
    var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = off ? "DoW4Painter_eyeoff" : "DoW4Painter_eye", hideFlags = HideFlags.DontUnloadUnusedAsset };
    for (var py = 0; py < n; py++)
    {
      for (var px = 0; px < n; px++)
      {
        float x = px - c, y = py - c;
        var outline = 0f;
        if (Mathf.Abs(x) <= w + 1f)
        {
          var edge = h * Mathf.Max(0f, 1f - x * x / (w * w));
          outline = Mathf.Clamp01(2.4f - Mathf.Abs(Mathf.Abs(y) - edge));
        }
        var pupil = Mathf.Clamp01(7.5f - Mathf.Sqrt(x * x + y * y));
        var a = Mathf.Max(outline, pupil);
        if (off)
        {
          var d = Mathf.Abs(x + y) / 1.41421f;
          var slash = Mathf.Abs(x) <= 25f ? Mathf.Clamp01(2.8f - d) : 0f;
          a = Mathf.Max(a * Mathf.Clamp01(d - 3.8f), slash);
        }
        tex.SetPixel(px, py, new Color(1, 1, 1, a));
      }
    }
    tex.Apply(false, true);
    var s = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
    s.hideFlags = HideFlags.DontUnloadUnusedAsset;
    return s;
  }
}
