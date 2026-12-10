using Assets.Code.ArmyPainter;
using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Close-up sharpness in the Painter (Andreas, Dec 9: patterns and freehand paint "get real ugly" when zoomed in;
/// "we somehow need to maintain the same quality as from distance"). The Painter paints a scheme into each model's own
/// textures (ArmyPainterModelBaker: 4096 x 2048 DXT5, no mipmaps, from its _descriptors), so up close one texel covers
/// several screen pixels and pattern edges step. This bakes the unit on show at Studio.CloseUpDetail times that size
/// (2: 8192 x 4096). Only LOD0, only between the Painter scene's Show and Hide, and not while the parade loads units:
/// battles bake through the same class (LOD3, while loading) and keep the game's size. A baker allocates once, so the
/// setting reaches units loaded after it changes.
/// </summary>
[HarmonyPatch]
internal static class Bake
{
  /// <summary>The dev bridge's bakescale, in place of the config until the game closes.</summary>
  internal static float? Override;

  static float Factor => Override ?? Plugin.Cfg.CloseUpDetail.Value;

  static bool _inPainter;

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.ShowArmyPainterScene))]
  static void Shown() => _inPainter = true;

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.HideArmyPainterScene))]
  static void Hidden() => _inPainter = false;

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.Allocate))]
  static void Allocate(ArmyPainterModelBaker __instance)
  {
    var factor = Mathf.Min(Factor, 2f);
    if (factor <= 1.01f || !_inPainter || Studio.Parade.Busy || __instance._modelData?.name?.EndsWith("_LOD0") != true)
    {
      return;
    }
    var d = __instance._descriptors;
    for (var i = 0; d != null && i < d.Length; i++)
    {
      // TextureDesc is a value type, so d[i] is a copy that goes back into the array once changed.
      var desc = d[i];
      var o = (object)desc;
      foreach (var n in new[] { "width", "height" })
      {
        if (o.GetType().GetProperty(n) is { CanWrite: true } p && p.GetValue(o) is int v && v > 0 && v <= 4096)
        {
          p.SetValue(o, Mathf.RoundToInt(v * factor));
        }
      }
      d[i] = desc;
    }
  }

  static IEnumerable<ArmyPainterModelBakerScope> Bakers()
  {
    var list = Studio.Scene?._bakers;
    for (var i = 0; list != null && i < list.Count; i++)
    {
      if (list[i] != null)
      {
        yield return list[i];
      }
    }
  }

  static string Props(object o, params string[] names) =>
    string.Join(" ", names.Select(n => o.GetType().GetProperty(n)?.GetValue(o) is { } v ? $"{n}={v}" : null).Where(s => s != null));

  /// <summary>For the dev bridge: the Painter's bakers, their settings and texture sizes.</summary>
  internal static string Describe()
  {
    var lines = new List<string> { $"close-up detail {Factor} (in Painter {_inPainter}, parade busy {Studio.Parade.Busy})" };
    lines.Add($"quality: texture mipmap limit {QualitySettings.globalTextureMipmapLimit}, lod bias {QualitySettings.lodBias}, max LOD {QualitySettings.maximumLODLevel}, mipmap streaming {QualitySettings.streamingMipmapsActive} ({QualitySettings.streamingMipmapsMemoryBudget} MB), aniso {QualitySettings.anisotropicFiltering}");
    foreach (var b in Bakers())
    {
      var md = b._modelData;
      lines.Add($"baker {b.AssetGUID}: model data {md?.name} compression {md?.TextureCompression} mipmaps {md?.TextureMipMaps} culling {md?.TileCulling}");
      var d = b._descriptors;
      for (var i = 0; d != null && i < d.Length; i++)
      {
        lines.Add("  descriptor " + Props(d[i], "name", "width", "height", "format", "useMipMap"));
      }
      var tex = b.RenderTexture?._textures;
      for (var i = 0; tex != null && i < tex.Length; i++)
      {
        var t = tex[i];
        lines.Add(t == null ? "  texture null" : $"  texture {t.name} {t.width}x{t.height} {t.graphicsFormat} mips {t.mipmapCount} filter {t.filterMode}");
      }
    }
    return string.Join("\n", lines);
  }
}
