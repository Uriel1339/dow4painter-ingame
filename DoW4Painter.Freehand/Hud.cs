using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>
/// The brush bar at the bottom middle of the Painter (Unity UI; the game's IMGUI is stripped) and the colour picker
/// above it, plus a ring at the cursor showing the brush size. Rows: brush on/off, colour, recent colours, eyedropper,
/// eraser, undo | techniques | size, edge, opacity, flow, part limit, protect, plastic primer | status. The picker: a
/// saturation/value square and a hue strip (any colour), metal on/off, and the Painter's own colour list (its colours
/// and the Citadel colours the painter mod adds), with names on hover. Unity thread only.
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

  /// <summary>Any window shape (Andreas plays from a phone at times: 1080 x 2248): the canvas is 1440 units high, so
  /// its width follows the aspect. On a wide screen the bar sits between the Painter's menus and the Studio panel;
  /// on a narrow one it is centred and scaled down to fit.</summary>
  static void Place()
  {
    var width = Screen.width * 1440f / Math.Max(1, Screen.height);
    var scale = Math.Min(1f, (width - 20) / W);
    var x = width >= 2300 ? 78f : 0f;
    _bar!.localScale = new Vector3(scale, scale, 1);
    _bar.anchoredPosition = new Vector2(x, 96);
    _tab!.localScale = _bar.localScale;
    _tab.anchoredPosition = _bar.anchoredPosition;
    _picker!.localScale = new Vector3(scale, scale, 1);
    // Wide screens: the picker opens on the left, over the Painter's own menus, so it doesn't cover the unit (seen
    // covering the legs at 2560 x 1440); narrow ones keep it above the bar.
    var left = width >= 2 * W + 60;
    _picker.anchoredPosition = left
      ? new Vector2(-width / 2 + 20 + W / 2, 96 + (_barHeight + 6) * scale)
      : new Vector2(x, 96 + (_barHeight + 6) * scale);
    if (_paints != null)
    {
      _paints.localScale = _picker.localScale;
      _paints.anchoredPosition = _picker.anchoredPosition;
    }
  }

  static readonly Color Panel = new(0.045f, 0.047f, 0.055f, 0.94f);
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
    if (Plugin.Cfg.Folded.Value)
    {
      return _tab != null && RectTransformUtility.RectangleContainsScreenPoint(_tab, at, null);
    }
    return RectTransformUtility.RectangleContainsScreenPoint(_bar, at, null)
      || (_picker != null && _picker.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(_picker, at, null))
      || (_paints != null && _paints.gameObject.activeSelf && RectTransformUtility.RectangleContainsScreenPoint(_paints, at, null));
  }

  internal static bool PickerOpen => _picker != null && !_picker.WasCollected && _picker.gameObject.activeSelf;

  static T Add<T>(GameObject go) where T : Component => go.AddComponent(Il2CppType.Of<T>()).Cast<T>();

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

    // The bar: between the Painter's left menus and the Studio panel, above the unit selector.
    const float height = Gap * 7 + Row * 5 + 28;
    _bar = Box("Bar", _root.transform, 0, 0, W, height);
    _bar.anchorMin = _bar.anchorMax = new Vector2(0.5f, 0);
    _bar.pivot = new Vector2(0.5f, 0);
    _barHeight = height;
    Add<Image>(_bar.gameObject).color = Panel;

    // The fold button above the bar's right corner, and the tab that stands in for the folded bar.
    Btn(_bar, "fold", W - 40, -34, 40, "–", () => Fold(true), 30);
    _tab = Btn(_root.transform, "tab", 0, 0, 220, "Freehand brush +", () => Fold(false), 36).rectTransform;
    _tab.anchorMin = _tab.anchorMax = new Vector2(0.5f, 0);
    _tab.pivot = new Vector2(0.5f, 0);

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
    // Pick, Eraser, Fill, Undo, Redo share what is left of the row (their keys are on the status line).
    var bw = (W - x - Gap - 4 * 4) / 5;
    Btn(_bar, "pick", x, y, bw, "Pick", () => { Brush.Picking = !Brush.Picking; Brush.Filling = false; });
    x += bw + 4;
    Btn(_bar, "eraser", x, y, bw, "Eraser (X)", () => Brush.Eraser = !Brush.Eraser);
    x += bw + 4;
    Btn(_bar, "fill", x, y, bw, "Fill", () => { Brush.Filling = !Brush.Filling; Brush.Picking = false; });
    x += bw + 4;
    Btn(_bar, "undo", x, y, bw, "Undo", () => Brush.Undo());
    x += bw + 4;
    Btn(_bar, "redo", x, y, bw, "Redo", () => Brush.Redo());

    // The rows below share their width by label length, so every label has room for its words.
    void Share(params (string Key, string Text, Action Click)[] items)
    {
      var room = W - 2 * Gap - 4 * (items.Length - 1);
      var weight = items.Sum(i => Math.Max(5, i.Text.Length) + 3);
      x = Gap;
      foreach (var (key, text, click) in items)
      {
        var w = room * (Math.Max(5, text.Length) + 3) / weight;
        Btn(_bar!, key, x, y, w, text, click);
        x += w + 4;
      }
    }

    // Row 2: techniques.
    y += Row + Gap;
    Share(Brush.Presets.Where(p => !Brush.Varnishes.Contains(p.Name) && p.Name is not ("Chipping" or "Dust"))
      .Select(p => p.Name).Select(name => ("preset " + name, name, (Action)(() => Brush.UsePreset(name)))).ToArray());

    // Row 3: varnish and weathering, then what the paint is: metal, sheen, or a Painter style.
    y += Row + Gap;
    Share(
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
    void Setting(string key, Action down, Action up)
    {
      var l = Box("Setting " + key, _bar!, x, y, lw, Row);
      Labels[key] = Text(l, key, 15);
      x += lw;
      Btn(_bar!, key + "-", x, y, 32, "-", down);
      x += 32 + 2;
      Btn(_bar!, key + "+", x, y, 32, "+", up);
      x += 32 + Gap;
    }
    Setting("size", () => Brush.Size = MathF.Max(1f, Brush.Size / 1.25f), () => Brush.Size = MathF.Min(400f, Brush.Size * 1.25f));
    Setting("edge", () => Brush.Hardness = MathF.Max(0f, MathF.Round(Brush.Hardness - 0.1f, 2)), () => Brush.Hardness = MathF.Min(1f, MathF.Round(Brush.Hardness + 0.1f, 2)));
    Setting("opacity", () => Brush.Opacity = MathF.Max(0.05f, MathF.Round(Brush.Opacity - 0.1f, 2)), () => Brush.Opacity = MathF.Min(1f, MathF.Round(Brush.Opacity + 0.1f, 2)));
    Setting("flow", () => Brush.Flow = MathF.Max(0.05f, MathF.Round(Brush.Flow - 0.1f, 2)), () => Brush.Flow = MathF.Min(1f, MathF.Round(Brush.Flow + 0.1f, 2)));

    // Row 5: where the paint may go, the primer, decals over or under the paint, the stabiliser, symmetry, paints used.
    y += Row + Gap;
    Share(
      ("part", "Stay in part: on", () => Brush.StayInPart = !Brush.StayInPart),
      ("protect", "Protect other paint: off", () => Brush.Protect = !Brush.Protect),
      ("primer", "Primer: zenithal", () => Brush.NextPrimer()),
      // Decals over the paint, or under it to paint over or around them (Andreas, Dec 10).
      ("decals", "Decals: on top of paint", () =>
      {
        Plugin.Cfg.DecalsOnTop.Value = !Plugin.Cfg.DecalsOnTop.Value;
        Game.Rebake();
      }),
      ("steady", "Steady (L)", () => Brush.Steady = Brush.Steady > 0 ? 0 : Brush.SteadyOn),
      ("mirror", "Mirror (M)", () => Brush.Mirror = !Brush.Mirror),
      ("paints", "Paints", () => TogglePaints()));

    // Row 6: status.
    y += Row + Gap;
    _status = Text(Box("Status", _bar, Gap, y, W - 2 * Gap, 24), "", 14, TextAlignmentOptions.MidlineLeft);

    BuildPicker(height);
    BuildPaints();

    _ring = Box("Ring", _root.transform, 0, 0, 10, 10);
    _ring.anchorMin = _ring.anchorMax = Vector2.zero;
    _ring.pivot = new Vector2(0.5f, 0.5f);
    var ringImg = Add<RawImage>(_ring.gameObject);
    ringImg.texture = RingTexture();
    ringImg.raycastTarget = false;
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
    _svTex = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
    Keep.Asset(_svTex);
    _svImg.texture = _svTex;
    _hueStrip = Box("Hue", _picker, 274, 10, 28, 256);
    var hue = new Texture2D(1, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
    var hp = new Color32[128];
    for (var i = 0; i < 128; i++)
    {
      hp[i] = UnityEngine.Color.HSVToRGB(i / 127f, 1, 1);
    }
    hue.SetPixels32((Il2CppStructArray<Color32>)hp);
    hue.Apply(false, false);
    Keep.Asset(hue);
    Add<RawImage>(_hueStrip.gameObject).texture = hue;
    var prev = Box("Preview", _picker, 312, 10, 116, 60);
    _pickPreview = Add<Image>(prev.gameObject);
    Btn(_picker, "metal", 312, 78, 116, "Metal: off", () => Brush.Metal = !Brush.Metal, 36);
    Btn(_picker, "close", 312, 230, 116, "Close", () => TogglePicker(), 36);
    _palette = Box("Palette", _picker, 440, 10, 528, 264);
    Add<RawImage>(_palette.gameObject).texture = null;
    _pickName = Text(Box("Name", _picker, 440, 276, 528, 20), "The Painter's colours: click one. Left: any colour.", 14, TextAlignmentOptions.MidlineLeft);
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
      for (var i = 0; i < hits.Count && i < 4; i++)
      {
        for (var t = hits[i].gameObject?.transform; t != null; t = t.parent)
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
      _root!.SetActive(true);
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
      _status!.text = $"{said}{(Brush.Eraser ? "Eraser (X)" : Brush.ColorName + (Brush.Metal ? " (metal)" : ""))} · {Brush.Preset}{mode} · X: eraser · Shift+click: line · Alt+click: pick · F: fill · Ctrl+Z / Ctrl+Y: undo / redo{(painted > 0 ? $" · {painted} painted" : "")}";
      if (PickerOpen)
      {
        RedrawPalette();
        PickerInput();
        _pickPreview!.color = Brush.Color;
        Say("metal", Brush.Metal ? "Metal: on" : "Metal: off");
        Light("metal", Brush.Metal);
      }
      var show = Brush.On && Native.GameFocused() && !Over(Native.CursorInGame());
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
