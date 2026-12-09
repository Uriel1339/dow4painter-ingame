using Assets.Code.UI.com.kingart.dow.ui.PopUpViewModels;
using HarmonyLib;
using KingArt.UI.Services;
using KingArt.Ui.Public.MVVM;
using KingArt.Ui.Public.Services;
using KingArt.Ui.Public.PopUpViewModels;

namespace DoW4Painter.InGame;

/// <summary>
/// The game's pop-ups (seen through their view models): confirmations, errors, and the plain ones with a title, a text
/// and Close ("Switching To Basic Painter", help). During a screenshot run the mod answers them itself: the run kept
/// redeeming behind an open pop-up and the game crashed (Dec 8). Outside a run nothing is answered for the player;
/// codes just wait until the pop-up is gone.
/// </summary>
[HarmonyPatch]
internal static class PopUps
{
  static long _blackSince;

  // The Painter's black screen while it swaps the model (a code for another army, Dec 8): redeeming again in the
  // middle of it crashed the game.
  [HarmonyPostfix, HarmonyPatch(typeof(BlackScreenManager), nameof(BlackScreenManager.ShowBlackScreen))]
  static void BlackShown() => Interlocked.Exchange(ref _blackSince, DateTime.UtcNow.Ticks);

  [HarmonyPostfix, HarmonyPatch(typeof(BlackScreenManager), nameof(BlackScreenManager.HideBlackScreen))]
  static void BlackHidden() => Interlocked.Exchange(ref _blackSince, 0);

  /// <summary>The Painter is loading a model behind its black screen (at most 30 seconds, in case the end is missed).</summary>
  internal static bool Busy
  {
    get
    {
      var since = Interlocked.Read(ref _blackSince);
      return since != 0 && DateTime.UtcNow.Ticks - since < TimeSpan.FromSeconds(30).Ticks;
    }
  }

  // When the latest pop-up appeared: a run answers a pop-up only once it has been up for a moment and the Painter's
  // black screen is gone (or after 10 seconds, in case the black screen waits for it).
  static long _seenAt;

  static void Seen()
  {
    Interlocked.Exchange(ref _seenAt, DateTime.UtcNow.Ticks);
    _manager ??= WindowViewModel.PopUpManager;
  }

  /// <summary>The open pop-up can be answered without cutting into the game's own work.</summary>
  internal static bool Ready
  {
    get
    {
      var up = TimeSpan.FromTicks(DateTime.UtcNow.Ticks - Interlocked.Read(ref _seenAt));
      return up >= TimeSpan.FromSeconds(1.5) && (!Busy || up >= TimeSpan.FromSeconds(10));
    }
  }

  static ConfirmationPopUpViewModel? _confirm;
  static ErrorPopUpViewModel? _error;
  static BasePopUpViewModel? _info;
  static HelpPopUpViewModel? _help;

  [HarmonyPostfix, HarmonyPatch(typeof(ConfirmationPopUpViewModel), nameof(ConfirmationPopUpViewModel.OnPayloadReceived))]
  static void Confirmation(ConfirmationPopUpViewModel __instance, ConfirmationPopUpPayload __0)
  {
    _confirm = __instance;
    Seen();
    Plugin.Logger.LogInfo($"Game pop-up: \"{__0?.Title}\" / \"{__0?.Content}\" (buttons: {__0?.ApplyButtonText} | {__0?.DiscardButtonText} | {__0?.CancelButtonText})");
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ErrorPopUpViewModel), nameof(ErrorPopUpViewModel.OnPayloadReceived))]
  static void Error(ErrorPopUpViewModel __instance)
  {
    _error = __instance;
    Seen();
    Plugin.Logger.LogInfo($"Game error pop-up: \"{__instance.Title}\" / \"{__instance.Content}\"");
  }

  /// <summary>The plain pop-ups: title, text, Close ("Switching To Basic Painter").</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(BasePopUpViewModel), nameof(BasePopUpViewModel.OnPayloadReceived))]
  static void Info(BasePopUpViewModel __instance)
  {
    _info = __instance;
    Seen();
    Plugin.Logger.LogInfo($"Game pop-up: \"{__instance.Title}\" / \"{__instance.Content}\" (Close)");
  }

  [HarmonyPostfix, HarmonyPatch(typeof(HelpPopUpViewModel), nameof(HelpPopUpViewModel.OnPayloadReceived))]
  static void Help(HelpPopUpViewModel __instance)
  {
    _help = __instance;
    Seen();
    Plugin.Logger.LogInfo($"Game help pop-up: \"{__instance.Title}\"");
  }

  // No hooks on the pop-ups' close methods (HidePopUp, Cleanup, Apply...): with a postfix on BasePopUpViewModel.HidePopUp,
  // closing "Switching To Basic Painter" crashed the game every time, by hand too (Dec 8, coreclr 0xc0000005). Closing
  // runs the Painter switch inside HidePopUp, and something in it can't pass through a hooked method. The game's pop-up
  // manager says whether one is still open instead.
  static IPopUpManager? _manager;

  /// <summary>One of the game's pop-ups is on screen. Unity thread.</summary>
  internal static bool Open
  {
    get
    {
      if (_manager == null || _manager.WasCollected)
      {
        return false;
      }
      if (_manager.HasOpenPopUp())
      {
        return true;
      }
      _confirm = null;
      _error = null;
      _info = null;
      _help = null;
      return false;
    }
  }

  static bool Live(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase? vm) => vm != null && !vm.WasCollected;

  /// <summary>Answers the open pop-up as the player would to carry on: OK on a confirmation, Close on the others.
  /// Does nothing until the pop-up is <see cref="Ready"/>; callers keep asking each frame.</summary>
  internal static void Answer()
  {
    if (!Ready)
    {
      return;
    }
    if (_confirm != null && !_confirm.WasCollected)
    {
      var vm = _confirm;
      _confirm = null;
      Plugin.Logger.LogInfo("Screenshot run: confirming the game's pop-up");
      vm.Apply();
      return;
    }
    if (_error != null && !_error.WasCollected)
    {
      var vm = _error;
      _error = null;
      Plugin.Logger.LogInfo("Screenshot run: closing the game's error pop-up");
      // Its Close button, as a click would; hiding it is the fallback.
      if (vm.CloseButton != null)
      {
        vm.CloseButton.OnClick();
      }
      else
      {
        vm.HidePopUp();
      }
      return;
    }
    if (_info != null && !_info.WasCollected)
    {
      var vm = _info;
      _info = null;
      Plugin.Logger.LogInfo("Screenshot run: closing the game's pop-up");
      if (vm.CloseButton != null)
      {
        vm.CloseButton.OnClick();
      }
      else
      {
        vm.HidePopUp();
      }
      return;
    }
    if (_help != null && !_help.WasCollected)
    {
      var vm = _help;
      _help = null;
      Plugin.Logger.LogInfo("Screenshot run: closing the game's help pop-up");
      vm.HidePopUp();
    }
  }
}
