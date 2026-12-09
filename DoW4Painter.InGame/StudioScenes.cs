using Assets.Code.ArmyPainter;
using HarmonyLib;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Other backdrops (Andreas, Dec 8: "change different battlefield/scenes"): the Painter ships three environments,
  /// Highland, Iceland and Wasteland (AvailableScenes), and loads one, Highland, once per game session. Changing it while
  /// the Painter is open closed the game or left it on a black loading screen, whichever way it was done. The Studio
  /// picks the backdrop for the next start instead (Studio.Backdrop): the Painter then loads that environment through
  /// its own loading path.
  /// </summary>
  internal static class Scenes
  {
    internal static readonly string[] Backdrops = { "Highland", "Iceland", "Wasteland" };

    internal static string Current
    {
      get
      {
        var chosen = Plugin.Cfg.Backdrop.Value;
        return Loaded != null && Loaded != chosen ? $"{chosen} (next start)" : chosen;
      }
    }

    /// <summary>The backdrop this session loaded (null before the Painter loaded one).</summary>
    internal static string? Loaded { get; set; }

    internal static void Next(int by)
    {
      var i = Array.IndexOf(Backdrops, Plugin.Cfg.Backdrop.Value);
      var next = Backdrops[((i < 0 ? 0 : i) + by + Backdrops.Length) % Backdrops.Length];
      Plugin.Cfg.Backdrop.Value = next;
      StudioPanel.Say(next == Loaded ? $"Backdrop: {next}" : $"Backdrop: {next}. Restart the game to load it (the Painter loads its scene once per start).");
    }
  }
}

/// <summary>The Painter's environment, swapped for the chosen backdrop as it loads (Studio.Scenes).</summary>
[HarmonyPatch]
internal static class SceneBackdrop
{
  static void Swap(ref string sceneName)
  {
    if (string.IsNullOrEmpty(sceneName) || !sceneName.StartsWith("AP_") || !sceneName.EndsWith("_master"))
    {
      return;
    }
    var want = Plugin.Cfg.Backdrop.Value;
    if (Array.IndexOf(Studio.Scenes.Backdrops, want) >= 0)
    {
      var name = $"AP_{want}_master";
      if (name != sceneName)
      {
        Plugin.Logger.LogInfo($"Studio: backdrop {sceneName} -> {name}");
        sceneName = name;
      }
      Studio.Scenes.Loaded = want;
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.LoadSubscene))]
  static void Subscene(ref string sceneName) => Swap(ref sceneName);

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.LoadSceneRoots))]
  static void Roots(ref string sceneName) => Swap(ref sceneName);
}
