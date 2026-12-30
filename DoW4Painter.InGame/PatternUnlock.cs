using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using Assets.Code.UI.Ingame.Config;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// The "Pattern" surface type (Andreas, Dec 8: the game's tooltip lists it, the dropdown doesn't). The game has it all:
/// the material type, its pattern picker and colour settings, and pattern textures in its resource library; the style
/// editor just leaves it out of its allowed types. This adds it back before the editor lists its options, when the
/// library has pattern textures. Settings: Painter.PatternSurface.
/// </summary>
[HarmonyPatch]
internal static class PatternUnlock
{
  static int _patterns = -1;
  const string Option = "Pattern";

  /// <summary>How many pattern textures the game has (read once): the libraries' Textures, not their channel names.</summary>
  internal static int Patterns()
  {
    if (_patterns >= 0)
    {
      return _patterns;
    }
    _patterns = 0;
    var names = new List<string>();
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterResourceLibrary>()))
    {
      var lib = o.Cast<ArmyPainterResourceLibrary>();
      var textures = lib.Textures;
      for (var i = 0; textures != null && i < textures.Length; i++)
      {
        names.Add(textures[i].name);
      }
      _patterns = Math.Max(_patterns, textures?.Length ?? 0);
    }
    Plugin.Logger.LogInfo($"Pattern surface: {_patterns} pattern textures in the game ({string.Join(", ", names.Distinct().Take(20))})");
    return _patterns;
  }

  /// <summary>Before the picker lists its tiles: the mod's patterns in the library it reads (SW.RC, Dec 29: "where are my
  /// other patterns?"). A library loaded since the last surface type list had only the game's four when the first style
  /// opened was a Pattern style already.</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterPatternPickerProperty), nameof(ArmyPainterPatternPickerProperty.SetArmyPainterMaterial))]
  static void BeforePicker(ArmyPainterMaterial material, ArmyPainterResourceLibrary resourceLibrary)
  {
    if (!Plugin.Cfg.PatternSurface.Value)
    {
      return;
    }
    try
    {
      if (resourceLibrary != null)
      {
        PatternLibrary.Add(resourceLibrary);
      }
      PatternLibrary.Ensure(material?.PatternData?.Pattern);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Pattern list: " + e.Message);
    }
  }

  /// <summary>The pattern picker, for PatternTiles to label its tiles.</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterPatternPickerProperty), nameof(ArmyPainterPatternPickerProperty.SetArmyPainterMaterial))]
  static void Picker(ArmyPainterPatternPickerProperty __instance)
  {
    PatternTiles.Picker = __instance;
    PatternSize.Filter(__instance);
  }

  /// <summary>After the editor lists its surface types: "Pattern" too, mapped to the Pattern type.</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedMaterialPropertiesViewModel), nameof(ArmyPainterAdvancedMaterialPropertiesViewModel.RefreshMaterialOptions))]
  static void AddOption(ArmyPainterAdvancedMaterialPropertiesViewModel __instance)
  {
    if (!Plugin.Cfg.PatternSurface.Value || __instance == null || Patterns() == 0)
    {
      return;
    }
    var options = __instance.MaterialTypeOptions;
    var map = __instance._materialConversionDictionary;
    PatternLibrary.Install();
    if (options == null || map == null || options.Contains(Option))
    {
      return;
    }
    map[Option] = ArmyPainterMaterialType.Pattern;
    options.Add(Option);
    Plugin.Logger.LogInfo("Pattern surface: \"Pattern\" added to the surface type list");
  }
}
