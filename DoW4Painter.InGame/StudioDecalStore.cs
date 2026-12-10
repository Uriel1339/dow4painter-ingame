using System.Text.Json;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using Assets.Code.UI.Ingame.Config;
using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Decal changes kept across game starts. The game rebuilds every decal place from its army config when a scheme loads
  /// (Dec 9 test: a moved, enlarged decal and two added places were back to the config after a restart), so the mod keeps
  /// its own record: per scheme and unit type, the places as the player left them, in
  /// BepInEx/config/DoW4Painter/decals.json. Written when the scheme is saved; laid over the scheme after the game
  /// rebuilds it (ArmyPainterSchemeData.LoadArchetypeData, Deserialize) and before it builds a unit's decals
  /// (ArmyPainterSchemeDecalValues.GetDecalModifiers). Only players with the mod see the changes.
  /// </summary>
  [HarmonyPatch]
  internal static class DecalStore
  {
    internal sealed class Place
    {
      public string Target { get; set; } = "";
      public string Style { get; set; } = "";
      // The army base an added place comes from ("" for the scheme's own places).
      public string Army { get; set; } = "";
      public float[] Pos { get; set; } = new float[3];
      public float[] Scale { get; set; } = new float[3];
      public float[] Rot { get; set; } = { 0, 0, 0, 1 };
      public float BendX { get; set; }
      public float BendY { get; set; }
      // The parts the place skips (absent in records written before free placement).
      public int? Body { get; set; }
      public int? Material { get; set; }
      // The place's own symbol (the stencil texture; "" = its type's army-wide symbol; absent in older records).
      public string? Stencil { get; set; }
      // A place with a symbol of its own (Style "DoW4PSym_<target>", 0.7.2): the pickable decal it shows and its colours
      // as the Painter's decal slot set them (mask, RRGGBBAA x4, advanced override).
      public string? Symbol { get; set; }
      public int? ColorMask { get; set; }
      public string? Colors { get; set; }
      public bool? Override { get; set; }
    }

    static readonly string FilePath = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "decals.json");

    // Scheme id -> unit type -> places.
    static Dictionary<string, Dictionary<string, List<Place>>>? _all;

    static Dictionary<string, Dictionary<string, List<Place>>> All
    {
      get
      {
        if (_all == null)
        {
          try
          {
            _all = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, List<Place>>>>(File.ReadAllText(FilePath)) : null;
          }
          catch (Exception e)
          {
            Plugin.Logger.LogWarning("Decals: couldn't read " + FilePath + ": " + e.Message);
          }
          _all ??= new();
          Prune();
        }
        return _all;
      }
    }

    /// <summary>Records of schemes whose save file is gone (deleted in the game) are dropped.</summary>
    static void Prune()
    {
      var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DawnOfWar4", "Schemes");
      if (!Directory.Exists(dir))
      {
        return;
      }
      var gone = _all!.Keys.Where(id => !File.Exists(Path.Combine(dir, id + ".scheme"))).ToList();
      foreach (var id in gone)
      {
        _all.Remove(id);
      }
      if (gone.Count > 0)
      {
        Write();
        Plugin.Logger.LogInfo($"Decals: dropped the records of {gone.Count} deleted scheme(s)");
      }
    }

    // The decal values of each scheme seen loading, to find the scheme when the game builds its decals.
    static readonly Dictionary<IntPtr, string> SchemeOf = new();

    // Unit types changed while editing, and the army of each added place ("unit|target|style" -> army base).
    static readonly HashSet<string> Touched = new();
    static readonly Dictionary<string, string> AddedFrom = new();
    static IntPtr _editing;
    static ArmyPainterSchemeData? _editingScheme;
    static bool _saving;

    /// <summary>A change to a unit type's decals in the scheme being edited.</summary>
    internal static void Touch(ArmyPainterSchemeData working, string archetype, string? addedTarget = null, string? addedStyle = null, string? army = null)
    {
      if (working.Pointer != _editing)
      {
        _editing = working.Pointer;
        _editingScheme = working;
        Touched.Clear();
        AddedFrom.Clear();
      }
      Touched.Add(archetype);
      if (addedTarget != null && army != null)
      {
        AddedFrom[$"{archetype}|{addedTarget}|{addedStyle}"] = army;
      }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SaveScheme))]
    static void Saving() => _saving = true;

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SaveSchemeAsync))]
    static void SavingAsync() => _saving = true;

    /// <summary>A scheme's record as JSON (unit -> places), for the site; null when there is none.</summary>
    internal static string? Export(string schemeId) =>
      All.TryGetValue(schemeId, out var units) && units.Count > 0 ? JsonSerializer.Serialize(units) : null;

    /// <summary>A record from the site for a scheme (a redeemed code): kept, and laid on the scheme if it's loaded.</summary>
    internal static int Import(string schemeId, string json)
    {
      var units = JsonSerializer.Deserialize<Dictionary<string, List<Place>>>(json);
      if (units == null || units.Count == 0)
      {
        return 0;
      }
      All[schemeId] = units;
      Write();
      if (Painter?.ArmyPainterSchemeService?.GetCustomScheme(schemeId) is { } scheme)
      {
        Lay(scheme);
      }
      // The Painter draws from its working copy of the scheme on show.
      if (Painter?._workingScheme is { } working && working.Identifier == schemeId)
      {
        Lay(working);
      }
      Painter?.SetPreviewDirty();
      Plugin.Logger.LogInfo($"Decals: {units.Count} unit type(s) from the site for {schemeId}");
      return units.Count;
    }

    /// <summary>Twice a second while the Painter is open: once editing is over, a save puts the changes on record.</summary>
    internal static void Tick()
    {
      DecalShare.Tick();
      var p = Painter;
      if (p == null || p.InEditMode)
      {
        return;
      }
      if (_saving && Touched.Count > 0)
      {
        Commit(p);
      }
      _saving = false;
      if (_editing != IntPtr.Zero)
      {
        // Saved or discarded: the next edit starts afresh.
        _editing = IntPtr.Zero;
        _editingScheme = null;
        Touched.Clear();
        AddedFrom.Clear();
      }
    }

    /// <summary>A deleted scheme's record goes too (the game's own delete, after its confirmation).</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.DeleteScheme))]
    static void Deleted(string identifier)
    {
      if (identifier != null && All.Remove(identifier))
      {
        Write();
        Plugin.Logger.LogInfo($"Decals: record of deleted scheme {identifier} removed");
      }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.RemoveCustomScheme))]
    static void Removed(ArmyPainterSchemeData scheme) => Deleted(scheme?.Identifier!);

    static void Write()
    {
      try
      {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(All, new JsonSerializerOptions { WriteIndented = true }));
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Decals: couldn't write " + FilePath + ": " + e.Message);
      }
    }

    static void Commit(ArmyPainterViewModel p)
    {
      var data = p.SelectedPreset?.SchemeData;
      // Only the player's own schemes (a scheme just saved can report IsRoot, Dec 9; official ones aren't custom).
      if (data == null || data.DecalValues == null || string.IsNullOrEmpty(data.Identifier)
        || p.ArmyPainterSchemeService?.GetCustomScheme(data.Identifier) == null)
      {
        Plugin.Logger.LogInfo($"Decals: not kept for '{data?.Title}' ({data?.Identifier}): not one of your schemes");
        return;
      }
      var id = data.Identifier;
      // The edited copy has the changes; the scheme just saved may not have its units' decal data loaded yet (Dec 9).
      var source = _editingScheme is { WasCollected: false } edited && edited.DecalValues != null ? edited.DecalValues : data.DecalValues;
      var found = new Dictionary<string, List<Place>>();
      All.TryGetValue(id, out var scheme);
      foreach (var archetype in Touched)
      {
        if (!source.TryGetArchetypeDecalData(archetype, out var ad) || ad?._decalTargets?.Writable is not { } list)
        {
          continue;
        }
        List<Place>? before = null;
        scheme?.TryGetValue(archetype, out before);
        var places = new List<Place>();
        for (var i = 0; i < list.Count; i++)
        {
          var t = list[i];
          var key = $"{archetype}|{t.TargetIdentifier}|{t.DecalStyleIdentifier}";
          var army = t.TargetIdentifier.StartsWith(DecalPlace.FreePrefix) ? "free"
            : AddedFrom.TryGetValue(key, out var a) ? a
            : before?.FirstOrDefault(b => b.Target == t.TargetIdentifier && b.Style == t.DecalStyleIdentifier)?.Army ?? "";
          var r = t.Rotation;
          places.Add(new Place
          {
            Target = t.TargetIdentifier,
            Style = t.DecalStyleIdentifier,
            Army = army,
            Pos = new[] { t.Position.x, t.Position.y, t.Position.z },
            Scale = new[] { t.Scale.x, t.Scale.y, t.Scale.z },
            Rot = new[] { r.x, r.y, r.z, r.w },
            BendX = t.BendX,
            BendY = t.BendY,
            Body = (int)t.BodyPartMask,
            Material = (int)t.MaterialTypeMask,
            Stencil = t.CustomStencilPattern ?? "",
          });
          if (t.DecalStyleIdentifier.StartsWith(Decals.SymbolPrefix) && source._definedDecals is { } defined
            && defined.TryGetValue(t.DecalStyleIdentifier, out var own) && own != null)
          {
            var last = places[^1];
            last.Symbol = own.PickableDecalId;
            last.ColorMask = own.ColorOverrideMask;
            last.Colors = Decals.ColorsText(own.OverrideColors);
            last.Override = own.AdvancedOverride;
          }
        }
        found[archetype] = places;
      }
      if (found.Count == 0)
      {
        Plugin.Logger.LogInfo($"Decals: nothing to keep for '{data.Title}' ({id})");
        return;
      }
      if (scheme == null)
      {
        All[id] = scheme = new();
      }
      foreach (var (archetype, places) in found)
      {
        scheme[archetype] = places;
      }
      Write();
      Plugin.Logger.LogInfo($"Decals: kept {Touched.Count} unit type(s) of '{data.Title}' ({id})");
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeData), nameof(ArmyPainterSchemeData.LoadArchetypeData))]
    static void Loaded(ArmyPainterSchemeData __instance) => Lay(__instance);

    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeData), nameof(ArmyPainterSchemeData.Deserialize))]
    static void Read(ArmyPainterSchemeData __instance) => Lay(__instance);

    // The Painter's decal slots (Army-wide decals tab: Current model decal slots). A decal with its own symbol has its own
    // type, so the Painter lists it there with its symbol grid and colours (Dec 10).
    static AdvancedDecalModule? _module;

    /// <summary>When a slot was last picked in the Painter's list (the gold ring shows a moment after).</summary>
    internal static float SlotPickedAt = -100;

    [HarmonyPostfix, HarmonyPatch(typeof(AdvancedDecalModule), nameof(AdvancedDecalModule.PopulateDecalSlots))]
    static void Populated(AdvancedDecalModule __instance) => _module = __instance;

    /// <summary>The Painter's list again, after a decal or its own type came or went here.</summary>
    internal static void RefreshSlots()
    {
      try
      {
        if (_module != null && !_module.WasCollected && _module._workingScheme != null)
        {
          // The list picks its first slot as it's made: that's not the player picking a decal.
          _refreshing = true;
          _module.PopulateDecalSlots();
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: slots: " + e.Message);
      }
      finally
      {
        _refreshing = false;
      }
    }

    static bool _refreshing;

    [HarmonyPostfix, HarmonyPatch(typeof(AdvancedDecalModule), nameof(AdvancedDecalModule.OnSelectModifiableSlot))]
    static void SlotPicked(AdvancedDecalSlot __0)
    {
      if (_refreshing)
      {
        return;
      }
      try
      {
        var id = __0?.DecalStyle?.Identifier;
        var list = Decals.Places();
        for (var i = 0; id != null && list != null && i < list.Count; i++)
        {
          if (list[i].DecalStyleIdentifier == id)
          {
            Decals.Picked = i;
            SlotPickedAt = Time.unscaledTime;
            return;
          }
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: slot: " + e.Message);
      }
    }

    /// <summary>A symbol or colour picked in the Painter for a decal's own type: the unit's decals go on record at the save.</summary>
    static void EditedInPainter(SerializedBaseDecalStyle? style)
    {
      if (style?.Identifier?.StartsWith(Decals.SymbolPrefix) == true && Painter?._workingScheme is { } w && Scene?._archetype?.Identifier is { Length: > 0 } archetype)
      {
        Touch(w, archetype);
      }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(AdvancedDecalModule), nameof(AdvancedDecalModule.OnChangePattern))]
    static void PatternPicked(AdvancedDecalModule __instance) => EditedInPainter(__instance._selectedSlot?.DecalStyle);

    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedDecalProperties), nameof(ArmyPainterAdvancedDecalProperties.OnFinishAndSaveEdit))]
    static void ColoursSaved(ArmyPainterAdvancedDecalProperties __instance) => EditedInPainter(__instance._selectedSlot?.DecalStyle);

    // A scheme saved by 0.7.1 with a symbol of its own holds copies of the army-wide type that kept its identifier: the
    // game found "ChapterIcon" twice and stopped reading the scheme's decals (Dec 10). Each copy gets its own identifier
    // back as it's read, before the game files it.
    static ArmyPainterSchemeDecalValues? _reading;

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeDecalValues), nameof(ArmyPainterSchemeDecalValues.DeSerialize))]
    static void ReadingDecals(ArmyPainterSchemeDecalValues __instance) => _reading = __instance;

    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeDecalValues), nameof(ArmyPainterSchemeDecalValues.DeSerialize))]
    static void ReadDecals() => _reading = null;

    [HarmonyPostfix, HarmonyPatch(typeof(SerializedBaseDecalStyle), nameof(SerializedBaseDecalStyle.DeSerialize))]
    static void ReadStyle(SerializedBaseDecalStyle __instance)
    {
      try
      {
        var defined = _reading?._definedDecals;
        var id = __instance.Identifier;
        if (defined == null || string.IsNullOrEmpty(id) || !defined.ContainsKey(id) || string.IsNullOrEmpty(__instance.PickableDecalId))
        {
          return;
        }
        var key = Decals.SymbolPrefix + __instance.PickableDecalId;
        if (!defined.ContainsKey(key))
        {
          __instance.Identifier = key;
          Plugin.Logger.LogInfo($"Decals: repaired a symbol type of a scheme saved by 0.7.1 ({id} -> {key})");
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: " + e.Message);
      }
    }

    /// <summary>Every recorded unit type of a scheme laid over it.</summary>
    static void Lay(ArmyPainterSchemeData scheme)
    {
      try
      {
        var id = scheme.Identifier;
        if (string.IsNullOrEmpty(id) || scheme.DecalValues is not { } values)
        {
          return;
        }
        SchemeOf[values.Pointer] = id;
        if (!All.TryGetValue(id, out var units) || Editing(values))
        {
          return;
        }
        foreach (var (archetype, places) in units)
        {
          Lay(values, archetype, places);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: " + e.Message);
      }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeDecalValues), nameof(ArmyPainterSchemeDecalValues.GetDecalModifiers))]
    static void Building(ArmyPainterSchemeDecalValues __instance, string archetype)
    {
      try
      {
        if (All.Count == 0 || Editing(__instance))
        {
          return;
        }
        // The Painter's working copy carries its scheme's id without having been seen loading.
        if (!SchemeOf.TryGetValue(__instance.Pointer, out var id) && Painter?._workingScheme is { } w && w.DecalValues?.Pointer == __instance.Pointer)
        {
          id = w.Identifier;
        }
        if (id == null || !All.TryGetValue(id, out var units) || !units.TryGetValue(archetype, out var places))
        {
          return;
        }
        Lay(__instance, archetype, places);
        if (Logged.Add(id + "|" + archetype))
        {
          Plugin.Logger.LogInfo($"Decals: {places.Count} places of {archetype} in {id} laid (building its decals)");
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: " + e.Message);
      }
    }

    // Each scheme and unit laid once this session, for the log.
    static readonly HashSet<string> Logged = new();

    // The scheme being edited carries the player's changes itself.
    static bool Editing(ArmyPainterSchemeDecalValues values) =>
      Painter is { InEditMode: true } p && p._workingScheme?.DecalValues?.Pointer == values.Pointer;

    static void Lay(ArmyPainterSchemeDecalValues values, string archetype, List<Place> places)
    {
      if (!values.TryGetArchetypeDecalData(archetype, out var data) || data?._decalTargets?.Writable is not { } list)
      {
        return;
      }
      foreach (var p in places)
      {
        // A symbol of its own: the scheme gets the place's own type first (a scheme loaded again may lack it); 0.7.1's
        // records name a type per symbol.
        var own = p.Style.StartsWith(Decals.SymbolPrefix);
        if (own && p.Symbol is { Length: > 0 } symbol)
        {
          if (Decals.OwnStyle(values, p.Style, symbol) != null && values._definedDecals.TryGetValue(p.Style, out var style))
          {
            if (p.ColorMask is { } mask && Decals.ColorsOf(p.Colors) is { } colors)
            {
              style.ColorOverrideMask = mask;
              style.OverrideColors = colors;
            }
            if (p.Override is { } over)
            {
              style.AdvancedOverride = over;
            }
          }
        }
        else if (own)
        {
          Decals.SymbolStyle(values, p.Style[Decals.SymbolPrefix.Length..]);
        }
        ArmyPainterSerializedDecalTarget? t = null;
        for (var i = 0; i < list.Count && t == null; i++)
        {
          if (list[i].TargetIdentifier == p.Target && list[i].DecalStyleIdentifier == p.Style)
          {
            t = list[i];
          }
        }
        // One of the game's places with a symbol of its own: the game rebuilt it with its usual type.
        for (var i = 0; own && p.Army == "" && i < list.Count && t == null; i++)
        {
          if (list[i].TargetIdentifier == p.Target && !list[i].DecalStyleIdentifier.StartsWith(Decals.SymbolPrefix))
          {
            t = list[i];
            t.DecalStyleIdentifier = p.Style;
            t.CustomStencilPattern = "";
          }
        }
        if (t == null)
        {
          var made = p.Army == "free" ? Decals.Free(values, list, archetype, p.Style, p.Target)
            : p.Army == "" ? null
            : Decals.MakePlace(values, p.Army, archetype, p.Target, p.Style);
          if (made == null)
          {
            continue;
          }
          list.Add(made);
          t = made;
        }
        t.Position = new Vector3(p.Pos[0], p.Pos[1], p.Pos[2]);
        var size = new Vector3(p.Scale[0], p.Scale[1], p.Scale[2]);
        // Places of yours as deep as the game's (0.7.1 made them shallow; hidden ones stay at zero).
        t.Scale = p.Army == "free" && size.x > 0 ? new Vector3(size.x, size.y, Decals.Depth(size)) : size;
        t.Rotation = new Quaternion(p.Rot[0], p.Rot[1], p.Rot[2], p.Rot[3]);
        t.BendX = p.BendX;
        t.BendY = p.BendY;
        if (p.Stencil != null)
        {
          t.CustomStencilPattern = p.Stencil;
        }
        if (p.Body is { } body && p.Material is { } material)
        {
          t.BodyPartMask = (MaskFlag32)body;
          t.MaterialTypeMask = (MaskFlag32)material;
        }
      }
    }
  }
}
