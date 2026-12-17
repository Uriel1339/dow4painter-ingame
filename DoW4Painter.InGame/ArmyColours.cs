using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using HarmonyLib;
using KingArt.BattleLib.Config;
using KingArt.BattleLib.Factions;

namespace DoW4Painter.InGame;

/// <summary>
/// Armies in your colours (Andreas, Dec 11: "sounds good on all the campaign/conquest/artificial stuff"; the idea of
/// Kalabaster's Campaign / Conquest / Artificial Colours, Nexus 44, in our own code).
/// How the game picks an army's scheme (ArmyPainterSchemeService, decompiled Dec 11): GetSchemeFromBattleSlotConfig
/// takes the slot's chosen scheme (SetSchemeIdentifier), then the player's active scheme for the faction, then the
/// mission's and faction's own; in campaign battles (prioritizeCustomScheme off) only the latter, and campaign missions
/// set SetSchemeIdentifier to their story scheme themselves ("cadian" for the Guard in Ork Hunt, Dec 11).
/// Campaign settings are off by default (Andreas, Dec 11) and have checkboxes on the campaign screens (CampaignSwitch).
/// - Campaign, your army (CampaignOwnScheme): the scheme the game picked is swapped for your active scheme of that
///   faction, when that is one of your own (a built-in active scheme leaves the story colours).
/// - Campaign, other armies (CampaignOtherArmies): the same for armies of the other factions (with AiRandomSchemes, a
///   random one of your schemes for their faction instead); armies of your own faction keep the story colours, so
///   allies stay told apart.
/// - AI armies with no scheme chosen in skirmish and in battles started by other mods such as conquest campaigns
///   (AiRandomSchemes): a random one of your schemes for their faction, the same for the whole battle.
/// - Units of another faction in your army, e.g. Astra Field HQ's Guardsmen in a Space Marine army (OtherFactionUnits):
///   your active scheme for their faction instead of its default.
/// Multiplayer and Last Stand battles are never touched. Only your screen shows any of this: schemes live on your PC.
/// </summary>
[HarmonyPatch]
internal static class ArmyColours
{
  static readonly Random Dice = new();
  // Battle setup -> the slots already given a random scheme (or found to need none), so each slot is decided once.
  static IntPtr _setup;
  static readonly HashSet<int> Decided = new();

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.GetSchemeFromBattleSlotConfig))]
  static void Choose(ArmyPainterSchemeService __instance, BattleSetup battleSetup)
  {
    using var perf = Perf.Measure(Perf.ColoursSlot);
    try
    {
      if (battleSetup != null && Touchable(battleSetup) && !Story(battleSetup))
      {
        AssignRandom(__instance, battleSetup);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Army colours: " + e.Message);
    }
  }

  /// <summary>Campaign battles: the game's pick swapped for yours, per the settings. Other battles: units of another
  /// faction in your army get your scheme for their faction (OtherFactionUnits).</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.GetSchemeFromBattleSlotConfig))]
  static void Campaign(ArmyPainterSchemeService __instance, BattleSetup battleSetup, BattleSlotId battleSlot, ref ArmyPainterSchemeData __result)
  {
    using var perf = Perf.Measure(Perf.ColoursSlot);
    try
    {
      Trace("GetSchemeFromBattleSlotConfig", battleSetup, (int)battleSlot, __result);
      if (__result == null || battleSetup == null || !Touchable(battleSetup))
      {
        return;
      }
      if (battleSlot == KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID)
      {
        _playerScheme = (battleSetup.Pointer, __result.Identifier);
      }
      if (!Story(battleSetup))
      {
        if (OtherFactionUnits(__instance, battleSetup, (int)battleSlot, __result.Faction) is { } ally)
        {
          __result = ally;
        }
        return;
      }
      var mine = CampaignScheme(__instance, battleSetup, (int)battleSlot, __result.Faction);
      if (mine != null)
      {
        __result = mine;
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Army colours: " + e.Message);
    }
  }

  // Dev bridge on: the first lookups per battle in the log (which setup, modes, slot, the game's pick).
  static readonly HashSet<string> Seen = new();

  static void Trace(string where, BattleSetup? setup, int slot, ArmyPainterSchemeData? result)
  {
    if (!Plugin.Cfg.DevBridge.Value || Seen.Count > 80)
    {
      return;
    }
    var key = $"{where}|{setup?.Pointer}|{slot}|{result?.Identifier}";
    if (Seen.Add(key))
    {
      Plugin.Logger.LogInfo($"Army colours trace: {where} setup {setup?.Pointer} modes {setup?.ScenarioModes} slot {slot} -> {result?.Identifier} ({result?.Faction})");
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.TryGetSchemeWithBattleSlot))]
  static void Traced(BattleSlotId battleSlot, ref ArmyPainterSchemeData scheme)
  {
    using var perf = Perf.Measure(Perf.ColoursSlotTrace);
    Trace("TryGetSchemeWithBattleSlot", null, (int)battleSlot, scheme);
  }

  /// <summary>
  /// Battle units look their scheme up by ModelSchemeID (a battle slot's "dynamic" scheme, or a scheme of the mission's
  /// subfaction): campaign battles swap the game's pick here (Dec 11: GetSchemeFromBattleSlotConfig isn't asked in
  /// campaign missions). Your army: schemes of your army's faction that aren't yours (the story ones), so allies of
  /// your faction change with it; other armies: by their faction (CampaignOtherArmies).
  /// </summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.TryGetScheme), new[] { typeof(ModelSchemeID), typeof(ArmyPainterSchemeData) }, new[] { ArgumentType.Normal, ArgumentType.Out })]
  static void ByModel(ArmyPainterSchemeService __instance, ModelSchemeID schemeID, ref ArmyPainterSchemeData scheme, ref bool __result)
  {
    using var perf = Perf.Measure(Perf.ColoursModel);
    try
    {
      var setup = SchemeExtras.BattleHook.CurrentSetup;
      if (!__result || scheme == null || setup == null)
      {
        return;
      }
      var fs = schemeID.FactionScheme;
      var slot = fs.Dynamic ? (int)(BattleSlotId)fs : -1;
      var arch = schemeID.Archetype ?? "";
      if (Plugin.Cfg.DevBridge.Value)
      {
        Trace($"TryGetScheme({arch})", setup, slot, scheme);
      }
      if (!Touchable(setup))
      {
        return;
      }
      if (!Story(setup))
      {
        // Units of another faction in your army: their models ask with your army's scheme (no slot in the key; the
        // Sentinel of Astra Field HQ in a Space Marine army was baked in the Space Marine scheme, Dec 12), so the
        // model's own faction comes from its archetype.
        if (setup.Pointer == _playerScheme.Setup && scheme.Identifier == _playerScheme.Id && FactionOf(arch) is { } own
          && own != scheme.Faction && OtherFactionUnits(__instance, setup, (int)KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID, own) is { } ally)
        {
          scheme = ally;
        }
        return;
      }
      // Both campaign switches off: the game's pick, without asking anything more (Dec 14, performance report).
      if (!Plugin.Cfg.CampaignOwnScheme.Value && !Plugin.Cfg.CampaignOtherArmies.Value)
      {
        return;
      }
      // Already one of yours (a slot's chosen scheme): left as it is.
      if (__instance.GetCustomScheme(scheme.Identifier) != null)
      {
        return;
      }
      var player = (int)KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID;
      var playerFaction = SlotOf(setup, player)?.ChosenFaction;
      if (playerFaction == null)
      {
        return;
      }
      var who = slot > 0 ? slot : scheme.Faction == playerFaction ? player : -(int)scheme.Faction - 100;
      var mine = CampaignScheme(__instance, setup, who, scheme.Faction);
      if (mine != null)
      {
        scheme = mine;
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Army colours (model): " + (_modelWarned++ == 0 ? e.ToString() : e.Message));
    }
  }

  /// <summary>A story battle: a campaign mission, also when replayed from Play Mission (those carry no Campaign mode,
  /// Dec 11), i.e. single-player and neither skirmish nor Last Stand.</summary>
  internal static bool Story(BattleSetup setup) => (setup.ScenarioModes & ScenarioModes.Campaign) != 0
    || (setup.ScenarioModes & (ScenarioModes.Skirmish | ScenarioModes.TheLastStand | ScenarioModes.Multiplayer)) == 0;

  static bool Touchable(BattleSetup setup) => (setup.ScenarioModes & (ScenarioModes.Multiplayer | ScenarioModes.TheLastStand)) == 0;

  /// <summary>A battle where units of another faction can be in your army (OtherFactionUnits): skirmish and mod battles
  /// (not campaign, multiplayer or Last Stand), with your army not the Imperial Guard itself. Auto parts builds part masks
  /// for the battle models of Guard units only then (Dec 14: it built them for the enemy Guard of a campaign mission,
  /// ~3 s a model, 19 s of loading and ~0.85 GB of memory, with nothing of yours to draw).</summary>
  internal static bool AllyUnitsPossible(BattleSetup setup) => Plugin.Cfg.OtherFactionUnits.Value && Touchable(setup) && !Story(setup)
    && SlotOf(setup, (int)KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID)?.ChosenFaction is { } own && own != Faction.ImperialGuard;

  // Campaign picks per battle setup: (slot, faction) -> your scheme's id ("" for the game's own).
  static IntPtr _campaignSetup;
  static readonly Dictionary<(int Slot, Faction Faction), string> CampaignPicks = new();

  /// <summary>Your scheme for an army in a campaign battle (by the settings), or null for the game's pick. The same
  /// answer for the whole battle.</summary>
  internal static ArmyPainterSchemeData? CampaignScheme(ArmyPainterSchemeService svc, BattleSetup setup, int slotId, Faction faction)
  {
    if (setup.Pointer != _campaignSetup)
    {
      _campaignSetup = setup.Pointer;
      CampaignPicks.Clear();
    }
    if (!CampaignPicks.TryGetValue((slotId, faction), out var id))
    {
      id = PickCampaign(svc, setup, slotId, faction);
      CampaignPicks[(slotId, faction)] = id;
      if (id != "")
      {
        Plugin.Logger.LogInfo($"Army colours: campaign slot {slotId} ({faction}) wears your scheme {id}");
      }
    }
    return id == "" ? null : svc.GetCustomScheme(id);
  }

  static string PickCampaign(ArmyPainterSchemeService svc, BattleSetup setup, int slotId, Faction faction)
  {
    var player = (int)KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID;
    var isPlayer = slotId == player;
    if (isPlayer ? !Plugin.Cfg.CampaignOwnScheme.Value : !Plugin.Cfg.CampaignOtherArmies.Value)
    {
      return "";
    }
    if (!isPlayer)
    {
      var playerFaction = SlotOf(setup, player)?.ChosenFaction;
      if (playerFaction == null || playerFaction == faction || slotId == 0)
      {
        return "";
      }
      if (Plugin.Cfg.AiRandomSchemes.Value && RandomId(svc, faction) is { } random)
      {
        return random;
      }
    }
    // Your army: the scheme the game put in your slot (Play Mission puts your chosen scheme there, Dec 11), when it's
    // one of yours for this faction.
    if (isPlayer && SlotOf(setup, player)?.SetSchemeIdentifier is { Length: > 0 } chosen
      && svc.GetCustomScheme(chosen) is { } own && own.Faction == faction)
    {
      return chosen;
    }
    var active = svc.GetScheme(faction);
    return active != null && active.Faction == faction && svc.GetCustomScheme(active.Identifier) != null ? active.Identifier : "";
  }

  static int _modelWarned;
  // Model keys this battle: (key's scheme, model's faction) -> your scheme's key for that faction (null: leave it).
  static IntPtr _keySetup;
  static readonly Dictionary<(int Scheme, Faction Faction), FactionSchemeID?> Keys = new();

  /// <summary>
  /// The key a model of another faction in your army is drawn with: the key of your scheme for its faction, or null to
  /// leave it. The model's key carries your army's scheme and its colours come from the key, not from the scheme
  /// lookups above (Astra Field HQ's Sentinel stayed in the Guard's default colours with them swapped, Dec 12).
  /// </summary>
  static FactionSchemeID? AllyKey(FactionSchemeID current, string? arch)
  {
    var setup = SchemeExtras.BattleHook.CurrentSetup;
    if (setup == null || string.IsNullOrEmpty(arch) || !Plugin.Cfg.OtherFactionUnits.Value || !Touchable(setup) || Story(setup)
      || FactionOf(arch) is not { } own || setup.Pointer != _playerScheme.Setup)
    {
      return null;
    }
    if (setup.Pointer != _keySetup)
    {
      _keySetup = setup.Pointer;
      Keys.Clear();
    }
    var k = ((int)current, own);
    if (Keys.TryGetValue(k, out var hit))
    {
      return hit;
    }
    FactionSchemeID? res = null;
    var svc = IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();
    // The key's scheme as the game has it (no archetype, so ByModel leaves it): your army's, of another faction?
    if (svc != null && svc.TryGetScheme(new ModelSchemeID(current, ""), out var s) && s != null && s.Identifier == _playerScheme.Id && s.Faction != own
      && OtherFactionUnits(svc, setup, (int)KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID, own) is { } ally)
    {
      var fs = svc.GetSchemeIdentifier(ally.Identifier);
      if (fs.Index >= 0)
      {
        res = fs;
      }
      Plugin.Logger.LogInfo($"Army colours: {own} models ({arch}) in your army drawn with {ally.Identifier} (key {(int)current} -> {(res.HasValue ? (int)res.Value : -1)})");
    }
    Keys[k] = res;
    return res;
  }

  [HarmonyPrefix, HarmonyPatch(typeof(KingArt.Dow.Pool.ModelInstance), nameof(KingArt.Dow.Pool.ModelInstance.RefreshID), new[] { typeof(int), typeof(FactionSchemeID), typeof(string) })]
  static void Refresh(ref FactionSchemeID schemeID, string identifier)
  {
    using var perf = Perf.Measure(Perf.ColoursKey);
    try
    {
      if (AllyKey(schemeID, identifier) is { } k)
      {
        schemeID = k;
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Army colours (model key): " + (_modelWarned++ == 0 ? e.ToString() : e.Message));
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(KingArt.Dow.Pool.ModelInstance), nameof(KingArt.Dow.Pool.ModelInstance.RefreshID), new[] { typeof(FactionSchemeID) })]
  static void RefreshScheme(KingArt.Dow.Pool.ModelInstance __instance, ref FactionSchemeID schemeID)
  {
    using var perf = Perf.Measure(Perf.ColoursKey);
    try
    {
      if (AllyKey(schemeID, __instance.SchemeID.Archetype) is { } k)
      {
        schemeID = k;
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Army colours (model key): " + (_modelWarned++ == 0 ? e.ToString() : e.Message));
    }
  }

  /// <summary>Models drawn as entities (crowds of infantry) load their meshes by key here.</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(KingArt.Dow.Pool.Entities.EntityRuntimeModelSystem), nameof(KingArt.Dow.Pool.Entities.EntityRuntimeModelSystem.TryLoad), new[] { typeof(KingArt.Dow.Pool.ModelLODInstanceDescriptor), typeof(ModelSchemeID), typeof(KingArt.Dow.Pool.Entities.RuntimeRenderMeshDescription) }, new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out })]
  static void LoadEntity(ref ModelSchemeID slot) => SwapKey(ref slot);

  [HarmonyPrefix, HarmonyPatch(typeof(KingArt.Dow.Pool.Entities.EntityRuntimeModelSystem), nameof(KingArt.Dow.Pool.Entities.EntityRuntimeModelSystem.TryLoad), new[] { typeof(KingArt.Dow.Pool.ModelLODMeshEntry), typeof(ModelSchemeID), typeof(KingArt.Dow.Pool.Entities.RuntimeRenderMeshDescription) }, new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Out })]
  static void LoadEntry(ref ModelSchemeID slot) => SwapKey(ref slot);

  static void SwapKey(ref ModelSchemeID slot)
  {
    using var perf = Perf.Measure(Perf.ColoursEntity);
    try
    {
      if (AllyKey(slot.FactionScheme, slot.Archetype) is { } k)
      {
        slot = new ModelSchemeID(k, slot.Archetype);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Army colours (entity key): " + (_modelWarned++ == 0 ? e.ToString() : e.Message));
    }
  }

  // Your army's scheme in the current battle (the game's pick for your slot).
  static (IntPtr Setup, string Id) _playerScheme;

  /// <summary>A model's faction by its archetype or unit id ("imp_sentinel", "unit_imp_sentinel_multilas_default"); null
  /// for archetypes of other mods (God Machines' "warlord", "reaver", "warhound": they keep the army's scheme).</summary>
  static Faction? FactionOf(string arch)
  {
    var a = arch.StartsWith("unit_") ? arch[5..] : arch;
    return a.StartsWith("imp_") ? Faction.ImperialGuard : a.StartsWith("spm_") ? Faction.SpaceMarine : a.StartsWith("ork_") ? Faction.Ork
      : a.StartsWith("nec_") ? Faction.Necron : a.StartsWith("adm_") ? Faction.AdeptusMechanicus : null;
  }

  // Units of another faction in your army, per battle setup: faction -> your scheme's id ("" for the game's own).
  static IntPtr _allySetup;
  static readonly Dictionary<Faction, string> AllyPicks = new();

  /// <summary>
  /// Units of another faction in your army (Andreas, Dec 11, for Astra Field HQ, Nexus 61: its Space Marine and
  /// Mechanicus HQs train Cadian Guardsmen, Sentinels and Rogal Dorns): their models get your army's scheme, of the
  /// other faction (seen Dec 12). Your active scheme for their faction instead, when it is one of yours (the Imperial
  /// Guard has one through the Painter's fifth army, ExtraUnits). Your army only; AI armies keep the game's.
  /// </summary>
  static ArmyPainterSchemeData? OtherFactionUnits(ArmyPainterSchemeService svc, BattleSetup setup, int slotId, Faction faction)
  {
    if (!Plugin.Cfg.OtherFactionUnits.Value || slotId != (int)KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID)
    {
      return null;
    }
    var own = SlotOf(setup, slotId)?.ChosenFaction;
    if (own == null || own == faction)
    {
      return null;
    }
    if (setup.Pointer != _allySetup)
    {
      _allySetup = setup.Pointer;
      AllyPicks.Clear();
    }
    if (!AllyPicks.TryGetValue(faction, out var id))
    {
      // Your schemes of that faction, the active one (GetScheme(ImperialGuard) threw in a skirmish, Dec 12: the Guard
      // isn't an army of the battle).
      id = "";
      AllyPicks[faction] = id;
      var list = new Il2CppSystem.Collections.Generic.List<ArmyPainterSchemeData>();
      svc.GetCustomSchemes(faction, list, null);
      for (var i = 0; i < list.Count; i++)
      {
        if (list[i] != null && list[i].Faction == faction && svc.IsActiveScheme(faction, list[i].Identifier))
        {
          id = list[i].Identifier;
          break;
        }
      }
      AllyPicks[faction] = id;
      if (id != "")
      {
        Plugin.Logger.LogInfo($"Army colours: your {faction} units in your {own} army wear your scheme {id}");
      }
    }
    return id == "" ? null : svc.GetCustomScheme(id);
  }

  /// <summary>A random one of your schemes for a faction, or null when you have none.</summary>
  static string? RandomId(ArmyPainterSchemeService svc, Faction faction)
  {
    var list = new Il2CppSystem.Collections.Generic.List<ArmyPainterSchemeData>();
    svc.GetCustomSchemes(faction, list, null);
    var ids = new List<string>();
    for (var i = 0; i < list.Count; i++)
    {
      if (list[i] != null && list[i].Faction == faction && !string.IsNullOrEmpty(list[i].Identifier))
      {
        ids.Add(list[i].Identifier);
      }
    }
    return ids.Count == 0 ? null : ids[Dice.Next(ids.Count)];
  }

  /// <summary>Skirmish and mod battles: every AI slot with no scheme chosen gets a random one of yours for its faction
  /// (AiRandomSchemes), once per battle setup. Run before the battle's armies are announced (SchemeExtras) and from the
  /// game's scheme lookup.</summary>
  internal static void AssignRandom(ArmyPainterSchemeService svc, BattleSetup setup)
  {
    if (!Plugin.Cfg.AiRandomSchemes.Value || !Touchable(setup) || Story(setup))
    {
      return;
    }
    if (setup.Pointer != _setup)
    {
      _setup = setup.Pointer;
      Decided.Clear();
    }
    var player = (int)KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID;
    var slots = setup.Slots;
    for (var i = 0; slots != null && i < slots.Count; i++)
    {
      var slot = slots[i];
      var id = slot == null ? 0 : (int)slot.BattleSlotId;
      if (slot == null || id <= 0 || id == player || !Decided.Add(id) || !string.IsNullOrEmpty(slot.SetSchemeIdentifier))
      {
        continue;
      }
      if (RandomId(svc, slot.ChosenFaction) is { } pick)
      {
        slot.SetSchemeIdentifier = pick;
        Plugin.Logger.LogInfo($"Army colours: slot {id} ({slot.ChosenFaction}, {slot.AIType}) wears your scheme {pick} (random)");
      }
    }
  }

  static BattleSetup.Slot? SlotOf(BattleSetup setup, int id)
  {
    var slots = setup.Slots;
    for (var i = 0; slots != null && i < slots.Count; i++)
    {
      if (slots[i] != null && (int)slots[i].BattleSlotId == id)
      {
        return slots[i];
      }
    }
    return null;
  }
}
