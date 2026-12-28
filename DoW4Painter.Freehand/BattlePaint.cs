using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using HarmonyLib;
using KingArt.BattleLib.Config;
using BattleSetup = KingArt.BattleLib.Config.BattleSetup;
using KingArt.BattleLib.Factions;
using KingArt.Dow.ArmyPainter;
using KingArt.Dow.Pool;
using KingArt.GameLib;
using KGame = KingArt.GameLib.Game;
using KingArt.Rendering.DecalBaker;
using UnityEngine;

namespace DoW4Painter.Freehand;

/// <summary>
/// The player's paint on their units in local single-player battles. A battle bakes each unit's texture once per scheme
/// slot and model asset (ArmyPainterMaterialFactory.ResolveMaterial), with the modifier list ModelLODFactory gives it for
/// that slot. For the local player's slot (and, with [Battle] AiArmies, AI slots using a painted scheme of this PC) the
/// list gets one extra entry: a marker layer that names the scheme. The bake hook (BakeHook) takes the marker out before
/// the stack draws and paints the scheme's paint over the bake at the end, as in the Painter. Presentation only: the
/// simulation never sees any of it. Multiplayer battles get nothing unless DoW4 Painter's [Multiplayer] Painter is on.
/// </summary>
[HarmonyPatch]
internal static class BattlePaint
{
  internal const string MarkerPrefix = "dow4fh|";
  /// <summary>Model data of the battle bakes seen (dev: "bmasks NAME").</summary>
  internal static readonly Dictionary<string, ArmyPainterModelData> Seen = new();
  internal static int Calls, Marked, Baked, Drawn;
  internal static string Last = "", LastSkip = "";
  static readonly HashSet<string> Logged = new();

  [HarmonyPostfix, HarmonyPatch(typeof(ModelLODFactory), nameof(ModelLODFactory.GetSchemeModifiers))]
  static void Modifiers(ModelSchemeID __0, ref Il2CppSystem.Collections.Generic.IEnumerable<IModelTextureModifier<ArmyPainterModelBaker>> __result)
  {
    using var perf = Perf.Measure(Perf.BattlePaint);
    Calls++;
    try
    {
      if (!Plugin.Cfg.BattlePaint.Value || __result == null)
      {
        return;
      }
      var scheme = SchemeFor(__0, out var why);
      if (scheme == null)
      {
        LastSkip = why;
        return;
      }
      var list = new Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>>(__result);
      for (var i = 0; i < list.Count; i++)
      {
        // Already marked (the list may come from a cache this hook saw before).
        if (IsMarker(list[i], out _))
        {
          return;
        }
      }
      list.Add(Marker(scheme));
      __result = list.Cast<Il2CppSystem.Collections.Generic.IEnumerable<IModelTextureModifier<ArmyPainterModelBaker>>>();
      Marked++;
      Last = $"{__0.Archetype}: scheme {scheme}";
    }
    catch (Exception e)
    {
      LastSkip = "error " + e.Message;
      if (Logged.Add("err " + e.Message))
      {
        Plugin.Logger.LogWarning("Freehand: battle modifiers: " + e);
      }
    }
  }

  /// <summary>The game's loading manager: its _currentBattleSetup is the battle being started (modes and slots), set
  /// before the battle loads. The battle bakes its models while it loads, when the game itself has no setup, no local
  /// slot and state Offline yet (seen 2026-12-09), so that setup is the gate. Hooks tried first:
  /// LoadingManager.StartSingleplayerScenario crashed the game at Start Match (it has a Nullable struct parameter);
  /// LoadingManager.SetupBattleSlots and GameSetupService.StartSinglePlayerGameAsync don't run for a skirmish. The
  /// manager is captured from methods with no struct parameters.</summary>
  static KingArt.Application.LoadingManager? _lm;
  static string _mode = "no loading manager yet";

  [HarmonyPrefix, HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.StartGameMainMenu))]
  static void MainMenu(KingArt.Application.LoadingManager __instance) => Capture(__instance, "main menu");

  [HarmonyPrefix, HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.LoadLighting))]
  static void Lighting(KingArt.Application.LoadingManager __instance) => Capture(__instance, "battle lighting");

  static void Capture(KingArt.Application.LoadingManager lm, string where)
  {
    if (_lm == null || _lm.WasCollected || _lm.Pointer != lm.Pointer)
    {
      _lm = lm;
      _mode = "loading manager from " + where;
      Plugin.Logger.LogInfo("Freehand: loading manager found (" + where + ")");
    }
  }

  /// <summary>The slots of the battle being started or played, when it is single player, or multiplayer (online; the dev
  /// "pretend" counts) with DoW4 Painter's [Multiplayer] Painter switch on (the shared Mods in multiplayer menu); null
  /// otherwise.</summary>
  static List<BattleSetup.Slot>? SingleSlots(out string why, out bool online)
  {
    online = false;
    var lm = _lm != null && !_lm.WasCollected ? _lm : null;
    var setup = lm?._currentBattleSetup;
    if (setup == null)
    {
      why = "no battle setup (" + _mode + ")";
      return null;
    }
    var modes = setup.ScenarioModes;
    online = (modes & ScenarioModes.Multiplayer) != 0 || DoW4.Shared.MultiplayerMenu.Pretend;
    if (online && !DoW4.Shared.MultiplayerMenu.On("painter"))
    {
      why = "multiplayer battle, Mods in multiplayer: Painter off (" + modes + ")";
      return null;
    }
    if (!online && (modes & ScenarioModes.Singleplayer) == 0)
    {
      why = "not a single-player battle (" + modes + ")";
      return null;
    }
    var list = new List<BattleSetup.Slot>();
    var slots = setup.Slots;
    for (var i = 0; slots != null && i < slots.Count; i++)
    {
      if (slots[i] != null)
      {
        list.Add(slots[i]);
      }
    }
    why = "";
    return list;
  }

  /// <summary>The paint key (scheme identifier) of a scheme a battle bakes, when its units should show paint; null
  /// otherwise. Only in a battle started as single player, and only for the scheme of the player's slot (and, with
  /// [Battle] AiArmies, the schemes set on AI slots).</summary>
  static string? SchemeFor(ModelSchemeID key, out string why)
  {
    var svc = IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();
    var game = svc?._game;
    if (svc == null || game == null)
    {
      why = "no scheme service";
      return null;
    }
    var setup = SingleSlots(out why, out var online);
    if (setup == null)
    {
      return null;
    }
    // Multiplayer let through by the switch above: the single-player checks don't apply.
    if (!online && (!LocalSinglePlayer(game, out why) || (svc._multiplayerBattleSchemes?.Count ?? 0) > 0))
    {
      why = why == "" ? "multiplayer battle schemes" : why;
      return null;
    }
    if (!svc.TryGetScheme(key, out var data) || data == null || string.IsNullOrEmpty(data.Identifier))
    {
      why = $"scheme {key.FactionScheme.Index}: unknown";
      return null;
    }
    var id = data.Identifier;
    var whose = Whose(svc, setup, data);
    if (whose == "other" && LookWhose(svc, setup, id) is { } look)
    {
      whose = look;
    }
    var note = $"scheme {id} '{data.Title}' ({key.Archetype}): {whose}";
    if (Logged.Add(id + "|" + whose))
    {
      Plugin.Logger.LogInfo($"Freehand: battle {note}, paint {(Store.HasPaint(id) ? "yes" : "no")}");
    }
    if (whose == "other" || (whose == "ai" && !Plugin.Cfg.BattleAi.Value))
    {
      why = note;
      return null;
    }
    if (!Store.HasPaint(id))
    {
      why = note + ", no paint";
      return null;
    }
    why = "";
    return id;
  }

  /// <summary>"player" when the scheme is the one of the slot without an AI (its chosen scheme, else the active scheme
  /// of its army), "ai" when an AI slot has it set, else "other".</summary>
  static string Whose(ArmyPainterSchemeService svc, List<BattleSetup.Slot> slots, ArmyPainterSchemeData data)
  {
    var id = data.Identifier;
    var ai = false;
    // The player's slot in a single-player battle: the game's default player slot (the slot's AIType isn't reliable:
    // seen 2026-12-09, the player's scheme matched only as an AI slot's).
    var player = (int)KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID;
    foreach (var sl in slots)
    {
      if (sl == null)
      {
        continue;
      }
      var set = sl.SetSchemeIdentifier;
      var desc = $"slot {(int)sl.BattleSlotId} {sl.ChosenFaction} ai {sl.AIType} scheme '{set}' (player slot {player})";
      if (Logged.Add(desc))
      {
        Plugin.Logger.LogInfo("Freehand: battle " + desc);
      }
      var isPlayer = (int)sl.BattleSlotId == player;
      if (isPlayer && (set == id || (string.IsNullOrEmpty(set) && sl.ChosenFaction == data.Faction && svc.IsActiveScheme(data.Faction, id))))
      {
        return "player";
      }
      if (!isPlayer && set == id)
      {
        ai = true;
      }
    }
    return ai ? "ai" : "other";
  }

  static System.Reflection.MethodInfo? _basesOf;
  static bool _lookedBases;

  /// <summary>A squad look (DoW4 Painter's SquadLooks.BasesOf, by reflection: the DLLs don't reference each other) is
  /// "player" or "ai" as its base scheme is; null for a scheme that is no look.</summary>
  static string? LookWhose(ArmyPainterSchemeService svc, List<BattleSetup.Slot> slots, string id)
  {
    if (!_lookedBases)
    {
      _lookedBases = true;
      var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("DoW4Painter.InGame.SquadLooks")).FirstOrDefault(t => t != null);
      _basesOf = type?.GetMethod("BasesOf", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
    }
    string[]? bases;
    try
    {
      bases = _basesOf?.Invoke(null, new object[] { id }) as string[];
    }
    catch (Exception)
    {
      return null;
    }
    string? found = null;
    foreach (var b in bases ?? Array.Empty<string>())
    {
      if (svc.GetCustomScheme(b) is not { } d)
      {
        continue;
      }
      var w = Whose(svc, slots, d);
      if (w == "player")
      {
        return w;
      }
      found = w == "ai" ? w : found;
    }
    return found;
  }

  /// <summary>Skirmish, campaign or Last Stand on this PC only; never a multiplayer game. Battles call this while they
  /// load (state Offline, the game without a setup yet) and while they run.</summary>
  internal static bool LocalSinglePlayer(KGame game, out string why)
  {
    if (game.IsMultiplayerGame)
    {
      why = "multiplayer game";
      return false;
    }
    var state = game.State;
    if (state != GameState.Offline && state != GameState.Local && state != GameState.LocalPlaying)
    {
      why = "game state " + state;
      return false;
    }
    if (game.BattleSetup is { } now && (now.ScenarioModes & ScenarioModes.Multiplayer) != 0)
    {
      why = "multiplayer setup";
      return false;
    }
    if (KingArt.BattleLib.Battle.Instance != null && KingArt.BattleLib.Battle.IsMultiplayerGame)
    {
      why = "multiplayer battle";
      return false;
    }
    why = "";
    return true;
  }

  /// <summary>A layer the game never draws (the bake hook takes it out first); its pattern name carries the scheme.
  /// Should it be drawn anyway, it covers no part, no material and no target.</summary>
  static IModelTextureModifier<ArmyPainterModelBaker> Marker(string scheme)
  {
    var m = new ArmyPainterBrushLayer
    {
      pattern = MarkerPrefix + scheme,
      ignore = BrushRenderTarget.Color | BrushRenderTarget.Normal | BrushRenderTarget.Mask | BrushRenderTarget.Emissive,
      color = new Color(0, 0, 0, 0),
      color0 = new Color(0, 0, 0, 0),
      color1 = new Color(0, 0, 0, 0),
      bodyPartMask = (MaskFlag32)0,
      materialTypeMask = (MaskFlag32)0,
      _regions = new Il2CppSystem.Collections.Generic.List<Vector2Int>(),
      submesh = -1,
    };
    return new IModelTextureModifier<ArmyPainterModelBaker>(m.Pointer);
  }

  internal static bool IsMarker(IModelTextureModifier<ArmyPainterModelBaker>? e, out string scheme)
  {
    scheme = "";
    var l = e?.TryCast<ArmyPainterBrushLayer>();
    var p = l?.pattern;
    if (p == null || !p.StartsWith(MarkerPrefix, StringComparison.Ordinal))
    {
      return false;
    }
    scheme = p[MarkerPrefix.Length..];
    return true;
  }

  /// <summary>Bake hook, before the stack draws: takes the marker out of a battle baker's stack. Returns the marker (to
  /// put back after the bake, so later re-bakes of this baker still find it) and the paint to draw.</summary>
  internal static (IModelTextureModifier<ArmyPainterModelBaker> Marker, ModelPaint? Paint, LodPaint? Lod)? Take(ArmyPainterModelBaker baker)
  {
    // No marker handed out yet (menus, multiplayer, no paint): nothing to look for.
    var stack = Marked > 0 ? baker._stack : null;
    if (stack != null && baker._modelData is { } seen)
    {
      Seen[seen.name] = seen;
    }
    if (stack == null || !Plugin.Cfg.BattlePaint.Value)
    {
      return null;
    }
    for (var i = stack.Count - 1; i >= 0; i--)
    {
      var e = stack[i];
      if (!IsMarker(e, out var scheme))
      {
        continue;
      }
      stack.RemoveAt(i);
      Baked++;
      var guid = baker.TryCast<ArmyPainterModelBakerScope>()?.AssetGUID ?? "";
      var name = baker._modelData?.name ?? "";
      if (Pieces.Is(baker))
      {
        // An Armoury piece: its own paint in its own layout, the same at every level of detail.
        var own = Pieces.BattlePaintOf(scheme, baker, out var note);
        Last = $"bake {name} scheme {scheme}: {(own != null ? own.Layers.Count + " colours, " : "")}{note}";
        if (Logged.Add("piece " + scheme + name + note))
        {
          Plugin.Logger.LogInfo("Freehand: battle " + Last);
        }
        return (e, own, null);
      }
      var mp = Store.Find(scheme, guid, name);
      if (mp is not { Empty: false })
      {
        Last = $"bake {name} ({guid}) scheme {scheme}: no paint for this model";
        return (e, null, null);
      }
      // The Painter's own model asset (LOD0): the paint as it is. Any other level of detail has its own UV layout:
      // the paint redrawn there through the surface (LodMap).
      var same = guid != "" && guid == mp.Model;
      LodPaint? lod = null;
      if (!same)
      {
        try
        {
          lod = LodMap.For(mp, baker);
        }
        catch (Exception ex)
        {
          Plugin.Logger.LogWarning("Freehand: battle LOD paint of " + name + ": " + ex);
        }
      }
      Last = $"bake {name} ({guid}) scheme {scheme}: {mp.Layers.Count} colours, {(same ? "same model" : lod == null ? "no LOD paint: " + LodMap.Last : $"LOD paint {lod.W}x{lod.H}")}";
      if (Logged.Add("bake " + scheme + name))
      {
        Plugin.Logger.LogInfo("Freehand: battle " + Last);
      }
      return (e, same ? mp : null, lod);
    }
    return null;
  }

  /// <summary>Dev: the battle's model quality, LOD0 allowance and cap.</summary>
  internal static string LodInfo()
  {
    var lines = new List<string>();
    try
    {
      var mf = ModelInstance.ModelFactory?.Value?.TryCast<ModelFactory>();
      lines.Add(mf == null ? "no model factory" : $"model factory: LOD quality setting {mf._lodQualitySetting}, allow LOD0 {mf._allowLOD0Setting}, LOD0 cap {mf.LodZeroCapEnabled} ({mf.LodZeroUnitCount} units), settings initialised {mf._lodSettingsInitialized}");
      var lf = KingArt.Dow.Pool.RuntimeModelLODController.ModelLODFactory?.Value;
      if (lf != null)
      {
        lines.Add($"LOD factory: LOD0 cache {lf.LOD0CacheSize}, quality index {lf.LODQualityIndex}, allow LOD0 {lf._allowLOD0}, sequential {lf.SequentialProcessing}");
        var m = lf.LODMatrix;
        for (var i = 0; m != null && i < m.Length; i++)
        {
          var row = m[i];
          var vals = new List<string>();
          for (var k = 0; row != null && k < row.Length; k++)
          {
            vals.Add(row[k].ToString());
          }
          lines.Add($"  LOD matrix row {i}: {string.Join(" ", vals)}");
        }
      }
    }
    catch (Exception e)
    {
      lines.Add("error " + e.Message);
    }
    lines.Add("battle model data seen: " + string.Join(", ", Seen.Keys.OrderBy(k => k)));
    return string.Join("\n", lines);
  }

  internal static string Status() =>
    $"battle paint {(Plugin.Cfg.BattlePaint.Value ? "on" : "off")} (AI armies {Plugin.Cfg.BattleAi.Value}, {_mode}): modifier lists {Calls}, marked {Marked}, battle bakes with marker {Baked}, painted {Drawn}; last: {Last}; last skip: {LastSkip}";
}
