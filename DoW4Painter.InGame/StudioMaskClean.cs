using System.Diagnostics;
using System.Runtime.InteropServices;
using BepInEx;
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
/// The game's own masks too, in the Painter only (Dec 20, research 2026-12-20_pixel-bleed: the bolt rifle's mask has
/// 11,498 stray texels, dithered bands and one-texel lines of other materials, invisible in the stock colours and red
/// specks once painted): the same speck pass, then runs under 16 texels whose id has a larger run elsewhere. The work
/// (about 0.5 to 1 s for 4096 x 2048) runs off the main thread once per model; the Painter bakes again when it is done.
/// What it changed is kept for the session and on disk (BepInEx/config/DoW4Painter/mask-cache, checked against the
/// game's mask), so later views only read the mask back and upload the copy. The game's masks come back when the
/// Painter closes, so battles and multiplayer never see the copies. Setting: Studio CleanGameMasks.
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
      if (md == null || md.name == null || md.name.StartsWith("RemForge_") || md.name.StartsWith("Armoury_"))
      {
        return;
      }
      // Not in battles (Dec 20, Andreas: a 4-player skirmish with a Titan army hung at 70 % loading): battles draw no
      // selection outline, and each Titan cleaned its twenty 4096 x 4096 masks on the loading screen.
      if (SchemeExtras.BattleHook.InBattle && !Driver.PainterOpen)
      {
        return;
      }
      // The game's models are named ..._LOD0 (and _LOD1...); mod models named that way are listed in ModModelNames
      // (God Machines 0.1.5, Dec 11: warlord_legs_LOD0 and so on, so the Titan's masks went uncleaned again).
      // Only their Painter detail level (LOD0): battles show no selection outline.
      if (md.name.Contains("_LOD") && !(ModModel(md.name) && md.name.EndsWith("_LOD0")))
      {
        if (md.name.EndsWith("_LOD0") && !ModModel(md.name))
        {
          Game(md);
        }
        return;
      }
      if (!Plugin.Cfg.CleanModMasks.Value)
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
    var ids = Ids(Read(mask));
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

  /// <summary>A mask's texels as RGBA bytes, read back through a render target of its size (the game's masks aren't
  /// readable). Main thread only.</summary>
  static byte[] Read(Texture2D mask)
  {
    int w = mask.width, h = mask.height;
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    var filter = mask.filterMode;
    try
    {
      // Point sampling: ids are data, never blended.
      mask.filterMode = FilterMode.Point;
      Graphics.Blit(mask, rt);
      RenderTexture.active = rt;
      var read = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
      read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
      read.Apply(false);
      var raw = Bytes(read.GetRawTextureData());
      UnityEngine.Object.Destroy(read);
      return raw;
    }
    finally
    {
      mask.filterMode = filter;
      RenderTexture.active = before;
      RenderTexture.ReleaseTemporary(rt);
    }
  }

  /// <summary>Ids per texel (part * 32 + material; -1: not covered).</summary>
  internal static int[] Ids(byte[] raw)
  {
    var ids = new int[raw.Length / 4];
    for (var i = 0; i < ids.Length; i++)
    {
      var o = i * 4;
      ids[i] = raw[o + 3] < 128 ? -1 : ((raw[o] * 31 + 127) / 255) * 32 + (raw[o + 1] * 31 + 127) / 255;
    }
    return ids;
  }

  /// <summary>Two passes: each texel whose four neighbours all carry another id (and each id-0 texel inside a part)
  /// takes the id most of its eight neighbours carry, when three or more agree. Pure C#: safe off the main thread.</summary>
  internal static int[] Specks(int[] ids, int w, int h, out int changed)
  {
    changed = 0;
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
    return ids;
  }

  static Texture2D? Clean(Texture2D mask, string? archetype = null, string[]? materials = null)
  {
    int w = mask.width, h = mask.height;
    var raw = Read(mask);
    var ids = Specks(Ids(raw), w, h, out var changed);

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

  /// <summary>Runs of one id smaller than this merge into the part around them in the game's masks (the research's
  /// simulation used 16; lenses, seals and rivets are larger).</summary>
  internal static int GameMinIsland = 16;

  // Cache files: "DMC1", then the version (bump it when the cleaning changes: older files are made again).
  const int CacheMagic = 0x31434D44;
  const int CacheVersion = 1;

  sealed class GameMask
  {
    internal string Name = "";
    internal int W, H;
    // The cleaned copy, on the GPU while the Painter is open.
    internal Texture2D? Clean;
    // What cleaning changed (texel, new id): small, kept for the session and on disk.
    internal int[]? At;
    internal ushort[]? To;
    internal bool Busy;
    internal string Failed = "";
    // Model data that show the copy, with their own mask (back when the Painter closes).
    internal readonly Dictionary<IntPtr, (ArmyPainterModelData Md, Texture2D Own)> Holders = new();
  }

  // By model name and mask size.
  static readonly Dictionary<string, GameMask> GameMasks = new();

  static void Note(string line)
  {
    Report.Add(line);
    Plugin.Logger.LogInfo("Mask clean: " + line);
  }

  /// <summary>A game model allocated in the Painter: its cleaned mask if there is one, else made (from the cache
  /// right away, or off the main thread, then the Painter bakes again).</summary>
  static void Game(ArmyPainterModelData md)
  {
    // Painter only and never in multiplayer; auto parts makes its own masks for its models.
    if (!Plugin.Cfg.CleanGameMasks.Value || !Bake.InPainter || SchemeExtras.BattleHook.Multiplayer || AutoParts.Wanted(md.name))
    {
      return;
    }
    var mask = md._regionMaskTexture;
    if (mask == null || mask.name.EndsWith("_clean"))
    {
      return;
    }
    var key = $"{md.name} {mask.width}x{mask.height}";
    if (!GameMasks.TryGetValue(key, out var g))
    {
      GameMasks[key] = g = new GameMask { Name = md.name, W = mask.width, H = mask.height };
    }
    g.Holders[md.Pointer] = (md, mask);
    if (g.Clean != null && !g.Clean.WasCollected)
    {
      md._regionMaskTexture = g.Clean;
      return;
    }
    // One job per model; no read-backs while the parade loads its copies (they keep the game's masks).
    if (g.Busy || g.Failed != "" || Studio.Parade.Busy)
    {
      return;
    }
    var watch = Stopwatch.StartNew();
    var raw = Read(mask);
    var sum = Checksum(raw);
    if (g.At == null)
    {
      LoadCache(key, g, sum);
    }
    if (g.At != null && g.To != null)
    {
      Give(g, Upload(mask, raw, g.At, g.To));
      Note($"{g.Name} {g.W}x{g.H} (game): {g.At.Length} texels cleaned, known already, read and uploaded in {watch.ElapsedMilliseconds} ms");
      return;
    }
    g.Busy = true;
    int w = g.W, h = g.H, min = GameMinIsland;
    var readMs = watch.ElapsedMilliseconds;
    Task.Run(() =>
    {
      try
      {
        var work = Stopwatch.StartNew();
        var (at, to, islands) = Diff(raw, w, h, min);
        var ms = work.ElapsedMilliseconds;
        Driver.RunOnMain(() => GameCleaned(g, key, raw, at, to, sum, $"{at.Length} texels cleaned ({islands} runs under {min} texels) in {ms} ms off the main thread, read back in {readMs} ms"));
      }
      catch (Exception e)
      {
        Driver.RunOnMain(() =>
        {
          g.Busy = false;
          g.Failed = e.Message;
          Plugin.Logger.LogWarning($"Mask clean: {g.Name}: {e}");
        });
      }
    });
  }

  /// <summary>The speck pass and the small runs, as for mod masks but runs under minIsland (texel, new id). Pure C#:
  /// runs off the main thread.</summary>
  internal static (int[] At, ushort[] To, int Islands) Diff(byte[] raw, int w, int h, int minIsland)
  {
    var before = Ids(raw);
    var ids = Specks(before, w, h, out _);
    var islands = MergeSmallRuns(ids, w, h, minIsland, true);
    var at = new List<int>();
    var to = new List<ushort>();
    for (var i = 0; i < ids.Length; i++)
    {
      if (ids[i] != before[i] && ids[i] >= 0)
      {
        at.Add(i);
        to.Add((ushort)ids[i]);
      }
    }
    return (at.ToArray(), to.ToArray(), islands);
  }

  /// <summary>Back on the main thread after the work: kept, cached, and shown if the model is still on show.</summary>
  static void GameCleaned(GameMask g, string key, byte[] raw, int[] at, ushort[] to, ulong sum, string what)
  {
    g.Busy = false;
    g.At = at;
    g.To = to;
    SaveCache(key, g.W, g.H, sum, at, to);
    var users = g.Holders.Values.Where(u => u.Md != null && !u.Md.WasCollected && u.Own != null && !u.Own.WasCollected && u.Md._regionMaskTexture?.Pointer == u.Own.Pointer).ToList();
    if (!Bake.InPainter || !Plugin.Cfg.CleanGameMasks.Value || users.Count == 0)
    {
      Note($"{g.Name} {g.W}x{g.H} (game): {what}; shown next time (the Painter closed meanwhile)");
      return;
    }
    var watch = Stopwatch.StartNew();
    Give(g, Upload(users[0].Own, raw, at, to));
    // The unit on show baked with the game's mask meanwhile.
    Studio.Scene?.SetBakerDirty();
    Note($"{g.Name} {g.W}x{g.H} (game): {what}, uploaded in {watch.ElapsedMilliseconds} ms");
  }

  /// <summary>The model's own mask while a cleaned copy stands in for it, else null.</summary>
  internal static Texture2D? Own(ArmyPainterModelData md)
  {
    foreach (var g in GameMasks.Values)
    {
      if (g.Holders.TryGetValue(md.Pointer, out var held) && held.Own != null && !held.Own.WasCollected && held.Own.Pointer != md._regionMaskTexture?.Pointer)
      {
        return held.Own;
      }
    }
    return null;
  }

  static void Give(GameMask g, Texture2D clean)
  {
    g.Clean = clean;
    foreach (var (md, own) in g.Holders.Values)
    {
      if (md != null && !md.WasCollected && own != null && md._regionMaskTexture?.Pointer == own.Pointer)
      {
        md._regionMaskTexture = clean;
      }
    }
  }

  // Model data already looked at by OnShow's hold, by pointer and mask.
  static readonly HashSet<(IntPtr Md, IntPtr Mask)> Held = new();

  /// <summary>LateUpdate while the Painter is open: the cleaned mask on the model data the Painter really bakes from. The
  /// one passed to Allocate is often another object of the same name (two "ork_warboss_LOD0", Dec 26: every game unit
  /// was still painted with the game's own mask).</summary>
  internal static void Hold()
  {
    if (!Bake.InPainter || Studio.Parade.Busy || Studio.Scene?._bakers is not { } bakers)
    {
      return;
    }
    for (var i = 0; i < bakers.Count; i++)
    {
      if (bakers[i]?._modelData is not { } md || md._regionMaskTexture is not { } mask || Held.Contains((md.Pointer, mask.Pointer))
        || md.name is not { } name || !name.EndsWith("_LOD0") || name.StartsWith("Armoury_") || name.StartsWith("RemForge_") || ModModel(name))
      {
        continue;
      }
      Game(md);
      Held.Add((md.Pointer, mask.Pointer));
      if (md._regionMaskTexture?.Pointer != mask.Pointer)
      {
        Studio.Scene?.SetBakerDirty();
        Plugin.Logger.LogInfo($"Mask clean: on {name} ({md.GetInstanceID()}), the one on show");
      }
    }
  }

  /// <summary>Dev: the mask of each baker on show.</summary>
  internal static string OnShow()
  {
    var lines = new List<string>();
    var b = Studio.Scene?._bakers;
    for (var i = 0; b != null && i < b.Count; i++)
    {
      var md = b[i]?._modelData;
      lines.Add($"{md?.name} {md?.GetInstanceID()} {md?.Pointer} mask {md?._regionMaskTexture?.name} {md?._regionMaskTexture?.Pointer}");
    }
    return string.Join("\n", lines);
  }

  /// <summary>The game's mask bytes with the changes in, as a point-filtered texture with ids on the grid there.</summary>
  static Texture2D Upload(Texture2D own, byte[] raw, int[] at, ushort[] to)
  {
    for (var k = 0; k < at.Length; k++)
    {
      var o = at[k] * 4;
      raw[o] = (byte)((to[k] / 32 * 255 + 15) / 31);
      raw[o + 1] = (byte)((to[k] % 32 * 255 + 15) / 31);
      raw[o + 3] = 255;
    }
    Studio.DrawnDetails.Apply(own.name, raw, own.width, own.height);
    var clean = new Texture2D(own.width, own.height, TextureFormat.RGBA32, false, true)
    {
      name = own.name + "_clean",
      filterMode = FilterMode.Point,
      wrapMode = own.wrapMode,
      hideFlags = HideFlags.DontUnloadUnusedAsset,
    };
    clean.LoadRawTextureData((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)raw);
    // No copy in main memory (32 MB): the mod reads masks back through the GPU.
    clean.Apply(false, true);
    return clean;
  }

  /// <summary>The Painter closed: every game model gets its own mask back and the copies are freed (they come back from
  /// the kept changes at the next view).</summary>
  internal static void PainterClosed()
  {
    Held.Clear();
    foreach (var g in GameMasks.Values)
    {
      var t = g.Clean;
      foreach (var (md, own) in g.Holders.Values)
      {
        if (t != null && md != null && !md.WasCollected && own != null && !own.WasCollected && md._regionMaskTexture?.Pointer == t.Pointer)
        {
          md._regionMaskTexture = own;
        }
      }
      g.Holders.Clear();
      g.Clean = null;
      if (t != null)
      {
        // A moment later: a bake already recorded may still read it.
        Driver.RunLater(3f, () =>
        {
          if (t != null && !t.WasCollected)
          {
            UnityEngine.Object.Destroy(t);
          }
        });
      }
    }
  }

  static ulong Checksum(byte[] raw)
  {
    var h = 14695981039346656037UL;
    foreach (var v in MemoryMarshal.Cast<byte, ulong>(raw.AsSpan()))
    {
      h = (h ^ v) * 1099511628211UL;
    }
    return h;
  }

  static string CacheFile(string key) =>
    Path.Combine(Paths.ConfigPath, "DoW4Painter", "mask-cache", string.Concat(key.Select(ch => char.IsLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_')) + ".bin");

  /// <summary>The changes from an earlier session, if they were made from this very mask (same size, same bytes).</summary>
  static void LoadCache(string key, GameMask g, ulong sum)
  {
    try
    {
      var file = CacheFile(key);
      if (!File.Exists(file))
      {
        return;
      }
      using var r = new BinaryReader(File.OpenRead(file));
      if (r.ReadInt32() != CacheMagic || r.ReadInt32() != CacheVersion || r.ReadInt32() != g.W || r.ReadInt32() != g.H || r.ReadInt32() != GameMinIsland || r.ReadUInt64() != sum)
      {
        return;
      }
      var n = r.ReadInt32();
      if (n < 0 || n > g.W * g.H)
      {
        return;
      }
      var at = MemoryMarshal.Cast<byte, int>(r.ReadBytes(n * 4).AsSpan()).ToArray();
      var to = MemoryMarshal.Cast<byte, ushort>(r.ReadBytes(n * 2).AsSpan()).ToArray();
      if (at.Length != n || to.Length != n || at.Any(i => i < 0 || i >= g.W * g.H))
      {
        return;
      }
      g.At = at;
      g.To = to;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo($"Mask clean: cache of {g.Name} unreadable: {e.Message}");
    }
  }

  static void SaveCache(string key, int w, int h, ulong sum, int[] at, ushort[] to)
  {
    var file = CacheFile(key);
    var min = GameMinIsland;
    Task.Run(() =>
    {
      try
      {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        using (var wr = new BinaryWriter(File.Create(tmp)))
        {
          wr.Write(CacheMagic);
          wr.Write(CacheVersion);
          wr.Write(w);
          wr.Write(h);
          wr.Write(min);
          wr.Write(sum);
          wr.Write(at.Length);
          wr.Write(MemoryMarshal.AsBytes(at.AsSpan()));
          wr.Write(MemoryMarshal.AsBytes(to.AsSpan()));
        }
        File.Move(tmp, file, true);
      }
      catch (Exception e)
      {
        Driver.RunOnMain(() => Plugin.Logger.LogInfo("Mask clean: cache not written: " + e.Message));
      }
    });
  }
}
