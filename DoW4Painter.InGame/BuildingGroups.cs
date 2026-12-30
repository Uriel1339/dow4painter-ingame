using System.Runtime.InteropServices;
using KingArt.BattleLib.Config;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Building colour groups (Dec 21, BACKLOG priority 5; Andreas: "I can't change the gold still, and some of the other
/// pieces (e.g. the grey pieces in the middle; or the lenses of the electric equipment or gears, etc.)"). Parts the game
/// never paints in army colours (outside every channel of the building's _ArmyPainter mask), recoloured by kind: Gold
/// (metallic, hue 20-65 deg, saturated: the SPM HQ's trims and eagle wings), Metal (the other metallic texels: gears,
/// plating, pipes), Grey (unsaturated non-metal: stone, concrete, grey panels) and Lights (lit texels of the emission map
/// and the lens under them, and coloured glass: saturated non-metal, hue 50-330). Classes as measured in dev_docs/research/2026-12-20_buildings-in-painter.md (round 2).
///
/// Per material the albedo (and, with a Lights colour, the emission map) is read back through a render target, at most
/// 2048 px. Each texel's group weights come from the albedo, the metallic map and the army mask, with soft edges; the
/// copy gives those texels the colour picked times their own brightness over the group's average brightness, so the
/// average texel is the colour picked and the shading stays. Lights keep each texel's glow strength in the new colour,
/// scaled by the colour's own brightness (black turns them off). Copies are DXT5 with mips (about 5 MB at 2048), shared
/// by every material with the same textures and colours, and destroyed when no material uses them any more. One copy
/// is made per frame (0.1 to 0.3 s each), so a building's groups come in over a few frames.
///
/// BuildingColours.Paint calls Paint for each building material on the renderer's own material instances (never the
/// shared asset); a stock scheme puts the game's textures back. Unity thread only.
/// </summary>
internal static class BuildingGroups
{
  internal const int Gold = 0, Metal = 1, Grey = 2, Lights = 3, Statues = 4, Count = 5;
  internal static readonly string[] Keys = { "gold", "metal", "grey", "lights", "statues" };
  internal static readonly string[] Names = { "Gold", "Metal", "Grey", "Lights", "Statues" };
  internal static readonly string[] Labels = { "Gold trims", "Bare metal, gears", "Grey parts", "Lights, lenses", "Statues" };
  /// <summary>Each group as the game draws it, for its swatch while stock.</summary>
  internal static readonly string[] Stock = { "#B8892E", "#7D8188", "#8C8C88", "#D8C060", "#55585C" };
  const int MaxSize = 2048;

  /// <summary>The groups an army's buildings have (no gold on Necron or Ork buildings).</summary>
  internal static int[] Of(Faction f) => f switch
  {
    Faction.SpaceMarine => new[] { Gold, Metal, Grey, Lights, Statues },
    Faction.AdeptusMechanicus => new[] { Gold, Metal, Grey, Lights },
    Faction.Necron or Faction.Ork => new[] { Metal, Grey, Lights },
    _ => Array.Empty<int>(),
  };

  static bool _ids;
  static int _alb, _met, _pst, _emi;

  static void Init()
  {
    if (_ids)
    {
      return;
    }
    _ids = true;
    _alb = Shader.PropertyToID("_Albedo");
    _met = Shader.PropertyToID("_Metallic");
    _pst = Shader.PropertyToID("_ArmyPainter");
    _emi = Shader.PropertyToID("_Emission");
  }

  sealed class Made
  {
    internal Texture2D? Albedo, Emission;
    /// <summary>The mip level of the game's texture this copy was made from (0: full size).</summary>
    internal int Level;
    internal readonly HashSet<IntPtr> Holders = new();
  }

  sealed class Job
  {
    internal string Key = "";
    internal Texture Alb = null!;
    internal Texture? Met, Pst, Emi;
    internal Color?[] C = new Color?[Count];
    internal float Since = -1f;
    /// <summary>A copy is on already, made from a small level: this one takes its place once a larger level is loaded.</summary>
    internal bool Again;
    internal int Level, Need;
  }

  // Copies by job key (textures and colours).
  static readonly Dictionary<string, Made> Done = new();
  // A copy this made -> the game's texture it was made from.
  static readonly Dictionary<IntPtr, Texture> Origin = new();
  // Materials given a copy, or waiting for one: material -> (material, job key, its renderer). Material instances
  // outlive a destroyed renderer, so a gone renderer counts as gone too.
  static readonly Dictionary<IntPtr, (Material M, string Key, Renderer? R)> Given = new();
  static float _nextSweep;
  static readonly List<Job> Jobs = new();
  static readonly List<string> Log = new();
  static int _told;

  /// <summary>Some material has (or waits for) a copy.</summary>
  internal static bool Any => Given.Count > 0;

  /// <summary>A material that can take group colours: a building shader with an albedo map.</summary>
  internal static bool Takes(Material? m)
  {
    if (m == null || m.WasCollected)
    {
      return false;
    }
    Init();
    if (!m.HasProperty(_alb))
    {
      return false;
    }
    var shader = m.shader?.name ?? "";
    return shader.IndexOf("Building", StringComparison.OrdinalIgnoreCase) >= 0 || shader.IndexOf("Structure", StringComparison.OrdinalIgnoreCase) >= 0;
  }

  /// <summary>This gave the material a copy (or one is on its way): it has to be painted again to go back to stock.</summary>
  internal static bool Touched(Material? m) =>
    m != null && !m.WasCollected && (Given.ContainsKey(m.Pointer) || Ours(m, _alb) || Ours(m, _emi));

  static bool Ours(Material m, int id)
  {
    Init();
    if (!m.HasProperty(id))
    {
      return false;
    }
    var t = m.GetTexture(id);
    return t != null && Origin.ContainsKey(t.Pointer);
  }

  static Texture? Original(Texture? t) => t == null ? null : Origin.TryGetValue(t.Pointer, out var o) && o != null && !o.WasCollected ? o : t;

  static string Hex(Color? c) => c is { } x ? ColorUtility.ToHtmlStringRGB(x) : "-";

  /// <summary>The material's groups as the scheme has them (null: stock): the copy for its textures and colours, or the
  /// game's own textures again.</summary>
  internal static void Paint(Material m, Color?[] g, Renderer? owner)
  {
    Init();
    if (m == null || m.WasCollected || !m.HasProperty(_alb))
    {
      return;
    }
    var alb = Original(m.GetTexture(_alb));
    var emi = m.HasProperty(_emi) ? Original(m.GetTexture(_emi)) : null;
    var lights = g[Lights] != null;
    if (alb == null || g[Gold] == null && g[Metal] == null && g[Grey] == null && g[Statues] == null && !lights)
    {
      Restore(m);
      return;
    }
    var met = m.HasProperty(_met) ? m.GetTexture(_met) : null;
    var pst = m.HasProperty(_pst) ? m.GetTexture(_pst) : null;
    var key = $"{alb.Pointer}|{met?.Pointer}|{pst?.Pointer}|{(lights ? emi?.Pointer : null)}|{string.Join(",", g.Select(Hex))}";
    if (Given.TryGetValue(m.Pointer, out var was) && was.Key == key)
    {
      if (Done.TryGetValue(key, out var d))
      {
        Put(m, d, alb, emi);
      }
      return;
    }
    // Another copy or none before: the game's textures until this one is made.
    Restore(m);
    Given[m.Pointer] = (m, key, owner);
    if (Done.TryGetValue(key, out var made))
    {
      made.Holders.Add(m.Pointer);
      Put(m, made, alb, emi);
      return;
    }
    if (_work?.Job.Key != key && !Jobs.Any(j => j.Key == key))
    {
      Jobs.Add(new Job { Key = key, Alb = alb, Met = met, Pst = pst, Emi = lights ? emi : null, C = (Color?[])g.Clone() });
    }
  }

  static void Put(Material m, Made made, Texture alb, Texture? emi)
  {
    var a = made.Albedo != null ? made.Albedo : alb;
    if (m.GetTexture(_alb)?.Pointer != a.Pointer)
    {
      m.SetTexture(_alb, a);
    }
    if (emi != null && m.HasProperty(_emi))
    {
      var e = made.Emission != null ? made.Emission : emi;
      if (m.GetTexture(_emi)?.Pointer != e.Pointer)
      {
        m.SetTexture(_emi, e);
      }
    }
  }

  /// <summary>The game's own textures on the material again; the copy it had goes when nothing else uses it.</summary>
  static void Restore(Material m)
  {
    foreach (var id in new[] { _alb, _emi })
    {
      if (m.HasProperty(id) && m.GetTexture(id) is { } t && Origin.TryGetValue(t.Pointer, out var o) && o != null && !o.WasCollected)
      {
        m.SetTexture(id, o);
      }
    }
    if (Given.Remove(m.Pointer, out var was))
    {
      Release(m.Pointer, was.Key);
    }
  }

  static void Release(IntPtr mat, string key)
  {
    if (Done.TryGetValue(key, out var d))
    {
      d.Holders.Remove(mat);
      if (d.Holders.Count == 0)
      {
        Free(key, d);
      }
    }
    else if (!Given.Values.Any(v => v.Key == key))
    {
      Jobs.RemoveAll(j => j.Key == key);
    }
  }

  static void Free(string key, Made d)
  {
    Drop(d);
    Done.Remove(key);
  }

  static void Drop(Made d)
  {
    foreach (var t in new[] { d.Albedo, d.Emission })
    {
      if (t != null && !t.WasCollected)
      {
        Origin.Remove(t.Pointer);
        UnityEngine.Object.Destroy(t);
      }
    }
  }

  /// <summary>Dev bridge: pretend no more than this level is loaded (a graphics card short of memory); -1 off.</summary>
  internal static int TestLevel = -1;

  static int Loaded(Texture2D t) => Math.Max(t.loadedMipmapLevel, TestLevel);

  static bool Gone(Material? m, Renderer? r) => m == null || m.WasCollected || r is not null && (r.WasCollected || r == null);

  /// <summary>Materials gone with their building or the Painter's model: their copies go when nothing else uses them.</summary>
  internal static void Sweep()
  {
    foreach (var (ptr, (m, key, r)) in Given.ToList())
    {
      if (Gone(m, r))
      {
        Given.Remove(ptr);
        Release(ptr, key);
      }
    }
  }

  /// <summary>
  /// Every frame: the copy being made goes on (its texels are worked out on a worker thread; reading the game's textures
  /// and making the new ones stay on Unity's thread), then the next job starts; a finished copy goes on the materials
  /// waiting for it.
  /// </summary>
  internal static void Pump()
  {
    if (Given.Count > 0 && Time.unscaledTime >= _nextSweep)
    {
      _nextSweep = Time.unscaledTime + 5f;
      Sweep();
    }
    if (_work != null)
    {
      if (!_work.Task!.IsCompleted)
      {
        return;
      }
      var work = _work;
      _work = null;
      Finish(work);
      return;
    }
    // Dec 29: reading a texture back while a battle loads can wait on a busy graphics card for good.
    if (Jobs.Count == 0 || Driver.BattleLoads)
    {
      return;
    }
    var job = Jobs[0];
    Jobs.RemoveAt(0);
    if (job.Alb == null || job.Alb.WasCollected)
    {
      return;
    }
    if (Done.ContainsKey(job.Key) != job.Again || !Given.Values.Any(v => v.Key == job.Key))
    {
      job.Alb.TryCast<Texture2D>()?.ClearRequestedMipmapLevel();
      return;
    }
    // Streamed textures. Until Dec 29 the copy was made from whatever was loaded after 2 seconds and stayed (blurry for good); 0.19.0 waited 30
    // seconds for the full size and then left the game's colours (Dec 30, Shez1904: "structure colours don't work since update"). Now the
    // colour comes at once from what is loaded, and a sharper copy takes its place as soon as the game has a larger level.
    if (job.Alb.TryCast<Texture2D>() is { } streamed && streamed.streamingMipmaps)
    {
      if (job.Since < 0f)
      {
        job.Since = Time.unscaledTime;
      }
      // The player's texture quality caps what can ever be loaded.
      var need = Math.Max(0, streamed.activeMipmapLimit);
      for (var side = Math.Max(streamed.width, streamed.height); side >> need > MaxSize;)
      {
        need++;
      }
      var loaded = Loaded(streamed);
      if (loaded > need)
      {
        streamed.requestedMipmapLevel = need;
        // The first copy waits a second at most; a sharper one for the full size, or 10 seconds for any larger level.
        var waited = Time.unscaledTime - job.Since;
        if (job.Again ? loaded >= Done[job.Key].Level || waited < 10f : waited < 1f)
        {
          Jobs.Add(job);
          return;
        }
      }
      job.Level = loaded;
      job.Need = need;
    }
    Work w;
    try
    {
      w = Prepare(job);
    }
    catch (Exception e)
    {
      Tell($"{job.Alb.name}: couldn't read its textures: {e.Message}");
      Done.TryAdd(job.Key, new Made());
      return;
    }
    finally
    {
      if (job.Level <= job.Need)
      {
        job.Alb.TryCast<Texture2D>()?.ClearRequestedMipmapLevel();
      }
    }
    w.Task = System.Threading.Tasks.Task.Run(() => Compute(w));
    _work = w;
  }

  /// <summary>A finished copy: its textures made, then put on the materials waiting for it.</summary>
  static void Finish(Work w)
  {
    var job = w.Job;
    var made = new Made { Level = job.Level };
    var line = w.Line;
    Done.TryGetValue(job.Key, out var before);
    try
    {
      if (w.Task!.IsFaulted)
      {
        line = "failed: " + w.Task.Exception?.GetBaseException().Message;
      }
      else
      {
        if (w.OutA != null && job.Alb != null && !job.Alb.WasCollected)
        {
          made.Albedo = Texture(w.OutA, w.W, w.H, w.Srgb, job.Alb, "_groups");
        }
        if (w.OutE != null && job.Emi != null && !job.Emi.WasCollected)
        {
          made.Emission = Texture(w.OutE, w.W, w.H, w.ESrgb, job.Emi, "_glow");
        }
      }
    }
    catch (Exception e)
    {
      line = "failed: " + e.Message;
    }
    if (before != null && made.Albedo == null && made.Emission == null)
    {
      Tell($"{w.Name}: {line}, the copy it has stays");
      return;
    }
    Done[job.Key] = made;
    foreach (var (ptr, (m, key, r)) in Given.ToList())
    {
      if (key != job.Key)
      {
        continue;
      }
      if (Gone(m, r))
      {
        Given.Remove(ptr);
        continue;
      }
      made.Holders.Add(ptr);
      Put(m, made, job.Alb!, m.HasProperty(_emi) ? Original(m.GetTexture(_emi)) : null);
    }
    if (before != null)
    {
      Drop(before);
    }
    if (made.Holders.Count == 0)
    {
      Free(job.Key, made);
    }
    else if (job.Level > job.Need)
    {
      Jobs.Add(new Job { Key = job.Key, Alb = job.Alb!, Met = job.Met, Pst = job.Pst, Emi = job.Emi, C = job.C, Again = true });
    }
    var ms = (int)((Time.realtimeSinceStartup - w.Started) * 1000);
    Tell($"{w.Name}: {line} ({ms} ms, {made.Holders.Count} materials)");
  }

  static void Tell(string text)
  {
    Log.Add(text);
    if (Log.Count > 40)
    {
      Log.RemoveAt(0);
    }
    if (_told < 60)
    {
      _told++;
      Plugin.Logger.LogInfo("Building groups: " + text);
    }
  }

  /// <summary>The last copies made, for the bridge.</summary>
  internal static string Report() =>
    $"{Done.Count} copies ({Done.Values.Sum(d => d.Holders.Count)} materials), {Jobs.Count} waiting, {Given.Count} materials given\n  "
    + string.Join("\n  ", Log.TakeLast(16));

  // ---- the copy

  /// <summary>Size of the statue masks (StatueMask).</summary>
  const int StatueSize = 1024;
  static readonly Dictionary<string, byte[]?> StatueMasks = new();

  /// <summary>
  /// The statues' texels of a building albedo, 1024 x 1024 coverage bytes (row 0 at v 0), or null when the building
  /// has none. Made offline from the game's meshes: the triangles skinned to the building's statue joints (the Chapel
  /// Barracks' L_statue_JNT and R_statue_JNT, spm_production1_front), drawn in UV space; they share no texels with the
  /// rest of the building. Embedded as Resources/statues/&lt;albedo name&gt;.statues (zlib).
  /// </summary>
  static byte[]? StatueMask(string? albedo)
  {
    var name = (albedo ?? "").Replace(" (Instance)", "");
    if (StatueMasks.TryGetValue(name, out var known))
    {
      return known;
    }
    byte[]? mask = null;
    try
    {
      using var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("statues/" + name + ".statues");
      if (s != null)
      {
        using var z = new System.IO.Compression.ZLibStream(s, System.IO.Compression.CompressionMode.Decompress);
        using var ms = new MemoryStream();
        z.CopyTo(ms);
        mask = ms.Length == StatueSize * StatueSize ? ms.ToArray() : null;
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning($"Building groups: statue mask {name}: {e.Message}");
    }
    StatueMasks[name] = mask;
    return mask;
  }

  static readonly float[] Lin = Enumerable.Range(0, 256).Select(i =>
  {
    var c = i / 255.0;
    return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
  }).ToArray();

  static readonly byte[] Gamma = Enumerable.Range(0, 4096).Select(i =>
  {
    var c = i / 4095.0;
    var s = c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
    return (byte)Math.Round(Math.Clamp(s, 0, 1) * 255);
  }).ToArray();

  static byte Enc(float x, bool srgb)
  {
    x = x < 0 ? 0 : x > 1 ? 1 : x;
    return srgb ? Gamma[(int)(x * 4095 + 0.5f)] : (byte)(x * 255 + 0.5f);
  }

  static float Dec(byte b, bool srgb) => srgb ? Lin[b] : b / 255f;

  static float Smooth(float a, float b, float x)
  {
    var t = (x - a) / (b - a);
    t = t < 0 ? 0 : t > 1 ? 1 : t;
    return t * t * (3 - 2 * t);
  }

  /// <summary>One texel's group weights (gold, metal, grey, lights; together at most 1), from the stored albedo bytes
  /// (hue and saturation as the research measured them), the metallic map's R, the army mask and the emission map.</summary>
  static void Weigh(byte[] a, byte[]? met, byte[]? pst, byte[]? emi, byte[]? stat, int sw, int sh, int o, float[] w)
  {
    float r = a[o] / 255f, g = a[o + 1] / 255f, b = a[o + 2] / 255f;
    var mx = Math.Max(r, Math.Max(g, b));
    var mn = Math.Min(r, Math.Min(g, b));
    var d = mx - mn;
    var sat = mx > 0.001f ? d / mx : 0f;
    var hue = 0f;
    if (d > 0.0001f)
    {
      hue = mx == r ? 60f * ((g - b) / d) : mx == g ? 60f * ((b - r) / d + 2) : 60f * ((r - g) / d + 4);
      if (hue < 0)
      {
        hue += 360;
      }
    }
    var free = pst == null ? 1f : 1f - Math.Max(pst[o], Math.Max(pst[o + 1], pst[o + 2])) / 255f;
    var light = emi == null ? 0f : Smooth(0.08f, 0.2f, Math.Max(emi[o], Math.Max(emi[o + 1], emi[o + 2])) / 255f);
    // The building's statues (StatueMask), except their gold (a sword stays with Gold trims).
    var statue = stat == null ? 0f : stat[(o >> 2) % sw * StatueSize / sw + (o >> 2) / sw * StatueSize / sh * StatueSize] / 255f;
    var metal = met == null ? 0f : Smooth(0.35f, 0.65f, met[o] / 255f);
    var gold = metal * Smooth(14, 26, hue) * (1 - Smooth(59, 71, hue)) * Smooth(0.2f, 0.4f, sat);
    // Coloured glass: saturated non-metal from yellow-green round to purple (the AdMech HQ's green lenses, Necron
    // panels); rust and brown (hue under 50) stay out.
    var lens = (1 - metal) * Smooth(0.25f, 0.4f, sat) * Smooth(44, 56, hue) * (1 - Smooth(324, 336, hue));
    light = Math.Max(light, lens);
    var rest = free * (1 - light);
    w[Gold] = rest * gold;
    w[Statues] = rest * statue * (1 - gold);
    rest *= 1 - statue;
    w[Metal] = rest * (metal - gold);
    // Not the black gutter between UV islands.
    w[Grey] = rest * (1 - metal) * (1 - Smooth(0.12f, 0.25f, sat)) * Smooth(0.01f, 0.03f, mx);
    w[Lights] = free * light;
  }

  /// <summary>A copy on its way: the job, the game's texels (read on Unity's thread), the colours in linear light,
  /// and what the worker thread makes of them.</summary>
  sealed class Work
  {
    internal Job Job = null!;
    internal string Name = "";
    internal int W, H;
    internal bool Srgb, ESrgb;
    internal byte[] A = null!;
    internal byte[]? Met, Pst, Emi, Stat;
    internal readonly bool[] Set = new bool[Count];
    internal readonly float[] C = new float[Count * 3];
    internal float LightBright;
    internal float Started;
    internal System.Threading.Tasks.Task? Task;
    internal byte[]? OutA, OutE;
    internal string Line = "";
  }

  static Work? _work;

  /// <summary>Unity's thread: the game's textures read back at the copy's size, the colours as plain numbers.</summary>
  static Work Prepare(Job job)
  {
    int w = job.Alb.width, h = job.Alb.height;
    // (Battles had 1024 until Dec 29: blurry with the camera close.)
    for (var k = 0; k < job.Level || w > MaxSize || h > MaxSize; k++)
    {
      w = Math.Max(4, w / 2);
      h = Math.Max(4, h / 2);
    }
    var work = new Work
    {
      Job = job,
      Name = job.Alb.name,
      W = w,
      H = h,
      Srgb = job.Alb.isDataSRGB,
      Started = Time.realtimeSinceStartup,
      A = Read(job.Alb, w, h),
      Met = job.Met != null && !job.Met.WasCollected ? Read(job.Met, w, h) : null,
      Pst = job.Pst != null && !job.Pst.WasCollected ? Read(job.Pst, w, h) : null,
      Emi = job.Emi != null && !job.Emi.WasCollected ? Read(job.Emi, w, h) : null,
      ESrgb = job.Emi != null && !job.Emi.WasCollected && job.Emi.isDataSRGB,
      Stat = job.C[Statues] != null ? StatueMask(job.Alb.name) : null,
    };
    for (var k = 0; k < Count; k++)
    {
      if (job.C[k] is not { } col)
      {
        continue;
      }
      work.Set[k] = true;
      work.C[k * 3] = Lin[(int)Math.Round(Math.Clamp(col.r, 0, 1) * 255)];
      work.C[k * 3 + 1] = Lin[(int)Math.Round(Math.Clamp(col.g, 0, 1) * 255)];
      work.C[k * 3 + 2] = Lin[(int)Math.Round(Math.Clamp(col.b, 0, 1) * 255)];
      if (k == Lights)
      {
        work.LightBright = Math.Max(col.r, Math.Max(col.g, col.b));
      }
    }
    return work;
  }

  /// <summary>Worker thread, plain .NET only (no game calls): the copies' texels with their mipmaps.</summary>
  static void Compute(Work work)
  {
    int w = work.W, h = work.H;
    var srgb = work.Srgb;
    byte[] a = work.A;
    byte[]? met = work.Met, pst = work.Pst, emi = work.Emi, stat = work.Stat;
    var n = w * h;
    var wt = new float[Count];
    var sumW = new double[Count];
    var sumL = new double[Count];
    for (var i = 0; i < n; i++)
    {
      var o = i * 4;
      Weigh(a, met, pst, emi, stat, w, h, o, wt);
      var lum = 0.2126f * Dec(a[o], srgb) + 0.7152f * Dec(a[o + 1], srgb) + 0.0722f * Dec(a[o + 2], srgb);
      for (var k = 0; k < Count; k++)
      {
        sumW[k] += wt[k];
        sumL[k] += wt[k] * lum;
      }
    }
    // Groups with a colour and texels enough to show: 0.05% of the map; lights are small (an emission map lights 0.004
    // to 0.5% of its texels).
    var on = new bool[Count];
    var c = work.C;
    var refL = new float[Count];
    var parts = new List<string>();
    for (var k = 0; k < Count; k++)
    {
      parts.Add($"{Keys[k]} {100 * sumW[k] / n:0.##}%");
      if (!work.Set[k] || sumW[k] < n * (k == Lights ? 0.00001 : 0.0005))
      {
        continue;
      }
      on[k] = true;
      refL[k] = (float)Math.Max(sumL[k] / sumW[k], 0.01);
    }
    work.Line = $"{w}x{h} (level {work.Job.Level}, best {work.Job.Need}), {string.Join(", ", parts)}";
    if (on.Any(x => x))
    {
      var outA = new byte[n * 4];
      for (var i = 0; i < n; i++)
      {
        var o = i * 4;
        Weigh(a, met, pst, emi, stat, w, h, o, wt);
        float r = Dec(a[o], srgb), g = Dec(a[o + 1], srgb), b = Dec(a[o + 2], srgb);
        var total = 0f;
        float nr = 0, ng = 0, nb = 0;
        var lum = 0.2126f * r + 0.7152f * g + 0.0722f * b;
        for (var k = 0; k < Count; k++)
        {
          if (!on[k] || wt[k] <= 0)
          {
            continue;
          }
          var s = lum / refL[k];
          float tr = c[k * 3] * s, tg = c[k * 3 + 1] * s, tb = c[k * 3 + 2] * s;
          // Too bright: scaled down whole, so the hue stays.
          var top = Math.Max(tr, Math.Max(tg, tb));
          if (top > 1)
          {
            tr /= top;
            tg /= top;
            tb /= top;
          }
          total += wt[k];
          nr += wt[k] * tr;
          ng += wt[k] * tg;
          nb += wt[k] * tb;
        }
        if (total <= 0)
        {
          outA[o] = a[o];
          outA[o + 1] = a[o + 1];
          outA[o + 2] = a[o + 2];
        }
        else
        {
          outA[o] = Enc(r * (1 - total) + nr, srgb);
          outA[o + 1] = Enc(g * (1 - total) + ng, srgb);
          outA[o + 2] = Enc(b * (1 - total) + nb, srgb);
        }
        outA[o + 3] = a[o + 3];
      }
      work.OutA = Mips(outA, w, h, srgb);
      work.Line += "; albedo copied";
    }
    if (on[Lights] && emi != null)
    {
      // The glow keeps its strength (the texel's highest channel) in the new hue, times the colour's own brightness.
      var esrgb = work.ESrgb;
      float lr = c[Lights * 3], lg = c[Lights * 3 + 1], lb = c[Lights * 3 + 2];
      var top = Math.Max(lr, Math.Max(lg, lb));
      if (top > 0.0001f)
      {
        lr /= top;
        lg /= top;
        lb /= top;
      }
      else
      {
        lr = lg = lb = 0;
      }
      var bright = work.LightBright;
      var outE = new byte[n * 4];
      for (var i = 0; i < n; i++)
      {
        var o = i * 4;
        float r = Dec(emi[o], esrgb), g = Dec(emi[o + 1], esrgb), b = Dec(emi[o + 2], esrgb);
        var l = Smooth(0.08f, 0.2f, Math.Max(emi[o], Math.Max(emi[o + 1], emi[o + 2])) / 255f);
        if (l <= 0)
        {
          outE[o] = emi[o];
          outE[o + 1] = emi[o + 1];
          outE[o + 2] = emi[o + 2];
        }
        else
        {
          var v = Math.Max(r, Math.Max(g, b)) * bright;
          outE[o] = Enc(r + (lr * v - r) * l, esrgb);
          outE[o + 1] = Enc(g + (lg * v - g) * l, esrgb);
          outE[o + 2] = Enc(b + (lb * v - b) * l, esrgb);
        }
        outE[o + 3] = emi[o + 3];
      }
      work.OutE = Mips(outE, w, h, esrgb);
      work.Line += "; emission copied";
    }
  }

  /// <summary>A texture's texels as RGBA bytes as stored (an sRGB texture through an sRGB target), read back through a
  /// render target of the given size (the game's textures aren't readable).</summary>
  static byte[] Read(Texture t, int w, int h)
  {
    var srgb = t.isDataSRGB;
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    try
    {
      Graphics.Blit(t, rt);
      RenderTexture.active = rt;
      var read = new Texture2D(w, h, TextureFormat.RGBA32, false, !srgb);
      read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
      read.Apply(false);
      var raw = MaskClean.Bytes(read.GetRawTextureData());
      UnityEngine.Object.Destroy(read);
      return raw;
    }
    finally
    {
      RenderTexture.active = before;
      RenderTexture.ReleaseTemporary(rt);
    }
  }

  /// <summary>Level 0 and every mipmap below it in one array, as LoadRawTextureData takes them (averaged in linear
  /// light). Plain .NET.</summary>
  static byte[] Mips(byte[] level0, int w, int h, bool srgb)
  {
    var levels = new List<byte[]> { level0 };
    int lw = w, lh = h;
    while (lw > 1 || lh > 1)
    {
      var prev = levels[^1];
      int nw = Math.Max(1, lw / 2), nh = Math.Max(1, lh / 2);
      var next = new byte[nw * nh * 4];
      for (var y = 0; y < nh; y++)
      {
        for (var x = 0; x < nw; x++)
        {
          int x0 = Math.Min(lw - 1, x * 2), x1 = Math.Min(lw - 1, x * 2 + 1), y0 = Math.Min(lh - 1, y * 2), y1 = Math.Min(lh - 1, y * 2 + 1);
          int p00 = (y0 * lw + x0) * 4, p01 = (y0 * lw + x1) * 4, p10 = (y1 * lw + x0) * 4, p11 = (y1 * lw + x1) * 4, q = (y * nw + x) * 4;
          for (var ch = 0; ch < 3; ch++)
          {
            next[q + ch] = Enc((Dec(prev[p00 + ch], srgb) + Dec(prev[p01 + ch], srgb) + Dec(prev[p10 + ch], srgb) + Dec(prev[p11 + ch], srgb)) * 0.25f, srgb);
          }
          next[q + 3] = (byte)((prev[p00 + 3] + prev[p01 + 3] + prev[p10 + 3] + prev[p11 + 3] + 2) / 4);
        }
      }
      levels.Add(next);
      lw = nw;
      lh = nh;
    }
    var all = new byte[levels.Sum(l => l.Length)];
    var at = 0;
    foreach (var l in levels)
    {
      Buffer.BlockCopy(l, 0, all, at, l.Length);
      at += l.Length;
    }
    return all;
  }

  /// <summary>A copy from its full mip chain, compressed, sampled like the original. Unity's thread.</summary>
  static Texture2D Texture(byte[] all, int w, int h, bool srgb, Texture like, string suffix)
  {
    var tex = new Texture2D(w, h, TextureFormat.RGBA32, true, !srgb)
    {
      name = like.name + suffix,
      wrapMode = like.wrapMode,
      filterMode = like.filterMode,
      anisoLevel = like.anisoLevel,
    };
    var pin = GCHandle.Alloc(all, GCHandleType.Pinned);
    try
    {
      tex.LoadRawTextureData(pin.AddrOfPinnedObject(), all.Length);
    }
    finally
    {
      pin.Free();
    }
    tex.Compress(false);
    tex.Apply(false, true);
    Origin[tex.Pointer] = like;
    return tex;
  }
}
