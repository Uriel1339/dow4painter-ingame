using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// God Machines' Titans (LJC's mod, Nexus 63): 0.1.5 had the Warlord, 0.1.9 (Dec 16) adds the Reaver and the Warhound,
  /// each a unit type of its own ("warlord", "reaver", "warhound") that starts from the Knight Castellan's paint data (its
  /// donor) and shows in the Painter at a scale of its own. 0.1.95 (Dec 22) adds the Ork Stompa and Mega Stompa, the
  /// Necron Megalith and the Astraeus; 0.2.0 (Dec 26) ships the Gargant's model and lists five Knights. Read from God Machines' own list (ModBuild.Archetypes, by reflection; nothing of
  /// its files changes), so a unit it adds later gets the same treatment; the list as of 0.2.0 when that can't be read.
  /// </summary>
  internal static class Titans
  {
    internal sealed record Titan(string Id, string Name, float PainterScale, string Donor);

    // God Machines 0.2.0's ModBuild.Archetypes (ids, names, Painter scales, donors as it has them). Only the Titans, the
    // Gargant and the Astraeus come with a model so far.
    static readonly Titan[] Known =
    {
      new("warlord", "Warlord", 0.25f, "adm_knightcastellan"),
      new("reaver", "Reaver", 0.38f, "adm_knightcastellan"),
      new("warhound", "Warhound", 0.7f, "adm_knightcastellan"),
      new("knight_asterius", "Knight Asterius", 0.74f, "adm_knightcastellan"),
      new("knight_porphyrion", "Knight Porphyrion", 0.73f, "adm_knightcastellan"),
      new("ork_gargant", "Gargant", 0.284f, "ork_gorkanaut"),
      new("ork_stompa", "Stompa", 0.868f, "ork_gorkanaut"),
      new("ork_mega_stompa", "Mega Stompa", 0.6f, "ork_gorkanaut"),
      new("megalith", "Megalith", 0.207f, "nec_monolith"),
      new("astraeus", "Astraeus", 0.65f, "spm_repulsor"),
      new("knight_armiger", "Knight Armiger", 2.21f, "adm_knightcastellan"),
      new("knight_partisan", "Knight Partisan", 1.98f, "adm_knightcastellan"),
      new("questoris_knight", "Questoris Knight", 1.14f, "adm_knightcastellan"),
    };

    static Titan[]? _all;

    /// <summary>Where the list came from (for the dev bridge).</summary>
    internal static string Source = "not read yet";

    internal static IReadOnlyList<Titan> All
    {
      get
      {
        if (_all != null)
        {
          return _all;
        }
        var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "GodMachines");
        if (asm == null)
        {
          // Not loaded (yet): asked again next time.
          Source = "God Machines not loaded";
          return Known;
        }
        try
        {
          var field = asm.GetType("ModBuild")?.GetField("Archetypes", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
          if (field?.GetValue(null) is Array defs && defs.Length > 0)
          {
            var list = new List<Titan>();
            foreach (var d in defs)
            {
              var t = d.GetType();
              string? Str(string name) => t.GetField(name)?.GetValue(d) as string;
              var id = Str("ArchId");
              if (string.IsNullOrEmpty(id))
              {
                continue;
              }
              var scale = t.GetField("PainterScale")?.GetValue(d) is float f ? f : 1f;
              list.Add(new Titan(id, Str("ArchName") ?? id, scale, Str("DonorArchId") ?? ""));
            }
            if (list.Count > 0)
            {
              _all = list.ToArray();
              Source = "God Machines " + asm.GetName().Version;
              Plugin.Logger.LogInfo("Titans: " + string.Join(", ", _all.Select(x => $"{x.Id} ({x.Name}, Painter scale {x.PainterScale}, paint from {x.Donor})")));
              return _all;
            }
          }
          Source = "God Machines' list not found (changed?): the 0.2.0 list";
        }
        catch (Exception e)
        {
          Source = "God Machines' list unreadable (" + e.Message + "): the 0.2.0 list";
        }
        _all = Known;
        Plugin.Logger.LogInfo("Titans: " + Source);
        return _all;
      }
    }

    /// <summary>The Titan of a unit type, or null.</summary>
    internal static Titan? Of(string? archetype) => string.IsNullOrEmpty(archetype) ? null : All.FirstOrDefault(t => t.Id == archetype);

    /// <summary>The game unit type a Titan's paint data starts from, or null.</summary>
    internal static string? DonorOf(string? archetype) => Of(archetype)?.Donor is { Length: > 0 } d ? d : null;

    /// <summary>The Titan on show in the Painter, or null.</summary>
    internal static Titan? OnShow => Of(Scene?._archetype?.Identifier);

    /// <summary>The site's "Made with mods" tag of a God Machines unit; null for anything else. The site drops tags it
    /// doesn't know (DoW4_Mods::slugs, whose TERMS list has the ones below; the Knights of 0.2.0 have none yet).</summary>
    internal static string? Tag(string? archetype) => archetype switch
    {
      "warlord" => "warlord-titan",
      "reaver" => "reaver-titan",
      "warhound" => "warhound-titan",
      "ork_gargant" => "ork-gargant",
      "ork_stompa" => "ork-stompa",
      "ork_mega_stompa" => "ork-mega-stompa",
      "megalith" => "megalith",
      "astraeus" => "astraeus",
      _ => null,
    };
  }

  /// <summary>
  /// God Machines' Titans at full size or smaller in the Painter (Andreas, Dec 13: "give warlord titan an option for
  /// 'full size' versus 'smaller size'"). God Machines shrinks the Painter's Titan every frame so it fits the Painter's
  /// camera (GodMachines.PainterScale.Update): 0.1.5 scaled the model to 0.25; 0.1.9 scales the Painter's root (the scene
  /// manager's _root, with the post-processing volumes under it scaled back) to each Titan's own size (Warlord 0.25, Reaver
  /// 0.38, Warhound 0.7). Next to parade copies of other units the Titan then stands at that fraction of its size. Full
  /// size skips that method (a Harmony prefix, nothing of God Machines' files changes) and puts root and model back to 1;
  /// Smaller lets it run again. The Painter's camera stays where it was for the small Titan: Battlefield or the free camera
  /// frames the big one. Setting: Studio TitanFullSize (one switch for every Titan).
  /// </summary>
  internal static class TitanSize
  {
    static bool _tried;
    static bool _patched;

    /// <summary>God Machines is loaded and its scaling could be switched.</summary>
    internal static bool Available => _patched;

    internal static bool Full => Plugin.Cfg.TitanFullSize.Value;

    /// <summary>A Titan is the unit on show.</summary>
    internal static bool OnShow => Titans.OnShow != null;

    internal static string Label
    {
      get
      {
        var t = Titans.OnShow;
        var name = t != null ? Called(t) : "Titans";
        return Full ? name + ": full size" : name + ": smaller (" + Fraction(t) + ")";
      }
    }

    /// <summary>"Warlord Titan", but "Gargant", "Astraeus", "Knight Asterius": only the Imperial three are Titans by name.</summary>
    static string Called(Titans.Titan t) => t.Id is "warlord" or "reaver" or "warhound" ? t.Name + " Titan" : t.Name;

    static string Fraction(Titans.Titan? t) =>
      t == null ? "as God Machines shows them"
      : Mathf.Abs(t.PainterScale - 0.25f) < 0.005f ? "a quarter"
      : Mathf.Abs(t.PainterScale - 0.5f) < 0.005f ? "half"
      : $"{t.PainterScale * 100:0} %";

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
        Plugin.Logger.LogInfo($"Titan size: God Machines' Painter scaling found ({string.Join(", ", Titans.All.Select(x => x.Id))})");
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
      // Smaller: God Machines scales the Titan again from its next frame on. Setting a scale here as well (0.10.0 put the
      // model at 0.25) shrank it twice with 0.1.9, which scales the root.
      Hold();
      var t = Titans.OnShow;
      var name = t != null ? "The " + Called(t) : "God Machines' Titans";
      StudioPanel.Say(Full
        ? name + " at full size (as next to other units in a battle). Battlefield or the free camera (F8) frames it."
        : name + " smaller (" + Fraction(t) + " of its size), as God Machines shows it in the Painter.");
    }

    /// <summary>Every frame while the Painter is open: a Titan back to full size if something shrank it.</summary>
    internal static void Hold()
    {
      if (!_patched || !Full || !OnShow)
      {
        return;
      }
      // God Machines 0.1.9: the Painter's root, and the post-processing volumes under it that it scaled the other way.
      if (Scene?._root is { } root && !root.WasCollected && Mathf.Abs(root.localScale.x - 1f) > 0.001f)
      {
        root.localScale = Vector3.one;
        for (var i = 0; i < root.childCount; i++)
        {
          var child = root.GetChild(i);
          if (child.GetComponent<UnityEngine.Rendering.Volume>() != null)
          {
            child.localScale = Vector3.one;
          }
        }
      }
      // God Machines 0.1.5: the model.
      if (Model is { } m && Mathf.Abs(m.localScale.x - 1f) > 0.001f)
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
    static readonly HashSet<string> Logged = new();
    static float _next;
    // Titan data already given the Knight's styles on its own parts (ArchetypeParts.Fill), or found painted.
    static readonly HashSet<IntPtr> Filled = new();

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
      // Once every mask of the Titan is in (none for two seconds).
      if (Titans.Of(unit) != null && MaskClean.PartsOf.TryGetValue(unit, out var parts)
        && Time.unscaledTime - MaskClean.PartsChanged.GetValueOrDefault(unit) > 2f)
      {
        made |= Fill(Painter?._workingScheme, unit, parts);
        made |= Fill(Palette.Module?._workingScheme, unit, parts);
        made |= Fill(Palette.Scheme, unit, parts);
        made |= FitPlaces(Painter?._workingScheme, unit);
      }
      if (made)
      {
        Painter?.SetPreviewDirty();
      }
    }

    /// <summary>A Titan's parts the Knight lacks take the styles of its nearest Knight part (ArchetypeParts.Fill), once per
    /// paint data.</summary>
    static bool Fill(Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData? scheme, string unit, (HashSet<int> Parts, string[] Materials) model)
    {
      var dict = scheme?.ArchetypeDataDictionary;
      if (dict == null || !dict.ContainsKey(unit) || dict[unit] is not { } data || !Filled.Add(data.Pointer))
      {
        return false;
      }
      var note = ArchetypeParts.Fill(data, unit, model.Parts, model.Materials);
      if (note == "")
      {
        return false;
      }
      Plugin.Logger.LogInfo($"Unit data: '{scheme!.Title}' {unit}: {note}");
      return true;
    }

    // Decal place lists already put on the Titan's body (DecalPlace.FitToBody).
    static readonly HashSet<IntPtr> Placed = new();

    /// <summary>The Knight's decal places of a Titan on show moved onto its own body (or dropped), once per place list
    /// (the Painter's copy of the scheme on show; editing makes a new copy, fitted again).</summary>
    static bool FitPlaces(Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData? scheme, string unit)
    {
      var byUnit = scheme?.DecalValues?._archetypeDecalTargets;
      if (byUnit == null || !byUnit.ContainsKey(unit) || byUnit[unit]?._decalTargets?.Writable is not { } list || !Placed.Add(list.Pointer))
      {
        return false;
      }
      // The donor's places (the Knight Castellan's) stay where they are: a Titan's list or place that is the very same
      // object as the donor's is not moved (the list) or is moved as a copy (a place).
      var shared = new HashSet<IntPtr>();
      if (Titans.DonorOf(unit) is { } donor && byUnit.ContainsKey(donor) && byUnit[donor]?._decalTargets?.Writable is { } theirs)
      {
        if (theirs.Pointer == list.Pointer)
        {
          Plugin.Logger.LogInfo($"Titan decal places: {unit} shares its place list with {donor}; left as it is");
          return false;
        }
        for (var i = 0; i < theirs.Count; i++)
        {
          if (theirs[i] != null)
          {
            shared.Add(theirs[i].Pointer);
          }
        }
      }
      string note;
      try
      {
        note = DecalPlace.FitToBody(list, shared);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning($"Titan decal places: {unit}: {e.Message}");
        return false;
      }
      if (note == "")
      {
        return false;
      }
      Plugin.Logger.LogInfo($"Titan decal places: '{scheme!.Title}' {unit}: {note}");
      return true;
    }

    static bool Ensure(Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData? scheme, string unit)
    {
      var dict = scheme?.ArchetypeDataDictionary;
      if (dict == null || dict.ContainsKey(unit))
      {
        return false;
      }
      Assets.Code.ArmyPainter.Serialization.ArmyPainterArchetypeData? from = null;
      // A mod unit type and the game unit type whose data it starts from (God Machines' Titans: the Knight Castellan).
      var donor = Titans.DonorOf(unit);
      if (donor != null && dict.ContainsKey(donor))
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
