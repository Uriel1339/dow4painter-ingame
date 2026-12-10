using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// Dev bridge probes ("probe ..."): read what only the running game can tell (pattern textures, the model's components,
/// asset lifetimes, addressable keys, scenes). Off with the bridge. Unity thread.
/// </summary>
internal static class DevProbe
{
  static readonly List<Object> Kept = new();
  static float _watchUntil;
  static float _nextWatch;

  internal static string Run(string what, string arg)
  {
    switch (what)
    {
      case "patterns":
      {
        var lines = new List<string>();
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>()))
        {
          var lib = o.Cast<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>();
          var tex = lib._textures;
          lines.Add($"{lib.name}: textures {tex?.Length}, sprites {lib._sprites?.Length}, lookup {lib._textureLookupTable?.Count}, sprite lookup {lib._spriteLookupTable?.Count}");
          for (var i = 0; tex != null && i < tex.Length; i++)
          {
            var p = tex[i];
            var t = p.texture;
            lines.Add($"  {p.name}: {(t == null ? "null" : $"{t.name} {t.width}x{t.height} {t.format} {t.graphicsFormat} mips {t.mipmapCount} wrap {t.wrapMode} readable {t.isReadable}")} scale {p.scale} offset {p.offset}");
          }
          var sprites = lib._sprites;
          for (var i = 0; sprites != null && i < sprites.Length && i < 12; i++)
          {
            lines.Add($"  sprite {sprites[i]?.name}");
          }
          var keys = new List<string>();
          var e = lib._spriteLookupTable?.Keys.GetEnumerator();
          while (e != null && e.MoveNext())
          {
            keys.Add(e.Current);
          }
          lines.Add("  sprite keys: " + string.Join(", ", keys.Take(30)));
        }
        return string.Join("\n", lines);
      }
      case "comps":
      {
        var model = Studio.Model;
        if (model == null)
        {
          return "no model";
        }
        var lines = new List<string>();
        foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Component>(), true))
        {
          var name = c.GetIl2CppType().FullName;
          if (name != "UnityEngine.Transform")
          {
            lines.Add($"{c.gameObject.name}: {name}");
          }
        }
        var a = model.GetComponentInChildren(Il2CppType.Of<Animator>(), true)?.Cast<Animator>();
        if (a != null)
        {
          lines.Add($"Animator on {a.gameObject.name}: avatar {a.avatar?.name} controller {a.runtimeAnimatorController?.name} optimized {!a.hasTransformHierarchy} culling {a.cullingMode} update {a.updateMode} rootMotion {a.applyRootMotion}");
        }
        return string.Join("\n", lines.Distinct().Take(80));
      }
      case "keep":
      {
        Kept.Clear();
        var model = Studio.Model;
        foreach (var c in model!.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), true))
        {
          Kept.Add(c.Cast<SkinnedMeshRenderer>().sharedMesh);
        }
        var a = model.GetComponentInChildren(Il2CppType.Of<Animator>(), true)?.Cast<Animator>();
        if (a?.avatar != null)
        {
          Kept.Add(a.avatar);
        }
        var clip = Studio.Scene?._animation?._wrappedAnimator?._currentlyPlayedPlayable.GetAnimationClip();
        if (clip != null)
        {
          Kept.Add(clip);
        }
        return "kept " + string.Join(", ", Kept.Select(k => k.GetIl2CppType().Name + " " + k.name));
      }
      case "alive":
        return string.Join("\n", Kept.Select(k => $"{k.GetIl2CppType().Name}: alive {k != null && !k.WasCollected && k.GetInstanceID() != 0 && (Object)k != null}"));
      case "watch":
        _watchUntil = Time.unscaledTime + (float.TryParse(arg, out var s) ? s : 10f);
        return "watching the played clip";
      case "buildscenes":
      {
        var lines = new List<string>();
        for (var i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCountInBuildSettings; i++)
        {
          lines.Add(UnityEngine.SceneManagement.SceneUtility.GetScenePathByBuildIndex(i));
        }
        return string.Join("\n", lines);
      }
      case "tree":
      {
        // The first active object whose path has the text: its children (4 deep) and their components.
        Transform? found = null;
        foreach (var o in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<RectTransform>(), FindObjectsSortMode.None))
        {
          var t = o.Cast<Transform>();
          if (t.name.Contains(arg, StringComparison.OrdinalIgnoreCase))
          {
            found = t;
            break;
          }
        }
        if (found == null)
        {
          return "not found";
        }
        var lines = new List<string>();
        void Dump(Transform t, int depth)
        {
          var comps = t.GetComponents(Il2CppType.Of<Component>()).Select(c => c.GetIl2CppType().Name).Where(n => n != "RectTransform");
          lines.Add(new string(' ', depth * 2) + t.name + (t.gameObject.activeSelf ? "" : " (off)") + " [" + string.Join(",", comps) + "]");
          for (var i = 0; depth < 4 && i < t.childCount && lines.Count < 60; i++)
          {
            Dump(t.GetChild(i), depth + 1);
          }
        }
        Dump(found, 0);
        return string.Join("\n", lines);
      }
      case "vfx":
      {
        var lines = new List<string>();
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ParticleSystem>()))
        {
          lines.Add("ps " + o.Cast<ParticleSystem>().gameObject.transform.root.name);
        }
        return string.Join("\n", lines.Distinct().Take(80));
      }
    }
    return "unknown probe";
  }

  /// <summary>Every frame: the clip watch (which clip the Painter's model plays, and its time).</summary>
  internal static void Tick()
  {
    if (Time.unscaledTime > _watchUntil || Time.unscaledTime < _nextWatch)
    {
      return;
    }
    _nextWatch = Time.unscaledTime + 0.25f;
    var a = Studio.Scene?._animation?._wrappedAnimator;
    if (a == null)
    {
      return;
    }
    string clip;
    try
    {
      clip = a._currentlyPlayedPlayable.GetAnimationClip()?.name ?? "-";
    }
    catch (Exception)
    {
      clip = "?";
    }
    Plugin.Logger.LogInfo($"Probe: clip {clip} time {a.GetTime():0.00} of {a.GetDuration():0.00}");
  }
}

/// <summary>Probe logs for the skirmish lobby and battle setup (AI schemes groundwork).</summary>
[HarmonyPatch]
internal static class SetupProbe
{
  // The Painter's scene loading, as the game calls it (when it preloads, shows, hides and unloads its scene).
  static void Log(string what, Assets.Code.ArmyPainter.ArmyPainterSceneManager m, string arg = "") =>
    Plugin.Logger.LogInfo($"Probe scene: {what}({arg}) loaded {m.IsSceneLoaded} preview {m._previewSceneName} sub {m._subsceneName} at {Time.realtimeSinceStartup:0.0}");

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.PreloadArmyPainterScene))]
  static void Preload(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance, string sceneName) => Log("Preload", __instance, sceneName);

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.LoadArmyPainterScene))]
  static void LoadScene(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance, string sceneName) => Log("Load", __instance, sceneName);

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.UnloadArmyPainterScene))]
  static void Unload(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance) => Log("Unload", __instance);

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.ShowArmyPainterScene))]
  static void Show(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance) => Log("Show", __instance);

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.HideArmyPainterScene))]
  static void Hide(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance) => Log("Hide", __instance);

  [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.ResetForReload))]
  static void Reset(Assets.Code.ArmyPainter.ArmyPainterSceneManager __instance) => Log("ResetForReload", __instance);

  [HarmonyPostfix, HarmonyPatch(typeof(Assets.Code.UI.com.kingart.dow.ui.Party.PlayerSlotViewModel), nameof(Assets.Code.UI.com.kingart.dow.ui.Party.PlayerSlotViewModel.RefreshAvailableColors))]
  static void Colors(Assets.Code.UI.com.kingart.dow.ui.Party.PlayerSlotViewModel __instance)
  {
    try
    {
      var setup = __instance.AssignedSetupSlot;
      var slot = setup?.BattleSetup;
      var entries = __instance.ColorSetting?.AvailableEntries;
      var list = new List<string>();
      for (var i = 0; entries != null && i < entries.Count; i++)
      {
        var e = entries[i];
        list.Add($"[{e.Text}|{e.Icon}|{(e.HasColor ? ColorUtility.ToHtmlStringRGB(e.Color) : "-")}]");
      }
      Plugin.Logger.LogInfo($"Probe lobby: slot {slot?.BattleSlotId} ai {setup?.IsOccupiedByAI} faction {slot?.ChosenFaction} scheme '{slot?.SetSchemeIdentifier}' variant '{slot?.ModelVariantScheme}' selected {__instance.ColorSetting?.SelectedEntry?.Text}/{(__instance.ColorSetting?.SelectedEntry?.HasColor == true ? ColorUtility.ToHtmlStringRGB(__instance.ColorSetting.SelectedEntry.Color) : "-")} entries {string.Join(" ", list)}");
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Probe lobby: " + e.Message);
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.SetupBattleSlots))]
  static void Setup(KingArt.BattleLib.Config.BattleSetup battleSetup)
  {
    try
    {
      var slots = battleSetup?.Slots;
      for (var i = 0; slots != null && i < slots.Count; i++)
      {
        var s = slots[i];
        Plugin.Logger.LogInfo($"Probe setup: slot {s.BattleSlotId} faction {s.ChosenFaction} ai {s.AIType} scheme '{s.SetSchemeIdentifier}' variant '{s.ModelVariantScheme}'");
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Probe setup: " + e.Message);
    }
  }
}
