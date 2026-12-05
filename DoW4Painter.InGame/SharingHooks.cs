using Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainter;
using HarmonyLib;

namespace DoW4Painter.InGame;

/// <summary>
/// The Painter's scheme sharing module (Create Scheme Code / Redeem). Its view model is captured whenever the game
/// updates it, so the mod can read a newly created code and fill the Redeem box. Only the Painter uses it.
/// </summary>
[HarmonyPatch]
internal static class SharingHooks
{
  internal static ArmyPainterSchemeSharingModuleViewModel? Current;
  /// <summary>Set when the player clicks Create Scheme Code, so a code that is merely shown again isn't offered twice.</summary>
  internal static volatile bool GenerateClicked;
  static readonly HashSet<string> Seen = new();

  static void Capture(ArmyPainterSchemeSharingModuleViewModel vm, string hook)
  {
    if (Current == null || Current.Pointer != vm.Pointer)
    {
      Current = vm;
    }
    if (Seen.Add(hook))
    {
      Plugin.Logger.LogInfo("Sharing module seen via " + hook);
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.Update))]
  static void Updated(ArmyPainterSchemeSharingModuleViewModel __instance) => Capture(__instance, "Update");

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.RefreshButtons))]
  static void Refreshed(ArmyPainterSchemeSharingModuleViewModel __instance) => Capture(__instance, "RefreshButtons");

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.Prepare))]
  static void Prepared(ArmyPainterSchemeSharingModuleViewModel __instance) => Capture(__instance, "Prepare");

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.Cleanup))]
  static void CleanedUp(ArmyPainterSchemeSharingModuleViewModel __instance)
  {
    if (Current != null && Current.Pointer == __instance.Pointer)
    {
      Current = null;
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeSharingModuleViewModel), nameof(ArmyPainterSchemeSharingModuleViewModel.OnGenerateCodeClicked))]
  static void GenerateCodeClicked(ArmyPainterSchemeSharingModuleViewModel __instance)
  {
    Capture(__instance, "OnGenerateCodeClicked");
    GenerateClicked = true;
  }

  internal static ArmyPainterSchemeSharingModuleViewModel? Live => Current != null && !Current.WasCollected ? Current : null;

  /// <summary>Puts a code from the site into the game's Redeem box (and presses Redeem if configured).</summary>
  internal static void ApplyCode(string code)
  {
    var vm = Live;
    if (vm == null)
    {
      Plugin.Logger.LogWarning("Apply: the Painter's sharing module hasn't been seen yet");
      return;
    }
    vm.SwitchToRedeemCode();
    vm.CodeToRedeem = code;
    Plugin.Logger.LogInfo($"Code {code} put in the Redeem box");
    if (Plugin.Cfg.AutoRedeem.Value)
    {
      vm.TryRedeemCode();
    }
  }
}
