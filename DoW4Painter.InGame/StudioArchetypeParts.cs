namespace DoW4Painter.InGame;

/// <summary>
/// A mod model that borrows a game unit's type uses the game unit's parts (Andreas, Dec 11: schemes painted on the Knight
/// Castellan should carry over to God Machines' Warlord Titan, which shares its type, adm_knightcastellan). A scheme's
/// styles go to parts by number (body part, material type); 68 of the Warlord's 111 parts have numbers the Knight has, so
/// they take the Knight's styles; the other 43 (leg cloth 2, exhaust wax, turret leather 2...) matched no style and kept
/// the default. When the mod model's mask is cleaned (MaskClean), each part number the game unit doesn't have becomes the
/// nearest one it has: same body part and same kind of material (leather 2 -> leather 1), else the same material on
/// another body part (preferring the body), else the same kind anywhere. Numbers that find nothing stay. Titans with a
/// unit type of their own (God Machines 0.1.5 on) keep their parts; Fill gives the Knight's styles to them instead.
/// </summary>
internal static class ArchetypeParts
{
  /// <summary>Part numbers of the game's own model per unit type (read from the game, Dec 11; studio partlist).</summary>
  static readonly Dictionary<string, string> Known = new()
  {
    ["adm_knightcastellan"] = "0/0 0/1 0/2 0/3 0/8 0/9 0/10 0/11 0/14 0/15 0/16 0/17 0/21 0/22 0/23 0/24 0/25 0/26 0/27 0/28 0/29 0/30 1/0 1/3 1/8 1/9 1/10 1/11 1/13 1/14 1/15 1/16 1/17 1/18 1/19 1/20 1/21 1/22 1/23 1/24 1/25 1/28 1/29 1/30 2/0 2/3 2/8 2/9 2/10 2/11 2/14 2/15 2/16 2/17 2/19 2/20 2/21 2/22 2/23 2/24 2/25 2/28 2/29 2/30 3/0 3/8 3/14 3/15 3/16 3/24 3/28 3/30 4/0 4/8 4/14 4/15 4/16 4/24 4/28 4/30 5/0 5/1 5/8 5/11 5/14 5/15 5/16 5/17 5/21 5/22 5/23 5/24 5/25 5/28 5/30 6/0 6/8 6/11 6/14 6/15 6/16 6/17 6/21 6/22 6/23 6/24 6/25 6/28 6/30 7/0 7/11 7/14 7/15 7/16 7/17 7/21 7/22 7/23 7/24 7/25 7/28 7/30 8/0 8/11 8/14 8/15 8/16 8/17 8/21 8/22 8/23 8/24 8/25 8/28 8/30 9/0 9/3 9/8 9/14 9/15 9/16 9/17 9/21 9/22 9/23 9/24 9/25 9/28 9/29 9/30 9/31 10/0 10/3 10/8 10/14 10/15 10/16 10/17 10/21 10/22 10/23 10/24 10/25 10/28 10/29 10/30 11/0 11/14 11/15 11/16 11/17 11/24 11/28 11/29 11/30 12/0 12/14 12/15 12/16 12/17 12/24 12/28 12/29 12/30 13/0 13/3 13/8 13/9 13/13 13/14 13/16 13/17 13/21 13/22 13/23 13/29 13/30 14/0 14/3 14/8 14/22 14/24 14/28 14/29 14/30 15/0 15/3 15/8 15/14 15/15 15/16 15/17 15/19 15/21 15/22 15/23 15/24 15/28 15/29 15/30 16/0 16/3 16/8 16/13 16/14 16/15 16/16 16/17 16/19 16/21 16/22 16/23 16/24 16/28 16/29 16/30 17/0 17/3 17/4 17/8 17/14 17/15 17/16 17/17 17/18 17/19 17/21 17/22 17/23 17/24 17/25 17/27 17/28 17/29 17/30 17/31 18/0 18/3 18/8 18/14 18/15 18/16 18/17 18/18 18/19 18/21 18/22 18/23 18/24 18/27 18/28 18/29 18/30 18/31 19/14 19/15 19/16 19/17 19/19 19/21 19/24 19/25 19/30 20/0 20/3 20/8 20/10 20/11 20/14 20/15 20/16 20/17 20/21 20/22 20/23 20/24 20/25 20/28 20/29 20/30 21/3 21/14 21/15 21/16 21/24 21/25 21/28 21/29 21/30 22/0 22/3 22/8 22/10 22/11 22/14 22/15 22/16 22/17 22/18 22/21 22/22 22/23 22/24 22/25 22/28 22/29 22/30 29/0 29/3 29/8 29/9 29/11 29/13 29/14 29/15 29/16 29/17 29/18 29/19 29/20 29/21 29/22 29/23 29/24 29/25 29/28 29/29 29/30 30/0 30/3 30/8 30/9 30/10 30/13 30/14 30/15 30/16 30/17 30/20 30/21 30/22 30/23 30/24 30/28 30/29 30/30",
  };

  static readonly Dictionary<string, HashSet<int>> Parsed = new();

  static HashSet<int>? Of(string archetype)
  {
    if (Parsed.TryGetValue(archetype, out var set))
    {
      return set;
    }
    if (!Known.TryGetValue(archetype, out var text))
    {
      return null;
    }
    set = new HashSet<int>();
    foreach (var pair in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
    {
      var bm = pair.Split('/');
      set.Add(int.Parse(bm[0]) * 32 + int.Parse(bm[1]));
    }
    Parsed[archetype] = set;
    return set;
  }

  /// <summary>A material type's kind: its library name without the number ("painted_metal_2" -> "painted_metal").</summary>
  static string Kind(string[] names, int material) =>
    material < names.Length ? System.Text.RegularExpressions.Regex.Replace(names[material] ?? "", "_[0-9]+$", "") : "";

  static int Number(string[] names, int material) =>
    material < names.Length && System.Text.RegularExpressions.Regex.Match(names[material] ?? "", "_([0-9]+)$") is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;

  /// <summary>The ids (body * 32 + material, -1 none) rewritten in place to the unit type's own parts; returns a note
  /// for the log, "" when the type has no table.</summary>
  internal static string Remap(int[] ids, string? archetype, string[]? materialNames)
  {
    if (archetype == null || materialNames == null || Of(archetype) is not { } known)
    {
      return "";
    }
    var map = new Dictionary<int, int>();
    foreach (var id in ids)
    {
      if (id < 0 || known.Contains(id) || map.ContainsKey(id))
      {
        continue;
      }
      map[id] = Nearest(id, known, materialNames);
    }
    var moved = 0;
    for (var i = 0; i < ids.Length; i++)
    {
      if (ids[i] >= 0 && map.TryGetValue(ids[i], out var to) && to >= 0)
      {
        ids[i] = to;
        moved++;
      }
    }
    var done = map.Where(kv => kv.Value >= 0).Select(kv => $"{kv.Key / 32}/{kv.Key % 32}->{kv.Value / 32}/{kv.Value % 32}");
    var left = map.Where(kv => kv.Value < 0).Select(kv => $"{kv.Key / 32}/{kv.Key % 32}");
    return $", {map.Count(kv => kv.Value >= 0)} parts mapped to {archetype}'s ({moved} texels: {string.Join(" ", done)}){(left.Any() ? "; no match for " + string.Join(" ", left) : "")}";
  }

  /// <summary>The game unit's part nearest to a part it doesn't have: same body part and same kind of material (leather 2
  /// -> leather 1), else the same material on another body part (the body first), else the same kind anywhere; -1 none.</summary>
  static int Nearest(int id, HashSet<int> known, string[] materialNames)
  {
    int b = id / 32, m = id % 32;
    var kind = Kind(materialNames, m);
    var num = Number(materialNames, m);
    var to = known.Where(k => k / 32 == b && Kind(materialNames, k % 32) == kind).OrderBy(k => Math.Abs(Number(materialNames, k % 32) - num)).DefaultIfEmpty(-1).First();
    if (to < 0)
    {
      to = known.Where(k => k % 32 == m).OrderBy(k => k / 32).DefaultIfEmpty(-1).First();
    }
    if (to < 0)
    {
      to = known.Where(k => Kind(materialNames, k % 32) == kind).OrderBy(k => k / 32 == b ? 0 : 1).ThenBy(k => Math.Abs(Number(materialNames, k % 32) - num)).DefaultIfEmpty(-1).First();
    }
    return to;
  }

  /// <summary>
  /// God Machines' Titans have unit types of their own since 0.1.5 ("warlord"; 0.1.9 adds "reaver" and "warhound"), whose
  /// paint data starts as a copy of the Knight Castellan's (God Machines' Archetype.Copy, UnitData). Remap above only ran
  /// for models of the Knight's own type, so from 0.1.5 on the Titan's parts the Knight lacks were in none of the copied
  /// style lists and stayed unpainted (black under Heat Glow, Dec 13). Rather than merging those parts into the Knight's
  /// in the mask (fewer parts to paint on the Titan), each one joins the style lists of its nearest Knight part in the
  /// Titan's own data: base colours and Advanced styles alike. Only while none of those parts is in any list yet: once
  /// one is (filled here, or painted by the player), the data is left alone. Returns a note for the log, "" if nothing.
  /// Units copied from another donor (the Gargant and Stompas from the Gorkanaut, the Astraeus from the Repulsor, the
  /// Megalith from the Monolith) have no part table here: the parts their copied base colours name count as the donor's,
  /// and only parts no style names at all are filled (Dec 26).
  /// </summary>
  internal static string Fill(Assets.Code.ArmyPainter.Serialization.ArmyPainterArchetypeData data, string archetype, HashSet<int> modelParts, string[] materialNames)
  {
    if (Studio.Titans.DonorOf(archetype) is not { } donor)
    {
      return "";
    }
    var lists = new List<Il2CppSystem.Collections.Generic.List<UnityEngine.Vector2Int>>();
    var baseTargets = data.BaseMaterialTargets;
    for (var i = 0; baseTargets != null && i < baseTargets.Count; i++)
    {
      if (baseTargets[i]?.MaterialTargets is { } l)
      {
        lists.Add(l);
      }
    }
    var known = Of(donor) ?? Named(lists);
    var named = Of(donor) == null;
    var advanced = data.AdvancedTargets;
    for (var i = 0; advanced != null && i < advanced.Count; i++)
    {
      if (advanced[i]?.TargetList is { } l)
      {
        lists.Add(l);
      }
    }
    if (known.Count == 0)
    {
      Once(archetype, "no base colours in its data to take styles from");
      return "";
    }
    var listed = named ? Named(lists) : known;
    var extra = modelParts.Where(p => p > 0 && !listed.Contains(p)).ToList();
    if (extra.Count == 0)
    {
      Once(archetype, named ? $"all {modelParts.Count} parts of its masks have a style already"
        : $"all {modelParts.Count} parts of its masks are parts the {donor} has too: its styles reach them");
      return "";
    }
    var extraSet = new HashSet<int>(extra);
    foreach (var l in lists)
    {
      for (var i = 0; i < l.Count; i++)
      {
        if (extraSet.Contains(l[i].x * 32 + l[i].y))
        {
          Once(archetype, $"{extra.Count} parts the {donor} lacks; its data has styles on them already (God Machines' or the player's): left as it is");
          return "";
        }
      }
    }
    var added = 0;
    var mapped = new List<string>();
    foreach (var p in extra)
    {
      var q = Nearest(p, known, materialNames);
      if (q < 0)
      {
        continue;
      }
      var from = new UnityEngine.Vector2Int(q / 32, q % 32);
      var to = new UnityEngine.Vector2Int(p / 32, p % 32);
      var any = false;
      foreach (var l in lists)
      {
        if (l.Contains(from))
        {
          l.Add(to);
          added++;
          any = true;
        }
      }
      if (any)
      {
        mapped.Add($"{p / 32}/{p % 32}->{q / 32}/{q % 32}");
      }
    }
    return added == 0 ? "" : $"{mapped.Count} of its {extra.Count} parts the {donor} lacks take the styles of the nearest {donor} part ({added} list entries: {string.Join(" ", mapped)})";
  }

  /// <summary>Every part the style lists name.</summary>
  static HashSet<int> Named(List<Il2CppSystem.Collections.Generic.List<UnityEngine.Vector2Int>> lists)
  {
    var parts = new HashSet<int>();
    foreach (var l in lists)
    {
      for (var i = 0; i < l.Count; i++)
      {
        parts.Add(l[i].x * 32 + l[i].y);
      }
    }
    return parts;
  }

  static readonly HashSet<string> Told = new();

  /// <summary>Why a Titan's data was left alone, once per unit type and session.</summary>
  static void Once(string archetype, string why)
  {
    if (Told.Add(archetype))
    {
      Plugin.Logger.LogInfo($"Unit data: {archetype}: {why}");
    }
  }
}
