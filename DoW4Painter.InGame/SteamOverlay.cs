using HarmonyLib;
using KingArt.PlatformToolkit.Steam;
using Steamworks;

namespace DoW4Painter.InGame;

/// <summary>The Steam overlay's web browser (Shift+Tab), which is already signed in to the player's Steam account.</summary>
[HarmonyPatch]
internal static class SteamOverlay
{
  /// <summary>The panel was hidden to make room for the overlay.</summary>
  static volatile bool _panelWaiting;

  /// <param name="forBrowser">The browser panel made room for the overlay and comes back when it closes.</param>
  /// <returns>false when the player turned the Steam overlay off for this game.</returns>
  internal static bool Open(string url, bool forBrowser = true)
  {
    if (!SteamUtils.IsOverlayEnabled())
    {
      return false;
    }
    SteamFriends.ActivateGameOverlayToWebPage(url, EActivateGameOverlayToWebPageMode.k_EActivateGameOverlayToWebPageMode_Modal);
    _panelWaiting = forBrowser;
    return true;
  }

  /// <summary>
  /// The game's own handler for the overlay opening and closing. When the player closes the overlay without signing
  /// in, the panel that made room for it comes back. (After a sign-in the page has already brought it back.)
  /// </summary>
  [HarmonyPostfix, HarmonyPatch(typeof(SteamImplementation), "OnOverlayChanged")]
  static void Changed(GameOverlayActivated_t __0)
  {
    if (__0.m_bActive != 0 || !_panelWaiting)
    {
      return;
    }
    _panelWaiting = false;
    Driver.RunOnMain(() =>
    {
      if (!BrowserPanel.Visible)
      {
        BrowserPanel.Show(null);
      }
    });
  }
}
