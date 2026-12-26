using System.Text;
using System.Text.RegularExpressions;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using BepInEx;
using Il2CppInterop.Runtime;
using KingArt.BattleLib.Config;
using KingArt.Data;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Painter unit coverage (Andreas, Dec 25: "a regular missing-units check"; daily check section PAINTER UNITS). Lists
/// every unit the game knows (UnitData: base game and whatever mods added) with its members (ModelData, VehicleData)
/// and their Painter archetypes, and compares that with the Painter's unit menu: the archetypes the Painter listed this
/// session (Units.Listed, filled as each faction's list is built) and, for factions not opened yet, the game's own rule
/// (archetype shown in the Painter, faction one of the Painter's). Dev bridge "unitcoverage"; the full report goes to
/// BepInEx/config/DoW4Painter/unit-coverage.txt. Read only.
/// </summary>
internal static class UnitCoverage
{
  internal static string ReportPath => Path.Combine(Paths.ConfigPath, "DoW4Painter", "unit-coverage.txt");

  static readonly Faction[] Playable = { Faction.SpaceMarine, Faction.Ork, Faction.Necron, Faction.AdeptusMechanicus, Faction.ImperialGuard };

  // Units no player fields in skirmish or multiplayer (display folders Debug, TheLastStand, Crusade, Deprecated; ids
  // of campaign and test units): listed apart, not as missing.
  static readonly Regex NotPlayable = new("campaign|crusade|cutscene|cinematic|tutorial|test|debug|dummy|npc|laststand|last_stand|mission|prologue|deprecated|unused|obsolete|template", RegexOptions.IgnoreCase);

  sealed class Member
  {
    internal string Id = "";
    internal bool Vehicle;
    internal string Archetype = "";
    internal string State = "";
  }

  internal static string Run()
  {
    var painterFactions = new HashSet<Faction>();
    var pf = ArmyPainterViewModel._armyPainterFactions;
    for (var i = 0; pf != null && i < pf.Count; i++)
    {
      painterFactions.Add(pf[i]);
    }
    var mods = ModStrings();
    var texts = Units.Texts();
    var rows = new List<(Faction Faction, string Id, string Name, string Folder, string Source, List<Member> Members)>();
    foreach (var kv in AbstractScriptableData<UnitData>.DataByName)
    {
      var u = kv.Value;
      if (u == null)
      {
        continue;
      }
      var id = u.Identifier ?? kv.Key ?? "";
      var members = new List<Member>();
      var models = u.Models;
      for (var i = 0; models != null && i < models.Count; i++)
      {
        if (models[i]?.Model?.Identifier is { Length: > 0 } m)
        {
          members.Add(Describe(m, false, painterFactions));
        }
      }
      var vehicles = u.Vehicles;
      for (var i = 0; vehicles != null && i < vehicles.Count; i++)
      {
        if (vehicles[i]?.Vehicle?.Identifier is { Length: > 0 } v)
        {
          members.Add(Describe(v, true, painterFactions));
        }
      }
      var key = u.DisplayName ?? "";
      var name = texts != null && key != "" && texts.ContainsKey(key) && texts[key]?.LocalizedText is { Length: > 0 } t ? t : key;
      rows.Add((u.Faction, id, name, u.DisplayFolder.ToString(), SourceOf(id, u.name ?? "", mods), members));
    }

    var sb = new StringBuilder();
    sb.AppendLine($"DoW4 Painter unit coverage, {DateTime.Now:yyyy-MM-dd HH:mm}");
    sb.AppendLine($"Painter factions: {string.Join(", ", painterFactions)}; Guard units {(Units.GuardOn ? "on" : "off")}, scarabs {(Units.ScarabsOn ? "on" : "off")}");
    sb.AppendLine($"Listed by the Painter this session: {Units.Listed.Count} archetypes ({string.Join(", ", Units.Listed.Values.Distinct().OrderBy(x => x))}); open each army's unit list once for a full check");
    sb.AppendLine($"Mods scanned: {string.Join(", ", mods.Keys.OrderBy(x => x))}");
    sb.AppendLine("States: listed (seen in the Painter's menu), shown (the game's rule says listed; that army not opened yet), hidden (archetype not shown in the Painter), other army (archetype of an army the Painter lacks), no painter data (no archetype)");
    sb.AppendLine();
    var missing = new List<string>();
    var apart = new List<string>();
    foreach (var g in rows.GroupBy(r => r.Faction).OrderBy(g => g.Key.ToString()))
    {
      sb.AppendLine($"== {g.Key} ({g.Count()} units)");
      foreach (var r in g.OrderBy(r => r.Id))
      {
        var covered = r.Members.Any(m => m.State is "listed" or "shown");
        var line = $"{(covered ? "  ok " : "  -- ")}{r.Id} \"{r.Name}\" [{r.Folder}] {r.Source}: "
          + (r.Members.Count == 0 ? "no members" : string.Join(", ", r.Members.Select(m => $"{(m.Vehicle ? "vehicle " : "")}{m.Id} -> {(m.Archetype == "" ? "none" : m.Archetype)} ({m.State})")));
        sb.AppendLine(line);
        if (covered || r.Members.Count == 0)
        {
          continue;
        }
        var why = $"{r.Id} \"{r.Name}\" ({r.Faction}, {r.Source}, folder {(r.Folder == "" ? "none" : r.Folder)}): {string.Join(", ", r.Members.Select(m => $"{m.Id} {m.State}").Distinct())}";
        if (Array.IndexOf(Playable, r.Faction) < 0 || NotPlayable.IsMatch(r.Folder + " " + r.Id))
        {
          apart.Add(why);
        }
        else
        {
          missing.Add(why);
        }
      }
      sb.AppendLine();
    }
    sb.AppendLine($"MISSING from the Painter ({missing.Count}): units of the five armies with no member in the Painter's menu");
    missing.ForEach(m => sb.AppendLine("  " + m));
    sb.AppendLine();
    sb.AppendLine($"NOT IN THE PAINTER, likely not player units ({apart.Count}): campaign, test or other-army entries");
    apart.ForEach(m => sb.AppendLine("  " + m));
    try
    {
      Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
      File.WriteAllText(ReportPath, sb.ToString());
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning($"Unit coverage: report not written: {e.Message}");
    }
    var head = $"{rows.Count} units, {missing.Count} missing from the Painter, {apart.Count} non-player entries; report {ReportPath}";
    Plugin.Logger.LogInfo("Unit coverage: " + head);
    return head + "\n" + string.Join("\n", missing.Take(60));
  }

  static Member Describe(string id, bool vehicle, HashSet<Faction> painterFactions)
  {
    var m = new Member { Id = id, Vehicle = vehicle };
    ArmyPainterArchetypeConfig? cfg = null;
    var ownShow = true;
    if (vehicle)
    {
      if (AbstractScriptableData<VehicleData>.TryGetData(id, out var v) && v != null)
      {
        cfg = v.ArmyPainterArchetypeConfig;
      }
    }
    else if (AbstractScriptableData<ModelData>.TryGetData(id, out var d) && d != null)
    {
      cfg = d.ArmyPainterArchetypeConfig;
      ownShow = d.ShowInArmyPainter;
    }
    m.Archetype = cfg?.Identifier ?? "";
    // Units the mod adds keep the game's unit data as it is (no archetype there): ours by id (Dec 26, Nulpherus-1 was
    // reported missing).
    if (cfg == null && Units.OwnUnit(id) is { } own)
    {
      m.Archetype = own.Archetype;
      m.State = Units.Listed.ContainsKey(own.Archetype) ? "listed" : Units.ListsBuilt.Contains(own.Faction) ? "hidden" : "shown";
      return m;
    }
    m.State = m.Archetype == "" ? "no painter data"
      : Units.Listed.ContainsKey(m.Archetype) ? "listed"
      : !cfg!.ShowInArmyPainter || !ownShow ? "hidden"
      : !painterFactions.Contains(cfg.Faction) ? "other army"
      : Units.ListsBuilt.Contains(cfg.Faction) ? "hidden" // that army's list was built and this wasn't in it
      : "shown";
    return m;
  }

  /// <summary>Base game, or the mods whose files name the unit when its data looks made at run time (no asset name, or
  /// a copy's): God Machines' Titans and other mods' units.</summary>
  static string SourceOf(string id, string assetName, Dictionary<string, string> mods)
  {
    var named = mods.Where(kv => kv.Value.Contains(id, StringComparison.Ordinal)).Select(kv => kv.Key).ToList();
    var made = assetName == "" || assetName.Contains("(Clone)") || !string.Equals(assetName, id, StringComparison.OrdinalIgnoreCase) && named.Count > 0 && !assetName.Contains(id, StringComparison.OrdinalIgnoreCase);
    if (made)
    {
      return named.Count == 0 ? "a mod (made at run time)" : "mod " + string.Join("/", named);
    }
    return named.Count == 0 ? "base game" : $"base game (also named by {string.Join("/", named)})";
  }

  /// <summary>Per plugin folder: the text of its JSON files and the UTF-16 strings of its DLLs (ids mods add).</summary>
  static Dictionary<string, string> ModStrings()
  {
    var map = new Dictionary<string, string>();
    try
    {
      foreach (var dir in Directory.GetDirectories(Paths.PluginPath))
      {
        var name = Path.GetFileName(dir);
        if (name.StartsWith("DoW4Painter", StringComparison.OrdinalIgnoreCase))
        {
          continue;
        }
        var sb = new StringBuilder();
        foreach (var f in Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories).Take(200))
        {
          if (new FileInfo(f).Length < 4_000_000)
          {
            sb.Append(File.ReadAllText(f)).Append('\n');
          }
        }
        foreach (var f in Directory.GetFiles(dir, "*.dll", SearchOption.TopDirectoryOnly))
        {
          if (new FileInfo(f).Length < 20_000_000)
          {
            Utf16Strings(File.ReadAllBytes(f), sb);
          }
        }
        if (sb.Length > 0)
        {
          map[name] = sb.ToString();
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning($"Unit coverage: mod scan: {e.Message}");
    }
    return map;
  }

  static void Utf16Strings(byte[] b, StringBuilder sb)
  {
    // Both byte alignments: a string in the metadata's user-string heap starts after its length byte(s).
    var run = new StringBuilder();
    for (var start = 0; start < 2; start++)
    {
      for (var i = start; i + 1 < b.Length; i += 2)
      {
        var c = (char)(b[i] | b[i + 1] << 8);
        if (c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')
        {
          run.Append(c);
          continue;
        }
        if (run.Length >= 5)
        {
          sb.Append(run).Append('\n');
        }
        run.Clear();
      }
      if (run.Length >= 5)
      {
        sb.Append(run).Append('\n');
      }
      run.Clear();
    }
  }
}
