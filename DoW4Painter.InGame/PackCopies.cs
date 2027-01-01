using System.Text.RegularExpressions;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using HarmonyLib;
using KingArt.Data;

namespace DoW4Painter.InGame;

/// <summary>
/// Jan 1 (found with narfman0's factions 0.7.0): a faction mod built on the game's units copies their data, and the copies
/// ("md_sob_intercessor_base", "bdg_eld_droppod_...") stay after the battle. The Painter lists every model of an archetype,
/// so the Intercessor went from 9 models to 57, opened on a copy, and the game's own were counted anew
/// ("spm_intercessor_boltrifle_None_0" became "..._None_10"): saved looks, squad looks
/// and Armoury pieces go by that name.
/// The copies leave the list as it is built.
/// </summary>
[HarmonyPatch]
internal static class PackCopies
{
  static readonly Regex Building = new("^bdg_([a-z0-9]+)_", RegexOptions.CultureInvariant);
  static bool _told;

  /// <summary>How many copies were left out since the start.</summary>
  internal static int Left;

  /// <summary>Is this model a faction mod's copy? The game's own models never start with "md_", and a building of the
  /// archetype's army has that army's letters ("spm_droppod": "bdg_spm_droppod_...").</summary>
  internal static bool IsCopy(string archetype, string model)
  {
    if (model.StartsWith("md_", StringComparison.Ordinal))
    {
      return true;
    }
    var army = archetype.Split('_')[0];
    return army.Length == 3 && Building.Match(model) is { Success: true } m && m.Groups[1].Value.Length == 3 && m.Groups[1].Value != army && m.Groups[1].Value != "com";
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterViewModel), nameof(ArmyPainterViewModel.TryAddArchetype))]
  static void Listed(ArmyPainterViewModel __instance, ArmyPainterArchetypeConfig archetypeConfig)
  {
    try
    {
      // (a faction mod's own entries are made from a copy of the archetype: theirs to fill)
      if (archetypeConfig == null || (archetypeConfig.name ?? "").EndsWith("(Clone)", StringComparison.Ordinal))
      {
        return;
      }
      var map = __instance._modelSubModelIdentifierMapping;
      if (map == null || !map.TryGetValue(archetypeConfig, out var list) || list == null)
      {
        return;
      }
      var archetype = archetypeConfig.Identifier ?? "";
      var copies = new List<int>();
      for (var i = 0; i < list.Count; i++)
      {
        if (IsCopy(archetype, list[i]?.ModelIdentifier ?? ""))
        {
          copies.Add(i);
        }
      }
      if (copies.Count == 0 || copies.Count == list.Count)
      {
        return;
      }
      for (var i = copies.Count - 1; i >= 0; i--)
      {
        list.RemoveAt(copies[i]);
      }
      Left += copies.Count;
      if (!_told)
      {
        _told = true;
        Plugin.Logger.LogInfo($"Painter: a faction mod's copies of the game's units are left out of the model list ({archetype}: {copies.Count}, {list.Count} stay)");
      }
    }
    catch (Exception e)
    {
      if (!_told)
      {
        _told = true;
        Plugin.Logger.LogWarning($"Painter: faction mods' copies stay in the model list: {e.Message}");
      }
    }
  }
}
