using Assets.Code.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using HarmonyLib;
using Il2CppInterop.Runtime;
using KingArt.BattleLib.Config;
using KingArt.Data;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Units the game has Painter data for but doesn't list (Andreas, Dec 10: "adding ALL the missing units (IG, The Lion,
/// and any other in-game models like the scarabs)"). The Painter lists a faction's units in
/// ArmyPainterViewModel.RefreshModelsForFaction through TryAddArchetype; each unit's ArmyPainterArchetypeConfig has a
/// ShowInArmyPainter flag and a Faction. This class first describes what exists (dev bridge "unitsinfo").
/// </summary>
[HarmonyPatch]
internal static class Units
{
  // What TryAddArchetype was asked to add in the last faction refresh (archetype, data id, variants).
  internal static readonly List<string> Added = new();

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.RefreshModelsForFaction))]
  static void Refreshing(ArmyPainterViewModel __instance)
  {
    SetUpOnce(__instance);
    Added.Clear();
    _injected = false;
  }

  // Units the game sets up for the Painter (model data, a place in every army base of their faction) but hides: The Lion
  // (spm_primarch; campaign and Last Stand only).
  static readonly HashSet<string> Unhide = new() { "spm_primarch" };

  // Dev experiment (bridge "unitsexp archetype:dataId,..."): units injected into the list of the faction on show.
  internal static readonly List<(string Archetype, string Data)> Inject = new();
  // The dev bridge's own (kept across faction changes).
  internal static readonly List<(string Archetype, string Data)> DevInject = new();
  static bool _injecting, _injected;

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.TryAddArchetype))]
  static void Adding(ArmyPainterViewModel __instance, ArmyPainterArchetypeConfig archetypeConfig, string dataIdentifier, Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.PuppetVariant.PuppetVariant> puppetVariants, Faction currentFaction)
  {
    if (!_injecting && !_injected && GuardOn && currentFaction == Faction.ImperialGuard)
    {
      Inject.Clear();
      foreach (var (arche, data) in GuardList())
      {
        foreach (var d in data)
        {
          Inject.Add((arche, d));
        }
      }
    }
    else if (!_injecting && !_injected && ScarabsOn && currentFaction == Faction.Necron)
    {
      Inject.Clear();
      Inject.Add(("nec_scarabs", "nec_scarabs_standard"));
    }
    else if (!_injecting && !_injected && (GuardOn || ScarabsOn))
    {
      Inject.Clear();
    }
    if (!_injecting && !_injected)
    {
      Inject.AddRange(DevInject);
    }
    if (!_injecting && !_injected && Inject.Count > 0)
    {
      _injected = true;
      _injecting = true;
      try
      {
        var configs = new Dictionary<string, ArmyPainterArchetypeConfig>();
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterArchetypeConfig>()))
        {
          var a = o.Cast<ArmyPainterArchetypeConfig>();
          configs.TryAdd(a.Identifier ?? "", a);
        }
        var order = 900;
        foreach (var (arche, data) in Inject)
        {
          if (!configs.TryGetValue(arche, out var cfg))
          {
            Added.Add($"inject: no archetype {arche}");
            continue;
          }
          var was = cfg.Faction;
          cfg.Faction = currentFaction;
          cfg.ShowInArmyPainter = true;
          try
          {
            __instance.TryAddArchetype(cfg, data, new Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.PuppetVariant.PuppetVariant>(), new Il2CppSystem.Collections.Generic.List<ArmyPainterExtraModelVariants>(), currentFaction, order++);
            Added.Add($"inject: {arche} {data} added to {currentFaction}");
          }
          catch (Exception e)
          {
            Added.Add($"inject: {arche} {data} failed: {e.Message}");
          }
          finally
          {
            cfg.Faction = was;
          }
        }
      }
      finally
      {
        _injecting = false;
      }
    }
    if (archetypeConfig != null && !archetypeConfig.ShowInArmyPainter && Plugin.Cfg.ExtraUnits.Value && Unhide.Contains(archetypeConfig.Identifier ?? ""))
    {
      archetypeConfig.ShowInArmyPainter = true;
      Plugin.Logger.LogInfo($"Units: {archetypeConfig.Identifier} shown in the Painter");
    }
    Added.Add($"{archetypeConfig?.Identifier} data {dataIdentifier} variants {puppetVariants?.Count} show {archetypeConfig?.ShowInArmyPainter} faction {archetypeConfig?.Faction} (refresh for {currentFaction})");
  }

  /// <summary>
  /// A vehicle we inject (dev experiment, Dec 11): the Painter asks for its model without a prefab and waits forever
  /// ("Attempted to request a model without specifying any valid AssetReferenceGameObject", Dec 10). Its entry gets the
  /// vehicle's battle puppet (VehicleData.PuppetPrefab) as OverridePrefab, which the Painter's ModelDescriptor loads
  /// instead. Only entries we inject; the game's own vehicles keep theirs.
  /// </summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.TryAddArchetype))]
  static void AddedVehicle(ArmyPainterViewModel __instance, ArmyPainterArchetypeConfig archetypeConfig, string dataIdentifier)
  {
    if (!_injecting || archetypeConfig == null || !AbstractScriptableData<VehicleData>.TryGetData(dataIdentifier, out var vehicle) || vehicle?.PuppetPrefab == null)
    {
      return;
    }
    try
    {
      var map = __instance._modelSubModelIdentifierMapping;
      if (map == null || !map.ContainsKey(archetypeConfig))
      {
        Added.Add($"inject: {dataIdentifier}: no entry to give a prefab");
        return;
      }
      var list = map[archetypeConfig];
      for (var i = 0; i < list.Count; i++)
      {
        var sub = list[i];
        if (sub != null && sub.ModelIdentifier == dataIdentifier && (sub.OverridePrefab == null || !sub.OverridePrefab.RuntimeKeyIsValid()))
        {
          sub.OverridePrefab = vehicle.PuppetPrefab;
          Added.Add($"inject: {dataIdentifier} gets its battle puppet {vehicle.PuppetPrefab.RuntimeKey}");
        }
      }
    }
    catch (Exception e)
    {
      Added.Add($"inject: {dataIdentifier} prefab: {e.Message}");
    }
  }

  /// <summary>Dev bridge "vehicleinfo id": what the game has for a vehicle (puppet, Painter archetype config).</summary>
  internal static string VehicleInfo(string id)
  {
    if (!AbstractScriptableData<VehicleData>.TryGetData(id, out var v) || v == null)
    {
      var near = AbstractScriptableData<VehicleData>.AllEntries();
      var names = new List<string>();
      foreach (var e in near)
      {
        if (e != null && ((e.name ?? "").Contains(id, StringComparison.OrdinalIgnoreCase) || (e.Identifier ?? "").Contains(id, StringComparison.OrdinalIgnoreCase)))
        {
          names.Add($"{e.name} (id {e.Identifier})");
        }
      }
      return $"no vehicle with the id {id}; similar: {string.Join(", ", names.Take(20))}";
    }
    var cfg = v.ArmyPainterArchetypeConfig;
    return $"{id}: puppet {v.PuppetPrefab?.RuntimeKey} valid {v.PuppetPrefab?.RuntimeKeyIsValid()}, painter archetype {cfg?.Identifier ?? "none"} (show {cfg?.ShowInArmyPainter}, faction {cfg?.Faction}), base {v.BaseVehicleIdentifier}";
  }

  // The Imperial Guard's units in the Painter (archetype, entity ids as variants).
  internal static readonly (string Archetype, string[] Data)[] GuardUnits =
  {
    ("imp_guardsman", new[] { "imp_guardsman_lasgun", "imp_guardsmansgt_lasgun", "imp_guardsman_flamer", "imp_guardsman_meltagun", "imp_guardsman_plasmagun", "imp_guardsman_grenadelauncher" }),
    ("imp_veteran", new[] { "imp_veteran_base" }),
    ("imp_commander", new[] { "imp_commander_base" }),
  };

  // The Guard's vehicles (GuardVehicles setting, off until painting them is verified). Dec 10 they froze the Painter:
  // they were asked for by their asset names (vehicle_imp_sentinel_*), which the data registry doesn't know, so the
  // Painter had no model to load. By their data ids (imp_sentinel_multilas, Dec 11) the Sentinel loads; its entry gets
  // the battle puppet as prefab (AddedVehicle) and AutoParts makes its parts (it has no part masks).
  internal static readonly (string Archetype, string[] Data)[] GuardVehicles =
  {
    ("imp_sentinel", new[] { "imp_sentinel_multilas", "imp_sentinel_missile", "imp_sentinel_plasmacannon" }),
    ("imp_rogaldorntank", new[] { "imp_rogaldorntank_oppressor" }),
  };

  /// <summary>The Guard's units in the Painter: infantry, and the vehicles when GuardVehicles is on.</summary>
  static IEnumerable<(string Archetype, string[] Data)> GuardList() =>
    Plugin.Cfg.GuardVehicles.Value ? GuardUnits.Concat(GuardVehicles) : GuardUnits;

  internal static bool GuardOn;

  // The game's own unit names for archetypes it never names in the Painter.
  static readonly Dictionary<string, string> NameKeys = new()
  {
    ["imp_guardsman"] = "unit_imp_guardsman_lasgun_default_name",
    ["imp_veteran"] = "unit_imp_veteran_default_name",
    ["imp_commander"] = "unit_imp_commander_default_name",
    ["imp_sentinel"] = "unit_imp_sentinel_multilas_default_name",
    ["imp_rogaldorntank"] = "unit_imp_rogaldorntank_oppressor_default_name",
    ["nec_scarabs"] = "unit_nec_scarabs_standard_default_name",
  };

  static bool _setUp;
  static ArmyPainterViewModel? _vm;

  static ArmyPainterViewModel? Vm => Studio.Painter ?? _vm;

  /// <summary>Once, when the Painter first builds a unit list: the Guard as a faction, the Necrons' scarabs.</summary>
  static void SetUpOnce(ArmyPainterViewModel vm)
  {
    if (_setUp || !Plugin.Cfg.ExtraUnits.Value || vm?.ArmyPainterSchemeService == null)
    {
      return;
    }
    _setUp = true;
    _vm = vm;
    try
    {
      Plugin.Logger.LogInfo("Units: " + GuardSetup().Replace("\n", "; "));
      Plugin.Logger.LogInfo("Units: " + ScarabSetup().Replace("\n", "; "));
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Units: setup failed: " + e.Message);
    }
  }

  static string Text(string key, string fallback)
  {
    var table = Texts();
    return table != null && table.TryGetValue(key, out var t) && !string.IsNullOrEmpty(t?.LocalizedText) ? t.LocalizedText : fallback;
  }

  static Dictionary<string, ArmyPainterArchetypeConfig> Archetypes()
  {
    var archetypes = new Dictionary<string, ArmyPainterArchetypeConfig>();
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterArchetypeConfig>()))
    {
      var a = o.Cast<ArmyPainterArchetypeConfig>();
      archetypes.TryAdd(a.Identifier ?? "", a);
    }
    return archetypes;
  }

  /// <summary>The Painter paints only the body parts an archetype names (BodyPartMapping); the Guard's name one ("body")
  /// while their masks use 0-30 for the tiles of their texture, so all 32 get a name (Andreas, Dec 10: "the only piece I
  /// can select that accepts paint is this").</summary>
  static void AllBodyParts(ArmyPainterArchetypeConfig cfg)
  {
    var old = cfg.BodyPartMapping;
    if (old != null && old.Length >= 32)
    {
      return;
    }
    var names = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStringArray(32);
    for (var i = 0; i < 32; i++)
    {
      names[i] = old != null && i < old.Length && !string.IsNullOrEmpty(old[i]) ? old[i] : $"part_{i}";
    }
    cfg.BodyPartMapping = names;
  }

  static void Name(ArmyPainterArchetypeConfig cfg)
  {
    if (string.IsNullOrEmpty(cfg.LocalizationKeyOverride) && NameKeys.TryGetValue(cfg.Identifier ?? "", out var key))
    {
      cfg.LocalizationKeyOverride = key;
    }
  }

  // The scarabs (nec_scarabs): model data and the unit exist, but no Painter archetype; one is made from the Necron
  // Warrior's, and every Necron army base gets a config for it like the Warrior's.
  internal static bool ScarabsOn;

  internal static string ScarabSetup()
  {
    var vm = Vm;
    var svc = vm?.ArmyPainterSchemeService;
    if (vm == null || svc == null)
    {
      return "Open the Painter first";
    }
    var archetypes = Archetypes();
    if (!archetypes.TryGetValue("nec_scarabs", out var scarabs))
    {
      if (!archetypes.TryGetValue("nec_warrior", out var warrior))
      {
        return "no Necron Warrior archetype";
      }
      scarabs = UnityEngine.Object.Instantiate(warrior);
      scarabs.name = "nec_scarabs";
      scarabs.Identifier = "nec_scarabs";
      scarabs.ShowInArmyPainter = true;
      scarabs.hideFlags = HideFlags.DontUnloadUnusedAsset;
      scarabs.LocalizationKeyOverride = NameKeys["nec_scarabs"];
    }
    var roots = svc._rootSchemesConfig.RootSchemeObjects;
    var added = 0;
    for (var i = 0; i < roots.Count; i++)
    {
      var r = roots[i];
      if (r?.Configs == null)
      {
        continue;
      }
      Assets.Code.UI.Ingame.Config.ArmyPainterGenericConfig? like = null;
      var has = false;
      for (var j = 0; j < r.Configs.Count; j++)
      {
        var id = r.Configs[j]?.Archetype?.Identifier;
        has |= id == "nec_scarabs";
        if (id == "nec_warrior")
        {
          like = r.Configs[j];
        }
      }
      if (like == null || has)
      {
        continue;
      }
      r.Configs.Add(new Assets.Code.UI.Ingame.Config.ArmyPainterGenericConfig
      {
        Archetype = scarabs,
        BasicModeSetup = like.BasicModeSetup,
        Data = like.Data,
        CorpseColorAssignment = like.CorpseColorAssignment,
      });
      added++;
    }
    ScarabsOn = true;
    return $"scarabs: archetype ready, configs added to {added} Necron army bases";
  }

  /// <summary>Dev step (bridge "guardsetup"): Imperial Guard as a fifth Painter faction: the faction list, a Cadian army
  /// base cloned from the Ultramarines' with a config per Guard unit (the Intercessor's colour mapping as a start), a
  /// built-in Cadian scheme, and the Guard units fed to the faction's unit list.</summary>
  internal static string GuardSetup()
  {
    var lines = new List<string>();
    var vm = Vm;
    var svc = vm?.ArmyPainterSchemeService;
    if (vm == null || svc == null)
    {
      return "Open the Painter first";
    }
    var factions = ArmyPainterViewModel._armyPainterFactions;
    if (!factions.Contains(Faction.ImperialGuard))
    {
      factions._baseList.Add(Faction.ImperialGuard);
    }
    var entries = vm.AvailableFactions;
    for (var i = 0; entries != null && i < entries.Count; i++)
    {
      lines.Add($"entry {i}: '{entries[i].Text}' icon '{entries[i].Icon}'");
    }
    if (entries != null && entries.Count < factions.Count)
    {
      entries.Add(new KingArt.Ui.Public.MVVM.DropDownImageEntry(Text("faction_imperialguard_name", "Imperial Guard"), entries[0].Icon.Replace("SpaceMarine", "ImperialGuard")));
      lines.Add("entry added: " + entries[entries.Count - 1].Text + " icon " + entries[entries.Count - 1].Icon);
    }

    var archetypes = Archetypes();
    foreach (var (arche, _) in GuardUnits)
    {
      if (archetypes.TryGetValue(arche, out var named))
      {
        Name(named);
        AllBodyParts(named);
      }
    }
    // The Painter names a faction's colour slots "painter_<faction>_<slot>"; the game has none for the Guard, so the
    // swatches showed raw keys (Dec 11): the Space Marines' names stand in.
    if (Texts() is { } texts)
    {
      var added = 0;
      var keys = new List<string>();
      foreach (var kv in texts)
      {
        if (kv.Key.StartsWith("painter_spacemarine_"))
        {
          keys.Add(kv.Key);
        }
      }
      foreach (var key in keys)
      {
        var guard = "painter_imperialguard_" + key.Substring("painter_spacemarine_".Length);
        if (!texts.ContainsKey(guard) && texts[key]?.LocalizedText is { Length: > 0 } text)
        {
          texts[guard] = new KingArt.Localization.Internal.Text.LocalizedTextData(text);
          added++;
        }
      }
      lines.Add($"{added} colour slot names for the Guard from the Space Marines'");
    }
    // Vehicles keep their own body parts; only their names (the Painter showed "imp_sentinel").
    foreach (var (arche, _) in GuardVehicles)
    {
      if (archetypes.TryGetValue(arche, out var named))
      {
        Name(named);
      }
    }
    var roots = svc._rootSchemesConfig.RootSchemeObjects;
    Assets.Code.UI.Ingame.Config.ArmyPainterRootSchemeData? template = null, cadian = null;
    for (var i = 0; i < roots.Count; i++)
    {
      if (roots[i]?.RootSchemeIdentifier == "ultramarines")
      {
        template = roots[i];
      }
      if (roots[i]?.RootSchemeIdentifier == "cadian")
      {
        cadian = roots[i];
      }
    }
    if (template == null)
    {
      return string.Join("\n", lines) + "\nno Ultramarines army base";
    }
    if (cadian == null)
    {
      cadian = UnityEngine.Object.Instantiate(template);
      cadian.name = "imp_cadian";
      cadian.RootSchemeIdentifier = "cadian";
      cadian.hideFlags = HideFlags.DontUnloadUnusedAsset;
      Assets.Code.UI.Ingame.Config.ArmyPainterGenericConfig? like = null;
      for (var i = 0; i < template.Configs.Count && like == null; i++)
      {
        if (template.Configs[i]?.Archetype?.Identifier == "spm_intercessor")
        {
          like = template.Configs[i];
        }
      }
      // Vehicles take a Space Marine vehicle's colour mapping (the first of these the army base has).
      Assets.Code.UI.Ingame.Config.ArmyPainterGenericConfig? likeVehicle = null;
      foreach (var v in new[] { "spm_predator", "spm_repulsor", "spm_gladiator", "spm_rhino", "spm_dreadnought" })
      {
        for (var i = 0; i < template.Configs.Count && likeVehicle == null; i++)
        {
          if (template.Configs[i]?.Archetype?.Identifier == v)
          {
            likeVehicle = template.Configs[i];
          }
        }
      }
      lines.Add("vehicle template: " + (likeVehicle?.Archetype?.Identifier ?? "none (the Intercessor's)"));
      var configs = new Il2CppSystem.Collections.Generic.List<Assets.Code.UI.Ingame.Config.ArmyPainterGenericConfig>();
      foreach (var (arche, _) in GuardUnits.Concat(GuardVehicles))
      {
        var from = GuardVehicles.Any(g => g.Archetype == arche) ? likeVehicle ?? like : like;
        if (from == null || !archetypes.TryGetValue(arche, out var cfg))
        {
          lines.Add("no archetype " + arche);
          continue;
        }
        configs.Add(new Assets.Code.UI.Ingame.Config.ArmyPainterGenericConfig
        {
          Archetype = cfg,
          BasicModeSetup = from.BasicModeSetup,
          Data = from.Data,
          CorpseColorAssignment = from.CorpseColorAssignment,
        });
      }
      cadian.Configs = configs;
      roots.Add(cadian);
      lines.Add($"army base cadian added with {configs.Count} units");
    }

    var builtIn = svc._builtInSchemes;
    Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData? like2 = null, scheme = null;
    for (var i = 0; i < builtIn.Count; i++)
    {
      if (builtIn[i]?.Identifier == "ultramarines")
      {
        like2 = builtIn[i];
      }
      if (builtIn[i]?.Identifier == "cadian")
      {
        scheme = builtIn[i];
      }
    }
    if (scheme == null && like2 != null)
    {
      scheme = new Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData();
      scheme.CopyScheme(like2);
      scheme.Identifier = "cadian";
      scheme.Title = Text("subfaction_cadian", "Cadians");
      // The scheme list shows a built-in scheme by "subfaction_" + its title in lower case (ultramarines: Title
      // "Ultramarines", key subfaction_ultramarines); the game has no subfaction_cadians, so it showed the bare key.
      var key = "subfaction_" + scheme.Title.ToLowerInvariant();
      if (Texts() is { } table && !table.ContainsKey(key))
      {
        table[key] = new KingArt.Localization.Internal.Text.LocalizedTextData(scheme.Title);
      }
      scheme.Faction = Faction.ImperialGuard;
      try
      {
        scheme.LoadArchetypeData(cadian);
      }
      catch (Exception e)
      {
        lines.Add("LoadArchetypeData: " + e.Message);
      }
      builtIn.Add(scheme);
      lines.Add("built-in scheme cadian added");
    }
    GuardOn = true;
    try
    {
      lines.Add($"root faction of imp_cadian: {svc.GetRootSchemeFaction("imp_cadian")}, of cadian: {svc.GetRootSchemeFaction("cadian")}");
      var fill = new Il2CppSystem.Collections.Generic.List<Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData>();
      svc.GetBuiltInSchemes(Faction.ImperialGuard, fill);
      lines.Add($"built-in schemes for the Guard: {fill.Count}");
    }
    catch (Exception e)
    {
      lines.Add("checks: " + e.Message);
    }
    return string.Join("\n", lines);
  }

  /// <summary>The game's text table (key -> text), as God Machines reads it; null before the game has loaded it.</summary>
  internal static Il2CppSystem.Collections.Generic.Dictionary<string, KingArt.Localization.Internal.Text.LocalizedTextData>? Texts()
  {
    try
    {
      var service = KingArt.GameCore.ServiceLocator.GetService<KingArt.Localization.Public.ILocalizationService>();
      return service?.TryCast<KingArt.Localization.Internal.LocalizationService>()?._textManager?._baseTable;
    }
    catch (Exception)
    {
      return null;
    }
  }

  /// <summary>For the dev bridge: text keys and texts containing a word.</summary>
  internal static string FindTexts(string word)
  {
    var table = Texts();
    if (table == null)
    {
      return "no text table";
    }
    var hits = new List<string>();
    foreach (var kv in table)
    {
      var text = kv.Value?.LocalizedText ?? "";
      if (kv.Key.Contains(word, StringComparison.OrdinalIgnoreCase) || text.Contains(word, StringComparison.OrdinalIgnoreCase))
      {
        hits.Add($"{kv.Key} = {text}");
        if (hits.Count >= 60)
        {
          break;
        }
      }
    }
    return string.Join("\n", hits);
  }

  /// <summary>For the dev bridge: the names of the body parts (x) of an archetype and of the material types (y).</summary>
  internal static string PartNames(string archetype)
  {
    var lines = new List<string>();
    if (Archetypes().TryGetValue(archetype, out var cfg) && cfg.BodyPartMapping is { } bp)
    {
      lines.Add("body parts: " + string.Join(", ", Enumerable.Range(0, bp.Length).Select(i => $"{i}={bp[i]}")));
    }
    var bakers = Studio.Scene?._bakers;
    var lib = bakers != null && bakers.Count > 0 ? bakers[0]?.Library : null;
    if (lib?._materialTypeMapping is { } mt)
    {
      lines.Add("material types: " + string.Join(", ", Enumerable.Range(0, mt.Length).Select(i => $"{i}={mt[i]}")));
    }
    return lines.Count == 0 ? "nothing for " + archetype : string.Join(" || ", lines);
  }

  internal static string Describe()
  {
    var lines = new List<string>();
    var factions = ArmyPainterViewModel._armyPainterFactions;
    var names = new List<string>();
    for (var i = 0; factions != null && i < factions.Count; i++)
    {
      names.Add(factions[i].ToString());
    }
    lines.Add("Painter factions: " + string.Join(", ", names));
    var archetypes = new List<string>();
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterArchetypeConfig>()))
    {
      var a = o.Cast<ArmyPainterArchetypeConfig>();
      archetypes.Add($"{a.Identifier} ({a.Faction}{(a.ShowInArmyPainter ? "" : ", hidden")}{(string.IsNullOrEmpty(a.LocalizationKeyOverride) ? "" : ", name key " + a.LocalizationKeyOverride)})");
    }
    archetypes.Sort();
    lines.Add($"archetype configs loaded ({archetypes.Count}): " + string.Join("; ", archetypes));
    var roots = new List<string>();
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Assets.Code.UI.Ingame.Config.ArmyPainterRootSchemeData>()))
    {
      var r = o.Cast<Assets.Code.UI.Ingame.Config.ArmyPainterRootSchemeData>();
      var arche = new List<string>();
      for (var i = 0; r.Configs != null && i < r.Configs.Count; i++)
      {
        arche.Add(r.Configs[i]?.Archetype?.Identifier ?? "?");
      }
      roots.Add($"{r.RootSchemeIdentifier} ({r.name}, show {r.ShowInGame}, {arche.Count} units{(arche.Any(x => x.StartsWith("imp_") || x == "spm_primarch" || x == "nec_scarabs") ? ": " + string.Join(",", arche.Where(x => x.StartsWith("imp_") || x == "spm_primarch" || x == "nec_scarabs")) : "")})");
    }
    roots.Sort();
    lines.Add($"army bases ({roots.Count}): " + string.Join("; ", roots));
    lines.Add($"last refresh added {Added.Count}: " + string.Join(" | ", Added));
    return string.Join("\n", lines);
  }
}
