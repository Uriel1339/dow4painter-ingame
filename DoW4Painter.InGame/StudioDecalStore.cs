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
      // How often the symbol repeats across and down the place (the game's Tiling; 0 = once; absent before 0.8.0).
      public float[]? Tiling { get; set; }
      // Metallic and gloss of the decal, 0 to 1 (DecalFinish; absent: the game's, the finish of the paint under it).
      public float[]? Finish { get; set; }
      // The place's own type keeps colours of its own (Own colours, or its slot's colours edited in the Painter); false:
      // it follows the army-wide type's colours (absent before 0.9.1: own when the type is named after the place).
      public bool? OwnColors { get; set; }
      // How far the player pushed the decal in (+) or out (-) along its facing with In / Out, in metres; kept when the
      // decal is moved or resized (Dan [RC], Dec 13: "the in and out thing resets when moving"; absent before 0.9.2).
      public float? Sink { get; set; }
    }

    // Own types (per scheme) whose colours are the player's own, not the army-wide type's: "<scheme id>|<type id>".
    static readonly HashSet<string> OwnColourTypes = new();
    // Own types set back to the army decal's colours ("Use the army decal's colours"): "<scheme id>|<type id>".
    static readonly HashSet<string> ArmyColourTypes = new();

    internal static bool OwnColoursOf(string? schemeId, string style, string? symbol) => HasOwnColours(schemeId, style, symbol, null);

    internal static void MarkOwnColours(string? schemeId, string style)
    {
      if (!string.IsNullOrEmpty(schemeId))
      {
        OwnColourTypes.Add(schemeId + "|" + style);
        ArmyColourTypes.Remove(schemeId + "|" + style);
      }
    }

    /// <summary>An own type follows the army decal's colours again (Dan [RC], Dec 13: "how do you reset a decal to the
    /// default color").</summary>
    internal static void MarkArmyColours(string? schemeId, string style)
    {
      if (!string.IsNullOrEmpty(schemeId))
      {
        ArmyColourTypes.Add(schemeId + "|" + style);
        OwnColourTypes.Remove(schemeId + "|" + style);
      }
    }

    /// <summary>A place's own type keeps colours of its own: marked so, or (records before 0.9.1) named after its place
    /// rather than its symbol.</summary>
    static bool HasOwnColours(string? schemeId, string style, string? symbol, bool? recorded) =>
      !(!string.IsNullOrEmpty(schemeId) && ArmyColourTypes.Contains(schemeId + "|" + style))
      && ((!string.IsNullOrEmpty(schemeId) && OwnColourTypes.Contains(schemeId + "|" + style))
        || (recorded ?? (symbol == null || style != Decals.SymbolPrefix + symbol)));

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
    static string? _editingId;
    static bool _saving;

    /// <summary>A change to a unit type's decals in the scheme being edited.</summary>
    internal static void Touch(ArmyPainterSchemeData working, string archetype, string? addedTarget = null, string? addedStyle = null, string? army = null)
    {
      if (working.Pointer != _editing)
      {
        // A new working copy of the same scheme in the middle of an edit keeps the unit types changed so far: clearing
        // them left those changes off the record at the save, and they were back to the game's places on the next load.
        if (_editing != IntPtr.Zero && Touched.Count > 0 && _editingId == working.Identifier)
        {
          Plugin.Logger.LogInfo($"Decals: new working copy of '{working.Title}' ({working.Identifier}) mid-edit; the {Touched.Count} changed unit type(s) stay on the list ({string.Join(", ", Touched)})");
        }
        else
        {
          Touched.Clear();
          AddedFrom.Clear();
        }
        _editing = working.Pointer;
        _editingScheme = working;
        _editingId = working.Identifier;
      }
      if (Touched.Add(archetype))
      {
        Plugin.Logger.LogInfo($"Decals: editing the {archetype} decals of '{working.Title}' ({working.Identifier})");
      }
      if (addedTarget != null && army != null)
      {
        AddedFrom[$"{archetype}|{addedTarget}|{addedStyle}"] = army;
      }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SaveScheme))]
    static void Saving() => _saving = true;

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SaveSchemeAsync))]
    static void SavingAsync() => _saving = true;

    /// <summary>A recorded place's finish (DecalFinish), or null.</summary>
    internal static float[]? FinishOf(string schemeId, string archetype, string target, string style) =>
      All.TryGetValue(schemeId, out var units) && units.TryGetValue(archetype, out var places)
        ? places.FirstOrDefault(p => p.Target == target && p.Style == style)?.Finish
        : null;

    /// <summary>The scheme whose decal values these are (seen loading), or null.</summary>
    internal static string? SchemeIdOf(ArmyPainterSchemeDecalValues values) => SchemeOf.TryGetValue(values.Pointer, out var id) ? id : null;

    /// <summary>A scheme's record as JSON (unit -> places), for the site; null when there is none.</summary>
    internal static string? Export(string schemeId) =>
      All.TryGetValue(schemeId, out var units) && units.Count > 0 ? JsonSerializer.Serialize(units) : null;

    /// <summary>A scheme's record onto its copy (SchemeCopy). Returns the unit types copied.</summary>
    internal static int Copy(string from, string to) => Export(from) is { } json ? Import(to, json) : 0;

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
        _committed = true;
      }
      _saving = false;
      if (_editing != IntPtr.Zero)
      {
        // Saved or discarded: the next edit starts afresh, without the types added to a discarded copy.
        foreach (var k in PendingKeys(_editing))
        {
          Pending.Remove(k);
          PendingOwner.Remove(k);
        }
        if (Touched.Count > 0 && !_committed)
        {
          Plugin.Logger.LogInfo($"Decals: edit of {_editingId} ended without a save; {Touched.Count} changed unit type(s) not kept ({string.Join(", ", Touched)})");
        }
        _committed = false;
        _editing = IntPtr.Zero;
        _editingScheme = null;
        _editingId = null;
        Touched.Clear();
        AddedFrom.Clear();
      }
    }

    static bool _committed;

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

    static bool _backedUp;

    static void Write()
    {
      try
      {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        // Two ways back if a record goes wrong: the file as this game session found it, and as it was before this write.
        if (File.Exists(FilePath))
        {
          if (!_backedUp)
          {
            File.Copy(FilePath, FilePath + ".session.bak", true);
            _backedUp = true;
          }
          File.Copy(FilePath, FilePath + ".bak", true);
        }
        File.WriteAllText(FilePath, JsonSerializer.Serialize(All, new JsonSerializerOptions { WriteIndented = true }));
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Decals: couldn't write " + FilePath + ": " + e.Message);
      }
    }

    /// <summary>A unit type's places as they are now, as a record (the army base of each added place from this edit or
    /// the record before it).</summary>
    static List<Place> Snapshot(ArmyPainterSchemeDecalValues source, string archetype, Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget> list, List<Place>? before, string? schemeId = null)
    {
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
          Tiling = new[] { t.Tiling.x, t.Tiling.y },
          Finish = DecalFinish.FinishFor(archetype, t.TargetIdentifier, t.DecalStyleIdentifier,
            before?.FirstOrDefault(b => b.Target == t.TargetIdentifier && b.Style == t.DecalStyleIdentifier)?.Finish),
          Sink = Decals.SinkOf(_editingId ?? schemeId, archetype, t.TargetIdentifier, t.DecalStyleIdentifier) is var sunk && sunk != 0 ? sunk : null,
        });
        if (t.DecalStyleIdentifier.StartsWith(Decals.SymbolPrefix) && source._definedDecals is { } defined
          && defined.TryGetValue(t.DecalStyleIdentifier, out var own) && own != null)
        {
          var last = places[^1];
          last.Symbol = own.PickableDecalId;
          last.ColorMask = own.ColorOverrideMask;
          last.Colors = Decals.ColorsText(own.OverrideColors);
          last.Override = own.AdvancedOverride;
          last.OwnColors = HasOwnColours(schemeId, t.DecalStyleIdentifier, own.PickableDecalId, null);
        }
      }
      return places;
    }

    static void Commit(ArmyPainterViewModel p)
    {
      // The scheme that was edited (one of yours: its own id), else the one on show (a new scheme saved from a base keeps
      // the base's id until then). The one on show alone could be another scheme by the time the save is seen.
      var edited = _editingId != null ? p.ArmyPainterSchemeService?.GetCustomScheme(_editingId) : null;
      var shown = p.SelectedPreset?.SchemeData;
      if (edited != null && shown != null && edited.Identifier != shown.Identifier)
      {
        Plugin.Logger.LogInfo($"Decals: the save is kept for the edited '{edited.Title}' ({edited.Identifier}), not '{shown.Title}' on show");
      }
      var data = edited ?? shown;
      // Only the player's own schemes (a scheme just saved can report IsRoot, Dec 9; official ones aren't custom).
      if (data == null || data.DecalValues == null || string.IsNullOrEmpty(data.Identifier)
        || p.ArmyPainterSchemeService?.GetCustomScheme(data.Identifier) == null)
      {
        Plugin.Logger.LogInfo($"Decals: not kept for '{data?.Title}' ({data?.Identifier}): not one of your schemes");
        return;
      }
      var id = data.Identifier;
      // The edited copy has the changes; the scheme just saved may not have its units' decal data loaded yet (Dec 9).
      var source = _editingScheme is { WasCollected: false } copy && copy.DecalValues != null ? copy.DecalValues : data.DecalValues;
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
        var places = Snapshot(source, archetype, list, before, id);
        found[archetype] = places;
      }
      var editingId = _editingScheme is { WasCollected: false } ed ? ed.Identifier ?? "" : "";
      var pendingKeys = PendingKeys(_editingScheme is { WasCollected: false } ep ? ep.Pointer : _editing, editingId, id);
      if (pendingKeys.Count > 0)
      {
        var kept = new List<Place>();
        if (scheme != null && scheme.TryGetValue(ArmyTypesKey, out var before2))
        {
          kept.AddRange(before2);
        }
        foreach (var (army, style) in pendingKeys.SelectMany(k => Pending[k]))
        {
          if (!kept.Any(k => k.Army == army && k.Style == style))
          {
            kept.Add(new Place { Target = style, Style = style, Army = army, Pos = new float[3], Scale = new float[3], Rot = new float[] { 0, 0, 0, 1 } });
          }
        }
        found[ArmyTypesKey] = kept;
        foreach (var k in pendingKeys)
        {
          Pending.Remove(k);
          PendingOwner.Remove(k);
        }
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
        // Fewer decals of your own than on record: logged as a warning, so a reset shows in the log (Dan [RC], Dec 13:
        // "any way you can add more logging? so you can detect the decal restart").
        var had = scheme.TryGetValue(archetype, out var old) ? Yours(old) : 0;
        var now = Yours(places);
        var line = $"Decals: '{data.Title}' ({id}) {archetype}: {places.Count} place(s), {now} of your own (record had {had}), {places.Count(x => x.Sink != null)} pushed in/out";
        if (now < had)
        {
          Plugin.Logger.LogWarning(line + "; fewer of your own than before (removed with Reset, or reset by the game: previous file in decals.json.bak)");
        }
        else
        {
          Plugin.Logger.LogInfo(line);
        }
        scheme[archetype] = places;
      }
      DecalFinish.Committed();
      Write();
      Plugin.Logger.LogInfo($"Decals: kept {Touched.Count} unit type(s) of '{data.Title}' ({id})");
    }

    static int Yours(List<Place> places) => places.Count(x => x.Army == "free");

    // The game rebuilds a scheme's decal places from its army config when it loads archetype data or reads the scheme,
    // also on the copy being edited (Dan [RC], Dec 10: "existing decals cannot be resized or moved since they eventually
    // reset"). The places of the unit types changed in this edit are put back after it.
    static Dictionary<string, List<Place>>? Keep(ArmyPainterSchemeData scheme)
    {
      try
      {
        if (scheme.DecalValues is not { } values || !Editing(values) || Touched.Count == 0)
        {
          return null;
        }
        var kept = new Dictionary<string, List<Place>>();
        foreach (var archetype in Touched)
        {
          if (values.TryGetArchetypeDecalData(archetype, out var ad) && ad?._decalTargets?.Writable is { } list)
          {
            var id = scheme.Identifier ?? "";
            List<Place>? before = null;
            if (All.TryGetValue(id, out var units))
            {
              units.TryGetValue(archetype, out before);
            }
            kept[archetype] = Snapshot(values, archetype, list, before, id);
          }
        }
        return kept;
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: " + e.Message);
        return null;
      }
    }

    static void PutBack(ArmyPainterSchemeData scheme, Dictionary<string, List<Place>>? kept, string what)
    {
      if (kept == null || scheme.DecalValues is not { } values)
      {
        return;
      }
      try
      {
        foreach (var (archetype, places) in kept)
        {
          Lay(values, archetype, places);
        }
        Plugin.Logger.LogInfo($"Decals: the game {what} the scheme being edited; {kept.Count} changed unit type(s) put back ({string.Join(", ", kept.Keys)})");
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: " + e.Message);
      }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeData), nameof(ArmyPainterSchemeData.LoadArchetypeData))]
    static void LoadingArchetypes(ArmyPainterSchemeData __instance, out Dictionary<string, List<Place>>? __state)
    {
      using var perf = Perf.Measure(Perf.SchemeLoad);
      __state = Keep(__instance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeData), nameof(ArmyPainterSchemeData.LoadArchetypeData))]
    static void Loaded(ArmyPainterSchemeData __instance, Dictionary<string, List<Place>>? __state)
    {
      using var perf = Perf.Measure(Perf.SchemeLoad);
      Lay(__instance);
      Relay(__instance, __state, "loaded unit data into");
      PutBack(__instance, __state, "loaded unit data into");
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeData), nameof(ArmyPainterSchemeData.Deserialize))]
    static void Reading(ArmyPainterSchemeData __instance, out Dictionary<string, List<Place>>? __state)
    {
      using var perf = Perf.Measure(Perf.SchemeLoad);
      __state = Keep(__instance);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeData), nameof(ArmyPainterSchemeData.Deserialize))]
    static void Read(ArmyPainterSchemeData __instance, Dictionary<string, List<Place>>? __state)
    {
      using var perf = Perf.Measure(Perf.SchemeLoad);
      Lay(__instance);
      Relay(__instance, __state, "read");
      PutBack(__instance, __state, "read");
    }

    /// <summary>The scheme being edited, rebuilt by the game: the recorded unit types not changed in this edit are laid
    /// again (the changed ones come back with PutBack). Without this a rebuilt working copy showed the game's places for
    /// them, and a change to such a unit later saved those over the record: your decals were gone (Dec 13 reports).</summary>
    static void Relay(ArmyPainterSchemeData scheme, Dictionary<string, List<Place>>? kept, string what)
    {
      try
      {
        if (Off() || scheme.DecalValues is not { } values || !Editing(values) || string.IsNullOrEmpty(scheme.Identifier)
          || !All.TryGetValue(scheme.Identifier, out var units))
        {
          return;
        }
        var laid = new List<string>();
        foreach (var (archetype, places) in units)
        {
          if (archetype == ArmyTypesKey || (kept != null && kept.ContainsKey(archetype)))
          {
            continue;
          }
          Lay(values, archetype, places);
          laid.Add(archetype);
        }
        if (laid.Count > 0 && Logged.Add($"relay|{scheme.Pointer}|{what}"))
        {
          Plugin.Logger.LogInfo($"Decals: the game {what} '{scheme.Title}' while it's edited; {laid.Count} recorded unit type(s) laid again ({string.Join(", ", laid)})");
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: " + e.Message);
      }
    }

    // Army decal types added to a scheme (Decals.AddArmyType): kept in the record as the pseudo unit "_armytypes" (one place
    // per type: Target and Style the type, Army its army base), laid on every unit as its decals are built.
    internal const string ArmyTypesKey = "_armytypes";
    // Types added while editing, for units shown before the save.
    static readonly Dictionary<string, List<(string Army, string Style)>> Pending = new();
    // The edited copy each pending list belongs to: a new scheme keeps its base's id until it's saved (Dec 10).
    static readonly Dictionary<string, IntPtr> PendingOwner = new();

    /// <summary>The pending lists of an edited copy, whatever id it had when the types were added.</summary>
    static List<string> PendingKeys(IntPtr owner, params string[] ids) =>
      Pending.Keys.Where(k => ids.Contains(k) || (owner != IntPtr.Zero && PendingOwner.TryGetValue(k, out var o) && o == owner)).ToList();

    internal static void AddArmyType(ArmyPainterSchemeData working, string army, string style)
    {
      var id = working.Identifier ?? "";
      if (!Pending.TryGetValue(id, out var list))
      {
        Pending[id] = list = new();
      }
      if (!list.Contains((army, style)))
      {
        list.Add((army, style));
      }
      PendingOwner[id] = working.Pointer;
      _editingScheme = working;
    }

    /// <summary>An added army decal type out of the scheme again (undo): its places off every unit, its type undefined.</summary>
    internal static void RemoveArmyType(ArmyPainterSchemeData working, string style)
    {
      if (Pending.TryGetValue(working.Identifier ?? "", out var list))
      {
        list.RemoveAll(p => p.Style == style);
      }
      if (working.DecalValues is not { } values)
      {
        return;
      }
      if (values._archetypeDecalTargets is { } units)
      {
        foreach (var kv in units)
        {
          if (kv.Value?._decalTargets?.Writable is not { } places)
          {
            continue;
          }
          for (var i = places.Count - 1; i >= 0; i--)
          {
            if (places[i]?.DecalStyleIdentifier == style)
            {
              places.RemoveAt(i);
            }
          }
        }
      }
      values._definedDecals?.Remove(style);
    }

    /// <summary>The army type's places for one unit (the game's own setup of the army base's places), the missing ones
    /// added. Returns how many were added.</summary>
    internal static int LayArmyType(ArmyPainterSchemeDecalValues values, string archetype, string army, string style, Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget> list)
    {
      var added = 0;
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<ArmyPainterRootSchemeData>()))
      {
        var root = o.Cast<ArmyPainterRootSchemeData>();
        if (root.name != army)
        {
          continue;
        }
        var configs = root.Configs;
        for (var i = 0; configs != null && i < configs.Count; i++)
        {
          if (configs[i]?.Archetype?.Identifier != archetype)
          {
            continue;
          }
          var targets = configs[i].BasicModeSetup?.DecalTargets;
          for (var j = 0; targets != null && j < targets.Count; j++)
          {
            var t = targets[j];
            if (t == null || t.DecalStyle != style)
            {
              continue;
            }
            var present = false;
            for (var k = 0; k < list.Count && !present; k++)
            {
              present = list[k].TargetIdentifier == t.TargetIdentifier && list[k].DecalStyleIdentifier == style;
            }
            if (!present && Decals.MakePlace(values, army, archetype, t.TargetIdentifier, style) is { } made)
            {
              list.Add(made);
              added++;
            }
          }
        }
      }
      return added;
    }

    static IEnumerable<(string Army, string Style)> ArmyTypesOf(string schemeId)
    {
      if (All.TryGetValue(schemeId, out var units) && units.TryGetValue(ArmyTypesKey, out var places))
      {
        foreach (var p in places)
        {
          yield return (p.Army, p.Style);
        }
      }
      if (Pending.TryGetValue(schemeId, out var pending))
      {
        foreach (var p in pending)
        {
          yield return p;
        }
      }
    }

    static void LayArmyTypes(ArmyPainterSchemeDecalValues values, string schemeId, string archetype)
    {
      var types = ArmyTypesOf(schemeId).Distinct().ToList();
      if (types.Count == 0 || !values.TryGetArchetypeDecalData(archetype, out var data) || data?._decalTargets?.Writable is not { } list)
      {
        return;
      }
      foreach (var (army, style) in types)
      {
        if (values._definedDecals?.ContainsKey(style) != true)
        {
          // The scheme loaded without the type: defined again from the army base.
          foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<ArmyPainterRootSchemeData>()))
          {
            var root = o.Cast<ArmyPainterRootSchemeData>();
            for (var i = 0; root.name == army && root.DecalTypes != null && i < root.DecalTypes.Count; i++)
            {
              if (root.DecalTypes[i]?.Identifier == style && values.GetOrCreateDecalDefinition(root.DecalTypes[i]) is { } s)
              {
                s.AllowEdit = true;
              }
            }
          }
        }
        LayArmyType(values, archetype, army, style, list);
      }
    }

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

    // Every decal of the army in the Painter's own grid (Discord, Dec 10: the Black Templars' cross on a knee of any
    // scheme; Andreas: "use any decal of the faction for any scheme ... regardless of the base template"). The grid of a
    // decal slot lists only what the scheme's base allows; the missing ones of the faction (the icons or images the slot
    // takes) are added as tiles like the game's own, with the same click action and material.
    internal static int AddedTiles;

    [HarmonyPostfix, HarmonyPatch(typeof(AdvancedDecalModule), nameof(AdvancedDecalModule.PopulatePickableDecals))]
    static void PickablesPopulated(AdvancedDecalModule __instance, AdvancedDecalSlot __0)
    {
      try
      {
        var slots = __instance.PickableDecals?.Slots;
        var w = __instance._workingScheme;
        var svc = Painter?.ArmyPainterSchemeService;
        if (slots == null || w == null || svc == null)
        {
          return;
        }
        DecalTextureInteractable? template = null;
        var have = new HashSet<string>();
        for (var i = 0; i < slots.Count; i++)
        {
          var tile = slots[i]?.TryCast<DecalTextureInteractable>();
          if (tile?.DecalDefinition is { } d)
          {
            template ??= tile;
            have.Add(d.Identifier ?? "");
          }
        }
        if (template == null)
        {
          return;
        }
        var allowed = __0?.DecalStyle?.AllowedIconType;
        var added = 0;
        foreach (var type in new[] { DecalIconType.Icons, DecalIconType.Images })
        {
          if (allowed is { } a && a != type && a != (DecalIconType.Icons | DecalIconType.Images))
          {
            continue;
          }
          var list = new Il2CppSystem.Collections.Generic.List<ArmyPainterPickableDecalDefinition>();
          svc.GetPreDefinedDecals(w.Faction, type, list);
          for (var i = 0; i < list.Count; i++)
          {
            var d = list[i];
            if (d == null || string.IsNullOrEmpty(d.Identifier) || !have.Add(d.Identifier))
            {
              continue;
            }
            slots.Add(new DecalTextureInteractable(template._onClickAction, d, template._originalMaterial, __instance._rootSchemeData?.RootSchemeIdentifier ?? ""));
            added++;
          }
        }
        AddedTiles = added;
        if (added > 0 && Logged.Add("tiles " + w.Faction + allowed))
        {
          Plugin.Logger.LogInfo($"Decals: {added} more of the army's decals in the Painter's grid (it had {have.Count - added})");
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: grid: " + e.Message);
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
    static void ColoursSaved(ArmyPainterAdvancedDecalProperties __instance)
    {
      var style = __instance._selectedSlot?.DecalStyle;
      EditedInPainter(style);
      try
      {
        var w = Painter?._workingScheme;
        if (style?.Identifier is not { } key || w?.DecalValues is not { } values)
        {
          return;
        }
        if (key.StartsWith(Decals.SymbolPrefix))
        {
          // Colours set in the decal's own slot: they are its own from now on.
          MarkOwnColours(w.Identifier, key);
          return;
        }
        var n = Decals.FollowArmyColours(values, null);
        if (n > 0)
        {
          Painter?.SetPreviewDirty();
          if (Scene?._archetype?.Identifier is { Length: > 0 } archetype)
          {
            Touch(w, archetype);
          }
          Plugin.Logger.LogInfo($"Decals: {n} placed decal type(s) took the army decal's new colours");
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: " + e.Message);
      }
    }

    // A scheme saved by 0.7.1 with a symbol of its own holds copies of the army-wide type that kept its identifier: the
    // game found "ChapterIcon" twice and stopped reading the scheme's decals (Dec 10). Each copy gets its own identifier
    // back as it's read, before the game files it.
    static ArmyPainterSchemeDecalValues? _reading;

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeDecalValues), nameof(ArmyPainterSchemeDecalValues.DeSerialize))]
    static void ReadingDecals(ArmyPainterSchemeDecalValues __instance)
    {
      using var perf = Perf.Measure(Perf.SchemeLoad);
      _reading = __instance;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeDecalValues), nameof(ArmyPainterSchemeDecalValues.DeSerialize))]
    static void ReadDecals()
    {
      using var perf = Perf.Measure(Perf.SchemeLoad);
      _reading = null;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(SerializedBaseDecalStyle), nameof(SerializedBaseDecalStyle.DeSerialize))]
    static void ReadStyle(SerializedBaseDecalStyle __instance)
    {
      using var perf = Perf.Measure(Perf.SchemeLoad);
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

    // Multiplayer (Andreas, Dec 12: rumours of bans for custom decals in multiplayer): the mod's decal changes never reach
    // other players or multiplayer battles. A scheme the game packs for the lobby is packed again without them (Packed);
    // schemes unpacked from the lobby or for a multiplayer battle get none laid (_foreign); a multiplayer battle builds
    // its units' decals without them (Building, DecalFinish.Built).
    static int _foreign;
    static bool _packing;
    static bool _toldMultiplayer;

    /// <summary>No decal changes now: a multiplayer battle, or a scheme being packed or unpacked for other players.</summary>
    internal static bool Off()
    {
      if (_foreign > 0 || _packing)
      {
        return true;
      }
      if (!SchemeExtras.BattleHook.Multiplayer)
      {
        return false;
      }
      if (!_toldMultiplayer)
      {
        _toldMultiplayer = true;
        Plugin.Logger.LogInfo("Decals: multiplayer battle, the mod's decal changes are off");
      }
      return true;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.TryGetMultiplayerBattleScheme))]
    static void UnpackingBattle()
    {
      using var perf = Perf.Measure(Perf.SchemePack);
      _foreign++;
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.TryGetMultiplayerBattleScheme))]
    static void UnpackedBattle() => _foreign = Math.Max(0, _foreign - 1);

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.TryGetCompressedLobbyScheme))]
    static void UnpackingLobby()
    {
      using var perf = Perf.Measure(Perf.SchemePack);
      _foreign++;
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.TryGetCompressedLobbyScheme))]
    static void UnpackedLobby() => _foreign = Math.Max(0, _foreign - 1);

    /// <summary>A scheme packed for other players (lobby, multiplayer): unpacked without the mod's places and packed again.</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.GetCompressedSchemeAsBytes))]
    static void Packed(ArmyPainterSchemeService __instance, ArmyPainterSchemeData scheme, ref Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> __result)
    {
      using var perf = Perf.Measure(Perf.SchemePack);
      if (_packing || __result == null || scheme?.Identifier is not { } id || !All.ContainsKey(id))
      {
        return;
      }
      _packing = true;
      try
      {
        var clean = __instance.GetDecompressedArmyPainterScheme(__result);
        if (clean?.DecalValues is not { } values)
        {
          return;
        }
        // The game's places from the army base, as when a scheme loads (unpacking keeps moved places: Dec 12 test).
        var roots = __instance._rootSchemesConfig?.RootSchemeObjects;
        for (var i = 0; roots != null && i < roots.Count; i++)
        {
          if (roots[i]?.RootSchemeIdentifier == clean.BasedOnScheme)
          {
            clean.LoadArchetypeData(roots[i]);
            break;
          }
        }
        var removed = clean.DecalValues is { } now ? Unown(now) : 0;
        var again = __instance.GetCompressedSchemeAsBytes(clean);
        if (again != null)
        {
          __result = again;
          if (Logged.Add("packed|" + id))
          {
            Plugin.Logger.LogInfo($"Decals: '{scheme.Title}' packed for other players without the mod's decal changes ({removed} own symbol place(s) left out)");
          }
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: packing " + e.Message);
      }
      finally
      {
        _packing = false;
      }
    }

    /// <summary>Dev: what the game packs for other players. The scheme's first place is moved 5 m up in memory, packed as the
    /// game packs it (raw) and with the mod's repacking (a stand-in record for the scheme, in memory only), unpacked, and
    /// put back.</summary>
    internal static string PackTest(string id)
    {
      var svc = Assets.Code.ArmyPainter.IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();
      var scheme = svc?.GetCustomScheme(id);
      if (svc == null || scheme?.DecalValues?._archetypeDecalTargets is not { } byUnit)
      {
        return "no scheme " + id;
      }
      string? archetype = null;
      ArmyPainterSerializedDecalTarget? first = null;
      foreach (var entry in byUnit)
      {
        if (entry.Value?._decalTargets?.Writable is { Count: > 0 } list)
        {
          archetype = entry.Key;
          first = list[0];
          break;
        }
      }
      if (archetype == null || first == null)
      {
        return "no decal places in " + id;
      }
      string FirstOf(ArmyPainterSchemeData s) =>
        s.DecalValues.TryGetArchetypeDecalData(archetype, out var ad) && ad?._decalTargets?.Writable is { Count: > 0 } l
          ? $"{l.Count} places, first {l[0].TargetIdentifier} at {l[0].Position}" : "none";
      var lines = new List<string> { $"'{scheme.Title}' (based on {scheme.BasedOnScheme}) {archetype}: here {FirstOf(scheme)}" };
      var was = first.Position;
      var hadRecord = All.ContainsKey(id);
      try
      {
        // Unchanged: the mod's pack should be the game's.
        _packing = true;
        var rawSame = svc.GetCompressedSchemeAsBase64(scheme);
        _packing = false;
        All.TryAdd(id, new Dictionary<string, List<Place>>());
        var modSame = svc.GetCompressedSchemeAsBase64(scheme);
        if (!hadRecord)
        {
          All.Remove(id);
        }
        lines.Add($"unchanged scheme: raw {rawSame.Length} chars, mod {modSame.Length} chars, identical {rawSame == modSame}");
        first.Position = was + new Vector3(0, 5, 0);
        lines.Add($"moved in memory: {FirstOf(scheme)}");
        _packing = true;
        var raw = svc.GetCompressedSchemeAsBase64(scheme);
        lines.Add($"raw pack, unpacked: {FirstOf(svc.GetDecompressedArmyPainterScheme(raw))}");
        _packing = false;
        if (!hadRecord)
        {
          All[id] = new Dictionary<string, List<Place>>();
        }
        var mod = svc.GetCompressedSchemeAsBase64(scheme);
        _packing = true;
        lines.Add($"mod pack, unpacked: {FirstOf(svc.GetDecompressedArmyPainterScheme(mod))}");
      }
      finally
      {
        _packing = false;
        if (!hadRecord)
        {
          All.Remove(id);
        }
        first.Position = was;
      }
      lines.Add($"put back: {FirstOf(scheme)}");
      return string.Join("\n", lines);
    }

    /// <summary>The mod's own symbol places and styles out of decal values. Returns the places removed.</summary>
    static int Unown(ArmyPainterSchemeDecalValues values)
    {
      var removed = 0;
      if (values._archetypeDecalTargets is { } byUnit)
      {
        foreach (var entry in byUnit)
        {
          if (entry.Value?._decalTargets?.Writable is not { } list)
          {
            continue;
          }
          for (var i = list.Count - 1; i >= 0; i--)
          {
            if (list[i]?.DecalStyleIdentifier?.StartsWith(Decals.SymbolPrefix) == true)
            {
              list.RemoveAt(i);
              removed++;
            }
          }
        }
      }
      if (values._definedDecals is { } defined)
      {
        var own = new List<string>();
        foreach (var entry in defined)
        {
          if (entry.Key?.StartsWith(Decals.SymbolPrefix) == true)
          {
            own.Add(entry.Key);
          }
        }
        foreach (var key in own)
        {
          defined.Remove(key);
        }
      }
      return removed;
    }

    /// <summary>Every recorded unit type of a scheme laid over it.</summary>
    static void Lay(ArmyPainterSchemeData scheme)
    {
      try
      {
        if (Off())
        {
          return;
        }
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
        if (Logged.Add("lay|" + id))
        {
          Plugin.Logger.LogInfo($"Decals: record of '{scheme.Title}' ({id}) laid: {units.Count(u => u.Key != ArmyTypesKey)} unit type(s), {units.Where(u => u.Key != ArmyTypesKey).Sum(u => Yours(u.Value))} decal(s) of your own");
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
      using var perf = Perf.Measure(Perf.DecalModifiers);
      try
      {
        if (Editing(__instance))
        {
          if (Painter?._workingScheme?.Identifier is { } editing && Pending.ContainsKey(editing))
          {
            LayArmyTypes(__instance, editing, archetype);
          }
          return;
        }
        if (All.Count == 0 || Off())
        {
          return;
        }
        // The Painter's working copy carries its scheme's id without having been seen loading.
        if (!SchemeOf.TryGetValue(__instance.Pointer, out var id) && Painter?._workingScheme is { } w && w.DecalValues?.Pointer == __instance.Pointer)
        {
          id = w.Identifier;
        }
        if (id == null || !All.TryGetValue(id, out var units))
        {
          return;
        }
        if (!units.TryGetValue(archetype, out var places))
        {
          LayArmyTypes(__instance, id, archetype);
          return;
        }
        Lay(__instance, archetype, places);
        LayArmyTypes(__instance, id, archetype);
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
            var schemeId = SchemeIdOf(values);
            if (HasOwnColours(schemeId, p.Style, symbol, p.OwnColors))
            {
              MarkOwnColours(schemeId, p.Style);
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
            else
            {
              // A different symbol on the army's decal: its colours are the army-wide type's (Andreas, Dec 13: players
              // expect a decal colour change to reach the decals they placed too).
              Decals.FollowArmyColours(values, style);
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
        // Places of yours as deep as the game's (0.7.1 made them shallow; hidden ones stay at zero). Records with Tiling
        // (0.8.0 on) keep their depth: it's fitted to the surface (DecalPlace.FitDepth).
        t.Scale = p.Army == "free" && size.x > 0 && p.Tiling == null ? new Vector3(size.x, size.y, Decals.Depth(size)) : size;
        t.Rotation = new Quaternion(p.Rot[0], p.Rot[1], p.Rot[2], p.Rot[3]);
        t.BendX = p.BendX;
        t.BendY = p.BendY;
        if (p.Tiling is { Length: 2 } tiling)
        {
          t.Tiling = new Vector2(tiling[0], tiling[1]);
        }
        if (p.Stencil != null)
        {
          t.CustomStencilPattern = p.Stencil;
        }
        if (p.Body is { } body && p.Material is { } material)
        {
          t.BodyPartMask = (MaskFlag32)body;
          t.MaterialTypeMask = (MaskFlag32)material;
        }
        Decals.SetSink(SchemeIdOf(values), archetype, p.Target, p.Style, p.Sink ?? 0);
      }
    }
  }
}
