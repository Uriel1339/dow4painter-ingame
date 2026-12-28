using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.Ingame.Config;
using KingArt.BattleLib.Config;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Dev step (bridge "blackscheme"): one plain black scheme per army for dow4painter.com (Dec 28 request: "all
/// regions pure black for every faction"). Only the game's own scheme data, so the code works without this mod: every
/// base style, no effects, the decals' colours, and one custom style "Stray Pixels" on every part and material pair that no
/// base style names. The game's part masks hold such pairs (research 2026-12-20_pixel-bleed: the Chaplain's most of all),
/// and nothing in the Painter's style lists reaches them.
/// </summary>
internal static class BlackScheme
{
  const string Stray = "Stray Pixels";

  internal static string Make(Faction faction, string title)
  {
    var vm = SharingHooks.Painter;
    var svc = vm?.ArmyPainterSchemeService;
    if (vm == null || svc == null)
    {
      return "open the Painter first";
    }
    if (vm.InEditMode)
    {
      return "a scheme is being edited: leave it first";
    }
    ArmyPainterSchemeData? source = null;
    for (var i = 0; i < svc._builtInSchemes.Count; i++)
    {
      if (svc._builtInSchemes[i] is { } s && s.Faction == faction && (source == null || s.Identifier == "ultramarines"))
      {
        source = s;
      }
    }
    if (source == null)
    {
      return "no stock scheme of " + faction;
    }
    var w = new ArmyPainterSchemeData(source)
    {
      Identifier = Convert.ToBase64String(Guid.NewGuid().ToByteArray()).Replace("+", "").Replace("/", "").TrimEnd('='),
      ShortId = "",
      Title = title,
      EditedInAdvancedMode = true,
    };
    if (string.IsNullOrEmpty(w.BasedOnScheme))
    {
      w.BasedOnScheme = source.Identifier;
    }
    if (svc.GetRootSchemeConfig(w.BasedOnScheme) is { } root)
    {
      w.LoadArchetypeData(root);
    }

    var styles = 0;
    Seen.Clear();
    ArmyPainterMaterial? like = null;
    foreach (var kv in w.BaseValues._baseMaterialMapping)
    {
      Black(kv.Value);
      like ??= kv.Value;
      styles++;
    }
    foreach (var c in new[] { w.BaseValues.PrimaryColor, w.BaseValues.SecondaryColor, w.BaseValues.TertiaryColor })
    {
      if (c is { OverrideActive: true })
      {
        c.OverrideColor = Color.black;
      }
    }
    var stray = new ArmyPainterMaterial();
    stray.CopyStyle(like!);
    stray.Identifier = Guid.NewGuid().ToString();
    stray.DisplayName = Stray;
    stray.IsBuiltIn = false;
    Black(stray);
    w.AdvancedStyles.Clear();
    w.AdvancedStyles.Add(stray);

    int units = 0, fewest = int.MaxValue, most = 0;
    var none = new List<string>();
    foreach (var kv in w.ArchetypeDataDictionary)
    {
      if (kv.Value is not { } u)
      {
        continue;
      }
      var named = new HashSet<int>();
      for (var i = 0; u.BaseMaterialTargets != null && i < u.BaseMaterialTargets.Count; i++)
      {
        var l = u.BaseMaterialTargets[i]?.MaterialTargets;
        for (var k = 0; l != null && k < l.Count; k++)
        {
          named.Add(l[k].x * 32 + l[k].y);
        }
      }
      var over = new ArmyPainterAdvancedStyleTarget
      {
        Source = ArmyPainterAdvancedStyleTarget.StyleSource.AdvancedStyle, MaterialIdentifier = stray.Identifier,
      };
      for (var i = 0; i < 1024; i++)
      {
        if (!named.Contains(i))
        {
          over.TargetList.Add(new Vector2Int(i / 32, i % 32));
        }
      }
      u.AdvancedTargets.Clear();
      u.AdvancedTargets.Add(over);
      for (var i = 0; u.EffectLayers != null && i < u.EffectLayers.Count; i++)
      {
        u.EffectLayers[i].Amount = 0f;
        u.EffectLayers[i].Color = Color.black;
      }
      units++;
      if (named.Count == 0)
      {
        none.Add(kv.Key);
      }
      fewest = Math.Min(fewest, named.Count);
      most = Math.Max(most, named.Count);
    }

    var decals = 0;
    if (w.DecalValues?._definedDecals is { } types)
    {
      foreach (var kv in types)
      {
        if (kv.Value is { } d)
        {
          d.AdvancedOverride = true;
          d.ColorOverrideMask = 15;
          d.OverrideColors = Studio.Decals.ColorsOf("000000FF,000000FF,000000FF,000000FF")!.Value;
          decals++;
        }
      }
    }
    svc.StoreSharedScheme(w);
    return $"'{title}' id {w.Identifier} for {faction} from '{source.Title}' (base {w.BasedOnScheme}): {styles} styles, {units} units with {fewest} to {most} named pairs (none: {string.Join(" ", none)}), "
      + $"{decals} decal types, {svc.GetCompressedSchemeAsBytes(w).Length} bytes packed\n  was: {string.Join("; ", Seen)}";
  }

  /// <summary>A stored scheme on show, once the game lists it.</summary>
  internal static string Show(string id)
  {
    var vm = SharingHooks.Painter;
    if (vm?.ArmyPainterSchemeService?.GetCustomScheme(id) is not { } d)
    {
      return "not listed yet";
    }
    vm.OnSchemeDownloaded(d);
    return $"showing '{d.Title}'";
  }

  /// <summary>What the styles had besides their colour, for the log.</summary>
  static readonly HashSet<string> Seen = new();

  static void Black(ArmyPainterMaterial? m)
  {
    if (m == null)
    {
      return;
    }
    m._materialType = ArmyPainterMaterialType.Normal;
    m.Color = Color.black;
    m.SmoothnessValue = m.MetallicValue = m.EmissionValue = 0f;
    // The worn metal of the guns is a detail texture over the colour: it showed as black and white noise.
    Seen.Add($"{m.DetailTexture} h{m.HueValue:0.##} s{m.SaturationValue:0.##} l{m.LightnessValue:0.##} {m.GradientData?.GradientType} '{m.PatternData?.Pattern}'");
    m.DetailTexture = "";
    if (m.PatternData is { } p)
    {
      p.Pattern = "";
      p.Color = Color.black;
      p.Strength = 0f;
    }
    if (m.GradientData is { } g)
    {
      g.GradientType = GradientType.None;
      g.GradientColor = g.GradientSecondColor = Color.black;
    }
    foreach (var e in new[] { m.EffectVariant1, m.EffectVariant2, m.EffectVariant3, m.EffectVariant4 })
    {
      if (e != null)
      {
        e.Color = Color.black;
        e.Opacity = e.Amount = e.Smoothness = e.Metallic = e.Emission = 0f;
      }
    }
  }

  /// <summary>The Painter's own Create Scheme Code for the scheme on show; "code" reads the answer.</summary>
  internal static string Share()
  {
    if (SharingHooks.Live is not { } s)
    {
      return "no sharing module";
    }
    if (!s.CanShare)
    {
      return "the game says this scheme can't be shared now";
    }
    s.OnGenerateCodeClicked();
    return "asked for a code";
  }

  internal static string Code()
  {
    var d = SharingHooks.Painter?.SelectedPreset?.SchemeData;
    return SharingHooks.Live is { } s ? $"code '{s.GeneratedCode}' available {s.CodeAvailable} waiting {s.IsWaitingForResponse} feedback '{s.FeedbackText}'; '{d?.Title}' short '{d?.ShortId}'" : "no sharing module";
  }
}
