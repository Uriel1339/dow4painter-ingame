using Assets.Code.ArmyPainter;
using Assets.Code.Gameplay.Structures;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter;
using HarmonyLib;
using KingArt.BattleLib.Config;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Building colours per scheme (BACKLOG item 4, Dec 20; research dev_docs/research/2026-12-20_buildings-in-painter.md).
/// The game paints a building with three flat colours from its scheme (_Color_Primary, _Color_Secondary,
/// _Color_Tertiary on every material, blended in by the material's mask). This gives the body and the details of a
/// building their own colours: rows in the Studio panel's own Building colours section (shown while the Painter has a
/// building on show), stored with the scheme in SchemeExtras (one key per row, "#RRGGBB"; Stock removes it) so they
/// travel with the scheme code like the Beam colour rows.
///
/// Parts, from the material names (spm_hq_body_mat, spm_hq_front_mat, ...): details are fronts and doors, animated and
/// top pieces, attachments, servitors, add-ons and build-up scaffolds, and the Orks' shared scrap pieces; everything
/// else is the body. Rows per army, only the colours its masks really use: Space Marines primary and secondary, Orks
/// primary, Adeptus Mechanicus all three, Necrons secondary (their armour; primary and tertiary are almost unmasked).
///
/// Applied after the game sets the colours: in battles a postfix on StructureVisualInstance.UpdateSimpleArmyPainterColors
/// and SetStructureToPhase (army from the battle slot, as SchemeExtras.SchemeOfSlot gives it), in the Painter a postfix
/// on ArmyPainterSceneManager.ApplyPendingPreviewChanges for simple-paint buildings. Colours go on the renderer's own
/// material instances, never on shared assets. Multiplayer stays stock. Setting: [Painter] BuildingColours.
///
/// Groups (Dec 21): gold, bare metal, grey parts and lights, which no mask channel covers, take a colour per building
/// through recoloured texture copies (BuildingGroups; keys dow4.buildingcolours.gold / metal / grey / lights, rows in
/// a third section, part 2).
/// </summary>
[HarmonyPatch]
internal static class BuildingColours
{
  const string Prefix = "dow4.buildingcolours.";
  const int Body = 0, Details = 1;
  static readonly string[] PartKeys = { "body", "details" };
  static readonly string[] PartNames = { "Body", "Details" };
  static readonly string[] SlotKeys = { "primary", "secondary", "tertiary" };

  /// <summary>Paint colours that suit buildings: brass, bone, steel, black (Any colour does the rest).</summary>
  internal static readonly string[] Swatches = { "#B8892E", "#D9CDA6", "#7D8188", "#1C1C1C" };

  /// <summary>A building colour row: its SchemeExtras key, its label under the Studio section's title ("Body · primary"),
  /// a longer one for messages ("Building body · primary"), its part (0 body, 1 details, 2 groups), its colour slot
  /// (0 primary, 1 secondary, 2 tertiary; a group's -1), the slot's name as the Styles tab swatch shows it ("Primary")
  /// and, for a group, the colour its swatch shows while stock.</summary>
  internal sealed record PanelRow(string Mod, string Label, string Long, int Part, int Slot, string SlotName, string? Stock = null);

  const int Groups = 2;

  static string GroupKey(int group) => Prefix + BuildingGroups.Keys[group];

  /// <summary>The rows for the army of the scheme on show (Rows); RowsVersion goes up when they change.</summary>
  internal static readonly List<PanelRow> PanelRows = new();
  internal static int RowsVersion;

  /// <summary>Material name words that mark a detail part.</summary>
  static readonly HashSet<string> DetailWords = new()
  {
    "front", "door", "animated", "top", "attach", "attachment", "servitor", "frameparts", "socket", "mid", "upgrades",
    "buildup", "cables", "pipeset", "scaffolding",
  };

  static int[]? _ids;
  static int _enableId;

  static int[] Ids
  {
    get
    {
      if (_ids == null)
      {
        _ids = new[] { Shader.PropertyToID("_Color_Primary"), Shader.PropertyToID("_Color_Secondary"), Shader.PropertyToID("_Color_Tertiary") };
        _enableId = Shader.PropertyToID("_Enable_Army_Colors");
      }
      return _ids;
    }
  }

  /// <summary>A scheme's colours: [part, slot], null for stock.</summary>
  sealed class Overrides
  {
    internal readonly Color?[,] C = new Color?[2, 3];
    // Gold, metal, grey, lights (BuildingGroups).
    internal readonly Color?[] G = new Color?[BuildingGroups.Count];
    internal bool Any, AnyGroup;
  }

  static readonly Overrides Empty = new();
  static readonly Dictionary<string, Overrides?> Cache = new();
  // Material instances this made (r.materials), with the material the game had there: the game may keep writing its
  // colours to that one, so its colours are copied over before the overrides.
  static readonly Dictionary<IntPtr, Material> Sources = new();
  static readonly HashSet<string> Told = new();
  static IntPtr _battle;
  static bool _registered;

  static bool On => Plugin.Cfg.BuildingColours.Value;

  /// <summary>Multiplayer battles keep every building as the game draws it (as RollCage).</summary>
  static bool Blocked =>
    SchemeExtras.BattleHook.Multiplayer || KingArt.BattleLib.Battle.Instance != null && KingArt.BattleLib.Battle.IsMultiplayerGame;

  static string Key(int part, int slot) => Prefix + PartKeys[part] + "." + SlotKeys[slot];

  /// <summary>The colour slots an army's building masks really use.</summary>
  static int[] SlotsOf(Faction f) => f switch
  {
    Faction.SpaceMarine => new[] { 0, 1 },
    Faction.Ork => new[] { 0 },
    Faction.AdeptusMechanicus => new[] { 0, 1, 2 },
    Faction.Necron => new[] { 1 },
    _ => Array.Empty<int>(),
  };

  /// <summary>"Body · primary", or just "Body" for an army with one colour on its buildings.</summary>
  static string Label(Faction f, int part, int slot)
  {
    if (SlotsOf(f).Length == 1)
    {
      return PartNames[part];
    }
    var name = f == Faction.AdeptusMechanicus
      ? new[] { "primary metal", "secondary metal", "tertiary" }[slot]
      : SlotKeys[slot];
    return PartNames[part] + " · " + name;
  }

  static Overrides? OverridesOf(string? scheme)
  {
    if (string.IsNullOrEmpty(scheme))
    {
      return null;
    }
    if (Cache.TryGetValue(scheme, out var known))
    {
      return known;
    }
    var o = new Overrides();
    for (var part = 0; part < 2; part++)
    {
      for (var slot = 0; slot < 3; slot++)
      {
        if (SchemeExtras.Get(Key(part, slot), scheme) is { } hex && ColorUtility.TryParseHtmlString(hex.Trim(), out var c))
        {
          o.C[part, slot] = c;
          o.Any = true;
        }
      }
    }
    for (var g = 0; g < BuildingGroups.Count; g++)
    {
      if (SchemeExtras.Get(GroupKey(g), scheme) is { } hex && ColorUtility.TryParseHtmlString(hex.Trim(), out var c))
      {
        o.G[g] = c;
        o.Any = o.AnyGroup = true;
      }
    }
    Cache[scheme] = o.Any ? o : null;
    return Cache[scheme];
  }

  /// <summary>The scheme a battle slot's army wears; the building model's own scheme when the slot isn't known.</summary>
  static string? SchemeOf(StructureVisualInstance s)
  {
    var slot = (int)s.BattleSlotId;
    if (slot <= 0)
    {
      return null;
    }
    if (SchemeExtras.SchemeOfSlot(slot) is { } scheme)
    {
      return scheme;
    }
    var model = s._model;
    var svc = IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();
    return model != null && svc != null && svc.TryGetScheme(model.SchemeID, out var data) && data != null
      && !string.IsNullOrEmpty(data.Identifier) ? data.Identifier : null;
  }

  /// <summary>Body or details, from the material's name.</summary>
  static int PartOf(string? name)
  {
    var n = (name ?? "").Replace(" (Instance)", "").ToLowerInvariant();
    if (n.StartsWith("ork_shared_") || n.StartsWith("atlas_") || n.StartsWith("misc_"))
    {
      return Details; // the Orks' scrap pieces bolted onto every building
    }
    if (n.StartsWith("ork_"))
    {
      return Body;
    }
    foreach (var word in n.Split('_', ' ', '.'))
    {
      if (DetailWords.Contains(word))
      {
        return Details;
      }
    }
    return Body;
  }

  /// <summary>A building material that takes army colours (com_ materials shared by all armies have them off; the
  /// shader check keeps a unit's materials out while the Painter swaps models).</summary>
  static bool Army(Material? m)
  {
    if (m == null || !m.HasProperty(Ids[0]))
    {
      return false;
    }
    var shader = m.shader?.name ?? "";
    if (shader.IndexOf("Building", StringComparison.OrdinalIgnoreCase) < 0 && shader.IndexOf("Structure", StringComparison.OrdinalIgnoreCase) < 0)
    {
      if (Told.Count < 80 && Told.Add("shader " + shader))
      {
        Plugin.Logger.LogInfo($"Building colours: left alone: {m.name} (shader '{shader}', not a building shader)");
      }
      return false;
    }
    return !m.HasProperty(_enableId) || m.GetFloat(_enableId) > 0.5f;
  }

  /// <summary>A new battle (or none): what was kept for the last one goes.</summary>
  static void NewBattle()
  {
    var now = SchemeExtras.BattleHook.CurrentSetup?.Pointer ?? IntPtr.Zero;
    if (now != _battle)
    {
      _battle = now;
      Sources.Clear();
      Cache.Clear();
      BuildingGroups.Sweep();
    }
  }

  /// <summary>
  /// The building's materials get the scheme's part colours. Renderers with nothing to change are left as they are; on
  /// the others every army material gets the game's colours again (from the material the game writes to, when this made
  /// an instance) and then the overrides. Returns a line for the log.
  /// </summary>
  static string Paint(Transform root, Overrides o)
  {
    int painted = 0, made = 0, blocks = 0, renderers = 0, grouped = 0;
    var ids = Ids;
    foreach (var r in root.GetComponentsInChildren<Renderer>(true))
    {
      if (r == null || r.TryCast<ParticleSystemRenderer>() != null || r.TryCast<LineRenderer>() != null || r.TryCast<TrailRenderer>() != null)
      {
        continue;
      }
      var before = r.sharedMaterials;
      if (before == null || before.Length == 0)
      {
        continue;
      }
      var want = false;
      foreach (var m in before)
      {
        if (Army(m) && (Has(o, PartOf(m.name)) || Sources.ContainsKey(m.Pointer))
          || (o.AnyGroup ? BuildingGroups.Takes(m) : BuildingGroups.Touched(m)))
        {
          want = true;
          break;
        }
      }
      if (!want)
      {
        continue;
      }
      renderers++;
      // The renderer's own instances: the ones the game made for this building, or new ones (never the shared asset).
      var mats = r.materials;
      for (var i = 0; i < mats.Length; i++)
      {
        var m = mats[i];
        if (o.AnyGroup ? BuildingGroups.Takes(m) : BuildingGroups.Touched(m))
        {
          BuildingGroups.Paint(m, o.G, r);
          grouped++;
        }
        if (!Army(m))
        {
          continue;
        }
        Material? src = i < before.Length ? before[i] : null;
        if (src != null && src.Pointer != m.Pointer)
        {
          Sources[m.Pointer] = src;
          made++;
        }
        else if (Sources.TryGetValue(m.Pointer, out var orig) && orig != null && (m.name ?? "").StartsWith(orig.name ?? "\n"))
        {
          src = orig;
        }
        else
        {
          src = null;
        }
        if (src != null)
        {
          foreach (var id in ids)
          {
            m.SetColor(id, src.GetColor(id));
          }
        }
        var part = PartOf(m.name);
        for (var slot = 0; slot < 3; slot++)
        {
          if (o.C[part, slot] is { } c)
          {
            m.SetColor(ids[slot], c);
            painted++;
          }
        }
      }
      if (r.HasPropertyBlock())
      {
        blocks++;
      }
    }
    return $"{painted} colours on {renderers} renderers ({made} new material instances, {blocks} renderers with property blocks), groups on {grouped} materials";
  }

  static bool Has(Overrides o, int part) => o.C[part, 0] != null || o.C[part, 1] != null || o.C[part, 2] != null;

  /// <summary>Something to change or put back on this building: colours, or materials given group copies before.</summary>
  static bool Due(Overrides? o) => o != null || Sources.Count > 0 || BuildingGroups.Any;

  /// <summary>A battle building: its army's part colours, or the game's again where this changed them before.</summary>
  static void Apply(StructureVisualInstance s)
  {
    if (s == null || s.WasCollected)
    {
      return;
    }
    Register();
    NewBattle();
    var o = On && !Blocked ? OverridesOf(SchemeOf(s)) : null;
    if (!Due(o))
    {
      return;
    }
    var root = s.Root;
    if (root == null)
    {
      return;
    }
    var line = Paint(root, o ?? Empty);
    if (o != null && Told.Count < 80 && Told.Add(s.Identifier ?? root.name))
    {
      Plugin.Logger.LogInfo($"Building colours: {s.Identifier ?? root.name} (slot {(int)s.BattleSlotId}): {line}");
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(StructureVisualInstance), nameof(StructureVisualInstance.UpdateSimpleArmyPainterColors))]
  static void Coloured(StructureVisualInstance __instance)
  {
    try
    {
      Apply(__instance);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Building colours: " + e.Message);
    }
  }

  /// <summary>Each phase is a new prefab whose materials may load after this: painted now and twice more.</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(StructureVisualInstance), nameof(StructureVisualInstance.SetStructureToPhase))]
  static void Phased(StructureVisualInstance __instance)
  {
    try
    {
      if (!On || Blocked || OverridesOf(SchemeOf(__instance)) == null)
      {
        return;
      }
      Apply(__instance);
      var s = __instance;
      foreach (var delay in new[] { 1.5f, 5f })
      {
        Driver.RunLater(delay, () =>
        {
          if (s != null && !s.WasCollected && s.IsInstantiated)
          {
            Apply(s);
          }
        });
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Building colours: phase: " + e.Message);
    }
  }

  // ---- the Painter

  static bool _previewDue, _pending, _hookSeen;
  static string _previewKey = "";
  static int _repeats;
  static Faction? _rowsFaction;
  static bool _rowsOn;

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.ApplyPendingPreviewChanges))]
  static void PreviewBefore(ArmyPainterSceneManager __instance)
  {
    try
    {
      _previewDue = _pending || (Sources.Count > 0 || BuildingGroups.Any || _rowsOn) && __instance._simpleColorsDirty;
    }
    catch (Exception)
    {
      _previewDue = false;
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.ApplyPendingPreviewChanges))]
  static void PreviewAfter(ArmyPainterSceneManager __instance)
  {
    if (!_previewDue)
    {
      return;
    }
    _previewDue = false;
    _pending = false;
    _hookSeen = true;
    try
    {
      Preview(__instance);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Building colours: Painter: " + e.Message);
    }
  }

  /// <summary>The Painter's building (simple paint mode: not the Drop Pod or Thunderhawk) in the scheme on show.</summary>
  static void Preview(ArmyPainterSceneManager sm)
  {
    var arch = Shown(sm);
    if (arch == null)
    {
      return;
    }
    NewBattle();
    var o = On ? OverridesOf(SchemeExtras.Current) : null;
    if (!Due(o))
    {
      return;
    }
    var root = sm._model?.transform ?? Studio.Model ?? (arch.UseStructureRoot ? sm._rootStructure : null);
    if (root == null)
    {
      return;
    }
    var line = Paint(root, o ?? Empty);
    if (o != null && Told.Count < 80 && Told.Add("painter " + arch.Identifier))
    {
      Plugin.Logger.LogInfo($"Building colours: Painter, {arch.Identifier}: {line}");
    }
  }

  /// <summary>
  /// The building the Painter shows, as a simple-paint archetype (the HQ and every structure in the unit list; not the
  /// Drop Pod or the Thunderhawk, which have the full Painter), or null. Asked in three places, as the scene manager,
  /// the view model and the Styles tab's slot module each keep the archetype on show: any of them saying "building" is
  /// enough (Dec 20, round 2: the Studio section went by the scene manager's alone).
  /// </summary>
  static KingArt.Data.ArmyPainterArchetypeConfig? Shown(ArmyPainterSceneManager? sm)
  {
    foreach (var a in new[] { sm?._archetype, Studio.Painter?.CurrentArchetypeConfig, Palette.Module?._selectedArchetype })
    {
      if (a != null && !a.WasCollected && a.UseSimplePaintMode)
      {
        return a;
      }
    }
    return null;
  }

  /// <summary>The Painter shows a simple-paint building (whatever the setting; decals and Freehand say they can't go on
  /// it).</summary>
  internal static bool BuildingOnShow
  {
    get
    {
      try
      {
        return Studio.Scene is { } sm && Shown(sm) != null;
      }
      catch (Exception)
      {
        return false;
      }
    }
  }

  /// <summary>The Painter shows a building these colours change (the same test Preview paints by).</summary>
  internal static bool OnShow => On && BuildingOnShow;

  /// <summary>
  /// The building's own colours now ("#RRGGBB" for primary, secondary, tertiary): what the game's Current Structure
  /// Styles swatches show (its structure slots), else the scheme's simple colours; empty when neither can be read.
  /// </summary>
  internal static string[] GameColours()
  {
    try
    {
      var slots = Palette.Module?.StructureSlots?.Slots;
      if (slots != null && slots.Count > 0)
      {
        var fallback = SchemeColours();
        var hex = fallback.Length == 3 ? (string[])fallback.Clone() : new[] { "", "", "" };
        for (var i = 0; i < slots.Count; i++)
        {
          var s = slots[i];
          if (s != null && (int)s.SimpleColorType is var t and >= 0 and < 3)
          {
            hex[t] = Palette.Hex(s.Color);
          }
        }
        if (hex.All(h => h != ""))
        {
          return hex;
        }
      }
    }
    catch (Exception)
    {
      // The scheme's colours below.
    }
    return SchemeColours();
  }

  /// <summary>The scheme on show's own primary, secondary and tertiary colours ("#RRGGBB", the edit's while editing),
  /// for quick picks; empty when they can't be read.</summary>
  internal static string[] SchemeColours()
  {
    try
    {
      var p = Studio.Painter;
      var b = (p == null ? null : p.InEditMode ? p._workingScheme : p.SelectedPreset?.SchemeData)?.BaseValues;
      if (b == null)
      {
        return Array.Empty<string>();
      }
      return new[] { SimpleColorType.Primary, SimpleColorType.Secondary, SimpleColorType.Tertiary }
        .Select(t => Palette.Hex(b.GetSimpleColor(t))).ToArray();
    }
    catch (Exception)
    {
      return Array.Empty<string>();
    }
  }

  /// <summary>
  /// Twice a second while the Studio panel shows (StudioPanel.RefreshBuildings): the rows for the army of the scheme on show,
  /// and the Painter's building painted again when its model, the scheme or a row changed (the game is asked to put
  /// its colours back first, then the postfix adds the overrides).
  /// </summary>
  internal static void PainterTick()
  {
    try
    {
      Register();
      Rows();
      var sm = Studio.Scene;
      var arch = Shown(sm);
      if (sm == null || arch == null)
      {
        _previewKey = "";
        return;
      }
      if (_pending && !_hookSeen)
      {
        // The game didn't run its preview update since the last ask: painted from here instead.
        _pending = false;
        Preview(sm);
      }
      var scheme = SchemeExtras.Current;
      var texts = scheme == null ? "" : string.Join(",", Enumerable.Range(0, 6).Select(i => SchemeExtras.Get(Key(i / 3, i % 3), scheme) ?? "")
        .Concat(Enumerable.Range(0, BuildingGroups.Count).Select(g => SchemeExtras.Get(GroupKey(g), scheme) ?? "")));
      var key = $"{On}|{scheme}|{arch.Identifier}|{sm._model?.Pointer}|{texts}";
      if (key != _previewKey)
      {
        _previewKey = key;
        // A new model loads its parts over a moment: asked for four ticks (2 s).
        _repeats = 4;
      }
      if (_repeats > 0 && (On || Sources.Count > 0 || BuildingGroups.Any))
      {
        _repeats--;
        _hookSeen = false;
        _pending = true;
        sm._simpleColorsDirty = true;
      }
    }
    catch (Exception e)
    {
      if (Told.Add("tick " + e.Message))
      {
        Plugin.Logger.LogWarning("Building colours: Painter tick: " + e.Message);
      }
    }
  }

  /// <summary>The rows for the army of the scheme on show (none with the setting off or for armies without buildings).</summary>
  static void Rows()
  {
    var p = Studio.Painter;
    var data = p == null ? null : p.InEditMode ? p._workingScheme : p.SelectedPreset?.SchemeData;
    var faction = data != null ? data.Faction : _rowsFaction;
    if (faction == _rowsFaction && On == _rowsOn)
    {
      return;
    }
    _rowsFaction = faction;
    _rowsOn = On;
    PanelRows.Clear();
    RowsVersion++;
    if (!On || faction is not { } f)
    {
      return;
    }
    var slots = SlotsOf(f);
    for (var part = 0; part < 2; part++)
    {
      foreach (var slot in slots)
      {
        var label = Label(f, part, slot);
        var slotName = f == Faction.AdeptusMechanicus
          ? new[] { "Primary metal", "Secondary metal", "Tertiary" }[slot]
          : new[] { "Primary", "Secondary", "Tertiary" }[slot];
        PanelRows.Add(new PanelRow(Key(part, slot), label, "Building " + label.ToLowerInvariant(), part, slot, slotName));
      }
    }
    var groups = BuildingGroups.Of(f);
    foreach (var g in groups)
    {
      var label = BuildingGroups.Labels[g];
      PanelRows.Add(new PanelRow(GroupKey(g), label, "Building " + label.ToLowerInvariant(), Groups, -1, BuildingGroups.Names[g], BuildingGroups.Stock[g]));
    }
    Plugin.Logger.LogInfo($"Building colours: {slots.Length * 2} rows and {groups.Length} groups for {f}");
  }

  /// <summary>A row's colour changed (a click, a redeemed code, a copy, a discarded edit): forgotten, painted again.</summary>
  static void Register()
  {
    if (_registered)
    {
      return;
    }
    _registered = true;
    for (var part = 0; part < 2; part++)
    {
      for (var slot = 0; slot < 3; slot++)
      {
        SchemeExtras.OnChanged(Key(part, slot), scheme =>
        {
          Cache.Remove(scheme);
          _previewKey = "";
        });
      }
    }
    for (var g = 0; g < BuildingGroups.Count; g++)
    {
      SchemeExtras.OnChanged(GroupKey(g), scheme =>
      {
        Cache.Remove(scheme);
        _previewKey = "";
      });
    }
    SchemeExtras.OnBattle(() =>
    {
      Cache.Clear();
      Sources.Clear();
      BuildingGroups.Sweep();
    });
  }
}
