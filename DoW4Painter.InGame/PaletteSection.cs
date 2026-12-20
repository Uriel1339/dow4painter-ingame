using System.Globalization;
using System.Text.Json;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// "My Palette" in the Advanced painter's Styles tab, right above Custom Styles: a copy of the game's own Custom Styles
/// section (same header, swatches and "+"), with the game's bindings removed. It shows the saved styles; clicking one
/// paints the selected parts with it (it joins Custom Styles), dragging a style from any style section onto it saves
/// that style, dragging one of its swatches onto Custom Styles adds it there, "+" saves the selected style, and
/// right-clicking one renames it (an empty name removes it).
/// Above it, the Community Palette (Andreas, Dec 8): a copy of My Palette's section with the ready-made styles from
/// dow4painter.com (Community); clicking one adds it to Custom Styles and paints the selected parts. Between the two,
/// the Citadel Palette (Andreas, Dec 8, "a tab with Citadel palettes"): one style per Citadel paint, folded until opened.
/// </summary>
internal static class PaletteSection
{
  const string SectionName = "DoW4Painter_MyPalette";
  const string SwatchPrefix = "DoW4Palette_";

  /// <summary>A section of styles above My Palette (a copy of its section, without the "+" unless it has Add).</summary>
  sealed class Extra
  {
    public string Name = "";
    public string Title = "";
    public string Prefix = "";
    public bool Open;
    public Func<bool> Enabled = () => true;
    public Func<List<(string Id, string Name, JsonElement Style)>> Items = () => new();
    public Action<string> Click = _ => { };
    /// <summary>The section's own "+" (null: none).</summary>
    public Action? Add;
    /// <summary>A title that follows what's on show (null: Title).</summary>
    public Func<string>? TitleOf;
    /// <summary>What the items belong to (the unit on show): a change refills the section.</summary>
    public Func<string> Key = () => "";
    public string LastKey = "";
    public TMP_Text? Header;
    public string ShownTitle = "";
    public string? FlashText;
    public float FlashUntil;
    public GameObject? Go;
    public Transform? Grid;
    public GameObject? Template;
    public int Count = -1;
  }

  /// <summary>"Intercessor Palette": the styles saved for the unit on show (UnitPalette; Andreas, Dec 11).</summary>
  static readonly Extra UnitSection = new()
  {
    Name = "DoW4Painter_UnitPalette",
    Title = "Unit Palette",
    Prefix = "DoW4Unit_",
    Open = true,
    Enabled = () => UnitPalette.Archetype != null,
    Items = () => UnitPalette.Items.Select(e => (e.Id, e.Name, JsonSerializer.SerializeToElement(e.Style))).ToList(),
    Click = UnitPalette.Add,
    Add = () => UnitPalette.SaveSelected(),
    TitleOf = () => UnitPalette.Items.Count == 0 ? UnitPalette.Title + ": + saves the selected style" : UnitPalette.Title,
    Key = () => UnitPalette.Archetype ?? "",
  };

  static readonly Extra CommunitySection = new()
  {
    Name = "DoW4Painter_Community",
    Title = "Community Palette",
    Prefix = "DoW4Community_",
    Open = true,
    Enabled = () => Plugin.Cfg.CommunityPalette.Value,
    Items = () => Community.Items.Select(e => (e.Id, e.Name, e.Style)).ToList(),
    Click = Palette.AddCommunity,
  };

  static readonly Extra CitadelSection = new()
  {
    Name = "DoW4Painter_Citadel",
    Title = "Citadel Palette",
    Prefix = "DoW4Citadel_",
    Open = false,
    Enabled = () => Plugin.Cfg.CitadelColors.Value,
    Items = () => ColorLibrary.Styles,
    Click = id => ColorLibrary.Add(id),
  };

  // Top to bottom, above My Palette.
  static readonly Extra[] Extras = { UnitSection, CommunitySection, CitadelSection };
  static GameObject? _section;
  static GameObject? _template;

  /// <summary>My Palette's section, the model BuildingSection copies its sections from (null until built).</summary>
  internal static GameObject? MyPalette => _section != null && !_section.WasCollected ? _section : null;
  static Transform? _grid;
  static bool _open = true;
  static bool _dirty = true;
  static bool _broken;
  static TMP_Text? _headerText;
  static GameObject? _custom;
  static TMP_InputField? _rename;
  static string? _renameId;
  static bool _renameUnit;
  static int _renameFrames;
  static bool _loggedColors;

  internal static void MarkDirty()
  {
    _dirty = true;
    foreach (var x in Extras)
    {
      x.Count = -1;
    }
  }

  sealed class NotReady : Exception
  {
  }

  /// <summary>Unity thread, twice a second while the Painter is open: builds the section when the Styles tab shows.</summary>
  internal static void Tick()
  {
    if (_broken)
    {
      return;
    }
    // Building colours under the game's Current Structure Styles (round 2, Dec 20): built from My Palette's section, so
    // before Custom Styles is looked for (a building on show may have it hidden).
    BuildingSection.Tick(_section);
    var custom = GameObject.Find("MenuModule_AdvancedSlots");
    if (custom == null)
    {
      return;
    }
    if (_section == null || _section.WasCollected || _section.transform.parent.Pointer != custom.transform.parent.Pointer)
    {
      try
      {
        Build(custom);
      }
      catch (NotReady)
      {
        // No style swatch on screen yet (the Painter fills its sections a moment later): the next tick tries again.
      }
      catch (Exception e)
      {
        // Never retry in a loop.
        _broken = true;
        Plugin.Logger.LogError("Palette: couldn't add My Palette to the Styles tab: " + e);
      }
      return;
    }
    _custom = custom;
    if (_section.transform.GetSiblingIndex() != custom.transform.GetSiblingIndex() - 1)
    {
      _section.transform.SetSiblingIndex(custom.transform.GetSiblingIndex());
    }
    if (_dirty)
    {
      Fill();
    }
    // From the one next to My Palette upwards, each right above the one below it.
    var below = _section;
    foreach (var x in Extras.Reverse())
    {
      if (!x.Enabled())
      {
        if (x.Go != null && !x.Go.WasCollected && x.Go.activeSelf)
        {
          x.Go.SetActive(false);
        }
        continue;
      }
      if (x.Go != null && !x.Go.WasCollected && !x.Go.activeSelf)
      {
        x.Go.SetActive(true);
      }
      if (x.Go == null || x.Go.WasCollected || x.Go.transform.parent.Pointer != _section.transform.parent.Pointer)
      {
        BuildExtra(x);
      }
      if (x.Go == null)
      {
        continue;
      }
      if (x.Go.transform.GetSiblingIndex() != below.transform.GetSiblingIndex() - 1)
      {
        x.Go.transform.SetSiblingIndex(below.transform.GetSiblingIndex());
      }
      // A folded section fills when it's opened; one whose items belong to the unit on show also when the unit changes.
      var key = x.Key();
      if (x.Open && (x.Count != x.Items().Count || key != x.LastKey))
      {
        FillExtra(x);
      }
      x.LastKey = key;
      var flashing = x.FlashText != null && Time.unscaledTime < x.FlashUntil;
      if (x.TitleOf != null && x.Header != null && !x.Header.WasCollected && (flashing ? x.FlashText! : x.TitleOf()) is var title && title != x.ShownTitle)
      {
        x.Header.text = x.ShownTitle = title;
      }
      below = x.Go;
    }
    if (_flash != null && Time.unscaledTime >= _flashUntil)
    {
      _flash = null;
      Header(null);
    }
    // A drag preview never outlives its drag.
    if (!_pressed && _ghost != null)
    {
      EndDrag();
    }
  }

  /// <summary>Right-click on a swatch: a name box over its label. Enter keeps the new name, Esc keeps the old one, an
  /// empty name removes the style from the palette.</summary>
  internal static void RightClick(Vector2 point)
  {
    if (_section == null || _section.WasCollected)
    {
      return;
    }
    var c = SwatchAt(point);
    if (c != null)
    {
      StartRename(c, c.name[SwatchPrefix.Length..], false);
      return;
    }
    var u = UnitSwatchAt(point);
    if (u != null)
    {
      StartRename(u, u.name[UnitSection.Prefix.Length..], true);
    }
  }

  /// <summary>The unit palette swatch at a screen point, if any.</summary>
  static Transform? UnitSwatchAt(Vector2 point)
  {
    var grid = UnitSection.Grid;
    if (grid == null || grid.WasCollected || !grid.gameObject.activeInHierarchy)
    {
      return null;
    }
    for (var i = 0; i < grid.childCount; i++)
    {
      var c = grid.GetChild(i);
      if (c.name.StartsWith(UnitSection.Prefix) && c.gameObject.activeInHierarchy && Over(c.gameObject, point))
      {
        return c;
      }
    }
    return null;
  }

  static void StartRename(Transform swatch, string id, bool unit)
  {
    EndRename(false);
    var entry = unit ? UnitPalette.Find(id) : Palette.Items.Find(x => x.Id == id);
    var label = swatch.GetComponentInChildren(Il2CppType.Of<TMP_Text>(), true)?.Cast<TMP_Text>();
    if (entry == null || label == null)
    {
      return;
    }
    // Built from scratch over the swatch's label, in the label's font.
    var box = new GameObject("DoW4Rename");
    box.SetActive(false);
    box.transform.SetParent(label.transform.parent, false);
    var rt = box.AddComponent(Il2CppType.Of<RectTransform>()).Cast<RectTransform>();
    Stretch(rt, 0);
    var bg = box.AddComponent(Il2CppType.Of<Image>()).Cast<Image>();
    bg.color = new Color(0.05f, 0.05f, 0.05f, 0.95f);
    var area = new GameObject("Text Area");
    area.transform.SetParent(box.transform, false);
    var art = area.AddComponent(Il2CppType.Of<RectTransform>()).Cast<RectTransform>();
    Stretch(art, 3);
    area.AddComponent(Il2CppType.Of<RectMask2D>());
    var textGo = new GameObject("Text");
    textGo.transform.SetParent(area.transform, false);
    Stretch(textGo.AddComponent(Il2CppType.Of<RectTransform>()).Cast<RectTransform>(), 0);
    var text = textGo.AddComponent(Il2CppType.Of<TextMeshProUGUI>()).Cast<TextMeshProUGUI>();
    text.font = label.font;
    text.fontSize = label.fontSize;
    text.color = Color.white;
    text.alignment = TextAlignmentOptions.Center;
    var input = box.AddComponent(Il2CppType.Of<TMP_InputField>()).Cast<TMP_InputField>();
    input.textViewport = art;
    input.textComponent = text;
    input.targetGraphic = bg;
    input.characterLimit = 60;
    input.text = entry.Name;
    box.SetActive(true);
    input.Select();
    input.ActivateInputField();
    _rename = input;
    _renameId = id;
    _renameUnit = unit;
    _renameFrames = 0;
    Flash("Enter saves · empty name removes");
  }

  static void Stretch(RectTransform rt, float pad)
  {
    rt.anchorMin = Vector2.zero;
    rt.anchorMax = Vector2.one;
    rt.offsetMin = new Vector2(pad, pad);
    rt.offsetMax = new Vector2(-pad, -pad);
  }

  /// <summary>Unity thread, every frame: the name box closes when it loses the keyboard (Enter, Esc or a click elsewhere).</summary>
  internal static void EveryFrame()
  {
    Palette.EveryFrame();
    // Unity's null check: also true once the box went with its swatch (the palette was redrawn).
    if (_rename == null)
    {
      return;
    }
    // A few frames for the box to take the keyboard before "not focused" means it was closed.
    if (++_renameFrames > 5 && !_rename.isFocused)
    {
      EndRename(true);
    }
  }

  static void EndRename(bool keep)
  {
    if (_rename == null)
    {
      _rename = null;
      return;
    }
    var input = _rename;
    var id = _renameId;
    _rename = null;
    var name = (input.text ?? "").Trim();
    Object.Destroy(input.gameObject);
    if (!keep || id == null)
    {
      return;
    }
    if (_renameUnit)
    {
      if (name == "")
      {
        UnitPalette.Delete(id);
      }
      else
      {
        UnitPalette.Rename(id, name);
      }
    }
    else if (name == "")
    {
      Palette.Delete(id);
    }
    else
    {
      Palette.Rename(id, name);
    }
  }

  static void Build(GameObject custom)
  {
    // Copied under an inactive holder, so none of the game's scripts on the copy wake up before they are removed.
    var holder = new GameObject("DoW4Painter_Build");
    holder.SetActive(false);
    var copy = Object.Instantiate(custom, holder.transform).Cast<GameObject>();
    copy.name = SectionName;
    var grid = copy.transform.Find("ContentGrid") ?? throw new InvalidOperationException("no ContentGrid in Custom Styles");
    // A swatch to copy: one from Custom Styles, or (an army without custom styles yet) one from the sections below it.
    var swatch = FirstChild(grid, "ColorBlobInteractable_SlotToggle");
    if (swatch == null)
    {
      var parent = custom.transform.parent;
      for (var i = 0; i < parent.childCount && swatch == null; i++)
      {
        var other = parent.GetChild(i).Find("ContentGrid");
        var found = other == null ? null : FirstChild(other, "ColorBlobInteractable_SlotToggle");
        if (found != null)
        {
          swatch = Object.Instantiate(found.gameObject, grid).Cast<GameObject>().transform;
        }
      }
    }
    if (swatch == null)
    {
      Object.Destroy(holder);
      throw new NotReady();
    }
    PainterTab.StripGameLogic(copy);
    var add = FirstChild(grid, "ColorBlobInteractable_AddButton");
    for (var i = grid.childCount - 1; i >= 0; i--)
    {
      var c = grid.GetChild(i);
      if (c.Pointer != swatch.Pointer && (add == null || c.Pointer != add.Pointer))
      {
        Object.DestroyImmediate(c.gameObject);
      }
    }
    _template = swatch.gameObject;
    _template.name = "DoW4Template";
    _template.SetActive(false);
    if (add != null)
    {
      add.gameObject.SetActive(true);
      add.SetSiblingIndex(0);
      OnClick(add.gameObject, () => Palette.SaveSelected(null));
      _addButton = add;
    }

    var header = copy.transform.Find("SettingsLabel");
    if (header != null)
    {
      foreach (var t in header.GetComponentsInChildren(Il2CppType.Of<TMP_Text>(), true))
      {
        var text = t.Cast<TMP_Text>();
        if (!string.IsNullOrWhiteSpace(text.text))
        {
          _headerText = text;
          _headerText.overflowMode = TextOverflowModes.Ellipsis;
        }
      }
      OnClick(header.gameObject, () =>
      {
        _open = !_open;
        ShowOpen();
      });
    }

    copy.transform.SetParent(custom.transform.parent, false);
    copy.transform.SetSiblingIndex(custom.transform.GetSiblingIndex());
    Object.Destroy(holder);
    copy.SetActive(true);
    _section = copy;
    _grid = grid;
    _custom = custom;
    ShowOpen();
    Fill();
    Plugin.Logger.LogInfo("Palette: My Palette added to the Styles tab");
  }

  /// <summary>A copy of My Palette's section (no game logic left in it), without the "+" and the saved styles.</summary>
  static void BuildExtra(Extra x)
  {
    if (_section == null)
    {
      return;
    }
    var copy = Object.Instantiate(_section, _section.transform.parent).Cast<GameObject>();
    copy.name = x.Name;
    var grid = copy.transform.Find("ContentGrid");
    if (grid == null)
    {
      Object.Destroy(copy);
      return;
    }
    for (var i = grid.childCount - 1; i >= 0; i--)
    {
      var c = grid.GetChild(i);
      if (c.name == "DoW4Template")
      {
        x.Template = c.gameObject;
      }
      else if (x.Add != null && c.name.StartsWith("ColorBlobInteractable_AddButton"))
      {
        // The copy keeps My Palette's "+" without its click (listeners added at run time aren't copied).
        var add = x.Add;
        OnClick(c.gameObject, () => add());
      }
      else
      {
        Object.DestroyImmediate(c.gameObject);
      }
    }
    var header = copy.transform.Find("SettingsLabel");
    if (header != null)
    {
      foreach (var t in header.GetComponentsInChildren(Il2CppType.Of<TMP_Text>(), true))
      {
        var text = t.Cast<TMP_Text>();
        if (!string.IsNullOrWhiteSpace(text.text))
        {
          text.text = x.ShownTitle = x.TitleOf?.Invoke() ?? x.Title;
          text.overflowMode = TextOverflowModes.Ellipsis;
          x.Header = text;
        }
      }
      OnClick(header.gameObject, () =>
      {
        x.Open = !x.Open;
        if (x.Open && x.Count != x.Items().Count)
        {
          FillExtra(x);
        }
        ShowExtraOpen(x);
      });
    }
    copy.transform.SetSiblingIndex(_section.transform.GetSiblingIndex());
    x.Go = copy;
    x.Grid = grid;
    x.Count = -1;
    ShowExtraOpen(x);
    Plugin.Logger.LogInfo($"Palette: {x.Title} added to the Styles tab");
  }

  static void ShowExtraOpen(Extra x)
  {
    if (x.Go == null || x.Grid == null)
    {
      return;
    }
    x.Grid.gameObject.SetActive(x.Open);
    Deep(x.Go.transform, "UpArrowIcon")?.gameObject.SetActive(x.Open);
    Deep(x.Go.transform, "DownArrowIcon")?.gameObject.SetActive(!x.Open);
    LayoutRebuilder.MarkLayoutForRebuild(x.Go.transform.parent.Cast<RectTransform>());
  }

  /// <summary>One swatch per style of the section.</summary>
  static void FillExtra(Extra x)
  {
    if (x.Grid == null || x.Template == null)
    {
      return;
    }
    for (var i = x.Grid.childCount - 1; i >= 0; i--)
    {
      var c = x.Grid.GetChild(i);
      if (c.name.StartsWith(x.Prefix))
      {
        Object.DestroyImmediate(c.gameObject);
      }
    }
    var items = x.Items();
    foreach (var (itemId, itemName, style) in items)
    {
      var go = Object.Instantiate(x.Template, x.Grid).Cast<GameObject>();
      go.name = x.Prefix + itemId;
      foreach (var t in go.GetComponentsInChildren(Il2CppType.Of<TMP_Text>(), true))
      {
        t.Cast<TMP_Text>().text = itemName;
      }
      PaintJson(go.transform, style);
      foreach (var off in new[] { "SelectionFrame", "FocusBrackets", "AdditionalIconFrame" })
      {
        Deep(go.transform, off)?.gameObject.SetActive(false);
      }
      var id = itemId;
      OnClick(go, () => x.Click(id));
      if (x == UnitSection)
      {
        Pen(go.transform, () => Palette.Edit(id, UnitPalette.Archetype));
      }
      go.SetActive(true);
    }
    x.Count = items.Count;
    ShowExtraOpen(x);
  }

  static void ShowOpen()
  {
    if (_section == null || _grid == null)
    {
      return;
    }
    _grid.gameObject.SetActive(_open);
    var up = Deep(_section.transform, "UpArrowIcon");
    var down = Deep(_section.transform, "DownArrowIcon");
    up?.gameObject.SetActive(_open);
    down?.gameObject.SetActive(!_open);
  }

  /// <summary>One swatch per saved style, in palette order, after the "+".</summary>
  static void Fill()
  {
    _dirty = false;
    if (_grid == null || _template == null)
    {
      return;
    }
    for (var i = _grid.childCount - 1; i >= 0; i--)
    {
      var c = _grid.GetChild(i);
      if (c.name.StartsWith(SwatchPrefix))
      {
        Object.DestroyImmediate(c.gameObject);
      }
    }
    var shown = new List<string>();
    foreach (var e in Palette.Items)
    {
      var go = Object.Instantiate(_template, _grid).Cast<GameObject>();
      go.name = SwatchPrefix + e.Id;
      foreach (var t in go.GetComponentsInChildren(Il2CppType.Of<TMP_Text>(), true))
      {
        t.Cast<TMP_Text>().text = e.Name;
      }
      Paint(go.transform, e.Style);
      foreach (var off in new[] { "SelectionFrame", "FocusBrackets", "AdditionalIconFrame" })
      {
        Deep(go.transform, off)?.gameObject.SetActive(false);
      }
      var id = e.Id;
      OnClick(go, () =>
      {
        if (!_dragging && Time.unscaledTime - _dragEndedAt > 0.3f)
        {
          Palette.Add(id);
        }
      });
      Pen(go.transform, () => Palette.Edit(id, null));
      go.SetActive(true);
      var img = Deep(go.transform, "ImageIconMain")?.GetComponent(Il2CppType.Of<Image>())?.Cast<Image>();
      shown.Add($"{e.Name} {(img == null ? "no image" : "#" + ColorUtility.ToHtmlStringRGB(img.color))}");
    }
    if (!_loggedColors && shown.Count > 0)
    {
      _loggedColors = true;
      Plugin.Logger.LogInfo("Palette: My Palette swatches: " + string.Join(", ", shown));
    }
    Header(null);
    if (_section != null)
    {
      LayoutRebuilder.MarkLayoutForRebuild(_section.transform.parent.Cast<RectTransform>());
    }
  }

  /// <summary>The section's title, or a hint while something is dragged. An empty palette says how to fill it.</summary>
  static void Header(string? hint)
  {
    if (_headerText != null && !_headerText.WasCollected)
    {
      var flash = _flash != null && Time.unscaledTime < _flashUntil ? _flash : null;
      _headerText.text = hint ?? flash ?? _hoverHint ?? (Palette.Items.Count == 0 ? "My Palette: drag styles here" : "My Palette");
    }
  }

  static string? _flash;
  static float _flashUntil;
  static string? _hoverHint;
  static Transform? _addButton;

  /// <summary>A short message in the unit palette's header for a few seconds.</summary>
  internal static void FlashUnit(string message)
  {
    UnitSection.FlashText = UnitPalette.UnitName + ": " + message;
    UnitSection.FlashUntil = Time.unscaledTime + 4f;
  }

  /// <summary>A short message in the section's header for a few seconds (what a click or drop just did).</summary>
  internal static void Flash(string message)
  {
    _flash = message;
    _flashUntil = Time.unscaledTime + 3.5f;
    Header(null);
  }

  static void PaintColors(Transform swatch, Color main, Color? first, Color? second)
  {
    if (first is { } side && second != null)
    {
      // A reflected gradient: the style's color is the stripe between the two gradient colors.
      (main, first) = (side, main);
    }
    var mainImg = Deep(swatch, "ImageIconMain")?.GetComponent(Il2CppType.Of<Image>());
    if (mainImg != null)
    {
      mainImg.Cast<Image>().color = main;
    }
    var bars = swatch.GetComponentsInChildren(Il2CppType.Of<Transform>(), true).Select(t => t.Cast<Transform>()).Where(t => t.name == "ImageIconGradient").ToList();
    for (var i = 0; i < bars.Count; i++)
    {
      var color = i == 0 ? first : i == 1 ? second : null;
      bars[i].gameObject.SetActive(color != null);
      var img = bars[i].GetComponent(Il2CppType.Of<Image>());
      if (color is { } col && img != null)
      {
        img.Cast<Image>().color = col;
      }
    }
  }

  // --- Drag and drop, driven by Driver every frame from the left mouse button: a style from any of the Painter's
  // style sections dropped on My Palette is saved; a My Palette swatch dropped on Custom Styles is added there. ---

  static bool _pressed;
  static bool _dragging;
  static float _dragEndedAt = -10f;
  static Vector2 _pressAt;
  static string? _dragId;
  static AbstractStyleSlotViewModel? _dragStyle;
  static GameObject? _ghost;

  internal static void Pointer(bool down, Vector2 point)
  {
    if (_section == null || _grid == null || _template == null)
    {
      _pressed = false;
      EndDrag();
      return;
    }
    if (!down && !_pressed)
    {
      PenHover(point);
      var over = SwatchAt(point) != null ? "Click paints · pen edits · right-click renames or removes"
        : _addButton != null && _addButton.gameObject.activeInHierarchy && Over(_addButton.gameObject, point) ? "+ saves the selected style" : null;
      if (over != _hoverHint)
      {
        _hoverHint = over;
        Header(null);
      }
    }
    if (down && !_pressed)
    {
      _pressed = true;
      _dragging = false;
      _pressAt = point;
      var mine = SwatchAt(point);
      _dragId = mine == null ? null : mine.name[SwatchPrefix.Length..];
      _dragStyle = _dragId == null && Over(Viewport(), point) ? Palette.UnderCursor() : null;
      if (_dragId != null || _dragStyle != null)
      {
        HoldScroll(true);
      }
      return;
    }
    if (down)
    {
      if (!_dragging && (_dragId != null || _dragStyle != null) && (point - _pressAt).magnitude > 12f)
      {
        StartDrag();
      }
      if (_dragging)
      {
        Follow(point);
        EdgeScroll(point);
        Header(_dragStyle != null ? (Over(_section, point) ? "Drop to save" : "Drop here to save") : null);
      }
      return;
    }
    if (_pressed)
    {
      _pressed = false;
      if (_dragging)
      {
        Drop(point);
      }
      EndDrag();
    }
  }

  static ScrollRect? _heldScroll;

  /// <summary>While a swatch is dragged, the Styles list scrolls when the cursor is near its top or bottom edge (or past
  /// it), so a drop target out of view can be reached (Dec 13 report: with many custom styles they couldn't be dragged
  /// to My Palette any more). The list's own drag-scroll stays off meanwhile (HoldScroll).</summary>
  static void EdgeScroll(Vector2 point)
  {
    var sr = _heldScroll;
    var vp = Viewport();
    var canvas = RootCanvas();
    if (sr == null || sr.WasCollected || vp == null || canvas == null || sr.content == null)
    {
      return;
    }
    var rt = vp.transform.Cast<RectTransform>();
    var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, point, cam, out var local))
    {
      return;
    }
    var r = rt.rect;
    if (local.x < r.xMin - 40f || local.x > r.xMax + 40f)
    {
      return;
    }
    var band = Mathf.Min(140f, r.height * 0.15f);
    var dir = local.y > r.yMax - band ? 1f : local.y < r.yMin + band ? -1f : 0f;
    var overflow = sr.content.rect.height - r.height;
    if (dir == 0f || overflow <= 1f)
    {
      return;
    }
    // Faster the closer to (or further past) the edge: 400 to 1600 canvas units a second.
    var depth = dir > 0 ? local.y - (r.yMax - band) : (r.yMin + band) - local.y;
    var speed = Mathf.Lerp(400f, 1600f, Mathf.Clamp01(depth / (band * 2f)));
    sr.verticalNormalizedPosition = Mathf.Clamp01(sr.verticalNormalizedPosition + dir * speed * Time.unscaledDeltaTime / overflow);
  }

  /// <summary>Stops (or restores) the Styles list's drag-to-scroll, so dragging a swatch doesn't move the list.</summary>
  static void HoldScroll(bool hold)
  {
    if (hold)
    {
      var found = _section == null ? null : _section.GetComponentInParent(Il2CppType.Of<ScrollRect>());
      _heldScroll = found?.Cast<ScrollRect>();
      if (_heldScroll != null)
      {
        _heldScroll.StopMovement();
        _heldScroll.enabled = false;
      }
    }
    else if (_heldScroll != null)
    {
      if (!_heldScroll.WasCollected)
      {
        _heldScroll.enabled = true;
      }
      _heldScroll = null;
    }
  }

  static void EndDrag()
  {
    HoldScroll(false);
    _dragging = false;
    _dragId = null;
    _dragStyle = null;
    if (_ghost != null)
    {
      Object.Destroy(_ghost);
      _ghost = null;
    }
  }

  static void StartDrag()
  {
    _dragging = true;
    var canvas = RootCanvas();
    if (canvas == null)
    {
      return;
    }
    _ghost = Object.Instantiate(_template!, canvas.transform).Cast<GameObject>();
    _ghost.name = "DoW4DragGhost";
    var rt = _ghost.transform.Cast<RectTransform>();
    rt.anchorMin = new Vector2(0.5f, 0.5f);
    rt.anchorMax = new Vector2(0.5f, 0.5f);
    rt.pivot = new Vector2(0.5f, 0.5f);
    var grid = _grid!.GetComponent(Il2CppType.Of<GridLayoutGroup>());
    rt.sizeDelta = grid != null ? grid.Cast<GridLayoutGroup>().cellSize : new Vector2(120, 120);
    foreach (var g in _ghost.GetComponentsInChildren(Il2CppType.Of<Graphic>(), true))
    {
      g.Cast<Graphic>().raycastTarget = false;
    }
    var name = "";
    if (_dragStyle != null)
    {
      var c = Palette.SwatchColors(_dragStyle);
      PaintColors(_ghost.transform, c.main, c.first, c.second);
      name = _dragStyle.ArmyPainterMaterial?.DisplayName ?? "";
    }
    else
    {
      var e = Palette.Items.Find(x => x.Id == _dragId);
      if (e != null)
      {
        Paint(_ghost.transform, e.Style);
      }
      name = e?.Name ?? "";
    }
    foreach (var t in _ghost.GetComponentsInChildren(Il2CppType.Of<TMP_Text>(), true))
    {
      t.Cast<TMP_Text>().text = name;
    }
    foreach (var off in new[] { "SelectionFrame", "FocusBrackets", "AdditionalIconFrame" })
    {
      Deep(_ghost.transform, off)?.gameObject.SetActive(false);
    }
    _ghost.SetActive(true);
    _ghost.transform.SetAsLastSibling();
  }

  static void Follow(Vector2 point)
  {
    var canvas = RootCanvas();
    if (_ghost == null || canvas == null)
    {
      return;
    }
    var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas.transform.Cast<RectTransform>(), point, cam, out var local))
    {
      _ghost.transform.Cast<RectTransform>().anchoredPosition = local;
    }
  }

  static void Drop(Vector2 point)
  {
    try
    {
      var style = _dragStyle?.ArmyPainterMaterial;
      if (style != null && Over(_section, point))
      {
        Palette.SaveMaterial(style, null, false);
      }
      else if (_dragId != null && _custom != null && Over(_custom, point))
      {
        Palette.Add(_dragId, paint: false);
      }
      else if (_dragId != null && !Over(Viewport(), point))
      {
        // Dropped on the model: the part under the cursor gets it.
        Palette.PaintPartUnderCursor(_dragId);
      }
      else
      {
        Flash(_dragId != null ? "Drop it on Custom Styles or the model" : "Drop it on My Palette");
      }
    }
    finally
    {
      _dragEndedAt = Time.unscaledTime;
      EndDrag();
      Header(null);
    }
  }

  /// <summary>The scroll area that shows the Styles sections (the nearest masked parent).</summary>
  static GameObject? Viewport()
  {
    for (var t = _section == null ? null : _section.transform.parent; t != null; t = t.parent)
    {
      if (t.GetComponent(Il2CppType.Of<RectMask2D>()) != null || t.GetComponent(Il2CppType.Of<Mask>()) != null)
      {
        return t.gameObject;
      }
    }
    return _section == null ? null : _section.transform.parent.gameObject;
  }

  static Canvas? RootCanvas()
  {
    var found = _section == null ? null : _section.GetComponentInParent(Il2CppType.Of<Canvas>());
    return found == null ? null : found.Cast<Canvas>().rootCanvas;
  }

  static bool Over(GameObject? go, Vector2 point)
  {
    var canvas = RootCanvas();
    if (go == null || canvas == null)
    {
      return false;
    }
    var cam = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    return RectTransformUtility.RectangleContainsScreenPoint(go.transform.Cast<RectTransform>(), point, cam);
  }

  /// <summary>The My Palette swatch at a screen point, if any.</summary>
  static Transform? SwatchAt(Vector2 point)
  {
    if (_grid == null || !_grid.gameObject.activeInHierarchy)
    {
      return null;
    }
    for (var i = 0; i < _grid.childCount; i++)
    {
      var c = _grid.GetChild(i);
      if (c.name.StartsWith(SwatchPrefix) && c.gameObject.activeInHierarchy && Over(c.gameObject, point))
      {
        return c;
      }
    }
    return null;
  }

  /// <summary>Fallback when the game's swatch colors aren't available: worked out from the saved summary.</summary>
  static void Paint(Transform swatch, Dictionary<string, object?> style) => PaintJson(swatch, JsonSerializer.SerializeToElement(style));

  static void PaintJson(Transform swatch, JsonElement s)
  {
    var main = Deep(swatch, "ImageIconMain");
    var gradients = swatch.GetComponentsInChildren(Il2CppType.Of<Transform>(), true).Select(c => c.Cast<Transform>()).Where(t => t.name == "ImageIconGradient").ToList();
    var type = Str(s, "type") ?? "";
    var hasGradient = s.TryGetProperty("gradient", out var g) && g.ValueKind == JsonValueKind.Object && type.Contains("Gradient");
    var reflect = hasGradient && type.Contains("Reflect");
    // As the game draws it: style color | gradient color, or for a reflected gradient side | stripe | side.
    SetColor(main, reflect ? Str(g, "color") : Str(s, "color"));
    for (var i = 0; i < gradients.Count; i++)
    {
      var hex = !hasGradient ? null : reflect ? (i == 0 ? Str(s, "color") : i == 1 ? Str(g, "color2") : null) : i == 0 ? Str(g, "color") : null;
      gradients[i].gameObject.SetActive(hex != null);
      SetColor(gradients[i], hex);
    }
  }

  static string? Str(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

  static void SetColor(Transform? t, string? hex)
  {
    var img = t?.GetComponent(Il2CppType.Of<Image>());
    if (img == null || hex is not { Length: 7 } || !int.TryParse(hex[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
    {
      return;
    }
    img.Cast<Image>().color = new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);
  }

  /// <summary>The swatch's copy of the game's edit pen (in its selection frame) runs <paramref name="edit"/>; shown while
  /// the cursor is over the swatch (PenHover), as the game shows it on its own styles.</summary>
  static void Pen(Transform swatch, Action edit)
  {
    var pen = Deep(swatch, "GenericMenuIconButton");
    if (pen == null)
    {
      return;
    }
    OnClick(pen.gameObject, edit);
  }

  static Transform? _penOn;

  static void PenHover(Vector2 point)
  {
    var over = SwatchAt(point) ?? UnitSwatchAt(point);
    if (over != null && _penOn != null && !_penOn.WasCollected && over.Pointer == _penOn.Pointer)
    {
      return;
    }
    if (_penOn != null && !_penOn.WasCollected)
    {
      ShowPen(_penOn, false);
    }
    _penOn = over;
    if (over != null)
    {
      ShowPen(over, true);
    }
  }

  static void ShowPen(Transform swatch, bool on)
  {
    var pen = Deep(swatch, "GenericMenuIconButton");
    if (pen == null)
    {
      return;
    }
    // The pen and every frame above it up to the swatch.
    for (var t = pen; t != null && t.Pointer != swatch.Pointer; t = t.parent)
    {
      if (on || t.Pointer == pen.Pointer || t.name == "SelectionFrame")
      {
        t.gameObject.SetActive(on);
      }
    }
  }

  internal static void OnClick(GameObject go, Action action)
  {
    var existing = go.GetComponent(Il2CppType.Of<Button>());
    var button = (existing ?? go.AddComponent(Il2CppType.Of<Button>())).Cast<Button>();
    button.onClick.AddListener((UnityEngine.Events.UnityAction)action);
  }

  static Transform? FirstChild(Transform parent, string prefix)
  {
    for (var i = 0; i < parent.childCount; i++)
    {
      if (parent.GetChild(i).name.StartsWith(prefix))
      {
        return parent.GetChild(i);
      }
    }
    return null;
  }

  internal static Transform? Deep(Transform root, string name)
  {
    foreach (var c in root.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
    {
      var t = c.Cast<Transform>();
      if (t.name == name)
      {
        return t;
      }
    }
    return null;
  }
}
