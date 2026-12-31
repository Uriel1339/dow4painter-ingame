using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// The mod's Unity UI pieces in the Painter's look (dark panel, gold frame and accents, the game's font): shared by the
/// DoW4Painter.com panel (NativePanel) and the Studio panel. Unity thread only.
/// </summary>
internal static class Ui
{
  internal static readonly Color PanelColor = new(0.045f, 0.047f, 0.055f, 0.97f);
  internal static readonly Color FrameColor = new(0.55f, 0.45f, 0.25f, 0.8f);
  internal static readonly Color ButtonColor = new(0.12f, 0.12f, 0.13f, 1f);
  internal static readonly Color LineColor = new(0.55f, 0.45f, 0.25f, 0.35f);
  internal static readonly Color FieldColor = new(0.02f, 0.02f, 0.025f, 1f);
  internal static readonly Color CardColor = new(0.085f, 0.085f, 0.095f, 1f);
  internal static readonly Color TextColor = new(0.92f, 0.9f, 0.85f, 1f);
  internal static readonly Color Muted = new(0.6f, 0.58f, 0.54f, 1f);
  internal static readonly Color Gold = new(0.87f, 0.71f, 0.36f, 1f);
  internal static readonly Color Dark = new(0.06f, 0.05f, 0.03f, 1f);
  internal static readonly Color Bad = new(0.95f, 0.45f, 0.4f, 1f);
  internal static readonly Color Clear = new(0, 0, 0, 0);

  internal enum Look { Normal, Primary, Tab, Link }

  /// <summary>The game's font, found once a panel is built.</summary>
  internal static TMP_FontAsset? Font;


  /// <summary>The font of the Painter's tabs (our own tab is a copy of one), else any label's.</summary>
  internal static TMP_FontAsset? GameFont()
  {
    var tab = GameObject.Find("DoW4PainterTab");
    var label = tab == null ? null : tab.GetComponentInChildren(Il2CppType.Of<TMP_Text>(), true)?.Cast<TMP_Text>();
    if (label != null && label.font is { } own && !own.name.StartsWith("Liberation", StringComparison.Ordinal))
    {
      return own;
    }
    return MostUsedFont();
  }

  /// <summary>The font most labels on screen have. Not TextMesh Pro's stock font (Liberation Sans), which a label without a font of its
  /// own gets: the first label found was sometimes one of those (Dec 31), and the panels came up in it. Null while there are only
  /// those: asked again later.</summary>
  internal static TMP_FontAsset? MostUsedFont()
  {
    var seen = new Dictionary<IntPtr, (TMP_FontAsset Font, int Count)>();
    foreach (var obj in Object.FindObjectsByType(Il2CppType.Of<TMP_Text>(), FindObjectsSortMode.None))
    {
      var t = obj.Cast<TMP_Text>();
      if (t.isActiveAndEnabled && t.font is { } f && !f.name.StartsWith("Liberation", StringComparison.Ordinal))
      {
        seen[f.Pointer] = (f, seen.TryGetValue(f.Pointer, out var had) ? had.Count + 1 : 1);
      }
    }
    return seen.Count == 0 ? null : seen.Values.OrderByDescending(x => x.Count).First().Font;
  }

  /// <summary>The panels' height in their own units: 1080 at menu size 100 %, more when the player wants them smaller
  /// (DblArchangel, Dec 27, a 49" screen: "make the menus smaller typeface, I dont see the whole menu text").</summary>
  internal static float Tall => 1080f / (Mathf.Clamp(Plugin.Cfg.MenuSize.Value, 60, 100) / 100f);

  static readonly List<CanvasScaler> Scalers = new();

  /// <summary>A panel's scaler: Tall units high in any window, at the player's menu size.</summary>
  internal static void Scaler(GameObject root)
  {
    var s = Add<CanvasScaler>(root);
    s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
    s.matchWidthOrHeight = 1f;
    s.referenceResolution = new Vector2(1920, Tall);
    Scalers.RemoveAll(x => x == null || x.WasCollected);
    Scalers.Add(s);
  }

  /// <summary>The menu size changed: every panel takes it at once.</summary>
  internal static void Resize()
  {
    foreach (var s in Scalers)
    {
      if (s != null && !s.WasCollected)
      {
        s.referenceResolution = new Vector2(1920, Tall);
      }
    }
  }

  /// <summary>One line of text that gets smaller when it doesn't fit, before anything is cut off. With a size: its size
  /// when it does fit.</summary>
  internal static void Fit(TMP_Text t, float size = 0)
  {
    if (size > 0)
    {
      t.fontSize = size;
    }
    t.fontSizeMax = t.fontSize;
    t.fontSizeMin = Mathf.Min(t.fontSize, 8f);
    t.enableAutoSizing = true;
    t.enableWordWrapping = false;
    t.overflowMode = TextOverflowModes.Ellipsis;
  }

  internal static T Add<T>(GameObject go) where T : Component => go.AddComponent(Il2CppType.Of<T>()).Cast<T>();

  internal static RectTransform Node(string name, Transform parent)
  {
    var go = new GameObject(name);
    go.transform.SetParent(parent, false);
    return Add<RectTransform>(go);
  }

  internal static RectTransform Row(RectTransform parent, float height)
  {
    var r = Node("Row", parent);
    var h = Add<HorizontalLayoutGroup>(r.gameObject);
    h.spacing = 8;
    h.childControlWidth = true;
    h.childControlHeight = true;
    h.childForceExpandWidth = false;
    h.childForceExpandHeight = true;
    Height(r.gameObject, height);
    return r;
  }

  internal static RectTransform Column(RectTransform parent, string name)
  {
    var c = Node(name, parent);
    var v = Add<VerticalLayoutGroup>(c.gameObject);
    v.spacing = 6;
    v.childControlWidth = true;
    v.childControlHeight = true;
    v.childForceExpandWidth = true;
    v.childForceExpandHeight = false;
    return c;
  }

  internal static void Spacer(RectTransform parent, bool tall = false)
  {
    var s = Node("Space", parent);
    if (tall)
    {
      Flex(s.gameObject);
    }
    else
    {
      Flex(s.gameObject, true);
    }
  }

  /// <summary>A thin gold rule across the panel.</summary>
  internal static void Line(RectTransform parent)
  {
    var l = Node("Line", parent);
    Add<Image>(l.gameObject).color = LineColor;
    Height(l.gameObject, 1);
  }

  /// <summary>A one-pixel border around a graphic.</summary>
  internal static void Frame(GameObject go, Color color)
  {
    var o = Add<Outline>(go);
    o.effectColor = color;
    o.effectDistance = new Vector2(1, -1);
  }

  internal static TextMeshProUGUI Label(RectTransform parent, string text, float size, Color color, TextAlignmentOptions align = TextAlignmentOptions.MidlineLeft)
  {
    var r = Node("Text", parent);
    var t = Add<TextMeshProUGUI>(r.gameObject);
    if (Font != null)
    {
      t.font = Font;
    }
    t.fontSize = size;
    t.color = color;
    t.alignment = align;
    t.enableWordWrapping = false;
    t.overflowMode = TextOverflowModes.Ellipsis;
    t.raycastTarget = false;
    t.text = text;
    return t;
  }

  internal static TextMeshProUGUI Caption(RectTransform parent, string text)
  {
    var t = Label(parent, text, 14, Muted);
    t.fontStyle = FontStyles.UpperCase;
    Height(t.gameObject, 17);
    return t;
  }

  internal static (Image img, TextMeshProUGUI label) Btn(RectTransform parent, string text, Action click, float width, Look look)
  {
    var r = Node("Button", parent);
    var img = Add<Image>(r.gameObject);
    img.color = look switch { Look.Primary => Gold, Look.Normal => ButtonColor, _ => Clear };
    if (look == Look.Normal)
    {
      Frame(r.gameObject, LineColor);
    }
    var b = Add<Button>(r.gameObject);
    b.targetGraphic = img;
    Hover(b);
    b.onClick.AddListener((UnityEngine.Events.UnityAction)click);
    var label = Label(r, text, look == Look.Primary ? 18 : 15, look switch { Look.Primary => Dark, Look.Link => Muted, _ => TextColor }, TextAlignmentOptions.Center);
    label.fontStyle = look == Look.Link ? FontStyles.Normal : FontStyles.UpperCase | (look == Look.Primary ? FontStyles.Bold : FontStyles.Normal);
    // Side padding only: the game's text hides a whole line that doesn't fit its box (the tabs were invisible).
    label.rectTransform.anchorMin = Vector2.zero;
    label.rectTransform.anchorMax = Vector2.one;
    label.rectTransform.offsetMin = new Vector2(6, 0);
    label.rectTransform.offsetMax = new Vector2(-6, 0);
    Fit(label);
    if (width > 0)
    {
      Width(r.gameObject, width);
    }
    else
    {
      Flex(r.gameObject, true);
    }
    return (img, label);
  }

  /// <summary>A tab: capitals, with a gold bar under it when active.</summary>
  internal static (Image bar, TextMeshProUGUI label) TabBtn(RectTransform parent, string text, Action click)
  {
    var (_, label) = Btn(parent, text, click, text.Length * 11 + 30, Look.Tab);
    Fit(label, 17);
    var bar = Node("Underline", label.transform.parent);
    bar.anchorMin = new Vector2(0, 0);
    bar.anchorMax = new Vector2(1, 0);
    bar.pivot = new Vector2(0.5f, 0);
    bar.offsetMin = new Vector2(6, 0);
    bar.offsetMax = new Vector2(-6, 2);
    var img = Add<Image>(bar.gameObject);
    img.color = Clear;
    img.raycastTarget = false;
    return (img, label);
  }

  /// <summary>A checkbox: a small framed box that fills gold when ticked, and its label. Returns the fill.</summary>
  internal static Image Check(RectTransform parent, string text, Action click)
  {
    var r = Node("Check", parent);
    var hit = Add<Image>(r.gameObject);
    hit.color = Clear;
    var b = Add<Button>(r.gameObject);
    b.targetGraphic = hit;
    b.onClick.AddListener((UnityEngine.Events.UnityAction)click);
    Flex(r.gameObject, true);
    var box = Node("Box", r);
    box.anchorMin = new Vector2(0, 0.5f);
    box.anchorMax = new Vector2(0, 0.5f);
    box.pivot = new Vector2(0, 0.5f);
    box.sizeDelta = new Vector2(18, 18);
    box.anchoredPosition = new Vector2(4, 0);
    var boxImg = Add<Image>(box.gameObject);
    boxImg.color = FieldColor;
    boxImg.raycastTarget = false;
    Frame(box.gameObject, Gold);
    var fill = Node("Fill", box);
    Stretch(fill, 4);
    var fillImg = Add<Image>(fill.gameObject);
    fillImg.color = Clear;
    fillImg.raycastTarget = false;
    var label = Label(r, text, 15, TextColor);
    label.rectTransform.anchorMin = Vector2.zero;
    label.rectTransform.anchorMax = Vector2.one;
    label.rectTransform.offsetMin = new Vector2(30, 0);
    label.rectTransform.offsetMax = Vector2.zero;
    return fillImg;
  }

  internal static void Hover(Button b)
  {
    var c = b.colors;
    c.normalColor = Color.white;
    c.highlightedColor = new Color(1.8f, 1.6f, 1.25f, 1f);
    c.pressedColor = new Color(0.8f, 0.7f, 0.5f, 1f);
    c.selectedColor = Color.white;
    c.colorMultiplier = 1f;
    b.colors = c;
  }

  internal static TMP_InputField Field(RectTransform parent, string placeholder, int limit)
  {
    // Configured while inactive, so the field never runs without its text parts.
    var go = new GameObject("Field");
    go.SetActive(false);
    go.transform.SetParent(parent, false);
    var box = Add<RectTransform>(go);
    var bg = Add<Image>(go);
    bg.color = FieldColor;
    Frame(go, LineColor);
    var area = Node("Text Area", box);
    area.anchorMin = Vector2.zero;
    area.anchorMax = Vector2.one;
    area.offsetMin = new Vector2(8, 1);
    area.offsetMax = new Vector2(-8, -1);
    Add<RectMask2D>(area.gameObject);
    var hint = Label(area, placeholder, 15, Muted);
    hint.fontStyle = FontStyles.Italic;
    Stretch(hint.rectTransform, 0);
    var text = Label(area, "", 16, TextColor);
    text.overflowMode = TextOverflowModes.Overflow;
    Stretch(text.rectTransform, 0);
    var input = Add<TMP_InputField>(go);
    input.textViewport = area;
    input.textComponent = text;
    input.placeholder = hint;
    input.targetGraphic = bg;
    input.characterLimit = limit;
    Height(go, 32);
    Flex(go, true);
    go.SetActive(true);
    return input;
  }

  internal static void Stretch(RectTransform rt, float pad)
  {
    rt.anchorMin = Vector2.zero;
    rt.anchorMax = Vector2.one;
    rt.offsetMin = new Vector2(pad, pad);
    rt.offsetMax = new Vector2(-pad, -pad);
  }

  /// <summary>A line of text along a card's bottom: <paramref name="y"/> above the bottom edge.</summary>
  internal static void Bottom(RectTransform rt, float y, float height)
  {
    rt.anchorMin = new Vector2(0, 0);
    rt.anchorMax = new Vector2(1, 0);
    rt.pivot = new Vector2(0.5f, 0);
    rt.offsetMin = new Vector2(8, y);
    rt.offsetMax = new Vector2(-8, y + height);
  }

  internal static LayoutElement Layout(GameObject go)
  {
    var found = go.GetComponent(Il2CppType.Of<LayoutElement>());
    return found != null ? found.Cast<LayoutElement>() : Add<LayoutElement>(go);
  }

  /// <summary>A fixed height. Flexible height 0 matters: a row's layout group would otherwise claim spare height
  /// (childForceExpand makes it flexible), which stretched every row into a tall button.</summary>
  internal static void Height(GameObject go, float h)
  {
    var l = Layout(go);
    l.preferredHeight = h;
    l.minHeight = h;
    l.flexibleHeight = 0;
  }

  internal static void Width(GameObject go, float w)
  {
    var l = Layout(go);
    l.preferredWidth = w;
    l.minWidth = w;
    l.flexibleWidth = 0;
  }

  /// <summary>A 0-to-1 slider (a bar with a gold fill and handle); <paramref name="changed"/> runs when the player drags it.</summary>
  internal static Slider Slide(RectTransform parent, Action<float> changed)
  {
    var root = Node("Slider", parent);
    Flex(root.gameObject, true);
    Add<Image>(root.gameObject).color = ButtonColor;
    var fillArea = Node("Fill Area", root);
    Stretch(fillArea, 3);
    var fill = Node("Fill", fillArea);
    fill.anchorMin = Vector2.zero;
    fill.anchorMax = new Vector2(0, 1);
    fill.offsetMin = Vector2.zero;
    fill.offsetMax = Vector2.zero;
    Add<Image>(fill.gameObject).color = new Color(Gold.r, Gold.g, Gold.b, 0.45f);
    var handleArea = Node("Handle Area", root);
    Stretch(handleArea, 0);
    handleArea.offsetMin = new Vector2(5, 0);
    handleArea.offsetMax = new Vector2(-5, 0);
    var handle = Node("Handle", handleArea);
    handle.sizeDelta = new Vector2(10, 0);
    var knob = Add<Image>(handle.gameObject);
    knob.color = Gold;
    var s = Add<Slider>(root.gameObject);
    s.fillRect = fill;
    s.handleRect = handle;
    s.targetGraphic = knob;
    s.direction = Slider.Direction.LeftToRight;
    s.minValue = 0;
    s.maxValue = 1;
    s.onValueChanged.AddListener((UnityEngine.Events.UnityAction<float>)changed);
    return s;
  }

  internal static void Flex(GameObject go, bool wide = false)
  {
    var l = Layout(go);
    if (wide)
    {
      l.flexibleWidth = 1;
    }
    else
    {
      l.flexibleHeight = 1;
    }
  }
}
