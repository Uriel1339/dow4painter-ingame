using Assets.Code.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.Freehand;

/// <summary>The Painter's objects: its view model (captured by a hook), scene manager, camera, model and bakers.</summary>
internal static class Game
{
  static ArmyPainterViewModel? _vm;

  internal static void Capture(ArmyPainterViewModel vm)
  {
    if (_vm == null || _vm.WasCollected || _vm.Pointer != vm.Pointer)
    {
      _vm = vm;
      Plugin.Logger.LogInfo("Freehand: Painter view model found");
    }
  }

  internal static ArmyPainterViewModel? Painter => _vm != null && !_vm.WasCollected ? _vm : null;

  static ArmyPainterSceneManager? _scene;

  /// <summary>Fallback when the view model hook doesn't fire: the scene manager seen in its own update.</summary>
  internal static void CaptureScene(ArmyPainterSceneManager s)
  {
    if (_scene == null || _scene.WasCollected || _scene.Pointer != s.Pointer)
    {
      _scene = s;
      Plugin.Logger.LogInfo("Freehand: Painter scene manager found");
    }
  }

  internal static ArmyPainterSceneManager? Scene
  {
    get
    {
      var s = Painter?._armyPainterSceneManager;
      if (s != null && !s.WasCollected)
      {
        return s;
      }
      return _scene != null && !_scene.WasCollected ? _scene : null;
    }
  }

  internal static Camera? Cam
  {
    get
    {
      var c = Scene?._armyPainterCameraController?._camera?.Camera;
      return c != null && !c.WasCollected ? c : null;
    }
  }

  internal static KingArt.Dow.Pool.ModelInstance? ModelInstance
  {
    get
    {
      var m = Scene?._animation?._model;
      return m != null && !m.WasCollected ? m : null;
    }
  }

  internal static Transform? Model
  {
    get
    {
      var t = ModelInstance?.transform;
      return t != null && !t.WasCollected ? t : null;
    }
  }

  /// <summary>The Painter is on screen with a model (its camera renders).</summary>
  internal static bool PainterOpen
  {
    get
    {
      var c = Cam;
      return c != null && c.isActiveAndEnabled && Model != null && Scene!.IsSceneLoaded;
    }
  }

  /// <summary>The Painter shows a building (simple paint: three flat colours, no paint bake for the brush to land in;
  /// 2026-12-20).</summary>
  internal static bool OnBuilding
  {
    get
    {
      try
      {
        return Scene?._archetype is { } a && !a.WasCollected && a.UseSimplePaintMode;
      }
      catch (Exception)
      {
        return false;
      }
    }
  }

  /// <summary>The Painter is editing a scheme (advanced edit mode).</summary>
  internal static bool Editing
  {
    get
    {
      try
      {
        return Painter?._inEditMode == true;
      }
      catch (Exception)
      {
        return false;
      }
    }
  }

  /// <summary>The ids of the player's own schemes.</summary>
  internal static HashSet<string> YourSchemes()
  {
    var ids = new HashSet<string>();
    try
    {
      var list = Painter?.ArmyPainterSchemeService?._customSchemes;
      for (var i = 0; list != null && i < list.Count; i++)
      {
        if (list[i]?.Identifier is { Length: > 0 } id)
        {
          ids.Add(id);
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Freehand: your schemes not listed: " + e.Message);
    }
    return ids;
  }

  /// <summary>The scheme on show: its identifier (the key of the paint on disk).</summary>
  internal static string SchemeId
  {
    get
    {
      var vm = Painter;
      if (vm == null)
      {
        return "";
      }
      string? id = null;
      try
      {
        id = vm.SelectedPreset?.SchemeData?.Identifier;
      }
      catch (Exception)
      {
        // A preset without scheme data.
      }
      if (string.IsNullOrEmpty(id))
      {
        id = vm._workingScheme?.Identifier;
      }
      return id ?? "";
    }
  }

  internal static string SchemeTitle
  {
    get
    {
      try
      {
        return Painter?.SelectedPreset?.SchemeData?.Title ?? "";
      }
      catch (Exception)
      {
        return "";
      }
    }
  }

  /// <summary>The Painter's bakers (one per model asset of the unit on show).</summary>
  internal static List<ArmyPainterModelBakerScope> Bakers()
  {
    var list = new List<ArmyPainterModelBakerScope>();
    var b = Scene?._bakers;
    for (var i = 0; b != null && i < b.Count; i++)
    {
      var x = b[i];
      if (x != null && !x.WasCollected)
      {
        list.Add(x);
      }
    }
    return list;
  }

  /// <summary>The Painter's baker behind this baker (battles and other menus bake too; those are left alone).</summary>
  internal static ArmyPainterModelBakerScope? PainterBaker(ArmyPainterModelBaker baker)
  {
    var b = Scene?._bakers;
    for (var i = 0; b != null && i < b.Count; i++)
    {
      var x = b[i];
      if (x != null && x.Pointer == baker.Pointer)
      {
        return x;
      }
    }
    return null;
  }

  /// <summary>Bakes only these parts again (bakers by asset GUID), on the textures they show, with the stack the
  /// Painter last gave them. Returns how many were baked.</summary>
  internal static int RebakeOnly(IEnumerable<string> guids)
  {
    var set = new HashSet<string>(guids.Where(g => !string.IsNullOrEmpty(g)));
    var bakers = Bakers();
    // Paint on Rem-Forge's helmet: only a full rebake makes Rem-Forge bake the helmet again (0: the caller does that).
    if (set.Any(g => bakers.All(b => b.AssetGUID != g)))
    {
      return 0;
    }
    var n = 0;
    foreach (var b in bakers)
    {
      if (set.Contains(b.AssetGUID ?? "") && b.RenderTexture != null)
      {
        b.Bake(b.RenderTexture);
        n++;
      }
    }
    if (n > 0)
    {
      BakeHook.RebakeAsked("part");
    }
    return n;
  }

  /// <summary>Asks the Painter to bake the model again (RebakeWay in the config; phase 0 test 5).</summary>
  internal static string Rebake(string? way = null)
  {
    way ??= Plugin.Cfg.Rebake.Value;
    var scene = Scene;
    if (scene == null)
    {
      return "no Painter";
    }
    switch (way)
    {
      case "refresh":
      {
        // A copy: RefreshPreview may clear its own list before taking the new one.
        var copy = new Il2CppSystem.Collections.Generic.List<KingArt.Rendering.DecalBaker.IModelTextureModifier<ArmyPainterModelBaker>>();
        var mods = scene._modelTextureModifiers;
        for (var i = 0; mods != null && i < mods.Count; i++)
        {
          copy.Add(mods[i]);
        }
        scene.RefreshPreview(copy);
        break;
      }
      case "preview":
        Painter?.SetPreviewDirty();
        break;
      case "direct":
        // The baker's own Bake on the textures the model shows, with the stack the Painter gave it.
        foreach (var b in Bakers())
        {
          if (b.RenderTexture != null)
          {
            b.Bake(b.RenderTexture);
          }
        }
        break;
      case "flag":
        scene._bakerDirty = true;
        break;
      case "apply":
        scene.SetBakerDirty();
        scene.ApplyPendingPreviewChanges();
        break;
      case "base":
        Painter?.UpdateBasePreview();
        break;
      case "load":
        Painter?.LoadSelectedScheme(true);
        break;
      default:
        scene.SetBakerDirty();
        break;
    }
    BakeHook.RebakeAsked(way);
    return "rebake " + way;
  }
}

/// <summary>Captures the Painter's view model (not through the hooks the painter mod uses for that: Prepare,
/// OnSchemeDownloaded); sees the scheme saved (SaveScheme, SaveSchemeAsync: the painter mod's decals hook them too).</summary>
[HarmonyPatch]
internal static class GameHooks
{
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.OnUpdate))]
  static void Updated(ArmyPainterViewModel __instance)
  {
    using var perf = Perf.Measure(Perf.PainterView);
    Game.Capture(__instance);
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.LoadSelectedScheme))]
  static void Loaded(ArmyPainterViewModel __instance)
  {
    using var perf = Perf.Measure(Perf.PainterView);
    Game.Capture(__instance);
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SetPreviewDirty))]
  static void Dirty(ArmyPainterViewModel __instance)
  {
    using var perf = Perf.Measure(Perf.PainterView);
    Game.Capture(__instance);
  }

  // The game saves the scheme (its Save button in the edit): the Freehand paint as it is then is the scheme's (EditGuard).
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SaveScheme))]
  static void Saving() => SchemeSaved();

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SaveSchemeAsync))]
  static void SavingAsync() => SchemeSaved();

  static void SchemeSaved()
  {
    try
    {
      EditGuard.Saved();
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Freehand: scheme save: " + e.Message);
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.Update))]
  static void SceneUpdated(ArmyPainterSceneManager __instance)
  {
    using var perf = Perf.Measure(Perf.SceneUpdate);
    Game.CaptureScene(__instance);
  }
}
