using System.Globalization;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Any size for the mod's patterns (Andreas, Dec 9, on the four fixed sizes: a free size slider is "exactly what I
/// want"). A style keeps only its pattern's name, so the size travels in the name: "dow4p_checks@1.37" is the checks
/// design tiled 1.37 times (the L size is 1). Such a pattern is added to the game's resource libraries when a scheme
/// with it loads or the slider sets it (hooking the libraries' FindPattern, which returns a struct, crashed the game on
/// Dec 9), is applied through the picker's own selection, and
/// stays out of the picker's tiles. The slider sits in the Studio panel (Patterns and gradients) and works on the style being edited.
/// </summary>
[HarmonyPatch]
internal static class PatternSize
{
  // Slider ends: tiling 6 (very small checks) to 0.3 (very big), on a log scale.
  const float Small = 6f, Big = 0.3f;
  static float _pending = -1, _at;

  /// <summary>The pattern of the style being edited, when it's one of the mod's designs.</summary>
  internal static (string Design, float Scale)? Current
  {
    get
    {
      var picker = PatternTiles.Picker;
      return picker == null || picker.WasCollected ? null : PatternLibrary.Parse(picker._setMaterial?.PatternData?.Pattern);
    }
  }

  /// <summary>Slider position (0 small .. 1 big) of the edited pattern's size.</summary>
  internal static float Position => Current is { } c ? Mathf.Clamp01(Mathf.Log(c.Scale / Small) / Mathf.Log(Big / Small)) : 0.5f;

  internal static string Text => Current is { } c ? $"{PatternTiles.DesignName(c.Design)} x{1 / c.Scale:0.00}" : "Pick one of the mod's patterns";

  /// <summary>The slider moved: applied a moment after it stops, a bake per step would stutter.</summary>
  internal static void Set(float position)
  {
    _pending = Small * Mathf.Pow(Big / Small, Mathf.Clamp01(position));
    _at = Time.unscaledTime + 0.25f;
  }

  /// <summary>The size buttons (S, M, L, XL) of the edited pattern's design.</summary>
  internal static void SetScale(float scale)
  {
    _pending = scale;
    _at = 0;
  }

  /// <summary>Unity thread, from the panel's refresh.</summary>
  internal static void Tick()
  {
    if (_pending < 0 || Time.unscaledTime < _at)
    {
      return;
    }
    var scale = _pending;
    _pending = -1;
    var picker = PatternTiles.Picker;
    var list = picker == null || picker.WasCollected ? null : picker.Patterns;
    if (Current is not { } c || list == null || list.Count == 0)
    {
      return;
    }
    var name = PatternLibrary.FreeName(c.Design, scale);
    PatternLibrary.Ensure(name);
    // The picker's own selection path (marks the scheme changed and re-bakes): any tile, named after the new size.
    var tile = list[0];
    var old = tile._Pattern_k__BackingField;
    tile._Pattern_k__BackingField = name;
    try
    {
      picker!.OnSelectPattern(tile);
    }
    finally
    {
      tile._Pattern_k__BackingField = old;
    }
  }

  /// <summary>A scheme loading (saved, redeemed or shared) with a free size: registered before anything draws it.</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSerializedPatternData), nameof(ArmyPainterSerializedPatternData.DeSerialize))]
  static void Loaded(ArmyPainterSerializedPatternData __instance)
  {
    using var perf = Perf.Measure(Perf.SchemeLoad);
    PatternLibrary.Ensure(__instance?.Pattern);
  }

  /// <summary>Free sizes stay out of the picker's tiles (the slider sets them), and so do the sharp copies the bake
  /// uses (PatternSharp).</summary>
  internal static void Filter(ArmyPainterPatternPickerProperty picker)
  {
    var list = picker?.Patterns;
    for (var i = (list?.Count ?? 0) - 1; i >= 0; i--)
    {
      if (list![i]?.Pattern is { } name && (name.Contains('@') || name.StartsWith("dow4ps_")))
      {
        list.RemoveAt(i);
      }
    }
  }

  internal static string Invariant(float f) => f.ToString("0.00", CultureInfo.InvariantCulture);
}
