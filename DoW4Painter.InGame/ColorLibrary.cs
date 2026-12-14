using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Assets.Code.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter;
using Assets.Code.UI.Ingame.Config;
using HarmonyLib;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// The Citadel paint colours (Andreas, Dec 8) at the end of the Painter's colour list, after the game's own: added to
/// the colour library the game builds its picker from (ArmyPainterColorLibraryConfig.Colors), once per session. Only
/// the picker changes: a style still stores the plain colour value, so schemes stay readable for players without the
/// mod. Data: citadel.json (official names; hex values from citadelcolour.com via SimoGecko/CitadelColours; shades and
/// contrasts are their mid colour over white). Base and Layer paints first, then the other ranges.
/// </summary>
[HarmonyPatch]
internal static class ColorLibrary
{
  sealed class Paint
  {
    public string Name { get; set; } = "";
    public string Range { get; set; } = "";
    public string Hex { get; set; } = "";
    public bool Metal { get; set; }
  }

  static bool _done;
  static Dictionary<string, Paint>? _byHex;

  /// <summary>The colour list, as the game reads it: the Citadel colours are added the first time (Andreas, Dec 8:
  /// grids built before the mod added them showed only the game's own colours).</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.GetColors))]
  static void Colors(Il2CppSystem.Collections.Generic.List<ArmyPainterColorConfig> __result)
  {
    using var perf = Perf.Measure(Perf.CitadelColours);
    if (!_done && __result != null && Plugin.Cfg.CitadelColors.Value)
    {
      Fill(__result);
    }
  }

  /// <summary>Each Citadel swatch says which paint it is.</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterColorsPropertiesViewModel), nameof(ArmyPainterColorsPropertiesViewModel.RefreshSwatchColors))]
  static void Named(ArmyPainterColorsPropertiesViewModel __instance)
  {
    var swatches = __instance?.SwatchColors;
    if (swatches == null || _byHex == null)
    {
      return;
    }
    for (var i = 0; i < swatches.Count; i++)
    {
      var blob = swatches[i]?.TryCast<ColorBlobInteractable>();
      if (blob != null && _byHex.TryGetValue(ColorUtility.ToHtmlStringRGB(blob.Color), out var p))
      {
        blob.SetToolTipText(p.Name, $"Citadel {p.Range}{(p.Metal ? ", metallic" : "")}");
      }
    }
  }

  /// <summary>Twice a second while the Painter is open: a fallback when the game read its colours before the hook.</summary>
  internal static void Tick()
  {
    if (_done || !Plugin.Cfg.CitadelColors.Value)
    {
      return;
    }
    var list = SharingHooks.Painter?.ArmyPainterSchemeService?._colorLibrary?.Colors;
    if (list == null)
    {
      return;
    }
    Fill(list);
    var painter = SharingHooks.Painter;
    painter?.ColorProperties?.RefreshSwatchColors();
    painter?.SimpleColorProperty?.RefreshSwatchColors();
  }

  static void Fill(Il2CppSystem.Collections.Generic.List<ArmyPainterColorConfig> list)
  {
    _done = true;
    var have = new HashSet<string>();
    // The game's own colours are Citadel paints too (abaddon_black, balthasar_gold_metal): those aren't added twice.
    var slugs = new List<string>();
    for (var i = 0; i < list.Count; i++)
    {
      var id = list[i]?.Identifier ?? "";
      have.Add(id);
      slugs.Add(id.ToLowerInvariant());
    }
    var before = list.Count;
    var order = new[] { "Base", "Layer", "Shade", "Contrast", "Dry", "Technical" };
    _byHex = new Dictionary<string, Paint>();
    foreach (var p in Load().OrderBy(p => Array.IndexOf(order, p.Range) is var i and >= 0 ? i : 99))
    {
      var slug = string.Concat(p.Name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));
      if (have.Contains(p.Name) || slugs.Any(s => s == slug || s.StartsWith(slug + "_")) || !TryColor(p.Hex, out var color))
      {
        continue;
      }
      var c = new ArmyPainterColorConfig();
      c.Identifier = p.Name;
      c.Color = color;
      list.Add(c);
      have.Add(p.Name);
      _byHex.TryAdd(ColorUtility.ToHtmlStringRGB(color), p);
    }
    Plugin.Logger.LogInfo($"Colour library: {before} game colours, {list.Count - before} Citadel colours added");
  }

  static List<(string Id, string Name, JsonElement Style)>? _styles;

  /// <summary>The Citadel Palette: one style per paint in range order (Base, Layer, Shade, Contrast, Dry, Technical).
  /// Metallic paints are metallic and glossier; shades and contrasts a little glossier than base and layer paints.</summary>
  internal static List<(string Id, string Name, JsonElement Style)> Styles => _styles ??= MakeStyles();

  static List<(string Id, string Name, JsonElement Style)> MakeStyles()
  {
    var order = new[] { "Base", "Layer", "Shade", "Contrast", "Dry", "Technical" };
    return Load()
      .Where(p => TryColor(p.Hex, out _))
      .OrderBy(p => Array.IndexOf(order, p.Range) is var i and >= 0 ? i : 99)
      .Select(p => ("citadel-" + string.Concat(p.Name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')), p.Name,
        JsonSerializer.SerializeToElement(new Dictionary<string, object>
        {
          ["type"] = "Normal",
          ["color"] = p.Hex.ToUpperInvariant(),
          ["metallic"] = p.Metal ? 0.9 : 0.0,
          ["smoothness"] = p.Metal ? 0.6 : p.Range is "Shade" or "Contrast" ? 0.45 : 0.3,
        })))
      .ToList();
  }

  /// <summary>A Citadel Palette click: the paint as a style in Custom Styles, on the selected parts.</summary>
  internal static void Add(string id)
  {
    var s = Styles.FirstOrDefault(x => x.Id == id);
    if (s.Id != null)
    {
      Palette.AddBuilt(s.Name, s.Style);
    }
  }

  static List<Paint> Load()
  {
    using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("citadel.json");
    return s == null ? new() : JsonSerializer.Deserialize<List<Paint>>(s, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
  }

  static bool TryColor(string hex, out Color color)
  {
    color = Color.black;
    if (hex is not { Length: 7 } || !int.TryParse(hex[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v))
    {
      return false;
    }
    color = new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1f);
    return true;
  }
}
