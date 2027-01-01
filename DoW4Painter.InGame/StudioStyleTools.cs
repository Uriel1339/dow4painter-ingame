using System.Text.RegularExpressions;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.Messages;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Style tools on the model in the Advanced painter (Andreas, Dec 11: "painter pivots sounds good, build accordingly";
  /// the functions of Painter Pivots by Kalabaster, Nexus 45, in our own code). A label at the cursor names the style of
  /// the part under it (swatch, name, surface, where it comes from, how many parts of the unit use it); F opens that
  /// style's editor (the style's own Edit button); Ctrl+C copies it, Ctrl+V paints the part under the cursor with it
  /// (only that part), Ctrl+Shift+V puts its values into the style under the cursor (every part with that style).
  /// The style under the cursor is the game's own lookup: the scene's hovered body part in the slot module's
  /// target-to-slot map. Painter Pivots uses the same keys and its own label: ours stay off while it's installed.
  /// </summary>
  internal static class StyleTools
  {
    static bool? _pivots;

    /// <summary>Painter Pivots (ArmyPainterStyleJump.dll) is loaded.</summary>
    internal static bool PivotsInstalled => _pivots ??= AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "ArmyPainterStyleJump");

    /// <summary>The keys and the label are on (the settings, and Painter Pivots isn't doing the same).</summary>
    internal static bool On => !PivotsInstalled;

    /// <summary>The Advanced painter shows its style lists: no style or decal editor open.</summary>
    static bool Selecting => Painter?.AdvancedModule is { } a && a.CurrentState == ArmyPainterAdvancedModeState.SelectingLayer;

    /// <summary>A style's name: its own, or the game's name for its base slot ("PrimaryColor": "Primary" for Space
    /// Marines, "Robe 1" for the Mechanicus; the words of the identifier when the game has none).</summary>
    internal static string NameOf(ArmyPainterMaterial m, string identifier)
    {
      if (!string.IsNullOrWhiteSpace(m.DisplayName))
      {
        return m.DisplayName.Trim();
      }
      var w = Words(identifier ?? "");
      var faction = Palette.Scheme?.Faction.ToString().ToLowerInvariant() ?? "";
      return Text($"painter_{faction}_{(identifier ?? "").ToLowerInvariant()}", w == "" ? "Style" : char.ToUpperInvariant(w[0]) + w.Substring(1));
    }

    /// <summary>The style slot of the part under the cursor, or null (no part, or the Advanced painter isn't up).</summary>
    internal static AbstractStyleSlotViewModel? Hovered(out Vector2Int part)
    {
      part = new Vector2Int(-1, -1);
      var scene = Scene;
      var module = Palette.Module;
      var map = module?._targetToSlot;
      if (scene == null || module == null || map == null || !module.IsActive)
      {
        return null;
      }
      part = scene.HoveredBodyPart;
      if (part.x < 0 || part.y < 0 || !map.ContainsKey(part))
      {
        return null;
      }
      var slot = map[part]?.TryCast<AbstractStyleSlotViewModel>();
      return slot != null && slot.ArmyPainterMaterial != null ? slot : null;
    }

    static bool InList(int count, Func<int, Il2CppObjectBase?> at, Il2CppObjectBase slot)
    {
      for (var i = 0; i < count; i++)
      {
        if (at(i)?.Pointer == slot.Pointer)
        {
          return true;
        }
      }
      return false;
    }

    /// <summary>Where the style comes from: a custom style, or the base style list it sits in (the game's own header).</summary>
    static string Source(ArmyPainterAdvancedSlotModule module, AbstractStyleSlotViewModel slot)
    {
      var custom = module.AdvancedSlots?.Slots;
      if (custom != null && InList(custom.Count, i => custom[i], slot))
      {
        return "custom style";
      }
      var root = module.RootSlots;
      if (root?.Slots != null && InList(root.Slots.Count, i => root.Slots[i], slot))
      {
        return Text(root.Header?._title, "All Army Styles");
      }
      var unit = module.BaseSlots;
      if (unit?.Slots != null && InList(unit.Slots.Count, i => unit.Slots[i], slot))
      {
        return Text(unit.Header?._title, "Current Model Styles");
      }
      return "";
    }

    /// <summary>The game's text for a text key (the list headers hold keys), else the fallback.</summary>
    internal static string Text(string? key, string fallback)
    {
      if (string.IsNullOrWhiteSpace(key))
      {
        return fallback;
      }
      var table = Units.Texts();
      return table != null && table.ContainsKey(key) && table[key]?.LocalizedText is { Length: > 0 } text ? text : fallback;
    }

    /// <summary>"PaintedMetal" as "painted metal".</summary>
    internal static string Words(string name) => Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])", " ").ToLowerInvariant();

    /// <summary>The label's text for a style.</summary>
    static string Label(ArmyPainterAdvancedSlotModule module, AbstractStyleSlotViewModel slot)
    {
      var m = slot.ArmyPainterMaterial;
      var name = NameOf(m, slot.Identifier);
      var parts = slot.TargetList?.Count ?? 0;
      var source = Source(module, slot);
      var surface = Words(m.MaterialType.ToString());
      var line2 = string.Join(", ", new[] { surface == "" ? "" : char.ToUpperInvariant(surface[0]) + surface.Substring(1), source, parts == 1 ? "1 part" : $"{parts} parts" }.Where(x => x != ""));
      var used = UsedOn(slot.Identifier);
      return $"<b>{name}</b>\n<size=85%>{line2}</size>" + (used == "" ? "" : $"\n<size=80%>{used}</size>");
    }

    static string _usedId = "", _usedText = "";
    static float _usedAt = -10f;

    /// <summary>
    /// Dec 25 (Dan: "a list of where a style is used"): the unit types of the scheme being edited whose data puts this
    /// style on parts, base colour or Advanced, with their part counts, most parts first: "Used on: Intercessor (14),
    /// Captain (6) +3 more". Cached per style for a second (the label is drawn every frame). "" when none or no scheme.
    /// </summary>
    internal static string UsedOn(string? id)
    {
      if (string.IsNullOrEmpty(id))
      {
        return "";
      }
      if (id == _usedId && Time.unscaledTime - _usedAt < 1f)
      {
        return _usedText;
      }
      _usedId = id;
      _usedAt = Time.unscaledTime;
      _usedText = "";
      try
      {
        var counts = UseCounts(id);
        if (counts.Count == 0)
        {
          return _usedText;
        }
        var top = counts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).ToList();
        // the Painter's own unit names ("Assault Intercessor"); archetype words for units not in its list
        var names = new Dictionary<string, string>();
        foreach (var e in Parade.Roster())
        {
          names.TryAdd(e.Archetype, e.Name);
        }
        var shown = string.Join(", ", top.Take(4).Select(kv => $"{(names.TryGetValue(kv.Key, out var n) ? n : SquadLooks.UnitName(kv.Key))} ({kv.Value})"));
        _usedText = $"Used on: {shown}" + (top.Count > 4 ? $" +{top.Count - 4} more" : "");
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning($"Style tools: used-on list failed: {e.Message}");
      }
      return _usedText;
    }

    /// <summary>The row of the Advanced painter's style lists (custom, army, unit) the mouse is on: the game's own
    /// hover flag on the row, read, not hooked.</summary>
    static AbstractStyleSlotViewModel? RowUnder(ArmyPainterAdvancedSlotModule module)
    {
      var custom = module.AdvancedSlots?.Slots;
      var root = module.RootSlots?.Slots;
      var unit = module.BaseSlots?.Slots;
      return Hover(custom?.Count ?? 0, i => custom![i]?.TryCast<AbstractStyleSlotViewModel>()) ?? Hover(root?.Count ?? 0, i => root![i]?.TryCast<AbstractStyleSlotViewModel>()) ?? Hover(unit?.Count ?? 0, i => unit![i]?.TryCast<AbstractStyleSlotViewModel>());
    }

    static AbstractStyleSlotViewModel? Hover(int count, Func<int, AbstractStyleSlotViewModel?> at)
    {
      for (var i = 0; i < count; i++)
      {
        if (at(i) is { } s && !s.WasCollected && s.IsHovered)
        {
          return s;
        }
      }
      return null;
    }

    /// <summary>Unit type -> parts that the scheme being edited gives this style.</summary>
    /// <summary>Dev bridge "usedon" with no id: every style id the scheme on show uses, with its part count.</summary>
    internal static string AllUses()
    {
      var all = new Dictionary<string, int>();
      var dict = Palette.Scheme?.ArchetypeDataDictionary;
      if (dict == null)
      {
        return "no scheme";
      }
      foreach (var kv in dict)
      {
        var data = kv.Value;
        var bases = data?.BaseMaterialTargets;
        for (var i = 0; bases != null && i < bases.Count; i++)
        {
          if (bases[i]?.AssignedMaterialIdentifier is { Length: > 0 } id)
          {
            all[id] = all.GetValueOrDefault(id) + (bases[i].MaterialTargets?.Count ?? 0);
          }
        }
        var advanced = data?.AdvancedTargets;
        for (var i = 0; advanced != null && i < advanced.Count; i++)
        {
          if (advanced[i]?.MaterialIdentifier is { Length: > 0 } id)
          {
            all[id] = all.GetValueOrDefault(id) + (advanced[i].TargetList?.Count ?? 0);
          }
        }
      }
      return all.Count + " styles: " + string.Join(", ", all.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}"));
    }

    internal static Dictionary<string, int> UseCounts(string id)
    {
      var counts = new Dictionary<string, int>();
      var dict = Palette.Scheme?.ArchetypeDataDictionary;
      if (dict == null)
      {
        return counts;
      }
      foreach (var kv in dict)
      {
        var data = kv.Value;
        if (data == null || string.IsNullOrEmpty(kv.Key))
        {
          continue;
        }
        var n = 0;
        var bases = data.BaseMaterialTargets;
        for (var i = 0; bases != null && i < bases.Count; i++)
        {
          if (bases[i]?.AssignedMaterialIdentifier == id)
          {
            n += bases[i].MaterialTargets?.Count ?? 0;
          }
        }
        var advanced = data.AdvancedTargets;
        for (var i = 0; advanced != null && i < advanced.Count; i++)
        {
          if (advanced[i]?.MaterialIdentifier == id)
          {
            n += advanced[i].TargetList?.Count ?? 0;
          }
        }
        if (n > 0)
        {
          counts[kv.Key] = n;
        }
      }
      return counts;
    }

    /// <summary>Each frame in the Painter: the label at the cursor, or none.</summary>
    internal static void Tick(Vector2 cursor)
    {
      // A decal picture under the cursor (Painter's decal grid): its name (DecalNames, [Painter] DecalNames).
      if (DecalNames.Tick(cursor))
      {
        return;
      }
      var painter = Painter;
      var show = On && Plugin.Cfg.StyleLabel.Value && painter != null && Selecting
        && !StudioPanel.Over(cursor) && !HideUi.On;
      var slot = show ? Hovered(out _) : null;
      var module = Palette.Module;
      // Dec 25 (Dan, Dec 17: "hover a style ... see which units have it, so you can spot the unused ones"): a row of
      // the style lists under the cursor gets a label too, its units or "Not used on any unit".
      if (slot == null && module != null && On && Plugin.Cfg.StyleLabel.Value && painter != null && !HideUi.On
        && RowUnder(module) is { } row)
      {
        var used = UsedOn(row.Identifier);
        var text = $"<b>{NameOf(row.ArmyPainterMaterial, row.Identifier)}</b>\n<size=85%>{(used == "" ? "Not used on any unit of this scheme" : used)}</size>";
        StudioPanel.ShowTip(Palette.SwatchColors(row).main, text, cursor);
        return;
      }
      if (slot == null || module == null)
      {
        // Over the Studio panel: a button's hover text, if it has one.
        if (!StudioPanel.ButtonTip(cursor))
        {
          StudioPanel.HideTip();
        }
        return;
      }
      StudioPanel.ShowTip(Palette.SwatchColors(slot).main, Label(module, slot), cursor);
    }

    /// <summary>F: the editor of the style under the cursor, as its Edit button opens it.</summary>
    internal static string? Edit()
    {
      var painter = Painter;
      if (!On || painter == null || !Selecting)
      {
        return null;
      }
      var slot = Hovered(out _);
      if (slot == null)
      {
        return null;
      }
      slot.ClickEdit();
      Plugin.Logger.LogInfo($"Style tools: editing \"{NameOf(slot.ArmyPainterMaterial, slot.Identifier)}\" ({slot.Identifier})");
      return null;
    }

    // The style copied with Ctrl+C: its slot's identifier and source in this scheme, and a copy of its values.
    static string? _copiedId;
    static ArmyPainterAdvancedStyleTarget.StyleSource _copiedSource;
    static ArmyPainterMaterial? _copiedValues;
    static string _copiedName = "";

    /// <summary>Ctrl+C: the style under the cursor, kept for Ctrl+V (and the Painter's clipboard, so its Paste and
    /// My Palette's Ctrl+Shift+S take it too).</summary>
    internal static string? Copy()
    {
      var module = Palette.Module;
      var slot = On && Selecting ? Hovered(out _) : null;
      if (slot == null || module == null)
      {
        return null;
      }
      var m = slot.ArmyPainterMaterial;
      _copiedId = slot.Identifier;
      var custom = module.AdvancedSlots?.Slots;
      _copiedSource = custom != null && InList(custom.Count, i => custom[i], slot)
        ? ArmyPainterAdvancedStyleTarget.StyleSource.AdvancedStyle
        : ArmyPainterAdvancedStyleTarget.StyleSource.BaseMaterial;
      _copiedValues = new ArmyPainterMaterial();
      _copiedValues.PasteMaterial(m, ArmyPainterMaterialCopyFlags.All);
      _copiedName = NameOf(m, slot.Identifier);
      try
      {
        slot.CopyPasteSection?.TryCopy();
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Style tools: the Painter's copy: " + e.Message);
      }
      PaletteSection.Flash($"Copied {_copiedName}: Ctrl+V paints a part with it");
      return $"Copied \"{_copiedName}\". Hover a part and press Ctrl+V to paint it with this style, Ctrl+Shift+V to give the part's style these values.";
    }

    /// <summary>Ctrl+V: the part under the cursor takes the copied style (that part alone); with
    /// <paramref name="values"/> (Ctrl+Shift+V) the style under the cursor takes the copied values instead, on every
    /// part that has it.</summary>
    internal static string? Paste(bool values)
    {
      var module = Palette.Module;
      var painter = Painter;
      var part = new Vector2Int(-1, -1);
      var slot = On && painter != null && Selecting ? Hovered(out part) : null;
      if (slot == null || module == null || painter == null)
      {
        return null;
      }
      if (_copiedValues == null || _copiedValues.WasCollected)
      {
        return "Copy a style first: hover a part and press Ctrl+C.";
      }
      if (painter._inEditMode != true)
      {
        return null;
      }
      var scheme = Palette.Scheme;
      if (values)
      {
        var target = slot.ArmyPainterMaterial;
        var keepName = target.DisplayName;
        var id = target.Identifier;
        var name = NameOf(target, slot.Identifier);
        target.PasteMaterial(_copiedValues, ArmyPainterMaterialCopyFlags.All);
        target.DisplayName = keepName;
        target.Identifier = id;
        Redraw(module);
        Undo.After();
        PaletteSection.Flash($"{name}: values of {_copiedName}");
        return $"\"{name}\" now has the values of \"{_copiedName}\" on every part that uses it.";
      }
      // The copied style must still be in this scheme (another scheme's style: paste its values instead).
      if (_copiedId == null || scheme == null || !scheme.TryGetMaterial(_copiedSource, _copiedId, out _))
      {
        return $"\"{_copiedName}\" isn't in this scheme: Ctrl+Shift+V gives the part's style its values instead.";
      }
      var parts = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
      parts.Add(part);
      Scene?.SetSelectedBodyParts(parts);
      module._parent?.OnPartsSelected(new BodyPartsSelectedMessage(module, parts, false));
      module.ApplySelectedMaterial(_copiedId, _copiedSource);
      Parts.AfterPaint();
      Redraw(module);
      Undo.After();
      PaletteSection.Flash($"Painted with {_copiedName}");
      return null;
    }

    /// <summary>Swatches, targets and the model, after styles changed.</summary>
    internal static void Redraw(ArmyPainterAdvancedSlotModule module)
    {
      module.RefreshSlotTargets();
      void Swatches(int count, Func<int, Il2CppObjectBase?> at)
      {
        for (var i = 0; i < count; i++)
        {
          at(i)?.TryCast<AbstractStyleSlotViewModel>()?.RefreshMaterialColors();
        }
      }
      var custom = module.AdvancedSlots?.Slots;
      if (custom != null)
      {
        Swatches(custom.Count, i => custom[i]);
      }
      var root = module.RootSlots?.Slots;
      if (root != null)
      {
        Swatches(root.Count, i => root[i]);
      }
      var unit = module.BaseSlots?.Slots;
      if (unit != null)
      {
        Swatches(unit.Count, i => unit[i]);
      }
      module._setPreviewDirtyAction?.Invoke();
      Painter?.SetPreviewDirty();
    }
  }

  /// <summary>The Painter's revert snapshots (ArmyPainterRevertUtil), taken after a change of ours as the game takes them
  /// after its own. Tested Dec 11: the game's revert (Discard Changes) still drops every change since editing began and
  /// leaves edit mode; there is no step-by-step undo in the game, so Reset is the way back for Adjust all styles.</summary>
  internal static class Undo
  {
    /// <summary>Dev: the snapshots the game holds, and the scheme being edited.</summary>
    internal static string Describe()
    {
      var p = Painter;
      var lines = new List<string>();
      string Of(ArmyPainterSchemeData? d) => d == null ? "none" : $"{d.Pointer} '{d.Title}' styles {d.AdvancedStyles?.Count} units {d.ArchetypeDataDictionary?.Count} parts "
        + (Scene?._archetype?.Identifier is { } a && d.TryGetArchetypeData(a, out var u) && u != null ? string.Join(",", Enumerable.Range(0, u.AdvancedTargets.Count).Select(i => u.AdvancedTargets[i].MaterialIdentifier + ":" + u.AdvancedTargets[i].TargetList?.Count)) : "-");
      lines.Add($"working {Of(p?._workingScheme)}");
      var list = p?.RevertUtil?._schemeSnapshots;
      for (var i = 0; list != null && i < list.Count; i++)
      {
        lines.Add($"  {i} latest {list[i].IsLatest} {Of(list[i].SnapShot)}");
      }
      return string.Join("\n", lines);
    }

    internal static void After()
    {
      History.Poke();
      var painter = Painter;
      if (painter == null || Plugin.Cfg.SharedUndo.Value)
      {
        return;
      }
      try
      {
        painter.TakeSnapshot(new ArmyPainterRequestTakeSnapshotMessage(painter));
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Undo snapshot: " + e.Message);
      }
    }
  }

  /// <summary>
  /// Adjust all styles at once (Global Adjust in Painter Pivots, our own take): Dirt, Gloss, Metallic and Glow move
  /// every style of the scheme (custom and base styles) by the same amount, so the styles keep their differences.
  /// Scope "selected parts" moves only the styles on the selected parts, so the Pose section's quick select ("All
  /// painted metal", select by material) picks what to adjust. Every slider starts at 0 (the values when adjusting
  /// started); back to 0 or Reset restores them. A style edited meanwhile starts it afresh from the new values. Only
  /// while the scheme is being edited: the scheme on show otherwise is the saved one.
  /// </summary>
  internal static class SchemeAdjust
  {
    internal enum Kind { Dirt, Gloss, Metallic, Glow }

    sealed class Start
    {
      public ArmyPainterMaterial M = null!;
      public float[] Values = Array.Empty<float>();
      public float[] Applied = Array.Empty<float>();
    }

    static readonly float[] Offsets = new float[4];
    static readonly List<Start> Started = new();
    static IntPtr _scheme;
    static bool _changed;
    internal static bool SelectedOnly;

    internal static float Offset(Kind k) => Offsets[(int)k];

    internal static string ScopeText => SelectedOnly ? "Styles on the selected parts" : "All styles of the scheme";

    internal static void ToggleScope()
    {
      SelectedOnly = !SelectedOnly;
      Restart();
    }

    /// <summary>The effect layer the Dirt row moves (1-4, EffectVariant1-4): the DirtLayer setting's number, or the
    /// layer the game titles with its text for this army (Dirt is the third for all four armies, Dec 11).</summary>
    static int DirtLayer
    {
      get
      {
        var want = Plugin.Cfg.DirtLayer.Value.Trim();
        if (int.TryParse(want, out var n) && n >= 1 && n <= 4)
        {
          return n;
        }
        var titles = LayerTitles();
        for (var i = 0; i < titles.Length; i++)
        {
          if (titles[i].Equals(want, StringComparison.OrdinalIgnoreCase))
          {
            return i + 1;
          }
        }
        return 3;
      }
    }

    /// <summary>The style editor's effect layer titles for the scheme's army, layer 1 to 4 ("" where the game has none).</summary>
    internal static string[] LayerTitles()
    {
      var faction = Palette.Scheme?.Faction.ToString().ToLowerInvariant() ?? "";
      return Enumerable.Range(0, 4).Select(i => StyleTools.Text($"painter_{faction}_effects_layer_{i}", "")).ToArray();
    }

    static ArmyPainterEffectLayerData? Layer(ArmyPainterMaterial m, int n) => n switch
    {
      1 => m.EffectVariant1,
      2 => m.EffectVariant2,
      3 => m.EffectVariant3,
      _ => m.EffectVariant4,
    };

    // The values each kind moves, in a fixed order: read and written by the same lists.
    static float[] Read(ArmyPainterMaterial m)
    {
      var g = m.GradientData;
      var p = m.PatternData;
      var dirt = Layer(m, DirtLayer);
      return new[]
      {
        dirt?.Amount ?? 0f,
        m.SmoothnessValue, g?.Smoothness ?? 0f, g?.SmoothnessSecond ?? 0f, p?.Smoothness ?? 0f,
        m.MetallicValue, g?.Metallic ?? 0f, g?.MetallicSecond ?? 0f, p?.Metallic ?? 0f,
        m.EmissionValue, g?.Emission ?? 0f, g?.EmissionSecond ?? 0f, p?.Emission ?? 0f,
      };
    }

    static void Write(ArmyPainterMaterial m, float[] v)
    {
      var g = m.GradientData;
      var p = m.PatternData;
      if (Layer(m, DirtLayer) is { } dirt)
      {
        dirt.Amount = v[0];
      }
      m.SmoothnessValue = v[1];
      m.MetallicValue = v[5];
      m.EmissionValue = v[9];
      if (g != null)
      {
        g.Smoothness = v[2];
        g.SmoothnessSecond = v[3];
        g.Metallic = v[6];
        g.MetallicSecond = v[7];
        g.Emission = v[10];
        g.EmissionSecond = v[11];
      }
      if (p != null)
      {
        p.Smoothness = v[4];
        p.Metallic = v[8];
        p.Emission = v[12];
      }
    }

    static Kind KindOf(int index) => index == 0 ? Kind.Dirt : index <= 4 ? Kind.Gloss : index <= 8 ? Kind.Metallic : Kind.Glow;

    /// <summary>The styles in scope: the scheme's custom and base styles, or those on the selected parts.</summary>
    static List<ArmyPainterMaterial> Styles()
    {
      var list = new List<ArmyPainterMaterial>();
      var seen = new HashSet<IntPtr>();
      void Take(ArmyPainterMaterial? m)
      {
        if (m != null && seen.Add(m.Pointer))
        {
          list.Add(m);
        }
      }
      var scheme = Palette.Scheme;
      if (scheme == null)
      {
        return list;
      }
      if (SelectedOnly)
      {
        var map = Palette.Module?._targetToSlot;
        var selected = Scene?.GetSelectedBodyParts();
        for (var i = 0; map != null && selected != null && i < selected.Count; i++)
        {
          if (map.ContainsKey(selected[i]))
          {
            Take(map[selected[i]]?.TryCast<AbstractStyleSlotViewModel>()?.ArmyPainterMaterial);
          }
        }
        return list;
      }
      var custom = scheme.AdvancedStyles;
      for (var i = 0; custom != null && i < custom.Count; i++)
      {
        Take(custom[i]);
      }
      var baseMap = scheme.BaseValues?._baseMaterialMapping;
      if (baseMap != null)
      {
        foreach (var kv in baseMap)
        {
          Take(kv.Value);
        }
      }
      return list;
    }

    /// <summary>Dev bridge "layerlook": one effect layer of every style in scope, set as a whole (test scheme only).</summary>
    internal static string LayerLook(int layer, Color colour, float opacity, float amount, float contrast)
    {
      var module = Palette.Module;
      if (module == null || Painter?._inEditMode != true)
      {
        return "edit a scheme first";
      }
      var styles = Styles();
      foreach (var m in styles)
      {
        if (Layer(m, layer) is { } l)
        {
          (l.Color, l.Opacity, l.Amount, l.Contrast) = (colour, opacity, amount, contrast);
        }
      }
      StyleTools.Redraw(module);
      return $"{styles.Count} styles, layer {layer} ({LayerTitles()[layer - 1]})";
    }

    /// <summary>Adjusting starts afresh: the styles' values now are the new 0.</summary>
    internal static void Restart()
    {
      Started.Clear();
      Array.Clear(Offsets);
      _scheme = Palette.Scheme?.Pointer ?? IntPtr.Zero;
      foreach (var m in Styles())
      {
        var v = Read(m);
        Started.Add(new Start { M = m, Values = v, Applied = (float[])v.Clone() });
      }
    }

    /// <summary>Another scheme, or a style changed by someone else since our last change: start afresh.</summary>
    static bool Stale()
    {
      if (Started.Count == 0 || Palette.Scheme?.Pointer != _scheme)
      {
        return true;
      }
      foreach (var s in Started)
      {
        if (s.M.WasCollected)
        {
          return true;
        }
        var now = Read(s.M);
        for (var i = 0; i < now.Length; i++)
        {
          if (Mathf.Abs(now[i] - s.Applied[i]) > 0.0005f)
          {
            return true;
          }
        }
      }
      return false;
    }

    /// <summary>A slider moved: <paramref name="offset"/> from -1 to 1 for that kind, on every style in scope.</summary>
    internal static void Set(Kind kind, float offset)
    {
      var module = Palette.Module;
      if (module == null || Palette.Scheme == null)
      {
        StudioPanel.Say("Open a scheme in the Advanced painter first.");
        return;
      }
      // Only a scheme being edited: the scheme on show otherwise is the saved one itself.
      if (Painter?._inEditMode != true)
      {
        StudioPanel.Say("Edit the scheme first (the pencil next to its name, or Create Advanced User Scheme).");
        return;
      }
      if (Stale())
      {
        var keep = offset;
        Restart();
        offset = keep;
      }
      if (Started.Count == 0)
      {
        StudioPanel.Say(SelectedOnly ? "Select parts first (Shift+A, or the quick select in Pose)." : "This scheme has no styles to adjust.");
        return;
      }
      Offsets[(int)kind] = Mathf.Clamp(offset, -1f, 1f);
      Apply(module);
      // One Revert step per drag (taken when the mouse button is let go) or click.
      _changed = true;
    }

    /// <summary>A step from the - and + buttons or PageUp / PageDown.</summary>
    internal static void Step(Kind kind, int by)
    {
      Set(kind, Offset(kind) + by * Plugin.Cfg.AdjustStep.Value);
      Tick(false);
      StudioPanel.Say($"{kind}: {Offset(kind) * 100:+0;-0;0}%");
    }

    static void Apply(ArmyPainterAdvancedSlotModule module)
    {
      foreach (var s in Started)
      {
        var v = new float[s.Values.Length];
        for (var i = 0; i < v.Length; i++)
        {
          v[i] = Mathf.Clamp01(s.Values[i] + Offsets[(int)KindOf(i)]);
        }
        Write(s.M, v);
        s.Applied = Read(s.M);
      }
      StyleTools.Redraw(module);
    }

    /// <summary>Every slider back to 0: the values from when adjusting started.</summary>
    internal static string Reset()
    {
      var module = Palette.Module;
      if (module == null || Started.Count == 0 || Stale() || Offsets.All(o => o == 0f))
      {
        Restart();
        return "Nothing to reset.";
      }
      Array.Clear(Offsets);
      Apply(module);
      if (Painter?._inEditMode == true)
      {
        Undo.After();
      }
      return "Back to the values from before adjusting.";
    }

    /// <summary>Each frame: a change ends when the mouse button is up, and becomes one Revert step.</summary>
    internal static void Tick(bool mouseDown)
    {
      if (!mouseDown && _changed)
      {
        _changed = false;
        Undo.After();
      }
    }
  }
}
