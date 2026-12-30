using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using HarmonyLib;
using KingArt.BattleLib.Factions;

namespace DoW4Painter.InGame;

/// <summary>
/// A saved scheme with the id of a scheme another mod added (Dec 30, swizzlewizzle's players: paint on God Machines'
/// titans gone after a restart). God Machines adds its own Ork schemes as built-in ones, but the game lets you edit them
/// in place, so the saved file carries the same id. After every save the game empties its table of saved schemes and
/// adds them again one by one; the id is already taken by the mod's scheme, the refill stops there and none of the
/// player's schemes can be looked up until the next start: decals, pieces and paint of the mods weren't kept in that
/// time. The player's saved scheme takes the id here, as it does by itself after a restart, and the list shows it once.
/// </summary>
[HarmonyPatch]
internal static class SchemeIds
{
  static readonly HashSet<string> Logged = new();
  /// <summary>What the mod had registered, for when the player deletes the saved scheme again.</summary>
  static readonly Dictionary<string, FactionSchemeID> Taken = new();

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.RefreshSavedSchemes))]
  static void Saved(ArmyPainterSchemeService __instance) => Free(__instance);

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.RefreshDynamicSchemesNoRead))]
  static void NoRead(ArmyPainterSchemeService __instance) => Free(__instance);

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.RefreshSavedSchemes))]
  static void SavedDone(ArmyPainterSchemeService __instance) => GiveBack(__instance);

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.RefreshDynamicSchemesNoRead))]
  static void NoReadDone(ArmyPainterSchemeService __instance) => GiveBack(__instance);

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.GetBuiltInSchemes))]
  static void BuiltIn(ArmyPainterSchemeService __instance, Il2CppSystem.Collections.Generic.List<ArmyPainterSchemeData> fillList) => Once(__instance, fillList);

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterSchemeService), nameof(ArmyPainterSchemeService.GetAllSchemesSorted))]
  static void All(ArmyPainterSchemeService __instance, Il2CppSystem.Collections.Generic.List<ArmyPainterSchemeData> fillList) => Once(__instance, fillList);

  static void Free(ArmyPainterSchemeService svc)
  {
    try
    {
      var map = svc._schemeMapping;
      var built = svc._builtInSchemes;
      for (var i = 0; map != null && built != null && i < built.Count; i++)
      {
        var id = built[i]?.Identifier;
        if (string.IsNullOrEmpty(id) || !map.ContainsKey(id) || !Own(svc, id))
        {
          continue;
        }
        Taken[id] = map[id];
        map.Remove(id);
        if (Logged.Add(id))
        {
          Plugin.Logger.LogInfo($"Scheme ids: your saved '{id}' replaces the scheme a mod added under the same id");
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Scheme ids: " + e.Message);
    }
  }

  static void GiveBack(ArmyPainterSchemeService svc)
  {
    try
    {
      var map = svc._schemeMapping;
      foreach (var (id, was) in Taken.ToArray())
      {
        if (map != null && !map.ContainsKey(id) && !Own(svc, id))
        {
          map[id] = was;
          Taken.Remove(id);
          Logged.Remove(id);
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Scheme ids: " + e.Message);
    }
  }

  /// <summary>The mod's own version leaves the list when the player's saved one is in it or can be looked up.</summary>
  static void Once(ArmyPainterSchemeService svc, Il2CppSystem.Collections.Generic.List<ArmyPainterSchemeData>? list)
  {
    try
    {
      var built = svc._builtInSchemes;
      for (var i = 0; list != null && built != null && i < built.Count; i++)
      {
        var b = built[i];
        var id = b?.Identifier;
        if (b == null || string.IsNullOrEmpty(id) || !Own(svc, id))
        {
          continue;
        }
        for (var k = list.Count - 1; k >= 0; k--)
        {
          if (list[k]?.Pointer == b.Pointer)
          {
            list.RemoveAt(k);
          }
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Scheme ids: " + e.Message);
    }
  }

  static bool Own(ArmyPainterSchemeService svc, string id)
  {
    var own = svc._customSchemes;
    for (var i = 0; own != null && i < own.Count; i++)
    {
      if (own[i]?.Identifier == id)
      {
        return true;
      }
    }
    return Studio.DecalStore.SchemeFileExists(id);
  }
}
