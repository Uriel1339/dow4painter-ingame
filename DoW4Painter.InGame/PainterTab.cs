using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// The "DoW4Painter.com" tab: a copy of the Painter's Advanced tab (same font, frame and spacing) placed right after
/// it, relabelled, with the game's own data bindings removed and our click handler added. Rebuilt if the game
/// recreates its tab bar.
/// </summary>
internal static class PainterTab
{
  static GameObject? _tab;
  static TMP_Text? _label;
  static bool _logged;

  static bool Says(TMP_Text t, string[] words)
  {
    var s = (t.text ?? "").Trim();
    return words.Any(w => string.Equals(s, w, StringComparison.OrdinalIgnoreCase));
  }

  internal static void Forget() => _tab = null;

  /// <summary>Off the Painter's screen: the game reuses the tab bar for other menus, where ours doesn't belong.</summary>
  internal static void Hide()
  {
    if (_tab != null && !_tab.WasCollected && _tab.activeSelf)
    {
      _tab.SetActive(false);
    }
  }

  /// <summary>True when the Unity screen point is on one of the game's own tabs (Basic, Advanced).</summary>
  internal static bool HitsGameTab(Vector2 point)
  {
    if (_tab == null || _tab.WasCollected)
    {
      return false;
    }
    var bar = _tab.transform.parent;
    var found = _tab.GetComponentInParent(Il2CppType.Of<Canvas>());
    var canvas = found == null ? null : found.Cast<Canvas>().rootCanvas;
    var cam = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    for (var i = 0; i < bar.childCount; i++)
    {
      var child = bar.GetChild(i);
      if (child.gameObject.activeInHierarchy && child.name != "DoW4PainterTab" && RectTransformUtility.RectangleContainsScreenPoint(child.Cast<RectTransform>(), point, cam))
      {
        return true;
      }
    }
    return false;
  }

  /// <returns>true while the Painter's tab bar is on screen (our tab is in it).</returns>
  internal static bool Ensure()
  {
    var anchor = FindAnchorTab();
    if (_tab != null && !_tab.WasCollected && _tab.activeInHierarchy)
    {
      // The game reuses this bar for every menu (Skirmish too): ours only counts beside Basic and Advanced.
      if (anchor != null && anchor.parent.Pointer == _tab.transform.parent.Pointer)
      {
        return true;
      }
      _tab.SetActive(false);
      return false;
    }
    if (anchor == null)
    {
      return false;
    }
    var parent = anchor.parent;
    for (var i = 0; i < parent.childCount; i++)
    {
      var sibling = parent.GetChild(i);
      if (sibling.name == "DoW4PainterTab")
      {
        _tab = sibling.gameObject;
        _tab.SetActive(true);
        return true;
      }
    }
    if (!_logged)
    {
      _logged = true;
      Plugin.Logger.LogInfo("Painter tab bar: " + Describe(parent, 0));
    }
    var copy = Object.Instantiate(anchor.gameObject, parent).Cast<GameObject>();
    copy.name = "DoW4PainterTab";
    copy.transform.SetSiblingIndex(anchor.GetSiblingIndex() + 1);
    StripGameLogic(copy);
    foreach (var text in copy.GetComponentsInChildren(Il2CppType.Of<TMP_Text>(), true))
    {
      text.Cast<TMP_Text>().text = Plugin.Cfg.TabLabel.Value;
    }
    var root = copy.GetComponent(Il2CppType.Of<Graphic>());
    if (root == null)
    {
      // A see-through background so the whole tab is clickable.
      var img = copy.AddComponent(Il2CppType.Of<Image>()).Cast<Image>();
      img.color = new Color(0, 0, 0, 0.004f);
    }
    var button = copy.AddComponent(Il2CppType.Of<Button>()).Cast<Button>();
    button.onClick.AddListener((UnityEngine.Events.UnityAction)new Action(Plugin.Cfg.TogglePanel));
    copy.SetActive(true);
    _tab = copy;
    Plugin.Logger.LogInfo("DoW4Painter.com tab added after \"" + anchor.name + "\"");
    return true;
  }

  /// <summary>The tab that holds the "Advanced" label: the label's ancestor that is a direct child of the tab bar.</summary>
  static Transform? FindAnchorTab()
  {
    var wanted = Plugin.Cfg.TabAnchor.Value.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    TMP_Text? label = null;
    // The label found last time while it is still up and still says "Advanced": no scan of every text in the scene
    // (a scan took ~175 ms in a battle, Dec 13 stutter report).
    if (_label != null && !_label.WasCollected && _label.isActiveAndEnabled && Says(_label, wanted))
    {
      label = _label;
    }
    else
    {
      foreach (var obj in Object.FindObjectsByType(Il2CppType.Of<TMP_Text>(), FindObjectsSortMode.None))
      {
        var t = obj.Cast<TMP_Text>();
        if (t.isActiveAndEnabled && Says(t, wanted))
        {
          label = t;
          break;
        }
      }
      _label = label;
    }
    if (label == null)
    {
      return null;
    }
    // Walk up until the parent also holds the "Basic" tab: the node below it is the Advanced tab.
    var basic = Plugin.Cfg.TabSibling.Value.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    var node = label.transform;
    while (node.parent != null)
    {
      var parent = node.parent;
      foreach (var obj in parent.GetComponentsInChildren(Il2CppType.Of<TMP_Text>(), false))
      {
        var s = (obj.Cast<TMP_Text>().text ?? "").Trim();
        if (basic.Any(w => string.Equals(s, w, StringComparison.OrdinalIgnoreCase)))
        {
          return node;
        }
      }
      node = parent;
    }
    return null;
  }

  /// <summary>Removes the copied tab's game behaviour (KING Art bindings and buttons) so clicking it does nothing of the game's.</summary>
  internal static void StripGameLogic(GameObject go)
  {
    var comps = go.GetComponentsInChildren(Il2CppType.Of<Component>(), true);
    for (var i = comps.Length - 1; i >= 0; i--)
    {
      var c = comps[i];
      var type = c.GetIl2CppType().FullName ?? "";
      if (type.StartsWith("KingArt.") || type.StartsWith("Assets.") || type.Contains("Binding") || type == "UnityEngine.UI.Button" || type == "UnityEngine.UI.Toggle")
      {
        Object.DestroyImmediate(c);
      }
    }
  }

  static string Describe(Transform t, int depth)
  {
    var names = new List<string>();
    var comps = t.GetComponents(Il2CppType.Of<Component>());
    foreach (var c in comps)
    {
      names.Add(c.GetIl2CppType().Name);
    }
    var s = t.name + " [" + string.Join(",", names) + "]";
    if (depth < 3 && t.childCount > 0)
    {
      var kids = new List<string>();
      for (var i = 0; i < t.childCount; i++)
      {
        kids.Add(Describe(t.GetChild(i), depth + 1));
      }
      s += " { " + string.Join("; ", kids) + " }";
    }
    return s;
  }
}
