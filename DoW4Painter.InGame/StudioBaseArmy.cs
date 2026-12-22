using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.Ingame.Config;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using static DoW4Painter.InGame.Ui;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Based on: the army base (chapter, dynasty, clan, forge world) a scheme of yours is built on (Dan, Dec 20; Andreas,
  /// Dec 21: top of the overnight batch). The game picks per-base things from the scheme's BasedOnScheme: the decal
  /// slots each unit gets (LoadArchetypeData), the decal types (ArmyPainterSchemeDecalValues.SetScheme /
  /// RefreshDecalTypes) and the decal picker's library (the advanced module's root). Switching sets BasedOnScheme on the
  /// scheme being edited and loads those again from the new base; the colours stay. Only the faction's official bases
  /// are offered (GetBuiltInSchemes), so other players see a scheme the game itself can make.
  /// Untested in game (written Dec 21 without game access): the steps log one line each ("Based on: ...").
  /// </summary>
  internal static class BaseArmy
  {
    // The base chosen in this edit (scheme being edited -> root id), checked at the save.
    static IntPtr _editing;
    static string _chosen = "";

    static ArmyPainterSchemeService? Service =>
      IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();

    /// <summary>The official army bases of the scheme's faction: root id and name, in the game's order.</summary>
    internal static List<(string Id, string Title)> Options(ArmyPainterSchemeData scheme)
    {
      var key = scheme.Faction.ToString();
      if (Known.TryGetValue(key, out var known))
      {
        return known;
      }
      var list = new List<(string Id, string Title, int Order)>();
      var svc = Service;
      if (svc == null)
      {
        return new();
      }
      var fill = new Il2CppSystem.Collections.Generic.List<ArmyPainterSchemeData>();
      svc.GetBuiltInSchemes(scheme.Faction, fill);
      for (var i = 0; i < fill.Count; i++)
      {
        var s = fill[i];
        var id = s == null ? "" : s.IsRoot ? s.Identifier ?? "" : s.BasedOnScheme ?? "";
        if (id == "" || list.Any(x => x.Id == id) || svc.GetRootSchemeConfig(id) == null)
        {
          continue;
        }
        var order = svc.TryGetRootSchemeDisplayOrder(id, out var o) ? o : 1000 + i;
        // A root's Title is its id ("darkangels"); the army's name reads better.
        var named = s!.IsRoot && !string.IsNullOrEmpty(s.Title) && !string.Equals(s.Title, id, StringComparison.OrdinalIgnoreCase);
        list.Add((id, named ? s.Title! : Decals.ArmyNameOf(id), order));
      }
      var sorted = list.OrderBy(x => x.Order).Select(x => (x.Id, x.Title)).ToList();
      if (sorted.Count > 0)
      {
        Known[key] = sorted;
      }
      return sorted;
    }

    // The bases per faction, once found (the official schemes don't change while the game runs).
    static readonly Dictionary<string, List<(string Id, string Title)>> Known = new();

    static ArmyPainterSchemeData? Working => Painter?._workingScheme;

    /// <summary>The panel's line.</summary>
    internal static string Text
    {
      get
      {
        var w = Working ?? Painter?.SelectedPreset?.SchemeData;
        if (w == null)
        {
          return "Based on: no scheme";
        }
        var id = w.IsRoot ? w.Identifier ?? "" : w.BasedOnScheme ?? "";
        var name = Options(w).FirstOrDefault(o => o.Id == id).Title ?? Decals.ArmyNameOf(id);
        return $"Based on: {name}";
      }
    }

    /// <summary>The panel's &lt; and &gt;: the next official base of the faction.</summary>
    internal static string Step(int dir)
    {
      var w = Working;
      if (Painter?._inEditMode != true || w == null)
      {
        return "Edit the scheme first (the pencil next to its name).";
      }
      if (w.IsRoot)
      {
        return "Official schemes keep their base; edit one of your own.";
      }
      var options = Options(w);
      if (options.Count < 2)
      {
        return "This army has one base only.";
      }
      var at = options.FindIndex(o => o.Id == w.BasedOnScheme);
      var next = options[((at < 0 ? 0 : at + dir) % options.Count + options.Count) % options.Count];
      return Switch(next.Id, next.Title);
    }

    /// <summary>Sets the scheme being edited on another base (bridge "basedon ID").</summary>
    internal static string Switch(string id, string? title = null)
    {
      var w = Working;
      var p = Painter;
      var svc = Service;
      if (p == null || svc == null || p._inEditMode != true || w == null)
      {
        return "Edit the scheme first (the pencil next to its name).";
      }
      var root = svc.GetRootSchemeConfig(id);
      if (root == null)
      {
        return $"No army base '{id}'.";
      }
      if (svc.GetRootSchemeFaction(id) != w.Faction)
      {
        return $"'{id}' belongs to another army.";
      }
      var was = w.BasedOnScheme ?? "";
      if (was == id)
      {
        return $"Already based on {title ?? id}.";
      }
      title ??= Options(w).FirstOrDefault(o => o.Id == id).Title ?? Decals.ArmyNameOf(id);
      var steps = new List<string>();
      void Run(string what, Action a)
      {
        try
        {
          a();
          steps.Add(what);
        }
        catch (Exception e)
        {
          steps.Add($"{what} failed ({e.Message})");
        }
      }
      var kept = DecalStore.BeforeSwitch(w);
      Run("base", () => w.BasedOnScheme = id);
      Run("painter", () =>
      {
        p._currentRootConfig = root;
        // The property, not the field: it notifies the "Official Schemes:" button (Dec 21 test: the field alone left
        // the old base's name there).
        p.SelectedPresetRoot = id;
      });
      // "Official Schemes: <base>" above the scheme's name. The preset button below it holds the scheme's own name.
      Run("label", () => p.ParentSchemeName = title);
      Run("decal types", () =>
      {
        w.DecalValues?.SetScheme(root);
        w.DecalValues?.RefreshDecalTypes(root);
      });
      Run("unit data", () => w.LoadArchetypeData(root));
      Run("decal library", () => p.AdvancedModule?.LoadScheme(w, root));
      // Your decals (moved, resized, added from an army) laid again: the steps above lay the new base's (Dec 22).
      Run("your decals", () => DecalStore.AfterSwitch(w, kept));
      Run("preview", () => p.SetPreviewDirty());
      _editing = w.Pointer;
      _chosen = id;
      var line = $"Based on: '{w.Title}' ({w.Identifier}) from {was} to {id}: {string.Join(", ", steps)}";
      Plugin.Logger.LogInfo(line);
      return steps.Any(s => s.Contains("failed")) ? line : $"Based on {title} now: its decal places and decals (save the scheme to keep it)";
    }

    /// <summary>At the save (StudioEditWatch): logs whether the saved scheme kept the base chosen in this edit.</summary>
    internal static void Saved(string id)
    {
      if (_chosen == "")
      {
        return;
      }
      var saved = Painter?.ArmyPainterSchemeService?.GetCustomScheme(id);
      var line = $"Based on: saved '{saved?.Title}' ({id}) is based on {saved?.BasedOnScheme} (chosen {_chosen})";
      if (saved != null && saved.BasedOnScheme != _chosen)
      {
        Plugin.Logger.LogWarning(line + ": the save didn't keep it");
      }
      else
      {
        Plugin.Logger.LogInfo(line);
      }
      _chosen = "";
      _editing = IntPtr.Zero;
    }

    /// <summary>A discarded edit: nothing chosen any more.</summary>
    internal static void Dropped()
    {
      _chosen = "";
      _editing = IntPtr.Zero;
    }

    // --- The game's "Official Schemes: <base>" box at the top of the Painter as a button (Andreas, Dec 22: "make it
    // clickable so it changes the army base", a list of the bases best). A framed overlay on the box's text with a hover
    // glow and a down arrow; a click opens the army's bases under it, a pick does what Studio > Army base does. The box
    // is found by its text (the base's name, ParentSchemeName, after a "...:" label) in the top fifth of the screen, so
    // no object path of the game's is needed and every language works.
    const string BoxName = "DoW4Painter_BaseBox";
    static TextMeshProUGUI? _boxText;
    static GameObject? _overlay;
    static float _boxSearchAt;
    static GameObject? _popup;
    static TextMeshProUGUI? _popupTitle;

    /// <summary>Twice a second with the Painter: the box found (again) and its overlay fitted to the text.</summary>
    internal static void BoxTick()
    {
      var name = Painter?.ParentSchemeName;
      if (string.IsNullOrEmpty(name))
      {
        ClosePopup();
        return;
      }
      if (_boxText != null && _boxText.WasCollected)
      {
        _boxText = null;
      }
      if (_boxText != null && !_boxText.gameObject.activeInHierarchy)
      {
        // Hidden (another screen, or the box shows only while editing): the overlay waits with it.
        ClosePopup();
        return;
      }
      if (_boxText == null || !Plain(_boxText.text).Contains(name, StringComparison.OrdinalIgnoreCase))
      {
        if (Time.unscaledTime < _boxSearchAt)
        {
          return;
        }
        _boxSearchAt = Time.unscaledTime + 3f;
        _boxText = FindBox(name);
        if (_boxText == null)
        {
          return;
        }
        Plugin.Logger.LogInfo($"Army base box: '{Plain(_boxText.text)}' at {PathOf(_boxText.transform)}");
      }
      Fit(_boxText);
    }

    static string Plain(string? text) => System.Text.RegularExpressions.Regex.Replace(text ?? "", "<[^>]+>", "").Trim();

    /// <summary>The box's text: the game's "ParentLabel" (Dec 22 test: ...PresetSelectorGroup-EditState/
    /// CurrentPaintPresetObject/PreviewItemTemplate/ParentLabel), else the base's name after a label ending in ':', near
    /// the top of the screen. Not a text that only equals the name: the official "Blood Ravens" on show put the overlay
    /// on the scheme's own name (SearchInputLabel).</summary>
    static TextMeshProUGUI? FindBox(string name)
    {
      TextMeshProUGUI? best = null;
      var bestScore = 1;
      foreach (var o in Object.FindObjectsByType(Il2CppType.Of<TextMeshProUGUI>(), FindObjectsSortMode.None))
      {
        var t = o.Cast<TextMeshProUGUI>();
        var text = Plain(t.text);
        var at = text.LastIndexOf(name, StringComparison.OrdinalIgnoreCase);
        if (at < 0 || !text.EndsWith(name, StringComparison.OrdinalIgnoreCase) || Ours(t.transform) || ScreenY(t) < Screen.height * 0.8f)
        {
          continue;
        }
        var score = t.gameObject.name == "ParentLabel" ? 4 : text[..at].TrimEnd().EndsWith(":") ? 3 : 0;
        if (score > bestScore)
        {
          best = t;
          bestScore = score;
        }
      }
      return best;
    }

    static bool Ours(Transform t)
    {
      for (var p = t; p != null; p = p.parent)
      {
        if (p.name.StartsWith("DoW4Painter", StringComparison.Ordinal))
        {
          return true;
        }
      }
      return false;
    }

    static float ScreenY(Graphic g)
    {
      var c = g.canvas;
      var cam = c == null || c.renderMode == RenderMode.ScreenSpaceOverlay ? null : c.worldCamera;
      return RectTransformUtility.WorldToScreenPoint(cam, g.rectTransform.position).y;
    }

    static string PathOf(Transform t)
    {
      var parts = new List<string>();
      for (var p = t; p != null && parts.Count < 8; p = p.parent)
      {
        parts.Insert(0, p.name);
      }
      return string.Join("/", parts);
    }

    /// <summary>The overlay over the box's text (made once), fitted to the text as drawn plus room for the arrow.</summary>
    static void Fit(TextMeshProUGUI t)
    {
      var rt = t.rectTransform;
      RectTransform box;
      if (rt.Find(BoxName) is { } found)
      {
        box = found.Cast<RectTransform>();
      }
      else
      {
        // One overlay at a time: a box found on another text drops the old one.
        if (_overlay != null && !_overlay.WasCollected)
        {
          Object.Destroy(_overlay);
        }
        box = Node(BoxName, rt);
        var img = Add<Image>(box.gameObject);
        img.color = Color.white;
        Frame(box.gameObject, new Color(Gold.r, Gold.g, Gold.b, 0.7f));
        var b = Add<Button>(box.gameObject);
        b.targetGraphic = img;
        // Dark at rest (the name stays readable), a gold glow under the pointer.
        var c = b.colors;
        c.normalColor = new Color(0.1f, 0.09f, 0.07f, 0.45f);
        c.highlightedColor = new Color(Gold.r, Gold.g, Gold.b, 0.45f);
        c.pressedColor = new Color(Gold.r, Gold.g, Gold.b, 0.75f);
        c.selectedColor = c.normalColor;
        c.colorMultiplier = 1f;
        b.colors = c;
        b.onClick.AddListener((UnityEngine.Events.UnityAction)new Action(TogglePopup));
        // A down arrow (">" turned) at the right end: the box reads as a list to open.
        var arrow = Label(box, ">", t.fontSize * 0.8f, Gold, TextAlignmentOptions.Center);
        arrow.raycastTarget = false;
        arrow.fontStyle = FontStyles.Bold;
        var ar = arrow.rectTransform;
        ar.anchorMin = ar.anchorMax = new Vector2(1, 0.5f);
        ar.pivot = new Vector2(0.5f, 0.5f);
        ar.sizeDelta = new Vector2(t.fontSize, t.fontSize);
        ar.anchoredPosition = new Vector2(-t.fontSize * 0.6f, 0);
        ar.localEulerAngles = new Vector3(0, 0, -90);
        _overlay = box.gameObject;
      }
      var bounds = t.textBounds;
      if (bounds.size.x <= 0)
      {
        return;
      }
      var right = t.fontSize * 1.2f + 8;
      box.anchorMin = box.anchorMax = rt.pivot;
      box.pivot = new Vector2(0.5f, 0.5f);
      box.anchoredPosition = new Vector2(bounds.center.x + (right - 8) / 2, bounds.center.y);
      box.sizeDelta = new Vector2(bounds.size.x + 8 + right, Mathf.Max(bounds.size.y + 10, t.fontSize * 1.3f));
    }

    /// <summary>A click on the box: the army's bases under it (the current one in gold), or closed again.</summary>
    static void TogglePopup()
    {
      if (_popup != null && !_popup.WasCollected)
      {
        ClosePopup();
        return;
      }
      var w = Working ?? Painter?.SelectedPreset?.SchemeData;
      var t = _boxText;
      var canvas = t?.canvas?.rootCanvas;
      if (w == null || t == null || canvas == null)
      {
        return;
      }
      // A see-through layer over the screen: a click beside the list closes it.
      var root = Node("DoW4Painter_BasePopup", canvas.transform);
      Stretch(root, 0);
      Add<Image>(root.gameObject).color = new Color(0, 0, 0, 0.01f);
      Add<Button>(root.gameObject).onClick.AddListener((UnityEngine.Events.UnityAction)new Action(ClosePopup));
      var list = Column(root, "List");
      var v = list.GetComponent(Il2CppType.Of<VerticalLayoutGroup>()).Cast<VerticalLayoutGroup>();
      var pad = new RectOffset();
      pad.left = pad.right = 10;
      pad.top = 8;
      pad.bottom = 10;
      v.padding = pad;
      Add<Image>(list.gameObject).color = PanelColor;
      Frame(list.gameObject, FrameColor);
      var fit = Add<ContentSizeFitter>(list.gameObject);
      fit.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
      fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
      list.anchorMin = list.anchorMax = new Vector2(0.5f, 0.5f);
      list.pivot = new Vector2(0, 1);
      var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
      (t.rectTransform.Find(BoxName)?.Cast<RectTransform>() ?? t.rectTransform).GetWorldCorners(corners);
      list.position = corners[0];
      // The game's canvas is scaled for its own large texts: the list follows the box's text size.
      list.localScale = Vector3.one * Mathf.Clamp(t.fontSize * 0.6f / 13f, 1f, 4f);
      _popupTitle = Label(list, PopupText(w), 13, Gold);
      _popupTitle.enableWordWrapping = true;
      Width(_popupTitle.gameObject, 300);
      Height(_popupTitle.gameObject, 36);
      var at = w.IsRoot ? w.Identifier : w.BasedOnScheme;
      foreach (var (id, title) in Options(w))
      {
        var pick = id;
        var name = title;
        Height(Btn(list, title, () => Choose(pick, name), 300, id == at ? Look.Primary : Look.Normal).img.gameObject, 28);
      }
      _popup = root.gameObject;
    }

    static string PopupText(ArmyPainterSchemeData w) =>
      w.IsRoot ? "Official schemes keep their base; edit one of your own."
      : Painter?._inEditMode != true ? "Army base: edit the scheme first (the pencil next to its name), then pick one."
      : "Army base (its decal places and decals come along; Save scheme keeps it):";

    static void Choose(string id, string title)
    {
      var said = Switch(id, title);
      StudioPanel.Say(said);
      if (said.StartsWith("Based on ", StringComparison.Ordinal))
      {
        ClosePopup();
      }
      else if (_popupTitle != null && !_popupTitle.WasCollected)
      {
        _popupTitle.text = said;
      }
    }

    static void ClosePopup()
    {
      if (_popup != null && !_popup.WasCollected)
      {
        Object.Destroy(_popup);
      }
      _popup = null;
      _popupTitle = null;
    }

    /// <summary>For the dev bridge ("basebox"): the box found, or why not; "basebox click" opens or closes the list.</summary>
    internal static string BoxDev(string arg)
    {
      if (arg == "click")
      {
        TogglePopup();
        return _popup != null ? "list open" : "list closed";
      }
      _boxSearchAt = 0;
      BoxTick();
      return _boxText == null ? $"no box for '{Painter?.ParentSchemeName}'" : $"'{Plain(_boxText.text)}' at {PathOf(_boxText.transform)} active {_boxText.gameObject.activeInHierarchy}";
    }
  }
}
