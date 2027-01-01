using Assets.Code.ArmyPainter.Input;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DoW4Painter.InGame;

/// <summary>
/// A click on a mod panel is no click on the model behind it (Andreas, Dec 31: See-through "keeps saying 'select parts on the
/// model first' but I did that"). The Painter's part selection reads the mouse on its own and only knows the game's menus:
/// every real click on the Studio, Armoury or Freehand panel counted as a click beside the model and cleared the selection
/// before the button looked at it. The press and its release both stay with the panel.
/// </summary>
[HarmonyPatch]
internal static class PanelClicks
{
  static bool _ours;

  /// <summary>How many clicks stayed with a panel (dev bridge "selparts").</summary>
  internal static int Kept;

  [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(ArmyPainterPartSelectionInputMode), nameof(ArmyPainterPartSelectionInputMode.LeftMouseButton))]
  static bool Click(ArmyPainterPartSelectionInputMode __instance, bool value, ref bool __result)
  {
    if (value)
    {
      _ours = Over(__instance._mousePosition);
      Kept += _ours ? 1 : 0;
    }
    if (!_ours)
    {
      return true;
    }
    __result = true;
    return false;
  }

  /// <summary>The topmost thing under that screen point (from the bottom left) belongs to one of the mods' panels.</summary>
  internal static bool Over(Vector2 at)
  {
    try
    {
      var es = EventSystem.current;
      if (es == null)
      {
        return false;
      }
      var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
      es.RaycastAll(new PointerEventData(es) { position = at }, hits);
      return hits.Count > 0 && hits[0].gameObject is { } go && go != null && IsPanel(go.transform.root.name);
    }
    catch (Exception e)
    {
      if (!_told)
      {
        _told = true;
        Plugin.Logger.LogInfo("Panel clicks: " + e.Message);
      }
      return false;
    }
  }

  static bool _told;

  internal static bool IsPanel(string root) =>
    root.StartsWith("DoW4Painter_", StringComparison.Ordinal) || root.StartsWith("DoW4Freehand_", StringComparison.Ordinal) || root.StartsWith("DoW4Armoury_", StringComparison.Ordinal);
}
