using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static DoW4Painter.InGame.Ui;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// Building colours in the Painter's own Styles tab (round 2, Dec 20; Andreas: the Studio rows felt out of place, "more
/// natural with the painter menu", and they looked for them under the game's Current Structure Styles). Two sections right
/// below that one while a building is on show, copies of My Palette's section (the game's look, its bindings gone):
/// "Body colours" and "Detail colours: fronts, doors, add-ons", one swatch per colour slot the army's building masks use
/// (BuildingColours.PanelRows), filled with the scheme's own colour for that part or the game's structure colour when
/// stock; a third, "Gold, metal, grey parts, lights", one swatch per group (BuildingGroups, Dec 21). Clicking a swatch opens a small colour box beside the section: Stock, the four building swatches, the scheme's
/// three structure colours and the Any colour sliders (ColourPicker), all saving through SchemeExtras exactly as the
/// Studio rows do. The Studio's Building colours section stays as the fallback while these aren't on screen (the Basic
/// tab, or a game update that moves the sections). Unity thread only.
/// </summary>
internal static class BuildingSection
{
  const string Prefix = "DoW4Building_";
  static readonly string[] Names = { "DoW4Painter_BuildingBody", "DoW4Painter_BuildingDetails", "DoW4Painter_BuildingGroups" };
  static readonly string[] Titles = { "Body colours", "Detail colours: fronts, doors, add-ons", "Gold, metal, grey parts, lights" };

  sealed class Part
  {
    public GameObject? Go;
    public Transform? Grid;
    public GameObject? Template;
    public bool Open = true;
    public int Version = -1;
    public readonly List<Swatch> Swatches = new();
  }

  sealed class Swatch
  {
    public BuildingColours.PanelRow Row = null!;
    public GameObject Go = null!;
    public Image? Main;
    public TMP_Text? Label;
    public Transform? Frame;
    public Transform? Pen;
    public string Shown = "";
  }

  static readonly Part[] Parts = { new(), new(), new() };
  static Transform? _structure;
  static bool _broken;
  // Where the sections went, as last logged (the Styles tab's sections and headers go to the log when it changes).
  static string? _loggedPlace;
  static int _logs;

  /// <summary>The sections are on screen (the Studio's Building colours section stays hidden meanwhile).</summary>
  internal static bool Showing
  {
    get
    {
      foreach (var p in Parts)
      {
        if (p.Go != null && !p.Go.WasCollected && p.Go.activeInHierarchy)
        {
          return true;
        }
      }
      return false;
    }
  }

  /// <summary>Twice a second while the Painter is open (PaletteSection.Tick, with My Palette's section once built).</summary>
  internal static void Tick(GameObject? myPalette)
  {
    if (_broken)
    {
      return;
    }
    try
    {
      Run(myPalette);
      Box.Tick();
    }
    catch (Exception e)
    {
      // Never retried in a loop: the Studio's section takes over.
      _broken = true;
      Plugin.Logger.LogError("Building colours: couldn't add the sections to the Styles tab (the Studio's Building colours section stays): " + e);
      Hide();
    }
  }

  /// <summary>Both sections and the colour box off (a unit on show, the Painter closing).</summary>
  internal static void Hide()
  {
    foreach (var p in Parts)
    {
      if (p.Go != null && !p.Go.WasCollected && p.Go.activeSelf)
      {
        p.Go.SetActive(false);
      }
    }
    Box.Close();
  }

  static void Run(GameObject? myPalette)
  {
    var rows = BuildingColours.PanelRows;
    if (myPalette == null || myPalette.WasCollected || rows.Count == 0 || !BuildingColours.OnShow)
    {
      Hide();
      return;
    }
    var parent = myPalette.transform.parent;
    if (parent == null)
    {
      Hide();
      return;
    }
    var after = StructureSection(parent);
    for (var part = 0; part < Parts.Length; part++)
    {
      var p = Parts[part];
      var mine = rows.Where(r => r.Part == part).ToList();
      if (mine.Count == 0)
      {
        if (p.Go != null && !p.Go.WasCollected && p.Go.activeSelf)
        {
          p.Go.SetActive(false);
        }
        continue;
      }
      if (p.Go == null || p.Go.WasCollected || p.Go.transform.parent == null || p.Go.transform.parent.Pointer != parent.Pointer)
      {
        Build(p, part, myPalette);
      }
      if (p.Go == null)
      {
        continue;
      }
      if (!p.Go.activeSelf)
      {
        p.Go.SetActive(true);
      }
      // Right below the game's structure section (or the section above, for Details).
      if (after != null)
      {
        PlaceAfter(p.Go.transform, after);
      }
      else if (p.Go.transform.GetSiblingIndex() != parent.childCount - 1 && part == 0)
      {
        p.Go.transform.SetAsLastSibling();
      }
      after = p.Go.transform;
      if (p.Version != BuildingColours.RowsVersion)
      {
        Fill(p, mine);
      }
    }
    Refresh();
  }

  /// <summary>Puts <paramref name="t"/> right after <paramref name="before"/> among their siblings.</summary>
  static void PlaceAfter(Transform t, Transform before)
  {
    var i = t.GetSiblingIndex();
    var b = before.GetSiblingIndex();
    if (i == b + 1)
    {
      return;
    }
    t.SetSiblingIndex(i < b ? b : b + 1);
  }

  /// <summary>
  /// The game's Current Structure Styles section among the Styles tab's sections: the one whose header reads as the
  /// slot module's structure header; else the last of the game's sections on screen (where it was in Andreas's
  /// screenshot). Kept while it stays there; the section names and headers go to the log once.
  /// </summary>
  static Transform? StructureSection(Transform parent)
  {
    if (_structure != null && !_structure.WasCollected && _structure.gameObject.activeSelf && _structure.parent != null
      && _structure.parent.Pointer == parent.Pointer)
    {
      return _structure;
    }
    _structure = null;
    var titles = new List<string>();
    try
    {
      var head = Palette.Module?.StructureSlots?.Header;
      if (head != null)
      {
        foreach (var s in new[] { head._title, head._buttonText })
        {
          if (!string.IsNullOrWhiteSpace(s))
          {
            titles.Add(Plain(s));
          }
        }
      }
    }
    catch (Exception)
    {
      // Matched by place below.
    }
    Transform? last = null;
    var seen = new List<string>();
    for (var i = 0; i < parent.childCount; i++)
    {
      var c = parent.GetChild(i);
      if (!c.gameObject.activeSelf || c.name.StartsWith("DoW4Painter") || c.name.StartsWith("DoW4"))
      {
        continue;
      }
      last = c;
      var label = c.Find("SettingsLabel");
      var text = "";
      if (label != null)
      {
        foreach (var t in label.GetComponentsInChildren(Il2CppType.Of<TMP_Text>(), true))
        {
          var tx = Plain(t.Cast<TMP_Text>().text ?? "");
          if (tx != "")
          {
            text = tx;
            break;
          }
        }
      }
      seen.Add($"{c.name} '{text}'");
      if (text != "" && titles.Any(x => string.Equals(x, text, StringComparison.OrdinalIgnoreCase)))
      {
        _structure = c;
      }
    }
    var placed = _structure?.name ?? "last " + last?.name;
    if (placed != _loggedPlace && _logs < 6)
    {
      _loggedPlace = placed;
      _logs++;
      Plugin.Logger.LogInfo($"Building colours: Styles tab sections {string.Join(", ", seen)}; structure header '{string.Join("' / '", titles)}'; "
        + (_structure != null ? $"ours go under {_structure.name}" : last != null ? $"no header match, ours go under the last one ({last.name})" : "ours go last"));
    }
    return _structure ?? last;
  }

  /// <summary>Text without rich text tags, trimmed.</summary>
  static string Plain(string s) => System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "").Trim();

  /// <summary>A copy of My Palette's section (no game logic left in it) without its "+" and saved styles.</summary>
  static void Build(Part p, int part, GameObject myPalette)
  {
    var copy = Object.Instantiate(myPalette, myPalette.transform.parent).Cast<GameObject>();
    copy.name = Names[part];
    var grid = copy.transform.Find("ContentGrid");
    if (grid == null)
    {
      Object.Destroy(copy);
      throw new InvalidOperationException("no ContentGrid in My Palette's section");
    }
    GameObject? template = null;
    for (var i = grid.childCount - 1; i >= 0; i--)
    {
      var c = grid.GetChild(i);
      if (c.name == "DoW4Template")
      {
        template = c.gameObject;
      }
      else
      {
        Object.DestroyImmediate(c.gameObject);
      }
    }
    if (template == null)
    {
      Object.Destroy(copy);
      throw new InvalidOperationException("no swatch template in My Palette's section");
    }
    var header = copy.transform.Find("SettingsLabel");
    if (header != null)
    {
      foreach (var t in header.GetComponentsInChildren(Il2CppType.Of<TMP_Text>(), true))
      {
        var text = t.Cast<TMP_Text>();
        if (!string.IsNullOrWhiteSpace(text.text))
        {
          text.text = Titles[part];
          text.overflowMode = TextOverflowModes.Ellipsis;
        }
      }
      PaletteSection.OnClick(header.gameObject, () =>
      {
        p.Open = !p.Open;
        ShowOpen(p);
        if (!p.Open && Box.OpenPart == part)
        {
          Box.Close();
        }
      });
    }
    p.Go = copy;
    p.Grid = grid;
    p.Template = template;
    p.Version = -1;
    p.Swatches.Clear();
    ShowOpen(p);
    Plugin.Logger.LogInfo($"Building colours: \"{Titles[part]}\" added to the Styles tab");
  }

  static void ShowOpen(Part p)
  {
    if (p.Go == null || p.Grid == null)
    {
      return;
    }
    p.Grid.gameObject.SetActive(p.Open);
    PaletteSection.Deep(p.Go.transform, "UpArrowIcon")?.gameObject.SetActive(p.Open);
    PaletteSection.Deep(p.Go.transform, "DownArrowIcon")?.gameObject.SetActive(!p.Open);
    if (p.Go.transform.parent is { } parent)
    {
      LayoutRebuilder.MarkLayoutForRebuild(parent.Cast<RectTransform>());
    }
  }

  /// <summary>One swatch per colour slot of the part (the army's rows).</summary>
  static void Fill(Part p, List<BuildingColours.PanelRow> rows)
  {
    p.Version = BuildingColours.RowsVersion;
    if (p.Grid == null || p.Template == null)
    {
      return;
    }
    for (var i = p.Grid.childCount - 1; i >= 0; i--)
    {
      var c = p.Grid.GetChild(i);
      if (c.name.StartsWith(Prefix))
      {
        Object.DestroyImmediate(c.gameObject);
      }
    }
    p.Swatches.Clear();
    Box.Close();
    foreach (var row in rows)
    {
      var go = Object.Instantiate(p.Template, p.Grid).Cast<GameObject>();
      go.name = Prefix + row.Mod;
      TMP_Text? label = null;
      foreach (var t in go.GetComponentsInChildren(Il2CppType.Of<TMP_Text>(), true))
      {
        var text = t.Cast<TMP_Text>();
        text.text = row.SlotName;
        label ??= text;
      }
      foreach (var off in new[] { "SelectionFrame", "FocusBrackets", "AdditionalIconFrame" })
      {
        PaletteSection.Deep(go.transform, off)?.gameObject.SetActive(false);
      }
      // One flat colour: no gradient bars.
      foreach (var c in go.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
      {
        var t = c.Cast<Transform>();
        if (t.name == "ImageIconGradient")
        {
          t.gameObject.SetActive(false);
        }
      }
      var s = new Swatch
      {
        Row = row,
        Go = go,
        Main = PaletteSection.Deep(go.transform, "ImageIconMain")?.GetComponent(Il2CppType.Of<Image>())?.Cast<Image>(),
        Label = label,
        Frame = PaletteSection.Deep(go.transform, "SelectionFrame"),
        Pen = PaletteSection.Deep(go.transform, "GenericMenuIconButton"),
      };
      var part = row.Part;
      PaletteSection.OnClick(go, () => Box.Toggle(s.Row, part, go.transform));
      go.SetActive(true);
      p.Swatches.Add(s);
    }
    if (p.Go?.transform.parent is { } parent)
    {
      LayoutRebuilder.MarkLayoutForRebuild(parent.Cast<RectTransform>());
    }
  }

  /// <summary>Each swatch shows the colour the part has now: the scheme's own, or the game's structure colour (stock);
  /// the one whose box is open is framed.</summary>
  static void Refresh()
  {
    var scheme = SchemeExtras.Current;
    var game = BuildingColours.GameColours();
    foreach (var p in Parts)
    {
      if (p.Go == null || p.Go.WasCollected || !p.Go.activeSelf)
      {
        continue;
      }
      foreach (var s in p.Swatches)
      {
        if (s.Go == null || s.Go.WasCollected)
        {
          continue;
        }
        var own = scheme != null ? SchemeExtras.Get(s.Row.Mod, scheme) : null;
        var hex = own ?? s.Row.Stock ?? (game.Length == 3 ? game[s.Row.Slot] : "");
        var text = own != null ? s.Row.SlotName + ": own" : s.Row.SlotName;
        var key = hex + "|" + text;
        if (key != s.Shown)
        {
          s.Shown = key;
          if (s.Main != null && !s.Main.WasCollected && ColorUtility.TryParseHtmlString(hex, out var c))
          {
            s.Main.color = c;
          }
          if (s.Label != null && !s.Label.WasCollected)
          {
            s.Label.text = text;
          }
        }
        var picked = Box.Mod == s.Row.Mod;
        if (s.Frame != null && !s.Frame.WasCollected && s.Frame.gameObject.activeSelf != picked)
        {
          s.Frame.gameObject.SetActive(picked);
          if (s.Pen != null && !s.Pen.WasCollected)
          {
            s.Pen.gameObject.SetActive(false);
          }
        }
      }
    }
  }

  /// <summary>
  /// The colour box beside the sections: the row's name, Stock, the four building swatches and Any colour, then the
  /// scheme's own three structure colours, the Any colour sliders (open) and a line saying what the part has now. One box,
  /// remade for each swatch clicked; the same swatch again or X closes it.
  /// </summary>
  static class Box
  {
    static GameObject? _root;
    static RectTransform? _panel, _body;
    static BuildingColours.PanelRow? _row;
    static int _part = -1;
    static ColourPicker? _picker;
    static TextMeshProUGUI? _title, _status, _stock;
    static readonly List<(int Pick, Image Img, Outline? Frame)> Swatches = new();
    static GameObject? _schemeLine;
    // The four building swatches, then the scheme's three structure colours (filled in Tick).
    static readonly string[] Picks = BuildingColours.Swatches.Concat(new[] { "", "", "" }).ToArray();

    internal static bool Open => _root != null && !_root.WasCollected && _root.activeSelf && _row != null;

    internal static string? Mod => Open ? _row!.Mod : null;

    internal static int OpenPart => Open ? _part : -1;

    internal static void Toggle(BuildingColours.PanelRow row, int part, Transform swatch)
    {
      if (Open && _row!.Mod == row.Mod)
      {
        Close();
        return;
      }
      Show(row, part, swatch);
    }

    internal static void Close()
    {
      _row = null;
      _part = -1;
      if (_root != null && !_root.WasCollected && _root.activeSelf)
      {
        _root.SetActive(false);
      }
    }

    static void Show(BuildingColours.PanelRow row, int part, Transform swatch)
    {
      if (_root == null || _root.WasCollected)
      {
        BuildRoot();
      }
      _row = row;
      _part = part;
      Fill(row);
      _root!.SetActive(true);
      Place(swatch);
      Tick();
    }

    static void BuildRoot()
    {
      Font ??= GameFont();
      _root = new GameObject("DoW4Painter_BuildingColours");
      Object.DontDestroyOnLoad(_root);
      var canvas = Add<Canvas>(_root);
      canvas.renderMode = RenderMode.ScreenSpaceOverlay;
      canvas.sortingOrder = 4995;
      var scaler = Add<CanvasScaler>(_root);
      scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
      scaler.referenceResolution = new Vector2(1920, 1080);
      scaler.matchWidthOrHeight = 1f;
      Add<GraphicRaycaster>(_root);
      _panel = Node("Panel", _root.transform);
      _panel.anchorMin = Vector2.zero;
      _panel.anchorMax = Vector2.zero;
      _panel.pivot = new Vector2(0, 1);
      _panel.sizeDelta = new Vector2(380, 0);
      Add<Image>(_panel.gameObject).color = PanelColor;
      Frame(_panel.gameObject, FrameColor);
      var v = Add<VerticalLayoutGroup>(_panel.gameObject);
      v.padding = new RectOffset(10, 10, 8, 10);
      v.spacing = 6;
      v.childControlWidth = true;
      v.childControlHeight = true;
      v.childForceExpandWidth = true;
      v.childForceExpandHeight = false;
      Add<ContentSizeFitter>(_panel.gameObject).verticalFit = ContentSizeFitter.FitMode.PreferredSize;
      var head = Row(_panel, 24);
      _title = Label(head, "", 15, Gold);
      _title.fontStyle = FontStyles.UpperCase | FontStyles.Bold;
      Flex(_title.gameObject, true);
      Btn(head, "X", Close, 28, Look.Link);
      _body = Column(_panel, "Body");
      _root.SetActive(false);
    }

    /// <summary>The box's rows for one building colour row (as the Studio's row: Stock, swatches, Any colour, Scheme).</summary>
    static void Fill(BuildingColours.PanelRow row)
    {
      for (var i = _body!.childCount - 1; i >= 0; i--)
      {
        Object.Destroy(_body.GetChild(i).gameObject);
      }
      Swatches.Clear();
      _title!.text = row.Long;
      var mod = row.Mod;
      var fixedCount = BuildingColours.Swatches.Length;
      var line = Row(_body, 26);
      _stock = Btn(line, "Stock", () => SchemeExtras.Pick(mod, null), 70, Look.Normal).label;
      var schemeLine = Row(_body, 26);
      _schemeLine = schemeLine.gameObject;
      var schemeLabel = Label(schemeLine, "Scheme", 12, Muted, TextAlignmentOptions.MidlineRight);
      schemeLabel.margin = new Vector4(0, 0, 4, 0);
      Width(schemeLabel.gameObject, 70);
      for (var i = 0; i < Picks.Length; i++)
      {
        var pick = i;
        var (img, _) = Btn(i < fixedCount ? line : schemeLine, "", () =>
        {
          if (Picks[pick] != "")
          {
            SchemeExtras.Pick(mod, Picks[pick]);
          }
        }, 30, Look.Normal);
        img.color = ColorUtility.TryParseHtmlString(Picks[i], out var col) ? col : ButtonColor;
        Swatches.Add((i, img, img.gameObject.GetComponent<Outline>()));
      }
      _picker = new ColourPicker(_body, line, mod, row.Long, Picks);
      _picker.OpenPicker();
      _status = Label(_body, "", 12, Muted);
      _status.enableWordWrapping = true;
      Height(_status.gameObject, 32);
    }

    /// <summary>Right of the clicked swatch's section, level with the swatch, kept on screen.</summary>
    static void Place(Transform swatch)
    {
      if (_panel == null)
      {
        return;
      }
      var k = 1080f / Mathf.Max(1, Screen.height);
      var x = 900f;
      var y = 700f;
      try
      {
        var canvas = swatch.GetComponentInParent(Il2CppType.Of<Canvas>())?.Cast<Canvas>()?.rootCanvas;
        var cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
        // The section's right edge (the Styles column), the swatch's top.
        var section = swatch.parent?.parent ?? swatch;
        section.Cast<RectTransform>().GetWorldCorners(corners);
        var right = RectTransformUtility.WorldToScreenPoint(cam, corners[2]).x;
        swatch.Cast<RectTransform>().GetWorldCorners(corners);
        var top = RectTransformUtility.WorldToScreenPoint(cam, corners[1]).y;
        x = (right + 16) * k;
        y = top * k;
      }
      catch (Exception)
      {
        // The default place.
      }
      var width = Screen.width * k;
      x = Mathf.Clamp(x, 0, Mathf.Max(0, width - 390));
      y = Mathf.Clamp(y, 260, 1070);
      _panel.anchoredPosition = new Vector2(x, y);
    }

    /// <summary>Twice a second while open: the scheme's colours in place, the picked swatch framed, the status line.</summary>
    internal static void Tick()
    {
      if (!Open)
      {
        return;
      }
      if (ModUi.Hidden || PopUps.Open || !BuildingColours.OnShow)
      {
        Close();
        return;
      }
      var row = _row!;
      var scheme = SchemeExtras.Current;
      var now = scheme != null ? SchemeExtras.Get(row.Mod, scheme) : null;
      var game = BuildingColours.GameColours();
      var fixedCount = BuildingColours.Swatches.Length;
      for (var i = 0; i < 3; i++)
      {
        Picks[fixedCount + i] = game.Length == 3 ? game[i] : "";
      }
      if (_schemeLine != null && !_schemeLine.WasCollected && _schemeLine.activeSelf != (game.Length == 3))
      {
        _schemeLine.SetActive(game.Length == 3);
      }
      foreach (var (pick, img, frame) in Swatches)
      {
        if (img == null || img.WasCollected)
        {
          continue;
        }
        var hex = Picks[pick];
        if (pick >= fixedCount && ColorUtility.TryParseHtmlString(hex, out var c))
        {
          img.color = c;
        }
        if (frame != null && !frame.WasCollected)
        {
          var picked = now != null && hex != "" && string.Equals(now, hex, StringComparison.OrdinalIgnoreCase);
          frame.effectColor = picked ? Gold : LineColor;
          frame.effectDistance = picked ? new Vector2(3, -3) : new Vector2(1, -1);
        }
      }
      if (_stock != null && !_stock.WasCollected)
      {
        _stock.color = scheme != null && now == null ? Gold : TextColor;
      }
      _picker?.Refresh(now);
      if (_status != null && !_status.WasCollected)
      {
        _status.text = scheme == null ? "Pick or save one of your own schemes to colour its buildings."
          : now != null ? $"{now.ToUpperInvariant()} for this scheme, in the Painter and single-player battles."
          : row.Slot < 0 ? "Stock: as the game draws it. Saved with the scheme and its code."
          : "Stock: the game's structure colour. Saved with the scheme and its code.";
        _status.color = scheme == null ? Gold : Muted;
      }
    }
  }
}
