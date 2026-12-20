using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>
/// The brush bar at the bottom middle of the Painter (Unity UI; the game's IMGUI is stripped) and the colour picker
/// above it, plus a ring at the cursor showing the brush size. Rows: brush on/off, colour, recent colours, eyedropper,
/// eraser, undo | techniques | size, edge, opacity, flow, part limit, protect, plastic primer | status; Basic mode keeps
/// the first row and one of size, opacity, part limit and mirror ([Hud] Mode). The picker: a
/// saturation/value square and a hue strip (any colour), metal on/off, and the Painter's own colour list (its colours
/// and the Citadel colours the painter mod adds), with names on hover. The bar and the picker move by their Move tabs
/// (HudPlaces: dragged, kept on screen, remembered; a right click on a tab puts its panel back). Unity thread only.
/// </summary>
internal static class Hud
{
  static GameObject? _root;
  static RectTransform? _bar;
  // The folded bar (Andreas, Dec 9: "an overall freehand menu toggle on/off similar to how you can minimize the
  // diorama/camera menu"): a small tab where the bar was.
  static RectTransform? _tab;
  static RectTransform? _picker;
  static RectTransform? _ring;
  static TextMeshProUGUI? _status;
  static Image? _current;
  static TextMeshProUGUI? _currentText;
  static readonly List<Image> RecentImgs = new();
  static readonly Dictionary<string, TextMeshProUGUI> Labels = new();
  static readonly Dictionary<string, Image> Lit = new();
  static RectTransform? _sv, _hueStrip, _palette;
  static RawImage? _svImg;
  static Texture2D? _svTex, _paletteTex;
  static Image? _pickPreview;
  static TextMeshProUGUI? _pickName;
  static float _h, _s, _v;
  static bool _broken, _leftWas;
  static string _dragging = "";
  static int _paletteCount = -1;
  static TMP_FontAsset? _font;
  static float _barHeight;
  /// <summary>What "Use Painter style" answered, on the status line for a few seconds.</summary>
  static string _styleSaid = "";
  static float _styleSaidUntil;
  // The Text tool's panel above the bar while the tool is on (the box; the font, size and turn; the font's licence)
  // and the letters' preview at the cursor. One low strip (Andreas, Dec 16: "WAAAY too huge"): it covers the legs.
  static RectTransform? _textPanel, _textPreview;
  static TMP_InputField? _textField;
  static TextMeshProUGUI? _textCredit, _textHint;
  static RawImage? _textPreviewImg;
  static string _fieldWas = "";
  static string _hintFor = "";
  static string _textSaid = "";
  static int _textMissing;
  static string _textMissingChars = "";
  const float TextH = 72;
  // The fold button above the bar's right corner (above the Text panel while that is open).
  static RectTransform? _fold;
  // The Move tabs above the bar's left corner (above the Text panel while that is open) and above the picker and the
  // paints list; the folded tab drags the bar too. While one is dragged a clear layer under the bar keeps the game's
  // camera, selection and the brush out of it.
  static RectTransform? _barGrip, _pickerGrip, _paintsGrip, _shield;
  static string _moving = "";
  static Vector2 _moveFrom, _movePress;
  const float PickerH = 300, Tab = 34;
  // Basic (two rows: the everyday controls) or Advanced (every row), as built; a change builds the bar again.
  static bool _builtAdvanced;
  static Texture2D? _ringTex, _hueTex;

  /// <summary>Any window shape (Andreas plays from a phone at times: 1080 x 2248): the canvas is 1440 units high, so
  /// its width follows the aspect. On a wide screen the bar sits between the Painter's menus and the Studio panel;
  /// on a narrow one it is centred and scaled down to fit.</summary>
  static void Place()
  {
    var width = Screen.width * 1440f / Math.Max(1, Screen.height);
    var scale = Math.Min(1f, (width - 20) / W);
    var x = width >= 2300 ? 78f : 0f;
    var y = 96f;
    // The Text tool's panel sits on the bar; the picker and the paints list go above it (the pen colour is the
    // picker's, so both are open at once).
    var up = TextUp(scale);
    // Dragged by its Move tab: kept on screen with the Text panel and the tabs above it.
    var barAt = HudPlaces.Get(HudPlaces.Bar);
    if (barAt is { } moved)
    {
      (x, y) = Spot(moved, width, W * scale, (_barHeight + Tab) * scale + up);
    }
    _bar!.localScale = new Vector3(scale, scale, 1);
    _bar.anchoredPosition = new Vector2(x, y);
    _tab!.localScale = _bar.localScale;
    _tab.anchoredPosition = _bar.anchoredPosition;
    _picker!.localScale = new Vector3(scale, scale, 1);
    if (_textPanel != null)
    {
      _textPanel.localScale = _picker.localScale;
      _textPanel.anchoredPosition = new Vector2(x, y + (_barHeight + 6) * scale);
    }
    // The fold button and the Move tab, in the bar's own units, so above the Text panel when that is open.
    var tabs = Tab + up / Math.Max(0.01f, scale);
    if (_fold != null)
    {
      _fold.anchoredPosition = new Vector2(W - 40, tabs);
    }
    if (_barGrip != null)
    {
      _barGrip.anchoredPosition = new Vector2(0, tabs);
    }
    // Wide screens: the picker opens on the left, over the Painter's own menus, so it doesn't cover the unit (seen
    // covering the legs at 2560 x 1440); narrow ones and a moved bar keep it above the bar (under it without room).
    var above = y + (_barHeight + 6) * scale + up;
    if (HudPlaces.Get(HudPlaces.Picker) is { } pickAt)
    {
      var (px, py) = Spot(pickAt, width, W * scale, (PickerH + Tab) * scale);
      _picker.anchoredPosition = new Vector2(px, py);
    }
    else if (width >= 2 * W + 60 && barAt == null)
    {
      _picker.anchoredPosition = new Vector2(-width / 2 + 20 + W / 2, above);
    }
    else
    {
      _picker.anchoredPosition = new Vector2(x, above + (PickerH + Tab) * scale <= 1440 ? above : Math.Max(0, y - (PickerH + 6) * scale));
    }
    if (_paints != null)
    {
      _paints.localScale = _picker.localScale;
      _paints.anchoredPosition = _picker.anchoredPosition;
    }
  }

  /// <summary>How much higher the Text tool's panel, while it's open, puts what sits above the bar (canvas units).</summary>
  static float TextUp(float scale) => _textPanel != null && _textPanel.gameObject.activeSelf ? (TextH + 6) * scale : 0f;

  /// <summary>A place (HudPlaces) as the anchored position (bottom middle) of a panel <paramref name="w"/> wide whose
  /// top, tabs included, is <paramref name="h"/> above its bottom, kept on screen. Canvas units: the canvas is 1440
  /// high, <paramref name="width"/> wide.</summary>
  static (float X, float Y) Spot(Vector2 at, float width, float w, float h)
  {
    var left = Mathf.Clamp01(at.x) * Math.Max(0, width - w);
    var bottom = Mathf.Clamp(at.y * 1440f, 0, Math.Max(0, 1440f - h));
    return (left + w / 2 - width / 2, bottom);
  }

  /// <summary>A Move tab above a panel's left corner (Box y -34, as the fold button): drags the bar or the picker.</summary>
  static RectTransform Grip(RectTransform panel, string key)
  {
    var r = Box("Move", panel, 0, -Tab, 104, 30);
    Add<Image>(r.gameObject).color = Panel;
    var dots = Add<Image>(Box("Dots", r, 10, 7, 10, 16).gameObject);
    dots.sprite = HudPlaces.Dots();
    dots.color = Muted;
    dots.raycastTarget = false;
    Text(Box("Label", r, 28, 0, 72, 30), "Move", 15, TextAlignmentOptions.MidlineLeft).color = Muted;
    Draggable(r.gameObject, key);
    return r;
  }

  /// <summary>uGUI's drag moves the bar or the picker (key); a right click puts it back in its default place.</summary>
  static void Draggable(GameObject go, string key)
  {
    var t = Add<EventTrigger>(go);
    HudPlaces.On(t, EventTriggerType.BeginDrag, e => BeginMove(key, e));
    HudPlaces.On(t, EventTriggerType.Drag, MoveTo);
    HudPlaces.On(t, EventTriggerType.EndDrag, _ => EndMove());
    HudPlaces.On(t, EventTriggerType.PointerClick, e => PutBack(key, e));
  }

  static void BeginMove(string key, PointerEventData e)
  {
    var panel = key == HudPlaces.Bar ? _bar : _picker;
    if (e.button != PointerEventData.InputButton.Left || !Alive(panel))
    {
      return;
    }
    // Nothing under the press is clicked when the button comes up (the folded tab would open the bar).
    e.eligibleForClick = false;
    _moving = key;
    _moveFrom = panel.anchoredPosition;
    _movePress = e.pressPosition;
    Shield(true);
  }

  static void MoveTo(PointerEventData e)
  {
    if (_moving == "")
    {
      return;
    }
    var width = Screen.width * 1440f / Math.Max(1, Screen.height);
    var scale = Math.Min(1f, (width - 20) / W);
    var w = W * scale;
    var to = _moveFrom + (e.position - _movePress) * (1440f / Math.Max(1, Screen.height));
    var room = width - w;
    var x = room > 1 ? Mathf.Clamp01((to.x + width / 2 - w / 2) / room) : 0.5f;
    var h = _moving == HudPlaces.Bar ? (_barHeight + Tab) * scale + TextUp(scale) : (PickerH + Tab) * scale;
    var y = Mathf.Clamp(to.y, 0, Math.Max(0, 1440f - h)) / 1440f;
    // Place() puts it there this frame (LateUpdate).
    HudPlaces.Set(_moving, new Vector2(x, y));
  }

  /// <summary>The drag ends (the button came up): the place goes to disk and the clear layer goes.</summary>
  static void EndMove()
  {
    Shield(false);
    if (_moving == "")
    {
      return;
    }
    var key = _moving;
    _moving = "";
    HudPlaces.Save(key);
    if (HudPlaces.Get(key) is { } at)
    {
      Plugin.Logger.LogInfo($"Freehand: {key} moved to {at.x:0.###} across, bottom at {at.y:0.###}");
    }
  }

  static void PutBack(string key, PointerEventData e)
  {
    if (e.button != PointerEventData.InputButton.Right || _moving != "" || HudPlaces.Get(key) == null)
    {
      return;
    }
    HudPlaces.Forget(key);
    _styleSaid = key == HudPlaces.Bar ? "The brush bar is back in its place" : "The colour picker is back in its place";
    _styleSaidUntil = 0;
  }

  /// <summary>While a panel is dragged: a clear layer over the whole screen under the bar (the canvas sorts over the
  /// game's menus), so the game sees the pointer on a menu where the panel can't follow it. A click on it ends a drag
  /// that lost its end.</summary>
  static void Shield(bool on)
  {
    if (!Alive(_shield))
    {
      if (!on || !Alive(_root))
      {
        return;
      }
      _shield = Box("Drag shield", _root.transform, 0, 0, 0, 0);
      _shield.anchorMin = Vector2.zero;
      _shield.anchorMax = Vector2.one;
      _shield.sizeDelta = Vector2.zero;
      _shield.anchoredPosition = Vector2.zero;
      _shield.SetAsFirstSibling();
      // Not quite clear, so no culling of transparent meshes can drop it from raycasts.
      Add<Image>(_shield.gameObject).color = new Color(0, 0, 0, 0.004f);
      HudPlaces.On(Add<EventTrigger>(_shield.gameObject), EventTriggerType.PointerDown, _ => EndMove());
    }
    if (_shield!.gameObject.activeSelf != on)
    {
      _shield.gameObject.SetActive(on);
    }
  }

  static bool Shown(RectTransform? r, Vector2 at) => r != null && r.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(r, at, null);

  static readonly Color Panel = new(0.045f, 0.047f, 0.055f, 0.94f);
  static readonly Color Muted = new(0.6f, 0.58f, 0.54f, 1f);
  static readonly Color ButtonColor = new(0.12f, 0.12f, 0.13f, 1f);
  static readonly Color Gold = new(0.87f, 0.71f, 0.36f, 1f);
  static readonly Color TextColor = new(0.92f, 0.9f, 0.85f, 1f);
  const float W = 980, Row = 42, Gap = 6;

  /// <summary>The bar or the open picker covers this screen point (Unity pixels, origin bottom left).</summary>
  internal static bool Over(Vector2 at)
  {
    if (_root == null || _root.WasCollected || !_root.activeSelf)
    {
      return false;
    }
    // A panel being dragged: no brush and no ring wherever the pointer goes.
    if (_moving != "")
    {
      return true;
    }
    if (Plugin.Cfg.Folded.Value)
    {
      return _tab != null && RectTransformUtility.RectangleContainsScreenPoint(_tab, at, null);
    }
    return RectTransformUtility.RectangleContainsScreenPoint(_bar, at, null)
      || (_fold != null && RectTransformUtility.RectangleContainsScreenPoint(_fold, at, null))
      || Shown(_barGrip, at) || Shown(_pickerGrip, at) || Shown(_paintsGrip, at)
      || (_picker != null && _picker.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(_picker, at, null))
      || (_textPanel != null && _textPanel.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(_textPanel, at, null))
      || (_paints != null && _paints.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(_paints, at, null));
  }

  internal static bool PickerOpen => _picker != null && !_picker.WasCollected && _picker.gameObject.activeSelf;

  static T Add<T>(GameObject go) where T : Component => go.AddComponent(Il2CppType.Of<T>()).Cast<T>();

  static bool Alive([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] Object? o) => o != null && !o.WasCollected;

  /// <summary>The bar in Advanced mode (every row); else Basic (two rows).</summary>
  internal static bool Advanced => string.Equals(Plugin.Cfg.HudMode.Value, "Advanced", StringComparison.OrdinalIgnoreCase);

  /// <summary>Basic or Advanced (remembered as [Hud] Mode); the bar is built again on the next frame.</summary>
  internal static string SetMode(string mode)
  {
    var advanced = mode.StartsWith("a", StringComparison.OrdinalIgnoreCase);
    Plugin.Cfg.HudMode.Value = advanced ? "Advanced" : "Basic";
    return advanced
      ? "bar: Advanced (colours; techniques; finishes; size, hardness, opacity, flow; part, protect, primer, decals, steady, mirror, paints)"
      : "bar: Basic (colours, Pick, Eraser, Fill, Text, Undo, Redo; size, opacity, Stay in part, Mirror); every key still works";
  }

  /// <summary>A child at (x, y) from its parent's top left, w x h.</summary>
  static RectTransform Box(string name, Transform parent, float x, float y, float w, float h)
  {
    var go = new GameObject(name);
    go.transform.SetParent(parent, false);
    var r = Add<RectTransform>(go);
    r.anchorMin = r.anchorMax = new Vector2(0, 1);
    r.pivot = new Vector2(0, 1);
    r.sizeDelta = new Vector2(w, h);
    r.anchoredPosition = new Vector2(x, -y);
    return r;
  }

  static TextMeshProUGUI Text(RectTransform r, string text, float size, TextAlignmentOptions align = TextAlignmentOptions.Center)
  {
    var t = Add<TextMeshProUGUI>(r.gameObject);
    if (_font != null)
    {
      t.font = _font;
    }
    t.fontSize = size;
    t.color = TextColor;
    t.alignment = align;
    t.enableWordWrapping = false;
    t.overflowMode = TextOverflowModes.Ellipsis;
    t.raycastTarget = false;
    t.text = text;
    return t;
  }

  static Image Btn(Transform parent, string key, float x, float y, float w, string text, Action click, float h = Row)
  {
    var r = Box("Button " + key, parent, x, y, w, h);
    var img = Add<Image>(r.gameObject);
    img.color = ButtonColor;
    var b = Add<Button>(r.gameObject);
    b.targetGraphic = img;
    b.onClick.AddListener((UnityEngine.Events.UnityAction)click);
    if (text != "")
    {
      var lr = Box("Text", r, 3, 0, w - 6, h);
      var t = Text(lr, text, 16);
      // Long labels shrink to fit rather than being cut off (Andreas, Dec 13: "you can't really read the options").
      t.enableAutoSizing = true;
      t.fontSizeMin = 11;
      t.fontSizeMax = 16;
      Labels[key] = t;
    }
    Lit[key] = img;
    return img;
  }

  static void Build()
  {
    _font = null;
    foreach (var o in Object.FindObjectsByType(Il2CppType.Of<TMP_Text>(), FindObjectsSortMode.None))
    {
      var t = o.Cast<TMP_Text>();
      if (t.isActiveAndEnabled && t.font != null)
      {
        _font = t.font;
        break;
      }
    }
    Labels.Clear();
    Lit.Clear();
    RecentImgs.Clear();
    // A new colour list shows its colours even when their count is the same as before.
    _paletteCount = -1;
    _root = new GameObject("DoW4Freehand_Hud");
    Object.DontDestroyOnLoad(_root);
    var canvas = Add<Canvas>(_root);
    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    // Under the painter mod's Studio panel (4990), over the game's menus.
    canvas.sortingOrder = 4980;
    var scaler = Add<CanvasScaler>(_root);
    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
    scaler.referenceResolution = new Vector2(2560, 1440);
    scaler.matchWidthOrHeight = 1;
    Add<GraphicRaycaster>(_root);

    // The bar: between the Painter's left menus and the Studio panel, above the unit selector. Basic (Andreas, Dec 16:
    // "whittle it down a bit into 'basic mode' and 'advanced' mode"): the colour row and one row of size, opacity, part
    // and mirror. Advanced: techniques, finishes and every setting. The keys work in both.
    var advanced = Advanced;
    _builtAdvanced = advanced;
    var rows = advanced ? 5 : 2;
    var height = Gap * (rows + 2) + Row * rows + 28;
    _bar = Box("Bar", _root.transform, 0, 0, W, height);
    _bar.anchorMin = _bar.anchorMax = new Vector2(0.5f, 0);
    _bar.pivot = new Vector2(0.5f, 0);
    _barHeight = height;
    Add<Image>(_bar.gameObject).color = Panel;

    // The fold button above the bar's right corner, and the tab that stands in for the folded bar.
    _fold = Btn(_bar, "fold", W - 40, -34, 40, "–", () => Fold(true), 30).rectTransform;
    _tab = Btn(_root.transform, "tab", 0, 0, 220, "Freehand brush +", () => Fold(false), 36).rectTransform;
    _tab.anchorMin = _tab.anchorMax = new Vector2(0.5f, 0);
    _tab.pivot = new Vector2(0.5f, 0);
    // The Move tab above the bar's left corner; the folded tab drags the bar as well.
    _barGrip = Grip(_bar, HudPlaces.Bar);
    Draggable(_tab.gameObject, HudPlaces.Bar);
    _moving = "";
    _shield = null;

    // Row 1: brush, colour, recent colours, eyedropper, eraser, undo.
    float x = Gap, y = Gap;
    Btn(_bar, "brush", x, y, 140, "Brush off (F10)", () => Brush.SetOn(!Brush.On));
    x += 140 + Gap;
    var cur = Btn(_bar, "colour", x, y, 110, "", () => TogglePicker());
    var inner = Box("Swatch", cur.transform, 3, 3, 104, Row - 6);
    _current = Add<Image>(inner.gameObject);
    _current.raycastTarget = false;
    _currentText = Text(Box("Hex", cur.transform, 0, 0, 110, Row), "", 15);
    x += 110 + Gap;
    for (var i = 0; i < 8; i++)
    {
      var index = i;
      var frame = Btn(_bar, "recent" + i, x, y, Row - 2, "", () => Brush.PickColor((index + 1).ToString()));
      var sw = Box("Swatch", frame.transform, 3, 3, Row - 8, Row - 6);
      var img = Add<Image>(sw.gameObject);
      img.raycastTarget = false;
      RecentImgs.Add(img);
      x += Row - 2 + 3;
    }
    x += Gap;
    // Pick, Eraser, Fill, Text, Undo, Redo share what is left of the row (their keys are on the status line).
    var bw = (W - x - Gap - 5 * 4) / 6;
    Btn(_bar, "pick", x, y, bw, "Pick", () => { Brush.Picking = !Brush.Picking; Brush.Filling = false; });
    x += bw + 4;
    Btn(_bar, "eraser", x, y, bw, "Eraser (X)", () => Brush.Eraser = !Brush.Eraser);
    x += bw + 4;
    Btn(_bar, "fill", x, y, bw, "Fill", () => { Brush.Filling = !Brush.Filling; Brush.Picking = false; });
    x += bw + 4;
    Btn(_bar, "text", x, y, bw, "Text", () => TextTool.SetOn(!TextTool.On));
    x += bw + 4;
    Btn(_bar, "undo", x, y, bw, "Undo", () => _styleSaid = Brush.Undo());
    x += bw + 4;
    Btn(_bar, "redo", x, y, bw, "Redo", () => _styleSaid = Brush.Redo());

    // The rows below share their width (from x = from) by label length, so every label has room for its words.
    void Share(float from, params (string Key, string Text, Action Click)[] items)
    {
      var room = W - Gap - from - 4 * (items.Length - 1);
      var weight = items.Sum(i => Math.Max(5, i.Text.Length) + 3);
      x = from;
      foreach (var (key, text, click) in items)
      {
        var w = room * (Math.Max(5, text.Length) + 3) / weight;
        Btn(_bar!, key, x, y, w, text, click);
        x += w + 4;
      }
    }

    // A setting: its value, then - and +.
    void Setting(string key, float lw, Action down, Action up)
    {
      var l = Box("Setting " + key, _bar!, x, y, lw, Row);
      Labels[key] = Text(l, key, 15);
      x += lw;
      Btn(_bar!, key + "-", x, y, 32, "-", down);
      x += 32 + 2;
      Btn(_bar!, key + "+", x, y, 32, "+", up);
      x += 32 + Gap;
    }
    Action sizeDown = () => Brush.Size = MathF.Max(1f, Brush.Size / 1.25f), sizeUp = () => Brush.Size = MathF.Min(400f, Brush.Size * 1.25f);
    Action opacityDown = () => Brush.Opacity = MathF.Max(0.05f, MathF.Round(Brush.Opacity - 0.1f, 2));
    Action opacityUp = () => Brush.Opacity = MathF.Min(1f, MathF.Round(Brush.Opacity + 0.1f, 2));
    (string, string, Action) part = ("part", "Stay in part: on", () => Brush.StayInPart = !Brush.StayInPart);
    (string, string, Action) mirror = ("mirror", "Mirror (M)", () => Brush.Mirror = !Brush.Mirror);

    if (advanced)
    {
      // Row 2: techniques.
      y += Row + Gap;
      Share(Gap, Brush.Presets.Where(p => !Brush.Varnishes.Contains(p.Name) && p.Name is not ("Chipping" or "Dust"))
        .Select(p => p.Name).Select(name => ("preset " + name, name, (Action)(() => Brush.UsePreset(name)))).ToArray());

      // Row 3: varnish and weathering, then what the paint is: metal, sheen, or a Painter style.
      y += Row + Gap;
      Share(Gap,
        ("varnish", "Varnish: gloss", () => Brush.NextVarnish()),
        ("preset Chipping", "Chipping", () => Brush.UsePreset("Chipping")),
        ("preset Dust", "Dust", () => Brush.UsePreset("Dust")),
        ("barmetal", "Metal: off", () => Brush.Metal = !Brush.Metal),
        ("sheen", "Sheen: the paint's own", () => Brush.NextSheen()),
        ("style", "Use Painter style", () => _styleSaid = Brush.UsePainterStyle()),
        // All freehand paint out of sight to judge the Painter's styles under it, and the unit's paint gone in one click
        // (Andreas, Dec 13: "we should likely have a 'hide all freehand' or 'clear all freehand' ... right now we only
        // have eraser which is manual effort").
        ("hide", "Hide paint", () => _styleSaid = Brush.ToggleShown()),
        ("clearunit", "Clear unit", () => _styleSaid = Brush.ClearUnit()));

      // Row 4: size, hardness, opacity, flow.
      y += Row + Gap;
      x = Gap;
      var lw = (W - 2 * Gap - 3 * Gap) / 4 - 2 * 34;
      Setting("size", lw, sizeDown, sizeUp);
      Setting("edge", lw, () => Brush.Hardness = MathF.Max(0f, MathF.Round(Brush.Hardness - 0.1f, 2)), () => Brush.Hardness = MathF.Min(1f, MathF.Round(Brush.Hardness + 0.1f, 2)));
      Setting("opacity", lw, opacityDown, opacityUp);
      Setting("flow", lw, () => Brush.Flow = MathF.Max(0.05f, MathF.Round(Brush.Flow - 0.1f, 2)), () => Brush.Flow = MathF.Min(1f, MathF.Round(Brush.Flow + 0.1f, 2)));

      // Row 5: where the paint may go, the primer, decals over or under the paint, the stabiliser, symmetry, paints used.
      y += Row + Gap;
      Share(Gap,
        part,
        ("protect", "Protect other paint: off", () => Brush.Protect = !Brush.Protect),
        ("primer", "Primer: zenithal", () => _styleSaid = Brush.NextPrimer()),
        // Decals over the paint, or under it to paint over or around them (Andreas, Dec 10).
        ("decals", "Decals: on top of paint", () =>
        {
          Plugin.Cfg.DecalsOnTop.Value = !Plugin.Cfg.DecalsOnTop.Value;
          Game.Rebake();
        }),
        ("steady", "Steady (L)", () => Brush.Steady = Brush.Steady > 0 ? 0 : Brush.SteadyOn),
        mirror,
        ("paints", "Paints", () => TogglePaints()));
    }
    else
    {
      // Row 2 (Basic): size, opacity, where the paint may go, symmetry.
      y += Row + Gap;
      x = Gap;
      Setting("size", 130, sizeDown, sizeUp);
      Setting("opacity", 150, opacityDown, opacityUp);
      Share(x, part, mirror);
    }

    // Last row: what the brush does now and its keys; Basic or Advanced.
    y += Row + Gap;
    _status = Text(Box("Status", _bar, Gap, y, W - 3 * Gap - 132, 24), "", 14, TextAlignmentOptions.MidlineLeft);
    Btn(_bar, "mode", W - Gap - 132, y, 132, advanced ? "Mode: Advanced" : "Mode: Basic", () => SetMode(advanced ? "Basic" : "Advanced"), 24);

    BuildPicker(height);
    BuildPaints();
    BuildText();

    _ring = Box("Ring", _root.transform, 0, 0, 10, 10);
    _ring.anchorMin = _ring.anchorMax = Vector2.zero;
    _ring.pivot = new Vector2(0.5f, 0.5f);
    var ringImg = Add<RawImage>(_ring.gameObject);
    // Kept across rebuilds (Basic / Advanced), as are the picker's textures.
    ringImg.texture = Alive(_ringTex) ? _ringTex : _ringTex = RingTexture();
    ringImg.raycastTarget = false;

    // The letters at the cursor, turned about their middle. No raycasts: a click through it must reach the model (the
    // game's own over-the-menus test would take it for a menu).
    _textPreview = Box("Text preview", _root.transform, 0, 0, 10, 10);
    _textPreview.anchorMin = _textPreview.anchorMax = Vector2.zero;
    _textPreviewImg = Add<RawImage>(_textPreview.gameObject);
    _textPreviewImg.raycastTarget = false;
    _textPreviewImg.color = new Color(1f, 1f, 1f, 0.85f);
    _textPreview.gameObject.SetActive(false);
  }

  /// <summary>The Text tool's panel, one low strip over the bar: the box (two lines) on the left; right of it the font
  /// (the arrows: the next or previous font; a click on its name: the next group, Shift: the one before) and the size,
  /// then the font's licence, Clear, Close and the turn. How a font is typed shows in the empty box; the last stamp and
  /// missing characters show on the bar's status line.</summary>
  static void BuildText()
  {
    // "Text" stays its name and the panel a child of the canvas: the painter mod keeps its Rem-Forge box clear of the
    // canvas's "Bar", "Text" and "Picker".
    _textPanel = Box("Text", _root!.transform, 0, 0, W, TextH);
    _textPanel.anchorMin = _textPanel.anchorMax = new Vector2(0.5f, 0);
    _textPanel.pivot = new Vector2(0.5f, 0);
    Add<Image>(_textPanel.gameObject).color = Panel;
    const float boxW = 360, h = 28, arrow = 30, small = 28, setW = 184, clearW = 58, zoneW = 150;
    _textField = Field(_textPanel, Gap, Gap, boxW, TextH - 2 * Gap);
    _fieldWas = "";
    _hintFor = "\0";
    _textSaid = TextTool.LastResult;
    var x = Gap + boxW + 8;
    var sx = W - Gap - setW;
    var mid = sx - 8 - x;
    float y = Gap;
    var shift = () => Native.KeyHeld(0x10);
    // Row 1: the font, the size (Shift: finer steps).
    Btn(_textPanel, "tfont-", x, y, arrow, "<", () => TextTool.StepFont(-1), h);
    Btn(_textPanel, "tfont", x + arrow + 4, y, mid - 2 * arrow - 8, "Font", () => TextTool.StepGroup(shift() ? -1 : 1), h);
    Btn(_textPanel, "tfont+", x + mid - arrow, y, arrow, ">", () => TextTool.StepFont(1), h);
    Btn(_textPanel, "tsize-", sx, y, small, "-", () => TextTool.SetSize(TextTool.Size / (shift() ? 1.05f : 1.2f)), h);
    Labels["tsize"] = Text(Box("Setting tsize", _textPanel, sx + small + 2, y, setW - 2 * small - 4, h), "", 14);
    Btn(_textPanel, "tsize+", sx + setW - small, y, small, "+", () => TextTool.SetSize(TextTool.Size * (shift() ? 1.05f : 1.2f)), h);
    // Row 2: the zone (whole unit, this part, this colour zone), the font's name and licence (FONT-CREDITS.txt has the
    // rest), Clear, Close; the turn (its middle: upright).
    y += h + 4;
    Btn(_textPanel, "tzone", x, y, zoneW, "Zone: this part", () => TextTool.StepZone(), h);
    _textCredit = Text(Box("Credit", _textPanel, x + zoneW + 6, y, mid - zoneW - 2 * clearW - 16, h), "", 13, TextAlignmentOptions.MidlineLeft);
    _textCredit.color = new Color(0.68f, 0.66f, 0.6f, 1f);
    Btn(_textPanel, "tclear", x + mid - 2 * clearW - 4, y, clearW, "Clear", () => TextTool.Content = "", h);
    Btn(_textPanel, "tclose", x + mid - clearW, y, clearW, "Close", () => TextTool.SetOn(false), h);
    Btn(_textPanel, "trot-", sx, y, small, "-", () => TextTool.SetRotation(TextTool.Rotation - (shift() ? 1f : 5f)), h);
    Btn(_textPanel, "trot", sx + small + 2, y, setW - 2 * small - 4, "Turn 0°", () => TextTool.SetRotation(0), h);
    Btn(_textPanel, "trot+", sx + setW - small, y, small, "+", () => TextTool.SetRotation(TextTool.Rotation + (shift() ? 1f : 5f)), h);
    Plugin.Logger.LogInfo($"Freehand: {Fonts.All.Count} font(s) for the Text tool");
    _textPanel.gameObject.SetActive(false);
  }

  /// <summary>The Text tool's box: several lines (Enter starts a new one), in the game's font.</summary>
  static TMP_InputField Field(RectTransform parent, float x, float y, float w, float h)
  {
    // Made while inactive, so the field never runs without its parts.
    var box = Box("Text box", parent, x, y, w, h);
    var go = box.gameObject;
    go.SetActive(false);
    var bg = Add<Image>(go);
    bg.color = new Color(0.015f, 0.015f, 0.02f, 1f);
    var area = Box("Text Area", box, 8, 5, w - 16, h - 10);
    Add<RectMask2D>(area.gameObject);
    _textHint = Text(Box("Placeholder", area, 0, 0, w - 16, h - 10), "", 13, TextAlignmentOptions.TopLeft);
    _textHint.fontStyle = FontStyles.Italic;
    _textHint.color = new Color(0.62f, 0.6f, 0.56f, 1f);
    _textHint.enableWordWrapping = true;
    var text = Text(Box("Text", area, 0, 0, w - 16, h - 10), "", 16, TextAlignmentOptions.TopLeft);
    text.overflowMode = TextOverflowModes.Overflow;
    var input = Add<TMP_InputField>(go);
    input.textViewport = area;
    input.textComponent = text;
    input.placeholder = _textHint;
    input.targetGraphic = bg;
    input.lineType = TMP_InputField.LineType.MultiLineNewline;
    input.characterLimit = 240;
    // Esc ends typing and keeps the text.
    input.restoreOriginalTextOnEscape = false;
    input.richText = false;
    input.onFocusSelectAll = false;
    input.customCaretColor = true;
    input.caretColor = Gold;
    go.SetActive(true);
    return input;
  }

  /// <summary>The Text tool's box has the keyboard.</summary>
  internal static bool TextFocused
  {
    get
    {
      try
      {
        return _textField != null && !_textField.WasCollected && _textPanel != null && _textPanel.gameObject.activeInHierarchy && _textField.isFocused;
      }
      catch (Exception)
      {
        return false;
      }
    }
  }

  /// <summary>The box takes the keyboard (dev bridge) or lets it go (the tool turned off).</summary>
  internal static string FocusText(bool on)
  {
    if (_textField == null || _textField.WasCollected || _textPanel == null)
    {
      return "no text box yet (the bar isn't built)";
    }
    if (on)
    {
      if (!_textPanel.gameObject.activeInHierarchy)
      {
        return "the Text tool's panel isn't open";
      }
      _textField.Select();
      _textField.ActivateInputField();
      return "the text box takes the keyboard";
    }
    if (_textField.isFocused)
    {
      _textField.DeactivateInputField(false);
      UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
    }
    return "the text box lets the keyboard go";
  }

  /// <summary>Every frame while the Text tool's panel is open: the box and the tool's text agree (the player's typing
  /// wins; text set elsewhere, the dev bridge, shows in the box), the labels, the font's licence and how it is typed,
  /// and a stamp's answer for the status line.</summary>
  static void TickText()
  {
    if (_textField != null)
    {
      var now = _textField.text ?? "";
      if (now != _fieldWas)
      {
        _fieldWas = now;
        TextTool.Content = now;
      }
      else if (TextTool.Content != now)
      {
        _textField.text = TextTool.Content;
        _fieldWas = TextTool.Content;
      }
    }
    Say("tsize", $"Size {TextTool.Size:0} px");
    Say("tzone", "Zone: " + TextTool.ZoneName);
    Say("trot", TextTool.Rotation == 0 ? "Turn 0°" : $"Turn {TextTool.Rotation:0}°");
    var font = TextTool.Font;
    Say("tfont", font == null ? TextTool.NoFonts : font.Group == "" ? font.Name : $"{font.Group} · {font.Name}");
    if (_textCredit != null)
    {
      _textCredit.text = font == null ? "fonts ship inside the mod" : font.Licence == "" ? font.Name : $"{font.Name} · {font.Licence}";
    }
    // How the font is typed (capitals only, Latin letters as runes...) in the empty box, instead of a line of its own.
    if (_textHint != null && (font?.Id ?? "") != _hintFor)
    {
      _hintFor = font?.Id ?? "";
      _textHint.text = "Type here. Enter: new line, Esc: done." + (font is { Keys: not "" } ? " " + font.Keys : " Then click the model.");
    }
    var b = font != null && TextTool.Content.Trim() != "" ? TextTool.Bitmap(out _) : null;
    _textMissing = b?.Missing ?? 0;
    _textMissingChars = b?.MissingChars ?? "";
    // A stamp's answer, or why there was none, on the status line for a few seconds.
    if (TextTool.LastResult != _textSaid)
    {
      _textSaid = TextTool.LastResult;
      if (_textSaid != "")
      {
        _styleSaid = _textSaid;
        _styleSaidUntil = 0;
      }
    }
  }

  /// <summary>The letters at the cursor while the Text tool is on and the cursor is off the bar.</summary>
  static void TickPreview(bool show, Vector2 at)
  {
    if (_textPreview == null || _textPreviewImg == null)
    {
      return;
    }
    TextBitmap? b = null;
    var tex = show ? TextTool.Preview(out b) : null;
    var on = tex != null && b != null;
    if (_textPreview.gameObject.activeSelf != on)
    {
      _textPreview.gameObject.SetActive(on);
    }
    if (!on)
    {
      return;
    }
    // The canvas scales by height: screen pixels -> canvas units. The pivot is the letters' middle (the cursor).
    var k = 1440f / Screen.height;
    _textPreviewImg.texture = tex;
    _textPreview.pivot = new Vector2(b!.OriginX / b.W, 1f - b.OriginY / b.H);
    _textPreview.sizeDelta = new Vector2(b.W, b.H) * k;
    _textPreview.anchoredPosition = at * k;
    _textPreview.localEulerAngles = new Vector3(0, 0, TextTool.Rotation);
    TextTool.TickClip(at, b!);
  }

  static void BuildPicker(float barHeight)
  {
    const float h = 300;
    _picker = Box("Picker", _root!.transform, 0, 0, W, h);
    _picker.anchorMin = _picker.anchorMax = new Vector2(0.5f, 0);
    _picker.pivot = new Vector2(0.5f, 0);
    Add<Image>(_picker.gameObject).color = Panel;
    _sv = Box("SV", _picker, 10, 10, 256, 256);
    _svImg = Add<RawImage>(_sv.gameObject);
    if (!Alive(_svTex))
    {
      _svTex = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
      Keep.Asset(_svTex);
    }
    _svImg.texture = _svTex;
    _hueStrip = Box("Hue", _picker, 274, 10, 28, 256);
    if (!Alive(_hueTex))
    {
      _hueTex = new Texture2D(1, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
      var hp = new Color32[128];
      for (var i = 0; i < 128; i++)
      {
        hp[i] = UnityEngine.Color.HSVToRGB(i / 127f, 1, 1);
      }
      _hueTex.SetPixels32((Il2CppStructArray<Color32>)hp);
      _hueTex.Apply(false, false);
      Keep.Asset(_hueTex);
    }
    Add<RawImage>(_hueStrip.gameObject).texture = _hueTex;
    var prev = Box("Preview", _picker, 312, 10, 116, 60);
    _pickPreview = Add<Image>(prev.gameObject);
    Btn(_picker, "metal", 312, 78, 116, "Metal: off", () => Brush.Metal = !Brush.Metal, 36);
    Btn(_picker, "close", 312, 230, 116, "Close", () => TogglePicker(), 36);
    _palette = Box("Palette", _picker, 440, 10, 528, 264);
    Add<RawImage>(_palette.gameObject).texture = null;
    _pickName = Text(Box("Name", _picker, 440, 276, 528, 20), "The Painter's colours: click one. Left: any colour.", 14, TextAlignmentOptions.MidlineLeft);
    _pickerGrip = Grip(_picker, HudPlaces.Picker);
    _picker.gameObject.SetActive(false);
  }

  static RectTransform? _paints;
  static TextMeshProUGUI? _paintsText;
  static string _paintsSaid = "";

  /// <summary>The paints-used list, where the picker opens (it closes the picker): the list, Copy and save, Close.</summary>
  static void BuildPaints()
  {
    const float h = 300;
    _paints = Box("Paints", _root!.transform, 0, 0, W, h);
    _paints.anchorMin = _paints.anchorMax = new Vector2(0.5f, 0);
    _paints.pivot = new Vector2(0.5f, 0);
    Add<Image>(_paints.gameObject).color = Panel;
    _paintsText = Text(Box("List", _paints, 12, 8, W - 160, h - 16), "", 15, TextAlignmentOptions.TopLeft);
    _paintsText.enableWordWrapping = true;
    _paintsText.overflowMode = TextOverflowModes.Truncate;
    Btn(_paints, "paintscopy", W - 140, 10, 128, "Copy and save", () => _paintsSaid = Brush.SavePaintsUsed(), 36);
    Btn(_paints, "paintsclose", W - 140, 54, 128, "Close", () => TogglePaints(), 36);
    // It opens where the picker does, so its tab moves the picker's place.
    _paintsGrip = Grip(_paints, HudPlaces.Picker);
    _paints.gameObject.SetActive(false);
  }

  internal static bool PaintsOpen => _paints != null && !_paints.WasCollected && _paints.gameObject.activeSelf;

  internal static void TogglePaints()
  {
    if (_paints == null)
    {
      return;
    }
    var open = !_paints.gameObject.activeSelf;
    _paints.gameObject.SetActive(open);
    _paintsSaid = "";
    if (open && _picker != null)
    {
      _picker.gameObject.SetActive(false);
    }
  }

  internal static bool TogglePickerForDev()
  {
    TogglePicker();
    return PickerOpen;
  }

  static void TogglePicker()
  {
    if (_picker == null)
    {
      return;
    }
    var open = !_picker.gameObject.activeSelf;
    _picker.gameObject.SetActive(open);
    if (open && _paints != null)
    {
      _paints.gameObject.SetActive(false);
    }
    if (open)
    {
      UnityEngine.Color.RGBToHSV(Brush.Color, out _h, out _s, out _v);
      RedrawSv();
    }
  }

  static void RedrawSv()
  {
    if (_svTex == null)
    {
      return;
    }
    var px = new Color32[64 * 64];
    for (var y = 0; y < 64; y++)
    {
      for (var x = 0; x < 64; x++)
      {
        px[y * 64 + x] = UnityEngine.Color.HSVToRGB(_h, x / 63f, y / 63f);
      }
    }
    _svTex.SetPixels32((Il2CppStructArray<Color32>)px);
    _svTex.Apply(false, false);
  }

  /// <summary>The colour list as a 24 x 12 texture, one texel per colour (rebuilt when the list changes).</summary>
  static void RedrawPalette()
  {
    var colours = Brush.GameColors();
    if (colours.Count == _paletteCount || _palette == null)
    {
      return;
    }
    _paletteCount = colours.Count;
    _paletteTex ??= new Texture2D(24, 12, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
    Keep.Asset(_paletteTex);
    var px = new Color32[24 * 12];
    for (var i = 0; i < px.Length; i++)
    {
      // Row 0 of the texture is the bottom: the list reads from the top left.
      var row = 11 - i / 24;
      px[row * 24 + i % 24] = i < colours.Count ? colours[i].Color : new Color32(20, 20, 22, 255);
    }
    _paletteTex.SetPixels32((Il2CppStructArray<Color32>)px);
    _paletteTex.Apply(false, false);
    _palette.GetComponent(Il2CppType.Of<RawImage>()).Cast<RawImage>().texture = _paletteTex;
  }

  /// <summary>Where a screen point falls in a rect, 0..1 from its bottom left; null outside.</summary>
  static Vector2? Local(RectTransform? r, Vector2 at)
  {
    if (r == null || !RectTransformUtility.ScreenPointToLocalPointInRectangle(r, at, null, out var local))
    {
      return null;
    }
    var rect = r.rect;
    var n = new Vector2((local.x - rect.x) / rect.width, (local.y - rect.y) / rect.height);
    return n.x is >= 0 and <= 1 && n.y is >= 0 and <= 1 ? n : null;
  }

  static int PaletteIndex(Vector2 n) => (int)((1 - n.y) * 12) * 24 + (int)(n.x * 24);

  /// <summary>The picker's square, strip and list follow the left mouse (polled, like the brush).</summary>
  static void PickerInput() => PickerInput(Native.CursorInGame(), Native.KeyHeld(0x01) && Native.GameFocused());

  /// <summary>Dev bridge: a click (press and release) of the picker at a screen point (Unity pixels), through the same
  /// code as the mouse.</summary>
  internal static string DevClick(Vector2 at)
  {
    if (!PickerOpen)
    {
      return "picker closed";
    }
    _leftWas = false;
    PickerInput(at, true);
    PickerInput(at, false);
    return $"colour {Brush.ColorName} #{Brush.Color.r:X2}{Brush.Color.g:X2}{Brush.Color.b:X2}{(Brush.Metal ? " metal" : "")}; name line '{_pickName?.text}'";
  }

  /// <summary>Screen point (Unity pixels) of a spot in the picker: "sv S V", "hue H" or "list I" (0..1 or an index).</summary>
  internal static Vector2? PickerPoint(string what, float a, float b)
  {
    var r = what switch { "sv" => _sv, "hue" => _hueStrip, "list" => _palette, _ => null };
    if (r == null)
    {
      return null;
    }
    float fx = a, fy = b;
    if (what == "hue")
    {
      fx = 0.5f;
      fy = a;
    }
    else if (what == "list")
    {
      var i = (int)a;
      fx = (i % 24 + 0.5f) / 24f;
      fy = 1 - (i / 24 + 0.5f) / 12f;
    }
    var rect = r.rect;
    var world = r.TransformPoint(new Vector3(rect.x + rect.width * fx, rect.y + rect.height * fy, 0));
    return RectTransformUtility.WorldToScreenPoint(null, world);
  }

  static void PickerInput(Vector2 at, bool left)
  {
    var pressed = left && !_leftWas;
    _leftWas = left;
    var colours = Brush.GameColors();
    if (Local(_palette, at) is { } hover)
    {
      var i = PaletteIndex(hover);
      if (i < colours.Count)
      {
        _pickName!.text = Brush.Pretty(colours[i].Id) + $"  #{colours[i].Color.r:X2}{colours[i].Color.g:X2}{colours[i].Color.b:X2}";
        if (pressed)
        {
          Brush.PickColor(colours[i].Id);
          UnityEngine.Color.RGBToHSV(Brush.Color, out _h, out _s, out _v);
          RedrawSv();
        }
      }
    }
    if (pressed)
    {
      _dragging = Local(_sv, at) != null ? "sv" : Local(_hueStrip, at) != null ? "hue" : "";
    }
    if (!left)
    {
      if (_dragging != "")
      {
        // Released: the colour goes to the recent ones.
        Brush.SetColor(Brush.Color, $"#{Brush.Color.r:X2}{Brush.Color.g:X2}{Brush.Color.b:X2}", Brush.Metal);
      }
      _dragging = "";
      return;
    }
    if (_dragging == "sv" && _sv != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(_sv, at, null, out var l))
    {
      var r = _sv.rect;
      _s = Mathf.Clamp01((l.x - r.x) / r.width);
      _v = Mathf.Clamp01((l.y - r.y) / r.height);
      Brush.Color = UnityEngine.Color.HSVToRGB(_h, _s, _v);
      Brush.Eraser = false;
    }
    else if (_dragging == "hue" && _hueStrip != null && RectTransformUtility.ScreenPointToLocalPointInRectangle(_hueStrip, at, null, out var lh))
    {
      var r = _hueStrip.rect;
      _h = Mathf.Clamp01((lh.y - r.y) / r.height);
      Brush.Color = UnityEngine.Color.HSVToRGB(_h, _s, _v);
      Brush.Eraser = false;
      RedrawSv();
    }
  }

  static Texture2D RingTexture()
  {
    const int n = 128;
    var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "DoW4Freehand_ring", filterMode = FilterMode.Bilinear };
    var px = new Color32[n * n];
    for (var y = 0; y < n; y++)
    {
      for (var x = 0; x < n; x++)
      {
        var d = MathF.Sqrt((x + 0.5f - n / 2f) * (x + 0.5f - n / 2f) + (y + 0.5f - n / 2f) * (y + 0.5f - n / 2f));
        var outer = MathF.Abs(d - (n / 2f - 2)) < 1.4f;
        var inner = MathF.Abs(d - (n / 2f - 4)) < 1.0f;
        px[y * n + x] = outer ? new Color32(255, 255, 255, 230) : inner ? new Color32(0, 0, 0, 160) : new Color32(0, 0, 0, 0);
      }
    }
    tex.SetPixels32((Il2CppStructArray<Color32>)px);
    tex.Apply(false, true);
    Keep.Asset(tex);
    return tex;
  }

  static void Light(string key, bool on)
  {
    if (Lit.TryGetValue(key, out var img))
    {
      img.color = on ? new Color(0.35f, 0.28f, 0.12f, 1f) : ButtonColor;
    }
  }

  static void Say(string key, string text)
  {
    if (Labels.TryGetValue(key, out var t))
    {
      t.text = text;
    }
  }

  /// <summary>A game pop-up is open (the game's pop-up manager), or the Painter's scheme browser covers the middle of
  /// the screen (a UI raycast there finds its tiles); the same checks as the painter mod's PopUps.Open and
  /// StudioPanel.ListOpen.</summary>
  static bool Covered()
  {
    try
    {
      if (KingArt.Ui.Public.MVVM.WindowViewModel.PopUpManager is { } pm && !pm.WasCollected && pm.HasOpenPopUp())
      {
        return true;
      }
      var es = UnityEngine.EventSystems.EventSystem.current;
      if (es == null)
      {
        return false;
      }
      var data = new UnityEngine.EventSystems.PointerEventData(es) { position = new Vector2(Screen.width * 0.55f, Screen.height * 0.5f) };
      var hits = new Il2CppSystem.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
      es.RaycastAll(data, hits);
      // The game's first four hits; the mods' own panels (moved to the middle, or the drag layer) don't count.
      for (int i = 0, seen = 0; i < hits.Count && seen < 4; i++)
      {
        var go = hits[i].gameObject;
        if (go == null)
        {
          continue;
        }
        var root = go.transform.root.name;
        if (root.StartsWith("DoW4Painter_") || root.StartsWith("DoW4Freehand_") || root.StartsWith("DoW4Armoury_"))
        {
          continue;
        }
        seen++;
        for (var t = go.transform; t != null; t = t.parent)
        {
          if (t.name.StartsWith("PresetSelector") || t.name.StartsWith("MenuModule_ScrollGrid_PainterPresets"))
          {
            return true;
          }
        }
      }
    }
    catch (Exception)
    {
      // Not knowing means not covered: the bar stays.
    }
    return false;
  }

  /// <summary>Every frame: shows the bar while the Painter is open and keeps it, the picker and the ring up to date.</summary>
  /// <summary>The bar folded to its tab, or open again; folding closes the picker and the paints list.</summary>
  static void Fold(bool folded)
  {
    Plugin.Cfg.Folded.Value = folded;
    if (folded)
    {
      _picker?.gameObject.SetActive(false);
      _paints?.gameObject.SetActive(false);
    }
  }

  internal static void Tick()
  {
    if (_broken || !Plugin.Cfg.Hud.Value)
    {
      return;
    }
    try
    {
      // A drag whose end never came (the bar hidden mid-drag) ends once the left button is up; the Studio's Reset
      // panel places puts the bar and the picker back (Place() reads the places every frame).
      if (_moving != "" && !Native.KeyHeld(0x01))
      {
        EndMove();
      }
      if (Time.frameCount % 30 == 0)
      {
        HudPlaces.ResetSeen();
      }
      // Hidden while the game shows a pop-up (Delete Scheme...) or the scheme browser over the Painter: the bar's
      // canvas sorts above the game's own UI (seen 2026-12-09), as the painter mod's Studio panel does the same check.
      if (!Game.PainterOpen || Covered())
      {
        if (_root != null && !_root.WasCollected)
        {
          _root.SetActive(false);
        }
        return;
      }
      if (_root == null || _root.WasCollected)
      {
        Build();
      }
      else if (_builtAdvanced != Advanced)
      {
        // Basic <-> Advanced (the bar's button, the dev bridge, the settings menu): built again. The picker and the
        // paints list close; the brush, the colour and the typed text stay.
        _root.SetActive(false);
        Object.Destroy(_root);
        Build();
      }
      _root!.SetActive(true);
      var textOpen = TextTool.On && !Plugin.Cfg.Folded.Value;
      if (_textPanel != null && _textPanel.gameObject.activeSelf != textOpen)
      {
        _textPanel.gameObject.SetActive(textOpen);
      }
      Place();
      // Turning the brush on (F10) opens a folded bar.
      if (Brush.On && Plugin.Cfg.Folded.Value)
      {
        Fold(false);
      }
      var folded = Plugin.Cfg.Folded.Value;
      _bar!.gameObject.SetActive(!folded);
      _tab!.gameObject.SetActive(folded);
      if (folded)
      {
        _ring!.gameObject.SetActive(false);
        TickPreview(false, Vector2.zero);
        return;
      }
      Say("brush", Brush.On ? "Brush ON (F10)" : "Brush off (F10)");
      Light("brush", Brush.On);
      var c = Brush.Color;
      _current!.color = c;
      _currentText!.text = Brush.Eraser ? "eraser" : $"#{c.r:X2}{c.g:X2}{c.b:X2}";
      _currentText.color = (c.r * 0.3f + c.g * 0.59f + c.b * 0.11f) > 140 ? new Color(0.05f, 0.05f, 0.05f) : TextColor;
      for (var i = 0; i < RecentImgs.Count; i++)
      {
        RecentImgs[i].color = i < Brush.Recent.Count ? Brush.Recent[i].Color : new Color(0, 0, 0, 0);
      }
      Light("pick", Brush.Picking);
      Light("fill", Brush.Filling);
      Light("text", TextTool.On);
      if (textOpen)
      {
        TickText();
      }
      Light("steady", Brush.Steady > 0);
      Light("mirror", Brush.Mirror);
      Light("paints", PaintsOpen);
      if (PaintsOpen && _paintsText != null && Time.frameCount % 15 == 0)
      {
        _paintsText.text = Brush.PaintsUsed() + (_paintsSaid != "" ? "\n\n" + _paintsSaid : "");
      }
      Light("eraser", Brush.Eraser);
      foreach (var p in Brush.Presets)
      {
        Light("preset " + p.Name, p.Name == Brush.Preset);
      }
      var varnish = Brush.Varnishes.Contains(Brush.Preset);
      Light("varnish", varnish);
      Say("varnish", "Varnish: " + (varnish ? Brush.Preset.ToLowerInvariant() : "off"));
      Light("barmetal", Brush.Metal);
      Say("barmetal", Brush.Metal ? "Metal: on" : "Metal: off");
      Light("sheen", Brush.Sheen >= 0);
      Say("sheen", Brush.Sheen < 0 ? "Sheen: the paint's own" : "Sheen: " + Brush.SheenName);
      Light("hide", !BakeHook.Show);
      Say("hide", BakeHook.Show ? "Hide paint" : "Show paint");
      Say("style", Brush.PainterStyle is { } ps ? "Use Painter style: " + ps.Name : "Use Painter style");
      Say("size", $"Size {Brush.Size:0} px");
      Say("edge", $"Hardness {Brush.Hardness * 100:0}%");
      Say("opacity", $"Opacity {Brush.Opacity * 100:0}%");
      Say("flow", $"Flow {Brush.Flow * 100:0}%");
      Light("part", Brush.StayInPart);
      Say("part", Brush.StayInPart ? "Stay in part: on" : "Stay in part: off");
      Light("protect", Brush.Protect);
      Say("protect", Brush.Protect ? "Protect other paint: on" : "Protect other paint: off");
      var primer = Brush.PrimerShown;
      Light("primer", primer != "");
      Light("decals", Plugin.Cfg.DecalsOnTop.Value);
      Say("decals", Plugin.Cfg.DecalsOnTop.Value ? "Decals: on top of paint" : "Decals: under the paint");
      Say("primer", "Primer: " + (primer == "" ? "off" : primer));
      var painted = Store.InMemory.Count(m => m.Scheme == Game.SchemeId && !m.Empty);
      var mode = Brush.Picking ? " · click the model to pick its colour" : Brush.Filling ? " · click a part to fill it (Shift: the whole unit)" : "";
      if (TextTool.On && !Brush.Picking && !Brush.Filling)
      {
        mode += Fonts.All.Count == 0 ? " · Text: " + TextTool.NoFonts : TextTool.Typing ? " · Text: typing (game keys off)" : " · Text: click the model to stamp";
        if (Fonts.All.Count > 0 && _textMissing > 0)
        {
          mode += $" (not in this font, left blank: {string.Join(" ", _textMissingChars.ToCharArray())})";
        }
        if (TextTool.CutCells > 0)
        {
          mode += TextTool.Zone == TextTool.TextZone.Unit ? " · red letters miss the model and won't paint" : $" · red letters fall outside the zone ({TextTool.ZoneName}) and won't paint";
        }
      }
      if (!_builtAdvanced)
      {
        // Set in Advanced, which Basic has no button for: still on, so the status line says it.
        var still = new List<string>();
        if (!BakeHook.Show)
        {
          still.Add("paint hidden");
        }
        if (Brush.Protect)
        {
          still.Add("Protect on");
        }
        if (primer != "")
        {
          still.Add("primer " + primer);
        }
        if (Brush.Sheen >= 0)
        {
          still.Add("sheen " + Brush.SheenName);
        }
        if (Brush.PainterStyle is { } style)
        {
          still.Add("Painter style " + style.Name);
        }
        if (Brush.Steady > 0)
        {
          still.Add("Steady on");
        }
        if (still.Count > 0)
        {
          mode += " · " + string.Join(", ", still) + " (Mode: Advanced to change)";
        }
      }
      // Painting one Armoury piece alone: said first, where it can't be missed (Andreas, Dec 16).
      var only = Brush.PickedPiece() is { } piece ? $"ONLY {Pieces.NameOf(piece).ToUpperInvariant()} TAKES PAINT (click outside it for the whole unit) · " : "";
      if (Brush.Note != "")
      {
        _styleSaid = Brush.Note;
        _styleSaidUntil = 0;
        Brush.Note = "";
      }
      var said = _styleSaid != "" && Time.unscaledTime < _styleSaidUntil ? _styleSaid + " · " : "";
      if (_styleSaid != "" && _styleSaidUntil == 0)
      {
        _styleSaidUntil = Time.unscaledTime + 4f;
      }
      else if (_styleSaid != "" && Time.unscaledTime >= _styleSaidUntil)
      {
        _styleSaid = "";
        _styleSaidUntil = 0;
      }
      // Outside the scheme edit the brush, eraser, Fill, Clear unit, primer and Undo don't change paint (EditGuard).
      // Buildings (2026-12-20): the game paints them with three flat colours and keeps no paint bake, so the brush
      // has nothing to paint into. Said instead of the keys.
      _status!.text = Game.OnBuilding
        ? $"{said}Freehand paints units only: buildings have no paint layer in the game (yet). Building colours are under Current Structure Styles."
        : Game.Editing
        ? $"{said}{only}{(Brush.Eraser ? "Eraser (X)" : Brush.ColorName + (Brush.Metal ? " (metal)" : ""))} · {Brush.Preset}{mode} · X: eraser · Shift+click: line · Alt+click: pick · F: fill · Ctrl+Z / Ctrl+Y: undo / redo{(painted > 0 ? $" · {painted} painted" : "")}"
        : $"{said}Open Edit scheme to paint: until then the brush, eraser, Fill, Clear unit, primer and Undo leave the paint alone · Pick (Alt+click) and Hide paint work{(painted > 0 ? $" · {painted} painted" : "")}";
      if (PickerOpen)
      {
        RedrawPalette();
        PickerInput();
        _pickPreview!.color = Brush.Color;
        Say("metal", Brush.Metal ? "Metal: on" : "Metal: off");
        Light("metal", Brush.Metal);
      }
      var cursor = Native.CursorInGame();
      var show = Brush.On && Native.GameFocused() && !Over(cursor);
      // The Text tool shows its letters at the cursor instead of the ring.
      TickPreview(show && TextTool.On && !Brush.Picking && !Brush.Filling, cursor);
      show = show && (!TextTool.On || Brush.Picking || Brush.Filling);
      _ring!.gameObject.SetActive(show);
      if (show)
      {
        // The canvas scales by height: screen pixels -> canvas units.
        var k = 1440f / Screen.height;
        _ring.anchoredPosition = (Brush.LazyPoint ?? Native.CursorInGame()) * k;
        _ring.sizeDelta = Vector2.one * (2 * Brush.Size * k);
      }
    }
    catch (Exception e)
    {
      _broken = true;
      Plugin.Logger.LogWarning("Freehand: the brush bar can't be shown (keys still work): " + e);
    }
  }
}
