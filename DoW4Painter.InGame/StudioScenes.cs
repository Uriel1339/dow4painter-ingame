using System.Collections;
using Assets.Code.ArmyPainter;
using BepInEx.Unity.IL2CPP.Utils;
using HarmonyLib;
using UnityEngine;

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
        return _reloading ? $"{chosen} (loading)" : Loaded != null && Loaded != chosen ? $"{chosen} (leave and come back)" : chosen;
      }
    }

    /// <summary>The backdrop this session loaded (null before the Painter loaded one).</summary>
    internal static string? Loaded { get; set; }

    /// <summary>How the Painter's scene is loaded again: "reset" (ResetForReload, unload, preload: without the reset the
    /// preload returns at once and loads nothing), "unload" or "none" (dev bridge).</summary>
    internal static string ReloadWay = "reset";

    static bool _reloading;

    internal static bool Reloading => _reloading;

    /// <summary>The Painter's Show, held while its scene loads again (its open sequence waits on it).</summary>
    internal static Il2CppSystem.Threading.Tasks.TaskCompletionSource<bool>? HeldShow;

    /// <summary>The Painter closed with another backdrop chosen: its scene is unloaded and loaded again in the background,
    /// as the game does around a battle, so the next visit shows the new backdrop (Andreas, Dec 9: "the next start is
    /// still super painful... trigger the reloading based on leaving the painter and going back into it").</summary>
    internal static void Closed(ArmyPainterSceneManager? m)
    {
      if (m == null || Loaded == null || Loaded == Plugin.Cfg.Backdrop.Value || _reloading || ReloadWay == "none")
      {
        return;
      }
      Driver.Instance?.StartCoroutine(Reload(m, ReloadWay));
    }

    internal static IEnumerator Reload(ArmyPainterSceneManager m, string way)
    {
      _reloading = true;
      // The game preloads its environment subscene by name (AP_Highland_master); the swap to the backdrop happens in LoadSubscene.
      var name = string.IsNullOrEmpty(m._subsceneName) ? "AP_Highland_master" : m._subsceneName;
      Plugin.Logger.LogInfo($"Studio: reloading the Painter's scene {name} ({way}) for {Plugin.Cfg.Backdrop.Value}");
      // The Painter hides its scene as it closes.
      yield return new WaitForSecondsRealtime(1.5f);
      Il2CppSystem.Threading.Tasks.Task? task = null;
      IEnumerator Wait(string step)
      {
        var waited = 0f;
        while (task != null && !task.IsCompleted && waited < 60f)
        {
          waited += Time.unscaledDeltaTime;
          yield return null;
        }
        Plugin.Logger.LogInfo($"Studio: {step} {(task == null ? "no task" : task.IsFaulted ? "failed: " + task.Exception?.Message : task.IsCompleted ? "done" : "still running")} after {waited:0.0} s");
      }
      if (way == "reset")
      {
        m.ResetForReload();
      }
      task = m.UnloadArmyPainterScene();
      yield return Wait("unload");
      task = m.PreloadArmyPainterScene(name);
      yield return Wait("preload");
      _reloading = false;
      // Back in the Painter before the scene was in (shown then, it was half a scene: washed out, model hidden; hidden and
      // shown again from here, a black loading screen): the Painter's own Show goes ahead now.
      if (HeldShow is { } held)
      {
        HeldShow = null;
        task = m.ShowArmyPainterScene();
        yield return Wait("show");
        held.TrySetResult(true);
      }
    }

    internal static void Next(int by)
    {
      var i = Array.IndexOf(Backdrops, Plugin.Cfg.Backdrop.Value);
      var next = Backdrops[((i < 0 ? 0 : i) + by + Backdrops.Length) % Backdrops.Length];
      Plugin.Cfg.Backdrop.Value = next;
      StudioPanel.Say(next == Loaded ? $"Backdrop: {next}" : $"Backdrop: {next}. Leave the Painter and come back to load it.");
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
    // "map:<scene>" (set by hand in the config, a test): a battle map's scene in place of the Painter's environment.
    var name = want.StartsWith("map:") ? want.Substring(4) : Array.IndexOf(Studio.Scenes.Backdrops, want) >= 0 ? $"AP_{want}_master" : null;
    if (name == null)
    {
      return;
    }
    if (name != sceneName)
    {
      Plugin.Logger.LogInfo($"Studio: backdrop {sceneName} -> {name}");
      sceneName = name;
    }
    Studio.Scenes.Loaded = want;
  }

  /// <summary>The backdrop under its own name in the Painter's scene manager too: the game hides and unloads the
  /// environment by that name, so with only the load swapped, Iceland and Wasteland stayed visible behind the main menu
  /// (Andreas, Dec 9) and a switched-away backdrop was never unloaded.</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.PreloadArmyPainterScene))]
  static void Preload(ArmyPainterSceneManager __instance, ref string sceneName)
  {
    Swap(ref sceneName);
    if (!string.IsNullOrEmpty(sceneName) && sceneName.EndsWith("_master"))
    {
      __instance._subsceneName = sceneName;
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.LoadSubscene))]
  static void Subscene(ref string sceneName) => Swap(ref sceneName);

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.LoadSceneRoots))]
  static void Roots(ref string sceneName) => Swap(ref sceneName);

  /// <summary>Entering the Painter while its scene loads again: the Show waits for the load (Studio.Scenes.Reload).</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.ShowArmyPainterScene))]
  static bool Show(ref Il2CppSystem.Threading.Tasks.Task __result)
  {
    if (!Studio.Scenes.Reloading)
    {
      return true;
    }
    Studio.Scenes.HeldShow ??= new Il2CppSystem.Threading.Tasks.TaskCompletionSource<bool>();
    __result = Studio.Scenes.HeldShow.Task;
    Plugin.Logger.LogInfo("Studio: the Painter opens while its backdrop loads; showing it when the load is done");
    return false;
  }

}
