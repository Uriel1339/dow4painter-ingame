using Assets.Code.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using HarmonyLib;
using Il2CppInterop.Runtime;
using KingArt.BattleLib.Config;
using KingArt.Data;
using BepInEx.Unity.IL2CPP.Utils;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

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

  /// <summary>Dec 25 (unit coverage, UnitCoverage): every archetype the Painter's unit lists showed this session, with
  /// the army whose list it was in, and the armies whose lists were built.</summary>
  internal static readonly Dictionary<string, string> Listed = new();
  internal static readonly HashSet<Faction> ListsBuilt = new();

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.RefreshModelsForFaction))]
  static void Refreshing(ArmyPainterViewModel __instance)
  {
    SetUpOnce(__instance);
    Added.Clear();
    _injected = false;
    _listOf = null;
  }

  // Nulpherus-1 turned in place (Andreas, Dec 20: "his whole model slides all over the place"): his preview clip (a
  // cutscene's talking head) holds him about 5.5 m in front of and 1.2 m beside the model's pivot, and the Painter turns
  // the model about that pivot. After each animation step his skeleton's root bone moves back by that offset.
  static IntPtr _centred;
  static bool _centreFound;
  static Vector3 _centreOffset, _baseLocal, _lastSet;
  static Transform? _centreBone;
  // Dec 26: the Alpha Squig's preview clip does the same (9.5 m off the pivot); his fifteen battle animations don't, so
  // the offset is measured again for each pose.
  static string _centrePose = "";
  static float _centreAt;

  /// <summary>LateUpdate while the Painter is open: Nulpherus-1's and the Alpha Squig's bodies over the model's pivot.</summary>
  internal static void HoldCentre()
  {
    var model = Studio.Model;
    if (model == null || Studio.Scene?._archetype?.Identifier is not (Nulpherus or AlphaSquig))
    {
      _centred = IntPtr.Zero;
      return;
    }
    if (model.Pointer != _centred)
    {
      _centred = model.Pointer;
      _centreFound = false;
      _centreBone = null;
      _centrePose = Studio.Pose.Name;
      _centreAt = 0f;
    }
    if (_centrePose != Studio.Pose.Name)
    {
      _centrePose = Studio.Pose.Name;
      if (_centreFound && _centreBone != null && !_centreBone.WasCollected && _centreBone.localPosition == _lastSet)
      {
        _centreBone.localPosition = _baseLocal;
      }
      _centreFound = false;
      // Past the blend into the new pose.
      _centreAt = Time.unscaledTime + 0.4f;
    }
    if (!_centreFound)
    {
      if (Time.unscaledTime < _centreAt)
      {
        return;
      }
      // Measured once the clip has moved him (the bind pose stands on the pivot).
      var smr = model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false).FirstOrDefault()?.Cast<SkinnedMeshRenderer>();
      if (smr == null || smr.rootBone == null)
      {
        return;
      }
      var c = model.InverseTransformPoint(smr.bounds.center);
      if (new Vector2(c.x, c.z).magnitude < 0.5f)
      {
        return;
      }
      _centreOffset = new Vector3(c.x, Studio.Scene?._archetype?.Identifier == AlphaSquig ? Sunk(model) : 0f, c.z);
      _centreBone = smr.rootBone;
      _centreFound = true;
      _lastSet = new Vector3(float.NaN, 0f, 0f);
      Plugin.Logger.LogInfo($"Units: {Studio.Scene?._archetype?.Identifier} moved {new Vector2(_centreOffset.x, _centreOffset.z).magnitude:0.00} m onto the turning point and {-_centreOffset.y:0.00} m up ({_centreBone.name})");
    }
    var bone = _centreBone;
    if (bone == null || bone.WasCollected)
    {
      _centreFound = false;
      return;
    }
    var lp = bone.localPosition;
    // A fresh pose from the animation (or a bone it doesn't move, still where this put it last frame).
    if (lp != _lastSet)
    {
      _baseLocal = lp;
    }
    var world = model.TransformVector(_centreOffset);
    _lastSet = _baseLocal - (bone.parent != null ? bone.parent.InverseTransformVector(world) : world);
    bone.localPosition = _lastSet;
  }

  /// <summary>How far the posed body reaches below the model's own ground, as a height (0 or less). Dec 26 (Andreas: "stuck
  /// in the ground"): the Alpha Squig's preview clip also holds him too low. Never above 0: a pose in the air stays there.</summary>
  static float Sunk(Transform model)
  {
    var low = 0f;
    foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
    {
      var smr = c.Cast<SkinnedMeshRenderer>();
      if (smr == null || !smr.enabled || smr.sharedMesh == null)
      {
        continue;
      }
      var mesh = new Mesh();
      try
      {
        smr.BakeMesh(mesh, false);
        // The copy holds the scale already: only its place and turn are left.
        var at = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
        var toModel = model.worldToLocalMatrix * at;
        foreach (var v in mesh.vertices)
        {
          low = Math.Min(low, toModel.m10 * v.x + toModel.m11 * v.y + toModel.m12 * v.z + toModel.m13);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Units: {smr.name} not measured against the ground: {e.Message}");
      }
      finally
      {
        UnityEngine.Object.Destroy(mesh);
      }
    }
    return low;
  }

  /// <summary>The end of the unit list: God Machines' units (Andreas, Dec 26: "all titan units should be on the bottom of
  /// the list, not on top"; the Gargant came first), then the campaign units this mod adds (Dec 20: Nulpherus-1 below the
  /// Titans, "kinda useless and just for fun"). The list keeps the order the units went in, so they move afterwards.</summary>
  [HarmonyPostfix, HarmonyPriority(Priority.Last), HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.RefreshModelsForFaction))]
  static void Refreshed(ArmyPainterViewModel __instance)
  {
    try
    {
      if (__instance.AvailableModels is not { } list || __instance._currentConfigDataDictionary is not { } configs)
      {
        return;
      }
      var titans = new List<string>();
      var campaign = new List<string>();
      for (var i = 0; i < list.Count; i++)
      {
        var name = list[i];
        if (name == null || !configs.TryGetValue(name, out var config) || config == null)
        {
          continue;
        }
        var id = config.Identifier;
        if (Studio.Titans.Of(id) != null)
        {
          titans.Add(name);
        }
        else if (CampaignUnits.Any(u => u.Id == id))
        {
          campaign.Add(name);
        }
      }
      var last = titans.Concat(campaign).ToList();
      if (last.Count == 0 || last.Count == list.Count)
      {
        return;
      }
      var first = list[0];
      foreach (var name in last)
      {
        var from = list.IndexOf(name);
        if (from >= 0 && from < list.Count - 1)
        {
          list.Move(from, list.Count - 1);
        }
      }
      // The game picks the first entry before this runs: keep the faction's own first unit selected.
      if (last.Contains(first) && __instance.SelectedModel == first)
      {
        __instance.SelectedModel = list[0];
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Units: Titans and campaign units not moved to the end: " + e.Message);
    }
  }

  // Units the game sets up for the Painter (model data, a place in every army base of their faction) but hides: The Lion
  // (spm_primarch; campaign and Last Stand only).
  static readonly HashSet<string> Unhide = new() { "spm_primarch" };

  // Dev experiment (bridge "unitsexp archetype:dataId,..."): units injected into the list of the faction on show.
  internal static readonly List<(string Archetype, string Data)> Inject = new();
  // The dev bridge's own (kept across faction changes).
  internal static readonly List<(string Archetype, string Data)> DevInject = new();
  static bool _injecting, _injected;
  // The army whose list is being built: the refresh's first call. Dec 28: narfman0's DoW4 Factions fills its armies' lists
  // with calls for the army it borrows from (T'au: Adeptus Mechanicus) inside that first call, so Nulpherus-1 went into
  // the T'au list. First, so the army is known before its prefix makes those calls.
  static Faction? _listOf;

  [HarmonyPrefix, HarmonyPriority(Priority.First), HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.TryAddArchetype))]
  static void Adding(ArmyPainterViewModel __instance, ArmyPainterArchetypeConfig archetypeConfig, string dataIdentifier, Il2CppSystem.Collections.Generic.List<KingArt.BattleLib.PuppetVariant.PuppetVariant> puppetVariants, Faction currentFaction)
  {
    _listOf ??= currentFaction;
    var borrowed = _listOf != currentFaction;
    if (!_injecting && !_injected && !borrowed && (GuardOn || ScarabsOn || CampaignOn))
    {
      Inject.Clear();
      if (GuardOn && currentFaction == Faction.ImperialGuard)
      {
        foreach (var (arche, data) in GuardList())
        {
          foreach (var d in data)
          {
            Inject.Add((arche, d));
          }
        }
      }
      else if (ScarabsOn && currentFaction == Faction.Necron)
      {
        Inject.Add(("nec_scarabs", "nec_scarabs_standard"));
      }
      else if (CampaignOn && currentFaction == Faction.AdeptusMechanicus)
      {
        Inject.Add((Nulpherus, "adm_tchpriestuniq_base"));
      }
      else if (CampaignOn && currentFaction == Faction.Ork)
      {
        Inject.Add((AlphaSquig, AlphaSquigData));
      }
    }
    if (!_injecting && !_injected && !borrowed)
    {
      Inject.AddRange(DevInject);
    }
    if (!_injecting && !_injected && !borrowed && Inject.Count > 0)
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
    ListsBuilt.Add(currentFaction);
    if (archetypeConfig is { ShowInArmyPainter: true } shown && !string.IsNullOrEmpty(shown.Identifier))
    {
      Listed[shown.Identifier] = currentFaction.ToString();
    }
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
    if (_injecting && archetypeConfig != null && CampaignPrefabs.ContainsKey(dataIdentifier ?? ""))
    {
      AddedCampaign(__instance, archetypeConfig, dataIdentifier!);
      return;
    }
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
          if (archetypeConfig.Identifier == AlphaSquig && _squigClip != null)
          {
            sub.OverrideClip = _squigClip;
          }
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

  /// <summary>Dev bridge "modelinfo id": an infantry unit's data (ModelData) and its Painter archetype config, which
  /// battles use to find the unit's paint in a scheme. Unknown ids list the entries whose name or id contains it.</summary>
  internal static string ModelInfo(string id)
  {
    if (!AbstractScriptableData<ModelData>.TryGetData(id, out var m) || m == null)
    {
      var names = new List<string>();
      foreach (var e in AbstractScriptableData<ModelData>.AllEntries())
      {
        if (e != null && ((e.name ?? "").Contains(id, StringComparison.OrdinalIgnoreCase) || (e.Identifier ?? "").Contains(id, StringComparison.OrdinalIgnoreCase)))
        {
          names.Add($"{e.name} (id {e.Identifier}, archetype {e.ArmyPainterArchetypeConfig?.Identifier ?? "none"})");
        }
      }
      return $"no unit data with the id {id}; similar: {string.Join(", ", names.Take(20))}";
    }
    var cfg = m.ArmyPainterArchetypeConfig;
    return $"{id} ({m.name}): painter archetype {cfg?.Identifier ?? "none"} (show {cfg?.ShowInArmyPainter}, faction {cfg?.Faction}); unit data show {m.ShowInArmyPainter}, painter id {m.ArmyPainterIdentifier}, variants {m.PuppetPrefabVariants?.Count}, extra {m.ArmyPainterExtraVariants?.Count}";
  }

  /// <summary>Dev bridge "schemekeys id [filter]": the unit types a saved scheme has paint for.</summary>
  internal static string SchemeKeys(string arg)
  {
    var w = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var svc = Assets.Code.ArmyPainter.IArmyPainterSchemeService.Instance?.TryCast<Assets.Code.ArmyPainter.ArmyPainterSchemeService>();
    var customs = svc?._customSchemes;
    for (var i = 0; w.Length > 0 && customs != null && i < customs.Count; i++)
    {
      var d = customs[i];
      if (d?.Identifier != w[0] || d.ArchetypeDataDictionary == null)
      {
        continue;
      }
      var keys = new List<string>();
      foreach (var kv in d.ArchetypeDataDictionary)
      {
        if (w.Length < 2 || kv.Key.Contains(w[1]))
        {
          keys.Add(kv.Key);
        }
      }
      return $"'{d.Title}' ({d.Faction}): {keys.Count} unit types: {string.Join(",", keys)}";
    }
    return "no saved scheme " + arg;
  }

  /// <summary>Dev bridge "modelshow id 0|1": sets the unit data's own ShowInArmyPainter.</summary>
  internal static string ModelShow(string arg)
  {
    var w = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (w.Length < 2 || !AbstractScriptableData<ModelData>.TryGetData(w[0], out var m) || m == null)
    {
      return "modelshow <unit data id> 0|1";
    }
    m.ShowInArmyPainter = w[1] == "1";
    return ModelInfo(w[0]);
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
    // Dec 22 (Andreas: the Imperial Guard mod's artillery, AstraFieldHQ's Astra Field Battery, a clone of this
    // structure, was missing): the Field Ordnance Battery. The game has its Painter model data (imp_ordnance_LOD0, no
    // part masks: AutoParts) but no Painter archetype; OrdnanceArchetype makes one.
    (Ordnance, new[] { "bdg_imp_ordnance_bombast_s1" }),
  };

  const string Ordnance = "imp_ordnance";

  /// <summary>The Field Ordnance Battery's Painter archetype: a copy of the Scout Sentinel's (a Guard vehicle the Painter
  /// paints through AutoParts), else the Drop Pod's (a structure), made once (as the scarabs').</summary>
  static void OrdnanceArchetype(Dictionary<string, ArmyPainterArchetypeConfig> archetypes, List<string> lines)
  {
    if (archetypes.ContainsKey(Ordnance))
    {
      return;
    }
    var like = archetypes.GetValueOrDefault("imp_sentinel") ?? archetypes.GetValueOrDefault("spm_droppod");
    if (like == null)
    {
      lines.Add("no archetype to copy for " + Ordnance);
      return;
    }
    var cfg = UnityEngine.Object.Instantiate(like);
    cfg.name = Ordnance;
    cfg.Identifier = Ordnance;
    cfg.Faction = Faction.ImperialGuard;
    cfg.ShowInArmyPainter = true;
    cfg.hideFlags = HideFlags.DontUnloadUnusedAsset;
    cfg.LocalizationKeyOverride = NameKeys[Ordnance];
    archetypes[Ordnance] = cfg;
    lines.Add($"archetype {Ordnance} made from {like.Identifier}'s");
  }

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
    // "Field Ordnance Battery"
    [Ordnance] = "bdg_imp_ordnance_bombast_s1_name",
    ["nec_scarabs"] = "unit_nec_scarabs_standard_default_name",
    // "Nulpherus-1" (the unit's name).
    ["adm_tchpriestuniq"] = "unit_adm_tchpriestuniq_default_name",
    // "Alpha Squig" (CampaignSetup adds the text; the game's own name for him is "Squigosaur", which the list has).
    ["ork_alphasquiguniq"] = "dow4painter_alphasquig_name",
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
      // The campaign character's archetype first.
      Plugin.Logger.LogInfo("Units: " + CampaignSetup().Replace("\n", "; "));
      Plugin.Logger.LogInfo("Units: " + GuardSetup().Replace("\n", "; "));
      Plugin.Logger.LogInfo("Units: " + ScarabSetup().Replace("\n", "; "));
      Plugin.Logger.LogInfo("Units: " + CampaignRoots().Replace("\n", "; "));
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
  static ArmyPainterArchetypeConfig? _scarabs;

  internal static string ScarabSetup()
  {
    // The Painter's scheme service, or the game's (battles loaded without opening the Painter first).
    var svc = Vm?.ArmyPainterSchemeService ?? IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();
    if (svc?._rootSchemesConfig?.RootSchemeObjects == null)
    {
      return "no scheme service yet";
    }
    var archetypes = Archetypes();
    if (!archetypes.TryGetValue("nec_scarabs", out var scarabs))
    {
      var warrior = archetypes.GetValueOrDefault("nec_warrior");
      if (warrior == null && AbstractScriptableData<ModelData>.TryGetData("nec_warrior_gaussflayer", out var w) && w != null)
      {
        warrior = w.ArmyPainterArchetypeConfig;
      }
      if (warrior == null)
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
    _scarabs = scarabs;
    return $"scarabs: archetype ready, configs added to {added} Necron army bases; {ScarabBattle(false)}";
  }

  /// <summary>
  /// Battles find a unit's paint through its unit data's archetype config (Bizzle02, Dec 20: scarabs in battle stay
  /// beige with green eyes after painting them): the scarabs' unit data gets ours, so a scheme with scarab paint shows
  /// it in battle (one without keeps the game's look). Each battle load (BattleHook) sets it up, without the Painter
  /// opened first; multiplayer battles keep the game's (no archetype: stock scarabs).
  /// </summary>
  internal static string ScarabBattle(bool multiplayer)
  {
    if (!AbstractScriptableData<ModelData>.TryGetData("nec_scarabs_standard", out var unit) || unit == null)
    {
      return "battle unit data nec_scarabs_standard not found";
    }
    var now = unit.ArmyPainterArchetypeConfig;
    if (multiplayer || !Plugin.Cfg.ExtraUnits.Value)
    {
      if (now != null && _scarabs != null && now.Pointer == _scarabs.Pointer)
      {
        unit.ArmyPainterArchetypeConfig = null;
        return "battle unit data back to the game's (no archetype)";
      }
      return "battle unit data left as the game's";
    }
    if (_scarabs == null && !ScarabSetup().StartsWith("scarabs:"))
    {
      return "scarab archetype not ready";
    }
    if (now == null)
    {
      unit.ArmyPainterArchetypeConfig = _scarabs;
      return "battle unit data had no archetype, now nec_scarabs";
    }
    return $"battle unit data keeps its archetype {now.Identifier}";
  }

  // The campaign's character (Andreas, Dec 19): Magos Dominus Nulpherus-1 (adm_tchpriestuniq) with the Adeptus
  // Mechanicus. He has Painter model data (adm_tchpriestuniq_LOD0/LOD3) but no Painter archetype, and part masks that are
  // all zero (AutoParts makes his parts from the UV islands, the colours and the bones). He has unit data
  // (adm_tchpriestuniq_base, WorkInProgress3DModel): his archetype is the Technoarcheologist's, his preview his own
  // talking-head clip (the dialogue portraits' animation). Governor Augusta Vorn (imp_governor) came out Dec 19 evening
  // (Andreas: "vorn really has no legs and her face is weird too. so that one is unusable"): her model is a dialogue
  // portrait bust. She had no unit data; her prefab was imp_governor_base.prefab, GUID 44372a040d86b764ca09185ecf31f64b,
  // on the Commander's archetype (83 of her 84 bone paths are his).
  internal const string Nulpherus = "adm_tchpriestuniq";
  // The Alpha Squig (Andreas, Dec 26: "so same as Nulpherus-1... just add them...? lol"): a campaign vehicle with
  // Painter model data (ork_alphasquiguniq_LOD0/LOD3), no Painter archetype and masks that name no part (AutoParts).
  // Archetype and army base configs start from the Squigosaur's; his battle puppet is his prefab (AddedVehicle), his
  // preview his own ui_idle clip. Painter only, as Nulpherus-1: battles keep the game's look.
  internal const string AlphaSquig = "ork_alphasquiguniq";
  const string AlphaSquigData = "ork_alphasquiguniq_base";
  const string AlphaSquigClipGuid = "64f0dd67054183f4b96c217d4933bc1d";

  // The added campaign units: archetype, the one it is copied from, and that one's stand-in.
  static readonly (string Id, string From, string Also)[] CampaignUnits =
  {
    (Nulpherus, "adm_tchnoarch", "adm_skimarshal"),
    (AlphaSquig, "ork_beastbosssquig", "ork_squighogboy"),
  };

  /// <summary>A unit this mod adds to the Painter without touching its unit data: its archetype and army.</summary>
  internal static (string Archetype, Faction Faction)? OwnUnit(string data) => !CampaignOn ? null : data switch
  {
    "adm_tchpriestuniq_base" => (Nulpherus, Faction.AdeptusMechanicus),
    AlphaSquigData => (AlphaSquig, Faction.Ork),
    _ => null,
  };

  internal static bool CampaignOn;
  // Unit data ids with the prefab to load (GUID; null: the unit data's own).
  static readonly Dictionary<string, string?> CampaignPrefabs = new()
  {
    ["adm_tchpriestuniq_base"] = null,
  };
  // Nulpherus's ui_talkinghead.anim (adm_tchpriestuniq/adm_tchpriestuniq_base/ui).
  const string NulpherusClipGuid = "4294cd24ad251ca489501079d7fc0998";
  static AnimationClip? _nulpherusClip;
  static string _clipState = "not asked for";
  static readonly List<string> CampaignNotes = new();

  /// <summary>The campaign units' archetypes, each cloned from a unit of the same army (CampaignUnits).</summary>
  internal static string CampaignSetup()
  {
    var lines = new List<string>();
    var archetypes = Archetypes();
    if (Texts() is { } texts && !texts.ContainsKey(NameKeys[AlphaSquig]))
    {
      texts[NameKeys[AlphaSquig]] = new KingArt.Localization.Internal.Text.LocalizedTextData("Alpha Squig");
    }
    foreach (var (id, from, also) in CampaignUnits)
    {
      if (archetypes.ContainsKey(id))
      {
        lines.Add($"{id}: archetype there");
        continue;
      }
      if (!archetypes.TryGetValue(from, out var source) && !archetypes.TryGetValue(also, out source))
      {
        lines.Add($"{id}: no {from} archetype to start from");
        continue;
      }
      var cfg = UnityEngine.Object.Instantiate(source);
      cfg.name = id;
      cfg.Identifier = id;
      cfg.ShowInArmyPainter = true;
      cfg.hideFlags = HideFlags.DontUnloadUnusedAsset;
      cfg.LocalizationKeyOverride = NameKeys[id];
      // The source unit's own animations for its models aren't his.
      cfg.AnimationOverrides = new Il2CppSystem.Collections.Generic.List<AnimationOverride>();
      AllBodyParts(cfg);
      // Dec 19 in game: Nulpherus-1 (5.3 m with his staff) touched the top of the screen at the Technoarcheologist's 14 m.
      if (id == Nulpherus)
      {
        cfg.CameraDistance = Math.Max(cfg.CameraDistance, 18f);
      }
      // Dec 26 in game: the squig (4.5 m, no rider) sat at the bottom of the picture at the Squigosaur's 30 m and 3.7 m.
      if (id == AlphaSquig)
      {
        cfg.CameraDistance = 24f;
        cfg.FocalPointHeight = 1.9f;
      }
      lines.Add($"{id}: archetype from {source.Identifier} ({Text(NameKeys[id], id)}), camera distance {cfg.CameraDistance}, focal height {cfg.FocalPointHeight}");
    }
    CampaignOn = true;
    LoadNulpherusClip();
    LoadSquigClip();
    CampaignNotes.Clear();
    CampaignNotes.AddRange(lines);
    return string.Join("\n", lines);
  }

  /// <summary>The campaign units' configs in every army base of their army (like the unit they are copied from).</summary>
  internal static string CampaignRoots()
  {
    var svc = Vm?.ArmyPainterSchemeService;
    if (svc == null)
    {
      return "Open the Painter first";
    }
    var archetypes = Archetypes();
    var lines = new List<string>();
    foreach (var (id, like1, like2) in CampaignUnits)
    {
      if (!archetypes.TryGetValue(id, out var cfg))
      {
        continue;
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
        Assets.Code.UI.Ingame.Config.ArmyPainterGenericConfig? like = null, second = null;
        var has = false;
        for (var j = 0; j < r.Configs.Count; j++)
        {
          var a = r.Configs[j]?.Archetype?.Identifier;
          has |= a == id;
          like = a == like1 ? r.Configs[j] : like;
          second = a == like2 ? r.Configs[j] : second;
        }
        like ??= second;
        if (like == null || has)
        {
          continue;
        }
        r.Configs.Add(new Assets.Code.UI.Ingame.Config.ArmyPainterGenericConfig
        {
          Archetype = cfg,
          BasicModeSetup = like.BasicModeSetup,
          Data = like.Data,
          CorpseColorAssignment = like.CorpseColorAssignment,
        });
        added++;
      }
      lines.Add($"{id}: configs added to {added} army bases");
    }
    CampaignNotes.AddRange(lines);
    return string.Join("\n", lines);
  }

  /// <summary>An injected campaign character's entry: a prefab by GUID where CampaignPrefabs names one, and
  /// Nulpherus's talking-head clip once loaded.</summary>
  static void AddedCampaign(ArmyPainterViewModel vm, ArmyPainterArchetypeConfig cfg, string data)
  {
    try
    {
      var map = vm._modelSubModelIdentifierMapping;
      if (map == null || !map.ContainsKey(cfg))
      {
        Added.Add($"inject: {data}: no entry");
        return;
      }
      var list = map[cfg];
      for (var i = 0; i < list.Count; i++)
      {
        var sub = list[i];
        if (sub == null || sub.ModelIdentifier != data)
        {
          continue;
        }
        if (CampaignPrefabs[data] is { } guid && (sub.OverridePrefab == null || !sub.OverridePrefab.RuntimeKeyIsValid()))
        {
          sub.OverridePrefab = new AssetReferenceGameObject(guid);
          Added.Add($"inject: {data} gets its prefab {guid}");
        }
        if (cfg.Identifier == Nulpherus && _nulpherusClip != null)
        {
          sub.OverrideClip = _nulpherusClip;
        }
      }
    }
    catch (Exception e)
    {
      Added.Add($"inject: {data} prefab: {e.Message}");
    }
  }

  static AnimationClip? _squigClip;
  static bool _squigClipAsked;

  static void LoadSquigClip()
  {
    if (_squigClipAsked || Driver.Instance == null)
    {
      return;
    }
    _squigClipAsked = true;
    Driver.Instance.StartCoroutine(LoadSquig());
  }

  static System.Collections.IEnumerator LoadSquig()
  {
    AsyncOperationHandle<AnimationClip> h;
    try
    {
      h = new AssetReferenceT<AnimationClip>(AlphaSquigClipGuid).LoadAssetAsync();
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Units: the Alpha Squig's preview clip failed: " + e.Message);
      yield break;
    }
    var waited = 0f;
    while (!h.IsDone && waited < 15f)
    {
      waited += Time.unscaledDeltaTime;
      yield return null;
    }
    if (!h.IsDone || h.Status != AsyncOperationStatus.Succeeded || h.Result == null)
    {
      Plugin.Logger.LogInfo("Units: the Alpha Squig's preview clip " + (h.IsDone ? "failed: " + h.Status : "timed out"));
      yield break;
    }
    _squigClip = h.Result;
    _squigClip.hideFlags = HideFlags.DontUnloadUnusedAsset;
    if (Archetypes().TryGetValue(AlphaSquig, out var cfg))
    {
      cfg.PreviewAnimation = _squigClip;
      cfg.DecalPreviewAnimation = _squigClip;
    }
    Plugin.Logger.LogInfo($"Units: the Alpha Squig's preview clip loaded ({_squigClip.name}, {_squigClip.length:0.0} s)");
  }

  static void LoadNulpherusClip()
  {
    if (_nulpherusClip != null || _clipState == "loading" || Driver.Instance == null)
    {
      return;
    }
    _clipState = "loading";
    Driver.Instance.StartCoroutine(LoadClip());
  }

  static System.Collections.IEnumerator LoadClip()
  {
    AsyncOperationHandle<AnimationClip> h;
    try
    {
      h = new AssetReferenceT<AnimationClip>(NulpherusClipGuid).LoadAssetAsync();
    }
    catch (Exception e)
    {
      _clipState = "failed: " + e.Message;
      Plugin.Logger.LogInfo("Units: Nulpherus-1's preview clip: " + _clipState);
      yield break;
    }
    var waited = 0f;
    while (!h.IsDone && waited < 15f)
    {
      waited += Time.unscaledDeltaTime;
      yield return null;
    }
    if (!h.IsDone || h.Status != AsyncOperationStatus.Succeeded || h.Result == null)
    {
      _clipState = h.IsDone ? "failed: " + h.Status : "timed out";
      Plugin.Logger.LogInfo("Units: Nulpherus-1's preview clip: " + _clipState);
      yield break;
    }
    _nulpherusClip = h.Result;
    _nulpherusClip.hideFlags = HideFlags.DontUnloadUnusedAsset;
    _clipState = $"loaded ({_nulpherusClip.name}, {_nulpherusClip.length:0.0} s)";
    if (Archetypes().TryGetValue(Nulpherus, out var cfg))
    {
      cfg.PreviewAnimation = _nulpherusClip;
      cfg.DecalPreviewAnimation = _nulpherusClip;
    }
    Plugin.Logger.LogInfo("Units: Nulpherus-1's preview clip " + _clipState);
  }

  /// <summary>Dev bridge "studio campaignunits": the campaign characters' archetypes, army bases and entries.</summary>
  internal static string CampaignDescribe()
  {
    var lines = new List<string> { $"campaign units {(CampaignOn ? "set up" : "not set up (ExtraUnits off or the Painter not opened yet)")}" };
    lines.AddRange(CampaignNotes);
    var archetypes = Archetypes();
    foreach (var (id, _, _) in CampaignUnits)
    {
      if (!archetypes.TryGetValue(id, out var cfg))
      {
        lines.Add($"{id}: no archetype");
        continue;
      }
      var parts = cfg.BodyPartMapping;
      lines.Add($"{id}: name '{Text(cfg.LocalizationKeyOverride ?? "", "?")}', faction {cfg.Faction}, show {cfg.ShowInArmyPainter}, preview {cfg.PreviewAnimation?.name ?? "none"}, decal preview {cfg.DecalPreviewAnimation?.name ?? "none"}, {parts?.Length ?? 0} body part names, camera distance {cfg.CameraDistance}, focal height {cfg.FocalPointHeight}");
    }
    lines.Add("Nulpherus-1's talking-head clip: " + _clipState);
    if (Vm?._modelSubModelIdentifierMapping is { } map)
    {
      foreach (var kv in map)
      {
        var arch = kv.Key?.Identifier;
        if (arch != Nulpherus && arch != AlphaSquig || kv.Value == null)
        {
          continue;
        }
        for (var i = 0; i < kv.Value.Count; i++)
        {
          var sub = kv.Value[i];
          lines.Add($"listed: {arch} {sub?.ModelIdentifier}, prefab {sub?.OverridePrefab?.RuntimeKey}, clip {sub?.OverrideClip?.name ?? "the archetype's"}");
        }
      }
    }
    lines.AddRange(Added.Where(a => a.Contains("tchpriestuniq") || a.Contains(AlphaSquig)));
    return string.Join("\n", lines);
  }

  /// <summary>The name of an installed narfman0 pack (DoW4 Factions) that is an Imperial Guard army, else null (Andreas,
  /// Dec 28: "load those models instead for painting since those would be used"). Read by reflection only.</summary>
  static string? GuardMod()
  {
    try
    {
      const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
        | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance;
      var packs = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "DoW4Factions")?.GetType("DoW4Factions.Packs", false);
      if (packs?.GetField("All", Any)?.GetValue(null) is not System.Collections.IEnumerable all)
      {
        return null;
      }
      foreach (var pack in all)
      {
        var name = pack?.GetType().GetField("Name", Any)?.GetValue(pack) as string ?? "";
        if (new[] { "Imperial Guard", "Astra Militarum" }.Any(x => name.Contains(x, StringComparison.OrdinalIgnoreCase)))
        {
          return name;
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Units: looking for a faction mod's Guard: " + e.Message);
    }
    return null;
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
    // A faction mod's own Guard is what gets played then: its entry is the one to paint, ours stays out of the list. The
    // army base and the Cadian scheme below are still made, so saved Guard schemes stay valid.
    var theirs = GuardMod();
    if (theirs != null)
    {
      lines.Add($"'{theirs}' (DoW4 Factions) brings its own Imperial Guard: no entry of ours");
    }
    else if (!factions.Contains(Faction.ImperialGuard))
    {
      factions._baseList.Add(Faction.ImperialGuard);
    }
    var entries = theirs != null ? null : vm.AvailableFactions;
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
    OrdnanceArchetype(archetypes, lines);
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
