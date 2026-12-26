using System.Globalization;
using KingArt.BattleLib.Config;
using UnityEngine;

namespace DoW4.BeamColours;

/// <summary>
/// Dev bridge (config [Dev] Bridge = true): commands from BepInEx/config/DoW4.BeamColours/dev-cmd.txt, one per line;
/// the file is deleted once read and the answers go to dev-out.txt next to it. Changes made here (set, toggle, on,
/// off) live in memory until "save".
/// </summary>
internal static class Bridge
{
  static float _next;

  const string Help = @"commands:
  status                      patches, colours, module colour check, counts
  reload                      read colours.json again and recolour tracked effects
  list [text]                 every effect recoloured so far (asset, army, category, parts)
  toggle <army> [on|off]      one army's colours on or off (army: SpaceMarines, Orks, Necrons, AdeptusMechanicus, AstraMilitarum or ig, sm...)
  set <army> <beam|projectile|muzzle|impact|all> <#RRGGBB|stock|follow|nofollow> [intensity]
  save                        write the in-memory colours to colours.json
  on | off                    master switch (in memory)
  restore                     every tracked effect back to stock and copies freed
  weapons [text]              visual weapons seen firing: kind, armies, effect count
  effects [text]              effect GUIDs learned from weapons: category, armies, weapons
  tracked [text]              effect instances tracked now and the colour they show
  patches                     each Harmony patch and whether it went in
  selftest                    state of the native particle colour calls
  pretend [on|off]            multiplayer guards treat a single-player battle as multiplayer (Mods in multiplayer test)
  mpmenu                      the shared Mods in multiplayer menu: who draws it, its sections";

  internal static void Tick()
  {
    if (!Host.Bridge() || Time.unscaledTime < _next)
    {
      return;
    }
    _next = Time.unscaledTime + 0.5f;
    var cmd = Path.Combine(Host.Folder, "dev-cmd.txt");
    if (!File.Exists(cmd))
    {
      return;
    }
    var lines = File.ReadAllLines(cmd);
    File.Delete(cmd);
    var output = new List<string>();
    foreach (var line in lines.Where(l => l.Trim() != ""))
    {
      string result;
      try
      {
        result = Run(line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries));
      }
      catch (Exception e)
      {
        result = "error: " + e;
      }
      output.Add($"[{DateTime.Now:HH:mm:ss}] {line.Trim()}");
      output.Add(result);
    }
    Directory.CreateDirectory(Host.Folder);
    File.WriteAllLines(Path.Combine(Host.Folder, "dev-out.txt"), output);
  }

  static string Arg(string[] a, int i) => a.Length > i ? a[i] : "";

  static bool Match(string text, string filter) => filter == "" || text.Contains(filter, StringComparison.OrdinalIgnoreCase);

  static string Run(string[] a)
  {
    switch (a[0].ToLowerInvariant())
    {
      case "help":
        return Help;
      case "pretend":
        if (Arg(a, 1) is "on" or "off")
        {
          DoW4.Shared.MultiplayerMenu.Pretend = Arg(a, 1) == "on";
        }
        return $"pretend multiplayer {DoW4.Shared.MultiplayerMenu.Pretend}; blocked {Battle.Blocked}";
      case "mpmenu":
        return DoW4.Shared.MultiplayerMenu.Describe();
      case "status":
      {
        var g = Battle.Game;
        return string.Join("\n",
          $"DoW4 Beam Colours {Host.Version}, plugin {(Host.Enabled() ? "on" : "off")}, colours {(Colours.File.Enabled ? "on" : "off")}, active {Colours.AnyActive}",
          $"colours: {Colours.Summary()}",
          $"patches: {Hooks.Report.Count(r => r.StartsWith("ok"))} of {Hooks.Report.Count} in" +
            (Hooks.Report.Any(r => !r.StartsWith("ok")) ? "; problems: " + string.Join("; ", Hooks.Report.Where(r => !r.StartsWith("ok"))) : ""),
          $"particle module colours: {Modules.State} (config moduleColours {Colours.File.ModuleColours})",
          $"battle: {(g == null ? "none" : g.IsMultiplayerGame ? "multiplayer" : "single player")}; blocked {Battle.Blocked} (multiplayer stock unless the host's [Multiplayer] switch is on; pretend {DoW4.Shared.MultiplayerMenu.Pretend}); slots seen: {string.Join(", ", Battle.SeenSlots)}",
          $"weapons seen {Weapons.ByWeapon.Count}, effect GUIDs learned {Weapons.ByGuid.Count}, tracked instances {Recolour.Count}, recoloured assets {Recolour.Done.Count}",
          $"copies: {Clones.MaterialCopies} materials, {Clones.RampCopies} ramp textures",
          NecronGlow.Status(),
          Lightning.Status(),
          $"config file: {Colours.PathName}");
      }
      case "glow":
        return NecronGlow.Status();
      case "lightning":
        // ours|stock|status|set NAME VALUE: the replacement arcs; probe|off|ztest|on: the game's effect (dev)
        return Arg(a, 1) is "ours" or "stock" or "status" or "set" or ""
          ? Lightning.Cmd(Arg(a, 1), Arg(a, 2), Arg(a, 3))
          : NecronGlow.LightningCmd(Arg(a, 1));
      case "reload":
        return Colours.Load() + "; " + Recolour.ReapplyAll();
      case "list":
      {
        var f = Arg(a, 1);
        var rows = Recolour.Done.Where(kv => Match(kv.Key, f) || Match(kv.Value, f)).OrderBy(kv => kv.Key).Select(kv => kv.Value + " -> " + kv.Key.Split(" | ").Last()).ToList();
        return rows.Count == 0 ? "nothing recoloured yet" : $"{rows.Count} recoloured:\n" + string.Join("\n", rows);
      }
      case "toggle":
      {
        var key = Colours.KeyOf(Arg(a, 1)) ?? throw new ArgumentException("unknown army '" + Arg(a, 1) + "'");
        var fc = Colours.File.Factions[key];
        var mode = Arg(a, 2).ToLowerInvariant();
        fc.Enabled = mode == "on" || (mode != "off" && !fc.Enabled);
        Colours.Refresh();
        return $"{key} {(fc.Enabled ? "on" : "off")}; {Recolour.ReapplyAll()}";
      }
      case "set":
      {
        var key = Colours.KeyOf(Arg(a, 1)) ?? throw new ArgumentException("unknown army '" + Arg(a, 1) + "'");
        var fc = Colours.File.Factions[key];
        var which = Arg(a, 2).ToLowerInvariant();
        var cats = which == "all"
          ? Enum.GetValues(typeof(Category)).Cast<Category>().ToArray()
          : new[] { Enum.TryParse<Category>(which, true, out var one) ? one : throw new ArgumentException("category: beam, projectile, muzzle, impact, flame or all") };
        var value = Arg(a, 3);
        foreach (var c in cats)
        {
          var slot = fc.Get(c);
          switch (value.ToLowerInvariant())
          {
            case "stock":
              slot.Colour = null;
              slot.Follow = false;
              break;
            case "follow":
              slot.Colour = null;
              slot.Follow = true;
              break;
            case "nofollow":
              slot.Follow = false;
              break;
            default:
              if (Colours.Parse(value) == null)
              {
                throw new ArgumentException("colour must be #RRGGBB, stock, follow or nofollow");
              }
              slot.Colour = value.StartsWith("#") ? value : "#" + value;
              break;
          }
          if (a.Length > 4)
          {
            slot.Intensity = float.Parse(a[4], CultureInfo.InvariantCulture);
          }
        }
        Colours.Refresh();
        return $"{Colours.Summary()}; {Recolour.ReapplyAll()} (not saved; use save)";
      }
      case "save":
        return Colours.Save();
      case "on":
      case "off":
        Colours.File.Enabled = a[0].ToLowerInvariant() == "on";
        Colours.Refresh();
        return $"colours {(Colours.File.Enabled ? "on" : "off")}; {Recolour.ReapplyAll()}";
      case "restore":
        return Recolour.RestoreAll();
      case "weapons":
      {
        var f = Arg(a, 1);
        var rows = Weapons.ByWeapon.Values.Where(w => Match(w.Name, f) || w.Factions.Any(x => Match(x.ToString(), f)))
          .OrderBy(w => w.Name)
          .Select(w => $"{w.Name}: {(w.Melee ? "melee" : w.Kind.ToString())}, armies [{string.Join(", ", w.Factions)}], {w.Guids.Count} effects")
          .ToList();
        return $"{rows.Count} weapons:\n" + string.Join("\n", rows);
      }
      case "effects":
      {
        var f = Arg(a, 1);
        var rows = Weapons.ByGuid.Values.Where(e => Match(e.Guid, f) || e.Weapons.Any(w => Match(w, f)) || Match(e.Category.ToString(), f))
          .OrderBy(e => e.Category).ThenBy(e => e.Guid)
          .Select(e => $"{e.Guid}: {e.Category} ({e.Kind} weapon), armies [{string.Join(", ", e.Factions)}], weapons [{string.Join(", ", e.Weapons.Take(6))}{(e.Weapons.Count > 6 ? ", ..." : "")}]")
          .ToList();
        return $"{rows.Count} effects:\n" + string.Join("\n", rows);
      }
      case "tracked":
      {
        var f = Arg(a, 1);
        var rows = Recolour.Instances.Where(t => Match(t.Name, f) || Match(t.Applied, f))
          .OrderBy(t => t.Name)
          .Select(t => $"{t.Name} [{t.Guid}]: {(t.Applied == "" ? "stock" : t.Applied)}, last {t.Faction} {t.Category}, {t.Parts.Count} parts, used {t.Uses}x")
          .ToList();
        return $"{rows.Count} tracked:\n" + string.Join("\n", rows);
      }
      case "seen":
        // Round 19 (flamer fire): seen on|off|clear, or seen [text] for the noted effects.
        if (Arg(a, 1) is "on" or "off")
        {
          Seen.On = Arg(a, 1) == "on";
          return "seen " + Arg(a, 1);
        }
        return Seen.List(Arg(a, 1));
      case "dump":
        return Seen.Dump(Arg(a, 1));
      case "scan":
        return Seen.Scan(Arg(a, 1));
      case "find":
        return Seen.Find(Arg(a, 1));
      case "patches":
        return string.Join("\n", Hooks.Report);
      case "selftest":
        return "particle module colours: " + Modules.State;
      default:
        return "unknown command '" + a[0] + "'\n" + Help;
    }
  }
}
