using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// God Machines' Warlord Titan at full size or smaller in the Painter (Andreas, Dec 13: "give warlord titan an option
  /// for 'full size' versus 'smaller size'"). God Machines 0.1.5 shrinks the Painter's Titan to a quarter every frame
  /// (GodMachines.PainterScale.Update: the model's scale to 0.25 while the unit is "warlord"), so it fits the Painter's
  /// camera, but next to parade copies of other units it stands a quarter of its size. Full size skips that method
  /// (a Harmony prefix, nothing of God Machines' files changes) and puts the model back to 1; Smaller lets it run again.
  /// The Painter's camera stays where it was for the small Titan: Battlefield or the free camera frames the big one.
  /// Setting: Studio TitanFullSize.
  /// </summary>
  internal static class TitanSize
  {
    const string Archetype = "warlord";
    static bool _tried;
    static bool _patched;

    /// <summary>God Machines is loaded and its scaling could be switched.</summary>
    internal static bool Available => _patched;

    internal static bool Full => Plugin.Cfg.TitanFullSize.Value;

    /// <summary>The Titan is the unit on show.</summary>
    internal static bool OnShow => Scene?._archetype?.Identifier == Archetype;

    internal static string Label => Full ? "Warlord Titan: full size" : "Warlord Titan: smaller (a quarter)";

    /// <summary>Once, when the Painter opens: the prefix on God Machines' scaling, if God Machines is there.</summary>
    internal static void Prepare()
    {
      if (_tried)
      {
        return;
      }
      _tried = true;
      try
      {
        var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "GodMachines");
        var method = asm?.GetType("GodMachines.PainterScale")?.GetMethod("Update", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
        if (method == null)
        {
          if (asm != null)
          {
            Plugin.Logger.LogInfo("Titan size: God Machines has no PainterScale.Update (changed?): the option stays off");
          }
          return;
        }
        new Harmony("com.dow4painter.ingame.titansize").Patch(method, prefix: new HarmonyMethod(typeof(TitanSize), nameof(Skip)));
        _patched = true;
        Plugin.Logger.LogInfo("Titan size: God Machines' Painter scaling found");
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Titan size: " + e.Message);
      }
    }

    // False skips God Machines' scaling (full size).
    static bool Skip() => !Full;

    internal static void Toggle()
    {
      Plugin.Cfg.TitanFullSize.Value = !Full;
      Hold();
      if (!Full && Model is { } m && OnShow)
      {
        m.localScale = Vector3.one * 0.25f;
      }
      StudioPanel.Say(Full
        ? "The Warlord Titan at full size (as next to other units in a battle). Battlefield or the free camera (F8) frames it."
        : "The Warlord Titan smaller, a quarter of its size, as God Machines shows it in the Painter.");
    }

    /// <summary>Every frame while the Painter is open: the Titan back to full size if something shrank it.</summary>
    internal static void Hold()
    {
      if (!_patched || !Full || !OnShow || Model is not { } m)
      {
        return;
      }
      if (Mathf.Abs(m.localScale.x - 1f) > 0.001f)
      {
        m.localScale = Vector3.one;
      }
    }
  }

  /// <summary>
  /// Paint data for a unit type the scheme has none of (Andreas, Dec 13: "the warlord is not accepting any paint").
  /// God Machines 0.1.5 lists its Warlord Titan (type "warlord") under the Space Marines too, but gives a scheme
  /// "warlord" data only when it has Knight Castellan data (its Archetype.Copy), and a "warlord" row only to the army
  /// bases that have a Castellan row. A Space Marine scheme has neither: the Painter showed the Titan unpainted, and a
  /// style clicked on its parts went nowhere (the game paints into a unit type's data only when the scheme has it).
  /// While the Painter shows such a unit, its data is made in the scheme on show: a copy of the Castellan's when the
  /// scheme has that (as God Machines does), else new data with the base colours set the game's way
  /// (RefreshBaseMaterialTargets) from the unit's row in an army base. It's saved with the scheme like any unit's data.
  /// Game units always have their data, so this does nothing for them. Nothing of God Machines' files changes.
  /// </summary>
  internal static class UnitData
  {
    /// <summary>A mod unit type and the game unit type whose data it starts from.</summary>
    static readonly Dictionary<string, string> Donor = new() { ["warlord"] = "adm_knightcastellan" };
    static readonly HashSet<string> Logged = new();
    static float _next;

    /// <summary>Four times a second while the Painter is open.</summary>
    internal static void Tick()
    {
      if (Time.unscaledTime < _next)
      {
        return;
      }
      _next = Time.unscaledTime + 0.25f;
      var unit = Scene?._archetype?.Identifier;
      if (string.IsNullOrEmpty(unit))
      {
        return;
      }
      var made = Ensure(Painter?._workingScheme, unit);
      made |= Ensure(Palette.Module?._workingScheme, unit);
      made |= Ensure(Palette.Scheme, unit);
      if (made)
      {
        Painter?.SetPreviewDirty();
      }
    }

    static bool Ensure(Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData? scheme, string unit)
    {
      var dict = scheme?.ArchetypeDataDictionary;
      if (dict == null || dict.ContainsKey(unit))
      {
        return false;
      }
      Assets.Code.ArmyPainter.Serialization.ArmyPainterArchetypeData? from = null;
      if (Donor.TryGetValue(unit, out var donor) && dict.ContainsKey(donor))
      {
        from = dict[donor];
      }
      var row = from == null ? Row(scheme!, unit) : null;
      if (from == null && row == null)
      {
        return false;
      }
      var d = scheme!.GetOrCreateArchetypeData(unit);
      string how;
      if (from != null)
      {
        d.CopyFrom(from);
        d.GradientBounds = from.GradientBounds;
        for (var i = 0; i < from.EffectLayers.Count; i++)
        {
          var e = from.EffectLayers[i];
          d.EffectLayers.Add(new Assets.Code.ArmyPainter.Serialization.ArmyPainterEffectMaterial
          {
            MaterialTypeMask = e.MaterialTypeMask,
            BodyPartMask = e.BodyPartMask,
            Variant = e.Variant,
            Amount = e.Amount,
            Opacity = e.Opacity,
            Contrast = e.Contrast,
            Color = e.Color,
          });
        }
        how = $"a copy of its {donor} data";
      }
      else
      {
        scheme.RefreshBaseMaterialTargets(row);
        if (Bounds(unit, donor) is { } b)
        {
          d.GradientBounds = b;
        }
        how = $"base colours from the {unit} row ({d.BaseMaterialTargets?.Count ?? -1} base targets), gradient bounds {d.GradientBounds}";
      }
      if (Logged.Add(scheme.Identifier + "|" + unit))
      {
        Plugin.Logger.LogInfo($"Unit data: '{scheme.Title}' had no data for {unit}; made it ({how}), so styles painted on it stay");
      }
      return true;
    }

    /// <summary>The unit's row in the scheme's army base, else in any army base (God Machines adds the Titan's).</summary>
    static Assets.Code.UI.Ingame.Config.ArmyPainterGenericConfig? Row(Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData scheme, string unit)
    {
      var svc = Assets.Code.ArmyPainter.IArmyPainterSchemeService.Instance?.TryCast<Assets.Code.ArmyPainter.ArmyPainterSchemeService>();
      var roots = svc?._rootSchemesConfig?.RootSchemeObjects;
      Assets.Code.UI.Ingame.Config.ArmyPainterGenericConfig? any = null;
      for (var i = 0; roots != null && i < roots.Count; i++)
      {
        var configs = roots[i]?.Configs;
        for (var k = 0; configs != null && k < configs.Count; k++)
        {
          if (configs[k]?.Archetype?.Identifier != unit)
          {
            continue;
          }
          if (roots[i].RootSchemeIdentifier == scheme.BasedOnScheme)
          {
            return configs[k];
          }
          any ??= configs[k];
        }
      }
      return any;
    }

    /// <summary>Gradient bounds of the unit (or its donor) from any built-in scheme that has its data.</summary>
    static Vector3? Bounds(string unit, string? donor)
    {
      var svc = Assets.Code.ArmyPainter.IArmyPainterSchemeService.Instance?.TryCast<Assets.Code.ArmyPainter.ArmyPainterSchemeService>();
      var list = svc?._builtInSchemes;
      for (var i = 0; list != null && i < list.Count; i++)
      {
        var dict = list[i]?.ArchetypeDataDictionary;
        if (dict == null)
        {
          continue;
        }
        if (dict.ContainsKey(unit))
        {
          return dict[unit].GradientBounds;
        }
        if (donor != null && dict.ContainsKey(donor))
        {
          return dict[donor].GradientBounds;
        }
      }
      return null;
    }
  }
}
