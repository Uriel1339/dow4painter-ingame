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
      // Opacity of the decal's four colours (R G B A = colours 1 to 4), 0 (hidden) to 1 (DecalFinish see-through; absent:
      // solid; absent before 0.14.0, site 0.71.5).
      public float[]? Opacity { get; set; }
      // The place's own type keeps colours of its own (Own colours, or its slot's colours edited in the Painter); false:
      // it follows the army-wide type's colours (absent before 0.9.1: own when the type is named after the place).
      public bool? OwnColors { get; set; }
      // How far the player pushed the decal in (+) or out (-) along its facing with In / Out, in metres; kept when the
      // decal is moved or resized (Dan [RC], Dec 13: "the in and out thing resets when moving"; absent before 0.9.2).
      public float? Sink { get; set; }

      internal Place Clone() => (Place)MemberwiseClone();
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

    /// <summary>A scheme's colour marks (own / army decal's colours), as copies: EditWatch keeps them when an edit opens.</summary>
    internal static (List<string> Own, List<string> Army) MarksOf(string schemeId) =>
      (OwnColourTypes.Where(k => k.StartsWith(schemeId + "|", StringComparison.Ordinal)).ToList(),
       ArmyColourTypes.Where(k => k.StartsWith(schemeId + "|", StringComparison.Ordinal)).ToList());

    /// <summary>A discarded edit: the scheme's colour marks as they were when it opened.</summary>
    internal static void PutMarksBack(string schemeId, (List<string> Own, List<string> Army) kept)
    {
      OwnColourTypes.RemoveWhere(k => k.StartsWith(schemeId + "|", StringComparison.Ordinal));
      ArmyColourTypes.RemoveWhere(k => k.StartsWith(schemeId + "|", StringComparison.Ordinal));
      OwnColourTypes.UnionWith(kept.Own);
      ArmyColourTypes.UnionWith(kept.Army);
    }

    /// <summary>A scheme's record as JSON (null when it has none): EditWatch keeps it when an edit opens.</summary>
    internal static string? RecordOf(string schemeId) => All.TryGetValue(schemeId, out var units) ? JsonSerializer.Serialize(units) : null;

    /// <summary>A discarded edit: the scheme's record as it was when the edit opened, if something changed it since (the
    /// record is written at a Save, so normally nothing did). True when it was put back.</summary>
    internal static bool PutRecordBack(string schemeId, string? kept)
    {
      if (RecordOf(schemeId) == kept)
      {
        return false;
      }
      var units = kept == null ? null : JsonSerializer.Deserialize<Dictionary<string, List<Place>>>(kept);
      if (units == null || units.Count == 0)
      {
        All.Remove(schemeId);
      }
      else
      {
        All[schemeId] = units;
      }
      Write();
      if (units != null && Painter?.ArmyPainterSchemeService?.GetCustomScheme(schemeId) is { } scheme)
      {
        Lay(scheme);
      }
      return true;
    }

    /// <summary>A copy of an own type (unlinked, mirrored, copied to other units) keeps or follows the army decal's
    /// colours as the original does, marked so (its new name says nothing about it).</summary>
    internal static void CopyColourMark(string? schemeId, string from, string to, string? symbol)
    {
      if (HasOwnColours(schemeId, from, symbol, null))
      {
        MarkOwnColours(schemeId, to);
      }
      else
      {
        MarkArmyColours(schemeId, to);
      }
    }

    /// <summary>A decal type the scheme's record names (taken, for a new own type's id).</summary>
    internal static bool Recorded(string? schemeId, string style) =>
      !string.IsNullOrEmpty(schemeId) && All.TryGetValue(schemeId, out var units) && units.Values.Any(list => list.Any(p => p.Style == style));

    /// <summary>A place's type changed (unlinked from a type it shared): what the mod keeps per place and type moves with
    /// it (In / Out, finish, the army base of an added place).</summary>
    internal static void Restyled(ArmyPainterSchemeData? working, string archetype, string target, string from, string to)
    {
      var id = working?.Identifier;
      if (working != null)
      {
        Touch(working, archetype);
      }
      Decals.SetSink(id, archetype, target, to, Decals.SinkOf(id, archetype, target, from));
      DecalFinish.CopyTo(archetype, target, from, archetype, target, to);
      if (AddedFrom.TryGetValue($"{archetype}|{target}|{from}", out var army))
      {
        AddedFrom[$"{archetype}|{target}|{to}"] = army;
      }
      else if (id != null && All.TryGetValue(id, out var units) && units.TryGetValue(archetype, out var places)
        && places.FirstOrDefault(p => p.Target == target && p.Style == from) is { Army: { Length: > 0 } was } && was != "free")
      {
        AddedFrom[$"{archetype}|{target}|{to}"] = was;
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
      var dir = SchemesDir;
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

    // Every unit type of the edited copy as the player pressed Save (SnapshotAll). The game then writes the scheme, reads
    // it back and builds its decals; the record laid over it then (the one from before this edit) put the old places back
    // before the save was seen (0.9.5 test, Dec 14: a moved decal was saved where it had been). So the record is held back
    // from that scheme until the save is on record (HeldBack), and laid again after it (ReLay).
    static Dictionary<string, List<Place>>? _atSave;
    static string? _atSaveId;
    static long _atSaveAt;

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SaveScheme))]
    static void Saving(ArmyPainterViewModel __instance) => Capture(__instance);

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.SaveSchemeAsync))]
    static void SavingAsync(ArmyPainterViewModel __instance) => Capture(__instance);

    static void Capture(ArmyPainterViewModel p)
    {
      _saving = true;
      try
      {
        var working = p._workingScheme ?? (_editingScheme is { WasCollected: false } ed ? ed : null);
        if (working?.DecalValues is not { } values || string.IsNullOrEmpty(working.Identifier))
        {
          return;
        }
        _atSave = SnapshotAll(values, working.Identifier);
        _atSaveId = working.Identifier;
        _atSaveAt = Environment.TickCount64;
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: " + e.Message);
      }
    }

    // A save of this scheme under way (at most 15 s): its record from before the save stays off it.
    static bool HeldBack(string? id) => id != null && id == _atSaveId && Environment.TickCount64 - _atSaveAt < 15000;

    /// <summary>Every unit type of a scheme's decal values as a record, unit type by unit type.</summary>
    static Dictionary<string, List<Place>> SnapshotAll(ArmyPainterSchemeDecalValues values, string id)
    {
      All.TryGetValue(id, out var scheme);
      var all = new Dictionary<string, List<Place>>();
      if (values._archetypeDecalTargets is { } byUnit)
      {
        foreach (var entry in byUnit)
        {
          if (!string.IsNullOrEmpty(entry.Key) && entry.Value?._decalTargets?.Writable is { } list)
          {
            List<Place>? before = null;
            scheme?.TryGetValue(entry.Key, out before);
            all[entry.Key] = Snapshot(values, entry.Key, list, before, id);
          }
        }
      }
      foreach (var archetype in Touched)
      {
        if (!all.ContainsKey(archetype) && values.TryGetArchetypeDecalData(archetype, out var ad) && ad?._decalTargets?.Writable is { } list)
        {
          List<Place>? before = null;
          scheme?.TryGetValue(archetype, out before);
          all[archetype] = Snapshot(values, archetype, list, before, id);
        }
      }
      return all;
    }

    /// <summary>After a save: the record as it is now laid on the saved scheme and on the Painter's copy of it.</summary>
    static void ReLay(ArmyPainterViewModel p, ArmyPainterSchemeData? saved, string? held)
    {
      var laid = false;
      var logged = new HashSet<string>();
      var heldScheme = held != null ? p.ArmyPainterSchemeService?.GetCustomScheme(held) : null;
      foreach (var s in new[] { saved, heldScheme, p._workingScheme })
      {
        if (s?.Identifier is { } id && (id == saved?.Identifier || id == held) && All.ContainsKey(id))
        {
          // Logged once per save.
          if (logged.Add(id))
          {
            Logged.Remove("lay|" + id);
          }
          Lay(s);
          laid = true;
        }
      }
      if (laid)
      {
        p.SetPreviewDirty();
      }
    }

    /// <summary>A recorded place's finish (DecalFinish), or null.</summary>
    internal static float[]? FinishOf(string schemeId, string archetype, string target, string style) =>
      All.TryGetValue(schemeId, out var units) && units.TryGetValue(archetype, out var places)
        ? places.FirstOrDefault(p => p.Target == target && p.Style == style)?.Finish
        : null;

    /// <summary>A recorded place's opacity per colour (DecalFinish see-through), or null for solid.</summary>
    internal static float[]? OpacityOf(string schemeId, string archetype, string target, string style) =>
      All.TryGetValue(schemeId, out var units) && units.TryGetValue(archetype, out var places)
        ? places.FirstOrDefault(p => p.Target == target && p.Style == style)?.Opacity
        : null;

    /// <summary>The scheme whose decal values these are (seen loading), or null.</summary>
    internal static string? SchemeIdOf(ArmyPainterSchemeDecalValues values) => SchemeOf.TryGetValue(values.Pointer, out var id) ? id : null;

    /// <summary>A scheme's record as JSON (unit -> places), for the site; null when there is none.</summary>
    internal static string? Export(string schemeId) =>
      All.TryGetValue(schemeId, out var units) && units.Count > 0 ? JsonSerializer.Serialize(units, Compact) : null;

    // Fields a place doesn't have are left out: smaller uploads, and the site's check sees only the fields that are set.
    static readonly JsonSerializerOptions Compact = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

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
      if (p == null)
      {
        return;
      }
      DropGone(p);
      if (p.InEditMode)
      {
        return;
      }
      // Every save, with or without decal edits in the Studio: the whole scheme's decals are checked against the record.
      if (_saving)
      {
        var saved = Commit(p);
        _committed = true;
        var held = _atSaveId;
        _atSave = null;
        _atSaveId = null;
        ReLay(p, saved, held);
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

    // Schemes the game took off its list of your schemes, and when (Environment.TickCount64). Every save does that: the
    // game's save task writes the file, takes the scheme off the list (RemoveCustomScheme) and puts it straight back
    // (GameAssembly, Dec 14). From 0.7.0 to 0.9.4 the mod took that for a delete and dropped the scheme's record at each
    // save; only the unit types changed in that edit went back on, so the others were reset at the next load (Dan [RC],
    // Dec 14 log: "record of deleted scheme ... removed", then "kept 2 unit type(s)" of 11). A record now goes only when
    // its scheme stays gone: off the list a second later and without its save file.
    static readonly Dictionary<string, long> Gone = new();
    // Schemes the game was asked to delete, and when: checked until they're gone (off the list and without a save file),
    // for at most 2 minutes (the game's confirmation dialog comes first). In the 0.9.5 test (Dec 14) the patches on the
    // service's DeleteScheme and RemoveCustomScheme didn't fire for a delete from the Painter (the game's own code calls
    // them directly), so the delete is caught where it starts: the Painter's Delete, the scheme list's delete steps.
    static readonly Dictionary<string, long> Deleting = new();

    /// <summary>A delete asked for or done: the record goes once the scheme is gone (DropGone).</summary>
    static void Deleted(string? identifier, string where)
    {
      if (string.IsNullOrEmpty(identifier) || !All.ContainsKey(identifier))
      {
        return;
      }
      lock (Gone)
      {
        Deleting[identifier] = Environment.TickCount64;
      }
      if (Logged.Add("delete|" + where))
      {
        Plugin.Logger.LogInfo($"Decals: delete of {identifier} seen ({where}); its record goes once the scheme is gone");
      }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.DeleteScheme))]
    static void ServiceDelete(string identifier) => Deleted(identifier, "service");

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeManagerViewModel), nameof(ArmyPainterSchemeManagerViewModel.DeleteScheme))]
    static void ListDelete(string __0) => Deleted(__0, "scheme list");

    // The two below read the game's scheme view models, and only while the Painter is open (a delete is a click
    // there). Loading a battle, the game clears its scheme list through ArmyPainterSchemesCollection.DeleteThisScheme
    // with view models whose scheme data pointer is already invalid: reading it was an access violation in .NET code,
    // which ends the game (0.9.5-0.10.0: campaign and multiplayer battles crashed at the start; GreyMagno and Andreas,
    // Dec 14; the runtime's last words named CollectionDelete -> get__schemeData -> il2cpp_object_get_class).
    // No hook on DeleteThisScheme any more (Dec 23): its native code is shared with UIElements.BaseListViewController.
    // RaiseItemsAdded and ParticleEffectPoolVFX.<CreateNewInstanceHandler>b__19_0 (GameAssembly 0x644dc0, a bare
    // delegate call), so the prefix also ran for list adds and pooled effects with other objects as its argument, the
    // same junk read. Deletes are caught by ListDelete (the only hook the logs ever saw catch one) and the two below.
    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeManagerViewModel), nameof(ArmyPainterSchemeManagerViewModel.OnDeleteScheme))]
    static void TileDelete(Assets.Code.UI.com.kingart.dow.ui.ArmyPainter.ArmyPainterSchemeViewModel __0)
    {
      if (Driver.PainterOpen)
      {
        Deleted(__0?._schemeData?.Identifier, "scheme tile");
      }
    }

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.DeleteCurrentScheme))]
    static void PainterDelete(ArmyPainterViewModel __instance)
    {
      if (Driver.PainterOpen)
      {
        Deleted(__instance?.SelectedPreset?.SchemeData?.Identifier, "Painter");
      }
    }

    /// <summary>A scheme off the game's list: a save (back a moment later) or a delete; checked a second later.</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.RemoveCustomScheme))]
    static void Removed(ArmyPainterSchemeData scheme)
    {
      var id = scheme?.Identifier;
      if (string.IsNullOrEmpty(id) || !All.ContainsKey(id))
      {
        return;
      }
      lock (Gone)
      {
        Gone[id] = Environment.TickCount64;
      }
    }

    /// <summary>The records of schemes taken off the list a second ago and still gone: dropped. A scheme back on the
    /// list (a save) or with its save file keeps its record.</summary>
    static void DropGone(ArmyPainterViewModel p)
    {
      List<string> due;
      List<(string Id, long Since)> deleting;
      var now = Environment.TickCount64;
      lock (Gone)
      {
        if (Gone.Count == 0 && Deleting.Count == 0)
        {
          return;
        }
        due = Gone.Where(g => now - g.Value >= 1000).Select(g => g.Key).ToList();
        foreach (var id in due)
        {
          Gone.Remove(id);
        }
        deleting = Deleting.Select(d => (d.Key, d.Value)).ToList();
      }
      bool There(string id) => p.ArmyPainterSchemeService?.GetCustomScheme(id) != null || SchemeFileExists(id);
      foreach (var id in due)
      {
        if (deleting.Any(d => d.Id == id))
        {
          continue;
        }
        if (There(id))
        {
          if (Logged.Add("resaved|" + id))
          {
            Plugin.Logger.LogInfo($"Decals: {id} saved (the game took it off its list and back); its record stays");
          }
          continue;
        }
        Drop(id);
      }
      foreach (var (id, since) in deleting)
      {
        if (!There(id))
        {
          lock (Gone)
          {
            Deleting.Remove(id);
          }
          Drop(id);
        }
        else if (now - since > 120000)
        {
          lock (Gone)
          {
            Deleting.Remove(id);
          }
          Plugin.Logger.LogInfo($"Decals: {id} still there 2 minutes after its delete was asked for (not confirmed?); its record stays (dropped at the next start if its file is gone)");
        }
      }
    }

    /// <summary>Neither on the game's list nor saved on disk: deleted (or never saved). EditWatch asks before it puts
    /// an unsaved edit back.</summary>
    internal static bool SchemeGone(string id) =>
      Painter?.ArmyPainterSchemeService?.GetCustomScheme(id) == null && !SchemeFileExists(id);

    /// <summary>A scheme deleted while it was being edited: its record goes now (it may be gone already).</summary>
    internal static void DropDeleted(string id)
    {
      lock (Gone)
      {
        Gone.Remove(id);
        Deleting.Remove(id);
      }
      Drop(id);
    }

    static void Drop(string id)
    {
      if (All.Remove(id))
      {
        Write();
        Plugin.Logger.LogInfo($"Decals: record of deleted scheme {id} removed");
      }
    }

    static string SchemesDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DawnOfWar4", "Schemes");

    internal static bool SchemeFileExists(string id) => File.Exists(Path.Combine(SchemesDir, id + ".scheme"));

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
          Opacity = DecalFinish.OpacityFor(archetype, t.TargetIdentifier, t.DecalStyleIdentifier,
            before?.FirstOrDefault(b => b.Target == t.TargetIdentifier && b.Style == t.DecalStyleIdentifier)?.Opacity),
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

    static ArmyPainterSchemeData? Commit(ArmyPainterViewModel p)
    {
      // The scheme that was edited (one of yours: its own id), else the one on show (a new scheme saved from a base keeps
      // the base's id until then). The one on show alone could be another scheme by the time the save is seen.
      var edited = _editingId != null ? p.ArmyPainterSchemeService?.GetCustomScheme(_editingId) : null;
      var shown = p.SelectedPreset?.SchemeData;
      // An advanced scheme made from a basic one: the save made a new scheme, so the record is the new one's (it starts
      // as a copy of the old one's, which stays as it was).
      if (edited != null && EditWatch.CopyOf(_editingId) is { } copyId && p.ArmyPainterSchemeService?.GetCustomScheme(copyId) is { } made)
      {
        if (RecordOf(_editingId!) is { } before0 && !All.ContainsKey(copyId))
        {
          All[copyId] = JsonSerializer.Deserialize<Dictionary<string, List<Place>>>(before0)!;
        }
        Plugin.Logger.LogInfo($"Decals: {_editingId} was saved as the new scheme {copyId}: its decals are kept there");
        edited = made;
      }
      if (edited != null && shown != null && edited.Identifier != shown.Identifier)
      {
        Plugin.Logger.LogInfo($"Decals: the save is kept for the edited '{edited.Title}' ({edited.Identifier}), not '{shown.Title}' on show");
      }
      var data = edited ?? shown;
      // Only the player's own schemes (a scheme just saved can report IsRoot, Dec 9; official ones aren't custom).
      if (data == null || data.DecalValues == null || string.IsNullOrEmpty(data.Identifier)
        || p.ArmyPainterSchemeService?.GetCustomScheme(data.Identifier) == null)
      {
        if (Touched.Count > 0)
        {
          Plugin.Logger.LogInfo($"Decals: not kept for '{data?.Title}' ({data?.Identifier}): not one of your schemes");
        }
        return null;
      }
      var id = data.Identifier;
      // The edited copy has the changes; the scheme just saved may not have its units' decal data loaded yet (Dec 9).
      var source = _editingScheme is { WasCollected: false } copy && copy.DecalValues != null ? copy.DecalValues : data.DecalValues;
      var found = new Dictionary<string, List<Place>>();
      All.TryGetValue(id, out var scheme);
      // The scheme as it was when Save was pressed; read now, it can already hold the record from before the save.
      var snaps = _atSave ?? SnapshotAll(source, id);
      foreach (var archetype in Touched)
      {
        if (snaps.TryGetValue(archetype, out var places))
        {
          found[archetype] = places;
        }
      }
      // Every other unit type the scheme has decals for goes on record too (Andreas, Dec 14: "update ALL metadata when
      // 'save scheme' is clicked locally"), unit type by unit type and only when it changed. Their places stay as
      // recorded: only an edit in the Studio moves or removes a place (Touch), so a recorded place the scheme lacks or
      // has elsewhere was reset by the game; it's kept, logged as a warning and laid again after the save. Colours,
      // symbols and finish follow the scheme. A unit type with decals of yours and no record yet gets one.
      var drift = new List<string>();
      foreach (var (archetype, now) in snaps)
      {
        if (archetype == ArmyTypesKey || Touched.Contains(archetype))
        {
          continue;
        }
        List<Place>? before = null;
        scheme?.TryGetValue(archetype, out before);
        if (before == null)
        {
          if (now.Any(Ours))
          {
            found[archetype] = now;
          }
          continue;
        }
        var merged = Merge(before, now, out var missing, out var moved);
        if (missing + moved > 0)
        {
          drift.Add($"{archetype} ({missing} missing, {moved} moved)");
        }
        if (JsonSerializer.Serialize(merged) != JsonSerializer.Serialize(before))
        {
          found[archetype] = merged;
        }
      }
      if (drift.Count > 0)
      {
        Plugin.Logger.LogWarning($"Decals: '{data.Title}' ({id}) at the save: {drift.Count} unit type(s) not edited this time differ from the record: {string.Join(", ", drift)}; the recorded places are kept and laid again (previous file in decals.json.bak)");
      }
      var layAgain = drift.Count > 0;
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
        if (Touched.Count > 0)
        {
          Plugin.Logger.LogInfo($"Decals: nothing to keep for '{data.Title}' ({id})");
        }
        if (layAgain)
        {
          LayAgain();
        }
        return data;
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
      Plugin.Logger.LogInfo($"Decals: kept {found.Count} unit type(s) of '{data.Title}' ({id}): {Touched.Count} edited, {found.Count - found.Keys.Count(Touched.Contains)} updated from the scheme");
      if (layAgain)
      {
        LayAgain();
      }
      return data;
    }

    /// <summary>The places the game reset come back on the saved scheme right after the save (ReLay); the panel says so.</summary>
    static void LayAgain()
    {
      StudioPanel.Say("Saved. Some decals of this scheme had been reset by the game; they're back (details in the BepInEx log)");
    }

    static int Yours(List<Place> places) => places.Count(x => x.Army == "free");

    /// <summary>A place of yours: placed freely, with a symbol of its own, or added from an army base.</summary>
    static bool Ours(Place p) => p.Army != "" || p.Style.StartsWith(Decals.SymbolPrefix);

    /// <summary>A recorded unit type not edited this time: the record's places with the colours, symbols and finish the
    /// scheme has now. Counts recorded places the scheme lacks (missing) or has elsewhere (moved).</summary>
    static List<Place> Merge(List<Place> before, List<Place> now, out int missing, out int moved)
    {
      missing = moved = 0;
      var merged = new List<Place>();
      // Each place of the scheme answers one record: a unit with two places of one id and type (the n-th record is the
      // n-th place) had the second record compared with the first place, "moved" (Dan [RC], Dec 15: the drop pod).
      var taken = new HashSet<Place>(ReferenceEqualityComparer.Instance);
      foreach (var r in before)
      {
        var s = now.FirstOrDefault(n => n.Target == r.Target && n.Style == r.Style && !taken.Contains(n));
        if (s == null)
        {
          missing++;
          merged.Add(r);
          continue;
        }
        taken.Add(s);
        // Depth (Scale z) is fitted to the surface as it's laid, so it isn't compared.
        if (!Near(r.Pos, s.Pos) || !Near(r.Scale.Take(2).ToArray(), s.Scale.Take(2).ToArray()) || !SameTurn(r.Rot, s.Rot))
        {
          moved++;
        }
        var m = r.Clone();
        m.Symbol = s.Symbol ?? r.Symbol;
        m.ColorMask = s.ColorMask ?? r.ColorMask;
        m.Colors = s.Colors ?? r.Colors;
        m.Override = s.Override ?? r.Override;
        m.OwnColors = s.OwnColors ?? r.OwnColors;
        m.Finish = s.Finish ?? r.Finish;
        m.Opacity = s.Opacity ?? r.Opacity;
        merged.Add(m);
      }
      return merged;
    }

    static bool Near(float[] a, float[] b) => a.Length == b.Length && a.Zip(b).All(x => Math.Abs(x.First - x.Second) < 1e-3f);

    // q and -q are the same turn.
    static bool SameTurn(float[] a, float[] b) => Near(a, b) || Near(a, b.Select(x => -x).ToArray());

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
      CheckFile(__instance);
      Lay(__instance);
      Relay(__instance, __state, "read");
      PutBack(__instance, __state, "read");
    }

    /// <summary>An army base switch (BaseArmy.Switch): the player's decals as they are before it. LoadArchetypeData puts
    /// them back, but the switch's later steps (the decal library's LoadScheme) lay the new base's places again (Dec 22
    /// test: a moved, resized decal and a place added from another army were back to the new base's after a switch).</summary>
    internal static Dictionary<string, List<Place>>? BeforeSwitch(ArmyPainterSchemeData scheme) => Keep(scheme);

    /// <summary>After a switch's last step: the recorded unit types and the ones changed in this edit laid again. Places
    /// the new base lacks come back only if they were added from an army (as everywhere else).</summary>
    internal static void AfterSwitch(ArmyPainterSchemeData scheme, Dictionary<string, List<Place>>? kept)
    {
      Relay(scheme, kept, "switched the army base of");
      PutBack(scheme, kept, "switched the army base of");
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
        // A decal's own type (DoW4PSym_, left out of what other players get) also lists the army picked in the Studio's
        // symbol filter (Dan [RC], Dec 15: decals of other factions); the army-wide slots keep to the scheme's army.
        var armies = new List<KingArt.BattleLib.Config.Faction> { w.Faction };
        if (__0?.DecalStyle?.Identifier?.StartsWith(Decals.SymbolPrefix) == true && Decals.ShownArmy != w.Faction)
        {
          armies.Add(Decals.ShownArmy);
        }
        foreach (var army in armies)
        {
          foreach (var type in new[] { DecalIconType.Icons, DecalIconType.Images })
          {
            if (allowed is { } a && a != type && a != (DecalIconType.Icons | DecalIconType.Images))
            {
              continue;
            }
            var list = new Il2CppSystem.Collections.Generic.List<ArmyPainterPickableDecalDefinition>();
            svc.GetPreDefinedDecals(army, type, list);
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
    static void EditedInPainter(string? key)
    {
      if (key?.StartsWith(Decals.SymbolPrefix) == true && Painter?._workingScheme is { } w && Scene?._archetype?.Identifier is { Length: > 0 } archetype)
      {
        Touch(w, archetype);
      }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(AdvancedDecalModule), nameof(AdvancedDecalModule.OnChangePattern))]
    static void PatternPicked(AdvancedDecalModule __instance) => EditedInPainter(__instance._selectedSlot?.DecalStyle?.Identifier);

    // The slot whose colours are being saved, read before the game finishes the edit: by the postfix the slot can be
    // cleared, and the colours set in an own type's slot were never marked as its own (Dan [RC], Dec 22: a pasted decal
    // that followed the army decal's colours went back to them at the save).
    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterAdvancedDecalProperties), nameof(ArmyPainterAdvancedDecalProperties.OnFinishAndSaveEdit))]
    static void SavingColours(ArmyPainterAdvancedDecalProperties __instance, out string? __state)
    {
      __state = null;
      try
      {
        __state = __instance._selectedSlot?.DecalStyle?.Identifier;
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: " + e.Message);
      }
    }

    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedDecalProperties), nameof(ArmyPainterAdvancedDecalProperties.OnFinishAndSaveEdit))]
    static void ColoursSaved(ArmyPainterAdvancedDecalProperties __instance, string? __state)
    {
      try
      {
        var key = __state ?? __instance._selectedSlot?.DecalStyle?.Identifier;
        EditedInPainter(key);
        var w = Painter?._workingScheme;
        if (key == null || w?.DecalValues is not { } values)
        {
          Plugin.Logger.LogInfo($"Decals: decal colours saved in the Painter, slot {key ?? "unknown"}, nothing kept (no edited scheme)");
          return;
        }
        if (key.StartsWith(Decals.SymbolPrefix))
        {
          // Colours set in the decal's own slot: they are its own from now on.
          MarkOwnColours(w.Identifier, key);
          Plugin.Logger.LogInfo($"Decals: colours of {key} set in its slot in the Painter: its own from now on");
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

    // Multiplayer (Dec 12 to Dec 26 the mod's decal changes never reached other players or multiplayer battles; since Dec
    // 26 [Multiplayer] Decals decides, on by default). Off: a scheme the game packs for the lobby is packed again without
    // them (Packed). Either way schemes unpacked from the lobby or for a multiplayer battle get none laid (_foreign), and
    // a multiplayer battle builds its units' decals from the places in the packed copies alone (Building and
    // DecalFinish.Built add nothing and take nothing away). Dec 26 (GreyMagno: with BepInEx moved away he and his friend
    // see the decals, with the mod and its switch on neither does): a multiplayer battle builds every army, your
    // own too, from the packed copies, so with Decals on the game's own pack is left alone (FullPack). That copy holds
    // the places the scheme file holds, the same as without the mod.
    static int _foreign;
    static bool _packing;
    static bool _toldMultiplayer;

    /// <summary>No decal changes now: a multiplayer battle (unless [Multiplayer] Painter is on), or a scheme being packed
    /// or unpacked for other players (always: the packed copy brings its own places, the record isn't laid over it).</summary>
    internal static bool Off()
    {
      if (_foreign > 0 || _packing)
      {
        return true;
      }
      if (!SchemeExtras.BattleHook.Stock)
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
      Session.MarkOnce("battleschemes", "multiplayer battle: players' schemes read");
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.TryGetMultiplayerBattleScheme))]
    static void UnpackedBattle() => _foreign = Math.Max(0, _foreign - 1);

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.TryGetCompressedLobbyScheme))]
    static void UnpackingLobby()
    {
      using var perf = Perf.Measure(Perf.SchemePack);
      _foreign++;
      Session.MarkOnce("lobbyschemes", "lobby: other players' schemes read");
    }

    [HarmonyFinalizer, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.TryGetCompressedLobbyScheme))]
    static void UnpackedLobby() => _foreign = Math.Max(0, _foreign - 1);

    /// <summary>[Multiplayer] Decals on, outside the Painter: the lobby gets the scheme as the game packs it, with its
    /// decal places, as without the mod. While the Painter is open packs are scheme codes, copies and paint hashes, which
    /// stay without the places (codes carry them in their own record).</summary>
    static bool FullPack => MultiplayerSwitch.DecalsOn && !Driver.PainterOpen;

    /// <summary>The player has decal changes recorded in any scheme (DecalNotice).</summary>
    internal static bool Any => All.Values.Any(units => units.Values.Any(l => l.Count > 0));

    /// <summary>A scheme packed for other players (lobby, multiplayer): unpacked without the mod's places and packed again,
    /// unless [Multiplayer] Decals is on (FullPack).</summary>
    [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.GetCompressedSchemeAsBytes))]
    static void Packed(ArmyPainterSchemeService __instance, ArmyPainterSchemeData scheme, ref Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> __result)
    {
      using var perf = Perf.Measure(Perf.SchemePack);
      if (_packing || __result == null || scheme?.Identifier is not { } id || !All.ContainsKey(id))
      {
        return;
      }
      if (FullPack)
      {
        Session.MarkOnce("packedfull", "scheme packed for other players with its decal places ([Multiplayer] Decals on)");
        if (Logged.Add("packedfull|" + id))
        {
          Plugin.Logger.LogInfo($"Decals: '{scheme.Title}' packed for other players with its decal places, as the game packs it ([Multiplayer] Decals is on)");
        }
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
          Session.MarkOnce("packed", "scheme packed for other players (lobby)");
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
        var back = svc.GetDecompressedArmyPainterScheme(mod);
        lines.Add($"mod pack, unpacked: {FirstOf(back)}");
        // What other players would get of the mod's places: none of its own types, none of its free places.
        if (back?.DecalValues?._archetypeDecalTargets is { } packed)
        {
          var own = 0;
          var free = 0;
          var units = new List<string>();
          foreach (var kv in packed)
          {
            var l = kv.Value?._decalTargets?.Writable;
            var n = 0;
            for (var i = 0; l != null && i < l.Count; i++)
            {
              own += l[i].DecalStyleIdentifier.StartsWith(Decals.SymbolPrefix) ? 1 : 0;
              free += l[i].TargetIdentifier.StartsWith(DecalPlace.FreePrefix) ? 1 : 0;
              n++;
            }
            units.Add($"{kv.Key} {n}");
          }
          var types = 0;
          foreach (var kv in back.DecalValues._definedDecals)
          {
            types += kv.Key.StartsWith(Decals.SymbolPrefix) ? 1 : 0;
          }
          lines.Add($"mod pack: {own} place(s) of own types, {free} free place(s), {types} own type(s) left; places per unit: {string.Join(", ", units)}");
        }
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
            // Own types, and places of yours of the army's types (a Chaplain's or Librarian's: the army base has none
            // for them, so the base laid again leaves them in).
            if (list[i]?.DecalStyleIdentifier?.StartsWith(Decals.SymbolPrefix) == true || list[i]?.TargetIdentifier?.StartsWith(DecalPlace.FreePrefix) == true)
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
    // GreyMagno, Dec 14: a scheme's decal places are in its .scheme file too, and battles show the file's places (also
    // for players without the mod). Andreas, Dec 16: keep them in the file, and warn in the Painter when the file and the
    // mod's record disagree. Scheme id -> the unit types whose places in the file differ from the record, as read last.
    static readonly Dictionary<string, List<string>> FileDiffers = new();

    /// <summary>The mod reads a scheme copy from memory (SiteUpdate's paint check): not a file, so no file check.</summary>
    internal static bool ReadingCopy;

    /// <summary>The unit types of a scheme whose places in its file differ from the record (empty when they agree or the
    /// scheme has no record).</summary>
    internal static IReadOnlyList<string> FileDiffersOf(string? schemeId) =>
      schemeId != null && FileDiffers.TryGetValue(schemeId, out var units) ? units : Array.Empty<string>();

    // Schemes with a record whose file was compared this session.
    static readonly HashSet<string> FileChecked = new();

    internal static string FileReport() => $"{FileChecked.Count} recorded scheme(s) read from their files this session; "
      + (FileDiffers.Count == 0 ? "every one agrees with the record" : "these differ:\n" + string.Join("\n", FileDiffers.Select(kv => $"{kv.Key}: {string.Join(", ", kv.Value)}")));

    /// <summary>
    /// A scheme just read from its file (Deserialize, before the record is laid): its places compared with the record,
    /// unit type by unit type, for the types both have. They differ when the scheme was saved while the mod was off or
    /// absent (the game saved its own places over yours), or the file came from elsewhere. The places in a file count;
    /// what the mod alone keeps (In/Out, finish, the army an added place came from) doesn't.
    /// </summary>
    static void CheckFile(ArmyPainterSchemeData scheme)
    {
      try
      {
        var id = scheme.Identifier;
        if (Off() || ReadingCopy || string.IsNullOrEmpty(id) || scheme.DecalValues is not { } values || HeldBack(id) || Editing(values))
        {
          return;
        }
        var differs = new List<string>();
        if (All.TryGetValue(id, out var units))
        {
          FileChecked.Add(id);
          foreach (var (archetype, places) in units)
          {
            if (archetype == ArmyTypesKey || !values.TryGetArchetypeDecalData(archetype, out var ad) || ad?._decalTargets?.Writable is not { } list)
            {
              continue;
            }
            if (!SamePlaces(Snapshot(values, archetype, list, places, id), places))
            {
              differs.Add(archetype);
            }
          }
        }
        if (differs.Count > 0)
        {
          var before = FileDiffers.TryGetValue(id, out var had) ? string.Join(",", had) : "";
          FileDiffers[id] = differs;
          if (before != string.Join(",", differs))
          {
            Plugin.Logger.LogInfo($"Decals: the file of '{scheme.Title}' ({id}) has other places than the mod's record for {string.Join(", ", differs)} (saved without the mod, or copied from elsewhere)");
          }
        }
        else
        {
          FileDiffers.Remove(id);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Decals: file check: " + e.Message);
      }
    }

    /// <summary>The same places: each place and decal type once on both sides, at the same spot, size and turn.</summary>
    static bool SamePlaces(List<Place> a, List<Place> b)
    {
      if (a.Count != b.Count)
      {
        return false;
      }
      static bool Near(float[]? x, float[]? y) => x != null && y != null && x.Length == y.Length && x.Zip(y).All(p => Math.Abs(p.First - p.Second) < 0.002f);
      static bool SameTurn(float[]? x, float[]? y) => Near(x, y) || (x != null && y != null && x.Length == y.Length && x.Zip(y).All(p => Math.Abs(p.First + p.Second) < 0.002f));
      foreach (var p in a)
      {
        var q = b.FirstOrDefault(o => o.Target == p.Target && o.Style == p.Style);
        if (q == null || !Near(p.Pos, q.Pos) || !Near(p.Scale, q.Scale) || !SameTurn(p.Rot, q.Rot))
        {
          return false;
        }
      }
      return true;
    }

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
        if (HeldBack(id) || !All.TryGetValue(id, out var units) || Editing(values))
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
        if (id == null || HeldBack(id) || !All.TryGetValue(id, out var units))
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
      // A unit the army gives no decal places (Chaplain, Librarian) gets its list back for decals placed on it.
      var list = values.TryGetArchetypeDecalData(archetype, out var data) ? data?._decalTargets?.Writable : null;
      if (list == null && archetype != ArmyTypesKey && places.Any(p => p.Army == "free"))
      {
        list = Decals.EnsureData(values, archetype);
      }
      if (list == null)
      {
        return;
      }
      // Each place takes one record (two places of one id and type: the n-th record on the n-th place).
      var used = new HashSet<IntPtr>();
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
          if (list[i].TargetIdentifier == p.Target && list[i].DecalStyleIdentifier == p.Style && !used.Contains(list[i].Pointer))
          {
            t = list[i];
          }
        }
        // One of the game's places with a symbol of its own: the game rebuilt it with its usual type.
        for (var i = 0; own && p.Army == "" && i < list.Count && t == null; i++)
        {
          if (list[i].TargetIdentifier == p.Target && !list[i].DecalStyleIdentifier.StartsWith(Decals.SymbolPrefix) && !used.Contains(list[i].Pointer))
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
        used.Add(t.Pointer);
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
