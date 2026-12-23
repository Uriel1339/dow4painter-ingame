using HarmonyLib;
using KingArt.Dow.ArmyPainter;

namespace DoW4Painter.InGame;

/// <summary>Before every bake (the Painter and single-player battles; stock multiplayer battles stay stock): the mod's
/// patterns a layer uses are put in the baker's library. Until 0.16.1 they went in only when a style's surface type
/// list opened, so in a fresh session a scheme with a pattern showed and played without its second colour.</summary>
[HarmonyPatch]
internal static class PatternPresent
{
  static string _error = "";

  [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.RenderCallback))]
  static void Before(ArmyPainterModelBaker __instance)
  {
    if (!Plugin.Cfg.PatternSurface.Value || SchemeExtras.BattleHook.Stock)
    {
      return;
    }
    try
    {
      var stack = __instance._stack;
      var lib = __instance.Library;
      if (stack == null || lib == null)
      {
        return;
      }
      for (var i = 0; i < stack.Count; i++)
      {
        if (stack[i]?.TryCast<ArmyPainterBrushLayer>()?.gradient?.pattern is { } name && name.StartsWith("dow4p_"))
        {
          PatternLibrary.Present(lib, name);
        }
      }
    }
    catch (Exception e)
    {
      if (_error != e.Message)
      {
        _error = e.Message;
        Plugin.Logger.LogWarning("Pattern bake: " + e);
      }
    }
  }
}
