using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Clean part masks for mod models (Andreas, Dec 10: the God Machines Warlord Titan's selection outline scribbles over
/// every panel). A model's region mask (ArmyPainterModelData.RegionMaskTexture, "APid": R and G are a part's two indices
/// in steps of 255/31) should hold one solid id per part; the Titan's has about 20,000 one-texel specks and 3-5 % texels of
/// no part per map, and the Painter's outline traces every one. When the Painter allocates a baker of a model that isn't
/// the game's (its model data isn't named "..._LOD0"), the mask is read back once, each texel whose four neighbours all
/// carry another id (and each texel of no part inside a part) takes the id most of its eight neighbours carry, and the
/// cleaned copy (uncompressed, point filtered, ids exactly on the grid) replaces the mask. Larger areas stay as they are.
/// Setting: Studio CleanModMasks.
/// </summary>
[HarmonyPatch]
internal static class MaskClean
{
  // Cleaned masks by model data name (read once per game), and what each pass changed.
  static readonly Dictionary<string, Texture2D> Cleaned = new();
  // The mod's own masks behind the cleaned ones, by the same key.
  static readonly Dictionary<string, Texture2D> Originals = new();
  internal static readonly List<string> Report = new();

  /// <summary>Runs of one id smaller than this (in texels) merge into the part around them.</summary>
  internal static int MinIsland = 32;

  /// <summary>The same for God Machines' Titans, whose masks split each part into many patches (the hover outline draws
  /// round every one, Dec 16). 32 like the rest until the census in game says how far to go (dev "maskmin titan n").</summary>
  internal static int TitanMinIsland = 32;

  static int MinIslandFor(string? archetype) => Studio.Titans.Of(archetype) != null ? TitanMinIsland : MinIsland;

  /// <summary>Dev: the cleaned masks forgotten, so the next bake of each cleans its mask again.</summary>
  internal static void Forget()
  {
    Cleaned.Clear();
    Report.Clear();
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.Allocate))]
  static void Allocating(ArmyPainterModelBaker __instance)
  {
    using var perf = Perf.Measure(Perf.MaskCleanBake);
    try
    {
      var md = __instance._modelData;
      // RemForge Mark VII bakes its helmets through the game's baker with its own masks, one per detail level under one
      // name: left as they are (cleaning them cached one LOD's mask for all and moved lens and trim paint).
      // The Armoury's pieces (model data "Armoury_<pack>") paint exact part ids and change their part map while the game
      // runs: cleaning found nothing ("0 texels cleaned") and its cache gave every later map of a piece its first one
      // (Armoury test turn, Dec 16: all colour presets looked the same until a restart). Left as they are too.
      if (!Plugin.Cfg.CleanModMasks.Value || md == null || md.name == null || md.name.StartsWith("RemForge_") || md.name.StartsWith("Armoury_"))
      {
        return;
      }
      // The game's models are named ..._LOD0 (and _LOD1...); mod models named that way are listed in ModModelNames
      // (God Machines 0.1.5, Dec 11: warlord_legs_LOD0 and so on, so the Titan's masks went uncleaned again).
      // Only their Painter detail level (LOD0): battles show no selection outline.
      if (md.name.Contains("_LOD") && !(ModModel(md.name) && md.name.EndsWith("_LOD0")))
      {
        return;
      }
      // By model and unit type: God Machines' three Titans (0.1.9) might name their models alike.
      var archetype = Studio.Scene?._archetype?.Identifier;
      var key = md.name + "|" + archetype;
      if (Cleaned.TryGetValue(key, out var done) && done != null && !done.WasCollected)
      {
        md._regionMaskTexture = done;
        return;
      }
      var names = __instance.Library?._materialTypeMapping;
      var materials = names == null ? null : Enumerable.Range(0, names.Length).Select(i => names[i] ?? "").ToArray();
      var mask = md._regionMaskTexture;
      // Cleaned before and forgotten (dev "maskmin"): cleaned again from the mod's own mask.
      if (mask != null && mask.name.EndsWith("_clean") && Originals.TryGetValue(key, out var own) && own != null && !own.WasCollected)
      {
        mask = own;
      }
      if (mask != null && !mask.name.EndsWith("_clean") && Clean(mask, archetype, materials) is { } clean)
      {
        Originals[key] = mask;
        Cleaned[key] = clean;
        md._regionMaskTexture = clean;
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Mask clean: " + e.Message);
    }
  }

  /// <summary>Part ids (body * 32 + material) each mod unit type's cleaned masks hold, with its material names: for
  /// ArchetypeParts.Fill.</summary>
  internal static readonly Dictionary<string, (HashSet<int> Parts, string[] Materials)> PartsOf = new();

  /// <summary>When a mask of the unit type last added parts (its model's masks are cleaned one by one as they load).</summary>
  internal static readonly Dictionary<string, float> PartsChanged = new();

  // God Machines' Titans name their models after their unit type (warlord_legs_LOD0): every Titan it lists counts, also
  // when the setting still holds 0.10.0's default ("warlord_").
  static bool ModModel(string name) =>
    Studio.Titans.All.Any(t => name.StartsWith(t.Id + "_", StringComparison.OrdinalIgnoreCase)) ||
    Plugin.Cfg.ModModelNames.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
      .Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));

  /// <summary>Runs of one id (4-connected) smaller than minIsland take the id most of their border carries; with
  /// onlyIfBigElsewhere, only when their id also has a run of minIsland or more (stray bits of a big part go, small
  /// parts of their own stay). Returns how many runs were merged.</summary>
  /// <summary>A game byte array copied in one block (element by element took seconds for a 4096 x 2048 map).</summary>
  internal static byte[] Bytes(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte> data)
  {
    var raw = new byte[data.Length];
    // The array's elements follow its header (class, monitor, bounds, length: four pointers).
    System.Runtime.InteropServices.Marshal.Copy(IntPtr.Add(data.Pointer, 4 * IntPtr.Size), raw, 0, raw.Length);
    return raw;
  }

  internal static int MergeSmallRuns(int[] ids, int w, int h, int minIsland, bool onlyIfBigElsewhere)
  {
    // Islands: runs of one id (4-connected). A run smaller than MinIsland takes the id most of its border carries, but
    // only when its id also has a run of MinIsland or more somewhere: stray bits of a big part go, small parts of their
    // own (rivets, trim) stay (Dec 10: merging every small run took the Titan's main map from 159 parts to 37).
    var islands = 0;
    var changed = 0;
    var comp = new int[w * h];
    var queue = new int[w * h];
    var sizes = new List<int> { 0 };
    var compId = new List<int> { -1 };
    var biggest = new Dictionary<int, int>();
    for (var start = 0; start < ids.Length; start++)
    {
      if (comp[start] != 0 || ids[start] < 0)
      {
        continue;
      }
      var id = ids[start];
      var label = sizes.Count;
      int head = 0, tail = 0;
      queue[tail++] = start;
      comp[start] = label;
      while (head < tail)
      {
        var i = queue[head++];
        int x = i % w, y = i / w;
        for (var k = 0; k < 4; k++)
        {
          var nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0);
          var ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
          if (nx < 0 || ny < 0 || nx >= w || ny >= h)
          {
            continue;
          }
          var j2 = ny * w + nx;
          if (comp[j2] == 0 && ids[j2] == id)
          {
            comp[j2] = label;
            queue[tail++] = j2;
          }
        }
      }
      sizes.Add(tail);
      compId.Add(id);
      biggest[id] = Math.Max(biggest.TryGetValue(id, out var b0) ? b0 : 0, tail);
    }
    // Border votes of each small run whose id has a big run elsewhere.
    var votes = new Dictionary<int, Dictionary<int, int>>();
    for (var i = 0; i < ids.Length; i++)
    {
      var c = comp[i];
      if (c == 0 || sizes[c] >= minIsland || (onlyIfBigElsewhere && biggest[compId[c]] < minIsland))
      {
        continue;
      }
      int x = i % w, y = i / w;
      for (var k = 0; k < 4; k++)
      {
        var nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0);
        var ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
        if (nx < 0 || ny < 0 || nx >= w || ny >= h)
        {
          continue;
        }
        var nid = ids[ny * w + nx];
        if (nid > 0 && nid != compId[c])
        {
          if (!votes.TryGetValue(c, out var v))
          {
            votes[c] = v = new Dictionary<int, int>();
          }
          v[nid] = v.TryGetValue(nid, out var n0) ? n0 + 1 : 1;
        }
      }
    }
    var into = new Dictionary<int, int>();
    foreach (var (c, v) in votes)
    {
      var best = -1;
      var most = 0;
      foreach (var (nid, n1) in v)
      {
        if (n1 > most)
        {
          most = n1;
          best = nid;
        }
      }
      if (best > 0)
      {
        into[c] = best;
        islands++;
      }
    }
    for (var i = 0; i < ids.Length; i++)
    {
      if (comp[i] != 0 && into.TryGetValue(comp[i], out var nid))
      {
        ids[i] = nid;
        changed++;
      }
    }
    return islands;
  }

  /// <summary>Dev: the runs (4-connected islands) of one part in a mask, or the parts with the most runs: how a mod's
  /// mask splits its parts into patches (the hover outline draws round each run).</summary>
  internal static string Census(Texture2D mask, int part = -1)
  {
    int w = mask.width, h = mask.height;
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    var filter = mask.filterMode;
    byte[] raw;
    try
    {
      mask.filterMode = FilterMode.Point;
      Graphics.Blit(mask, rt);
      RenderTexture.active = rt;
      var read = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
      read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
      read.Apply(false);
      raw = Bytes(read.GetRawTextureData());
      UnityEngine.Object.Destroy(read);
    }
    finally
    {
      mask.filterMode = filter;
      RenderTexture.active = before;
      RenderTexture.ReleaseTemporary(rt);
    }
    var ids = new int[w * h];
    for (var i = 0; i < ids.Length; i++)
    {
      var o = i * 4;
      ids[i] = raw[o + 3] < 128 ? -1 : ((raw[o] * 31 + 127) / 255) * 32 + (raw[o + 1] * 31 + 127) / 255;
    }
    var seen = new bool[w * h];
    var queue = new int[w * h];
    var runs = new Dictionary<int, List<int>>();
    for (var start = 0; start < ids.Length; start++)
    {
      if (seen[start] || ids[start] < 0)
      {
        continue;
      }
      var id = ids[start];
      int head = 0, tail = 0;
      queue[tail++] = start;
      seen[start] = true;
      while (head < tail)
      {
        var i = queue[head++];
        int x = i % w, y = i / w;
        for (var k = 0; k < 4; k++)
        {
          var nx = x + (k == 0 ? 1 : k == 1 ? -1 : 0);
          var ny = y + (k == 2 ? 1 : k == 3 ? -1 : 0);
          if (nx < 0 || ny < 0 || nx >= w || ny >= h)
          {
            continue;
          }
          var j = ny * w + nx;
          if (!seen[j] && ids[j] == id)
          {
            seen[j] = true;
            queue[tail++] = j;
          }
        }
      }
      if (!runs.TryGetValue(id, out var list))
      {
        runs[id] = list = new List<int>();
      }
      list.Add(tail);
    }
    string Line(int id, List<int> l)
    {
      l.Sort();
      var total = l.Sum(x => (long)x);
      int Under(int n) => l.Count(x => x < n);
      return $"{id / 32}/{id % 32}: {l.Count} runs, {total} texels, biggest {l[^1]}, median {l[l.Count / 2]}; runs under 256: {Under(256)}, 1024: {Under(1024)}, 4096: {Under(4096)}";
    }
    if (part >= 0)
    {
      return runs.TryGetValue(part, out var one) ? $"{mask.name} {w}x{h}: " + Line(part, one) : $"{mask.name}: no part {part / 32}/{part % 32}";
    }
    var all = runs.Values.SelectMany(x => x).ToList();
    return $"{mask.name} {w}x{h}: {runs.Count} parts in {all.Count} runs (under 256: {all.Count(x => x < 256)}, 1024: {all.Count(x => x < 1024)}, 4096: {all.Count(x => x < 4096)})\n  "
      + string.Join("\n  ", runs.OrderByDescending(kv => kv.Value.Count).Take(8).Select(kv => Line(kv.Key, kv.Value)));
  }

  static Texture2D? Clean(Texture2D mask, string? archetype = null, string[]? materials = null)
  {
    int w = mask.width, h = mask.height;
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    var filter = mask.filterMode;
    byte[] raw;
    try
    {
      // Point sampling: ids are data, never blended.
      mask.filterMode = FilterMode.Point;
      Graphics.Blit(mask, rt);
      RenderTexture.active = rt;
      var read = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
      read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
      read.Apply(false);
      raw = Bytes(read.GetRawTextureData());
      UnityEngine.Object.Destroy(read);
    }
    finally
    {
      mask.filterMode = filter;
      RenderTexture.active = before;
      RenderTexture.ReleaseTemporary(rt);
    }

    // Ids per texel (-1: not covered).
    var ids = new int[w * h];
    for (var i = 0; i < ids.Length; i++)
    {
      var o = i * 4;
      ids[i] = raw[o + 3] < 128 ? -1 : ((raw[o] * 31 + 127) / 255) * 32 + (raw[o + 1] * 31 + 127) / 255;
    }
    var changed = 0;
    var counts = new Dictionary<int, int>();
    for (var pass = 0; pass < 2; pass++)
    {
      var next = (int[])ids.Clone();
      for (var y = 1; y < h - 1; y++)
      {
        for (var x = 1; x < w - 1; x++)
        {
          var i = y * w + x;
          var c = ids[i];
          if (c < 0)
          {
            continue;
          }
          int l = ids[i - 1], r = ids[i + 1], u = ids[i - w], d = ids[i + w];
          var speck = c != l && c != r && c != u && c != d;
          var hole = c == 0 && l > 0 && r > 0 && u > 0 && d > 0;
          if (!speck && !hole)
          {
            continue;
          }
          counts.Clear();
          for (var dy = -1; dy <= 1; dy++)
          {
            for (var dx = -1; dx <= 1; dx++)
            {
              var n = ids[i + dy * w + dx];
              if ((dx != 0 || dy != 0) && n > 0)
              {
                counts[n] = counts.TryGetValue(n, out var k) ? k + 1 : 1;
              }
            }
          }
          var best = c;
          var most = 0;
          foreach (var (id, k) in counts)
          {
            if (k > most)
            {
              most = k;
              best = id;
            }
          }
          if (best != c && most >= 3)
          {
            next[i] = best;
            changed++;
          }
        }
      }
      ids = next;
    }

    var min = MinIslandFor(archetype);
    var islands = MergeSmallRuns(ids, w, h, min, true);
    // Part numbers the unit type's own model doesn't have become its nearest (ArchetypeParts).
    var remapped = ArchetypeParts.Remap(ids, archetype, materials);
    if (!string.IsNullOrEmpty(archetype) && materials != null)
    {
      if (!PartsOf.TryGetValue(archetype, out var known))
      {
        PartsOf[archetype] = known = (new HashSet<int>(), materials);
      }
      foreach (var id in ids)
      {
        if (id >= 0)
        {
          known.Parts.Add(id);
        }
      }
      PartsChanged[archetype] = Time.unscaledTime;
    }

    var outBytes = new byte[raw.Length];
    for (var i = 0; i < ids.Length; i++)
    {
      var o = i * 4;
      if (ids[i] < 0)
      {
        outBytes[o] = raw[o];
        outBytes[o + 1] = raw[o + 1];
        outBytes[o + 2] = raw[o + 2];
        outBytes[o + 3] = raw[o + 3];
        continue;
      }
      outBytes[o] = (byte)((ids[i] / 32 * 255 + 15) / 31);
      outBytes[o + 1] = (byte)((ids[i] % 32 * 255 + 15) / 31);
      outBytes[o + 2] = raw[o + 2];
      outBytes[o + 3] = 255;
    }
    var clean = new Texture2D(w, h, TextureFormat.RGBA32, false, true)
    {
      name = mask.name + "_clean",
      filterMode = FilterMode.Point,
      wrapMode = mask.wrapMode,
      hideFlags = HideFlags.DontUnloadUnusedAsset,
    };
    clean.LoadRawTextureData((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)outBytes);
    clean.Apply(false, false);
    var line = $"{mask.name} {w}x{h}: {changed} texels cleaned ({islands} islands under {min} texels){remapped}";
    Report.Add(line);
    Plugin.Logger.LogInfo("Mask clean: " + line);
    return clean;
  }
}
