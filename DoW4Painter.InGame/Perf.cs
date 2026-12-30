using System.Diagnostics;
using System.Text;
using BepInEx;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// The performance report (Dan [RC], Dec 14: "like 20 fps lost" in campaign battles with the mod on, "just add some
/// logging ... so we can send to you"). Frame times per game screen (campaign battle, skirmish, menus, Painter) and
/// what the mod's own work costs on each: its per-frame work and every hook it has in the game (calls, time), and the
/// slowest frames with the mod's share in them. Written to BepInEx/DoW4Painter-performance.txt, next to
/// LogOutput.log: once a minute and when the game screen changes (so the file is current right after a battle).
/// The Freehand plugin counts its hooks here too (through the AppDomain, see Publish).
/// </summary>
internal static class Perf
{
  internal static string FilePath => Path.Combine(Paths.BepInExRootPath, "DoW4Painter-performance.txt");

  const int Max = 192;
  // Frame time buckets of 1 ms up to 250 ms; the last bucket holds everything slower.
  const int Buckets = 251;
  static readonly string[] Names = new string[Max];
  static int _count;
  static readonly double TickMs = 1000.0 / Stopwatch.Frequency;

  internal static int Id(string name)
  {
    lock (Names)
    {
      for (var i = 0; i < _count; i++)
      {
        if (Names[i] == name)
        {
          return i;
        }
      }
      if (_count >= Max)
      {
        return Max - 1;
      }
      Names[_count] = name;
      return _count++;
    }
  }

  // The mod's per-frame work (Driver) and its hooks in the game. The same name adds up in one line.
  internal static readonly int FrameWork = Id("Per frame (In-Game): all of its per-frame work (the other In-Game \"Per frame\" lines are part of it)");
  internal static readonly int DevBridgeTick = Id("Per frame (In-Game): dev bridge (testing only)");
  internal static readonly int RimLightTick = Id("Per frame (In-Game): rim light setting (twice a second)");
  internal static readonly int BattleAnimeTick = Id("Per frame (In-Game): battle anime look (Battle AnimeLook)");
  internal static readonly int StudioAnimeBattle = Id("Per frame (In-Game): Studio anime look in battles");
  internal static readonly int RollCageTick = Id("Per frame (In-Game): roll cages per scheme (Warsuit, Sentinel; the Painter's unit twice a second and tracked battle units every 2 s while a scheme has one off)");
  internal static readonly int SeeThroughTick = Id("Per frame (In-Game): see-through parts (the Painter's unit four times a second, battle units once a second, only with a scheme that has some)");
  internal static readonly int Queued = Id("Per frame (In-Game): queued work (site answers, delayed steps)");
  internal static readonly int ScreenCheck = Id("Per frame (In-Game): screen check and Painter panels (twice a second)");
  internal static readonly int PainterTabScan = Id("Per frame (In-Game): Painter tab scan (twice a second, Painter screens only)");
  internal static readonly int CampaignScan = Id("Per frame (In-Game): campaign switches scan (twice a second, campaign screens only)");
  // The screen check's Painter steps, each on its own line (Dan [RC]'s report, Dec 18: the check took 69 ms twice a second
  // in the Painter; these say which step).
  internal static readonly int CheckNewCode = Id("Per frame (In-Game): screen check, new scheme code watch");
  internal static readonly int CheckPalette = Id("Per frame (In-Game): screen check, palette section");
  internal static readonly int CheckColorLibrary = Id("Per frame (In-Game): screen check, colour library");
  internal static readonly int CheckStudio = Id("Per frame (In-Game): screen check, Studio panel");
  internal static readonly int CheckSchemeTiles = Id("Per frame (In-Game): screen check, scheme copy tiles");
  internal static readonly int CheckPatternTiles = Id("Per frame (In-Game): screen check, pattern tiles");
  internal static readonly int CheckNativePanel = Id("Per frame (In-Game): screen check, DoW4Painter.com panel");
  internal static readonly int CheckSession = Id("Per frame (In-Game): screen check, session and edit watch");
  internal static readonly int PanelCover = Id("Per frame (In-Game): Studio panel, scheme list and pop-up check");
  internal static readonly int PanelPlace = Id("Per frame (In-Game): Studio panel, placing");
  internal static readonly int PanelModel = Id("Per frame (In-Game): Studio panel, model (pose, decal record, anime, photo studio, parts)");
  internal static readonly int PanelRefresh = Id("Per frame (In-Game): Studio panel, button texts");
  internal static readonly int PainterOpen = Id("Per frame (In-Game): Painter open (panels, keys, Studio)");
  internal static readonly int LateWork = Id("Per frame (In-Game): late update (Painter open only)");
  internal static readonly int ColoursSlot = Id("Hook (In-Game): army colours, battle slot scheme (GetSchemeFromBattleSlotConfig)");
  internal static readonly int ColoursSlotTrace = Id("Hook (In-Game): army colours, slot lookup (TryGetSchemeWithBattleSlot)");
  internal static readonly int ColoursModel = Id("Hook (In-Game): army colours, model scheme lookup (TryGetScheme)");
  internal static readonly int ColoursKey = Id("Hook (In-Game): army colours, model key (ModelInstance.RefreshID)");
  internal static readonly int SquadKey = Id("Hook (In-Game): squad looks, model key (ModelInstance.RefreshID)");
  internal static readonly int ColoursEntity = Id("Hook (In-Game): army colours, crowd meshes (EntityRuntimeModelSystem.TryLoad)");
  internal static readonly int RollCageHook = Id("Hook (In-Game): roll cages per scheme, LOD meshes (ModelLODController.Rebind)");
  internal static readonly int CitadelColours = Id("Hook (In-Game): Citadel colours (GetColors)");
  internal static readonly int Bakes = Id("Hook (In-Game): texture bakes, close-up detail (ArmyPainterModelBaker)");
  internal static readonly int AutoPartsBake = Id("Hook (In-Game): texture bakes, part masks of extra units (Allocate; ExtraUnits, OtherFactionUnits)");
  internal static readonly int MaskCleanBake = Id("Hook (In-Game): texture bakes, mod models' masks cleaned (Allocate; CleanModMasks)");
  internal static readonly int BakeTiles = Id("Hook (In-Game): texture bakes, tile grid (MaskTileCulling.Bind)");
  internal static readonly int DecalRender = Id("Hook (In-Game): decals, bake (ArmyPainterBrushDecal.Render)");
  internal static readonly int DecalModifiers = Id("Hook (In-Game): decals, decal list of a model (GetDecalModifiers)");
  internal static readonly int SchemeLoad = Id("Hook (In-Game): scheme loading (decals, patterns: Deserialize)");
  internal static readonly int SchemePack = Id("Hook (In-Game): scheme packing (multiplayer and lobby schemes)");

  /// <summary>Counts per game screen.</summary>
  sealed class Stats
  {
    internal readonly string Name;
    internal Stats(string name) => Name = name;
    internal long Frames;
    internal double Seconds;
    internal float Worst;
    internal long Slow;
    internal readonly long[] Hist = new long[Buckets];
    internal readonly long[] Calls = new long[Max];
    internal readonly long[] Ticks = new long[Max];
    // The mod's time on the main thread (outermost measures only, so nothing is counted twice).
    internal long ModTicks;
    internal readonly List<(DateTime At, float Ms, double ModMs, string Most)> Slowest = new();
  }

  static readonly Dictionary<string, Stats> Screens = new();
  static Stats _screen = Get("Starting the game");

  static Stats Get(string name)
  {
    if (!Screens.TryGetValue(name, out var s))
    {
      s = new Stats(name);
      Screens[name] = s;
    }
    return s;
  }
  static int _main = -1;
  [ThreadStatic] static int _depth;
  // This frame: the mod's main-thread time, and per measure (for the slowest frames).
  static long _frameTicks;
  static readonly long[] FrameIds = new long[Max];
  static float _nextWrite;
  static bool _announced;
  static int _gc0, _gc1, _gc2;
  static long _alloc;
  static readonly DateTime Started = DateTime.Now;

  internal static bool On = true;

  /// <summary>The outermost measure running on the main thread now (-1: none) and since when: the battle watch reads
  /// them from its own thread to say where a stuck frame is.</summary>
  internal static volatile int Inside = -1;
  internal static long InsideSince;

  /// <summary>Start of a measure; pass the result to End.</summary>
  internal static long Begin()
  {
    _depth++;
    return Stopwatch.GetTimestamp();
  }

  /// <summary>Begin that also tells the battle watch which measure runs.</summary>
  internal static long Begin(int id)
  {
    var t = Begin();
    if (_depth == 1 && Environment.CurrentManagedThreadId == _main)
    {
      InsideSince = t;
      Inside = id;
    }
    return t;
  }

  internal static string NameOf(int id) => (uint)id < Max ? Names[id] ?? "" : "";

  /// <summary>For the battle watch (any thread): the measures that took the most time since the last call on this
  /// screen. prev holds the totals seen last time.</summary>
  internal static string Busiest(long[] prev, ref object? screen)
  {
    var s = _screen;
    if (!ReferenceEquals(s, screen))
    {
      Array.Clear(prev);
      screen = s;
    }
    var items = new List<(double Ms, int Id)>();
    for (var i = 0; i < Max && i < _count; i++)
    {
      var t = Interlocked.Read(ref s.Ticks[i]);
      var d = t - prev[i];
      prev[i] = t;
      if (d > 0)
      {
        items.Add((d * TickMs, i));
      }
    }
    return items.Count == 0 ? "none" : string.Join("; ", items.OrderByDescending(x => x.Ms).Take(4)
      .Select(x => $"{x.Ms:F0} ms {NameOf(x.Id)}"));
  }

  internal static void End(int id, long t0)
  {
    var dt = Stopwatch.GetTimestamp() - t0;
    _depth--;
    if (_depth == 0 && Environment.CurrentManagedThreadId == _main)
    {
      Inside = -1;
    }
    if (!On || (uint)id >= Max)
    {
      return;
    }
    var s = _screen;
    Interlocked.Increment(ref s.Calls[id]);
    Interlocked.Add(ref s.Ticks[id], dt);
    if (Environment.CurrentManagedThreadId == _main)
    {
      FrameIds[id] += dt;
      if (_depth == 0)
      {
        _frameTicks += dt;
        s.ModTicks += dt;
      }
    }
  }

  /// <summary>End of a measure of someone else's work (a scene search by another plugin or the game): counted on
  /// its own line and in the slowest frames, not as the mod's time.</summary>
  internal static void EndOther(int id, long t0)
  {
    var dt = Stopwatch.GetTimestamp() - t0;
    if (!On || (uint)id >= Max)
    {
      return;
    }
    var s = _screen;
    Interlocked.Increment(ref s.Calls[id]);
    Interlocked.Add(ref s.Ticks[id], dt);
    if (Environment.CurrentManagedThreadId == _main)
    {
      FrameIds[id] += dt;
    }
  }

  /// <summary>using var _ = Perf.Measure(Perf.X); at the top of a hook.</summary>
  internal static Scope Measure(int id) => new(id, Begin(id));

  internal readonly struct Scope : IDisposable
  {
    readonly int _id;
    readonly long _t0;
    internal Scope(int id, long t0)
    {
      _id = id;
      _t0 = t0;
    }
    public void Dispose() => End(_id, _t0);
  }

  /// <summary>The Freehand plugin measures its hooks with these (no reference between the two plugins).</summary>
  internal static void Publish()
  {
    _main = Environment.CurrentManagedThreadId;
    AppDomain.CurrentDomain.SetData("DoW4Painter.Perf.Id", new Func<string, int>(Id));
    AppDomain.CurrentDomain.SetData("DoW4Painter.Perf.Begin", new Func<long>(Begin));
    AppDomain.CurrentDomain.SetData("DoW4Painter.Perf.End", new Action<int, long>(End));
    On = Plugin.Cfg.PerfReport.Value;
    Plugin.Cfg.PerfReport.SettingChanged += (_, _) => On = Plugin.Cfg.PerfReport.Value;
  }

  /// <summary>The game screen now (Driver, twice a second): "InGame (campaign)", "MainMenu", "ArmyPainter", ...</summary>
  internal static void SetScreen(string ui)
  {
    var lm = SchemeExtras.BattleHook.Manager;
    var name = ui == "" ? "Starting the game" : ui;
    if (lm != null && lm.IsLoading)
    {
      name = "Loading";
    }
    else if (ui == "InGame" && SchemeExtras.BattleHook.CurrentSetup is { } setup)
    {
      var m = setup.ScenarioModes;
      name += (m & KingArt.BattleLib.Config.ScenarioModes.Multiplayer) != 0 ? " (multiplayer)"
        : (m & KingArt.BattleLib.Config.ScenarioModes.TheLastStand) != 0 ? " (Last Stand)"
        : (m & KingArt.BattleLib.Config.ScenarioModes.Skirmish) != 0 ? " (skirmish)"
        : ArmyColours.Story(setup) ? " (campaign)" : $" ({m})";
    }
    if (name == _screen.Name)
    {
      return;
    }
    var left = _screen;
    _screen = Get(name);
    Session.Screen(name);
    BattleWatch.Screen(name);
    // Leaving a battle (or any screen after a while on it): the report and a line in the log now.
    if (On && left.Seconds >= 20)
    {
      if (left.Name.StartsWith("InGame"))
      {
        Plugin.Logger.LogInfo("Performance: " + Summary(left) + $" (details in {FilePath})");
      }
      Write();
    }
  }

  static string Summary(Stats s)
  {
    var avg = s.Seconds / Math.Max(1, s.Frames) * 1000;
    var mod = s.ModTicks * TickMs / Math.Max(1, s.Frames);
    return $"{s.Name}: {Minutes(s.Seconds)}, {1000 / Math.Max(0.01, avg):0} fps average ({avg:0.0} ms a frame), the mod {mod:0.00} ms a frame ({mod / Math.Max(0.01, avg) * 100:0.0}%)";
  }

  /// <summary>Every frame, first thing (Driver.Update): the frame that just ended.</summary>
  internal static void Frame()
  {
    if (!On)
    {
      return;
    }
    if (_main < 0)
    {
      _main = Environment.CurrentManagedThreadId;
    }
    var ms = Time.unscaledDeltaTime * 1000f;
    var s = _screen;
    s.Frames++;
    s.Seconds += ms / 1000.0;
    s.Hist[Math.Clamp((int)ms, 0, Buckets - 1)]++;
    s.Worst = Math.Max(s.Worst, ms);
    if (ms > 50f)
    {
      s.Slow++;
    }
    if (ms > 50f && s.Name != "Loading" && (s.Slowest.Count < 6 || ms > s.Slowest[^1].Ms))
    {
      var most = -1;
      for (var i = 0; i < _count; i++)
      {
        if (i != FrameWork && (most < 0 || FrameIds[i] > FrameIds[most]))
        {
          most = i;
        }
      }
      var what = most >= 0 && FrameIds[most] * TickMs >= 0.05 ? $"{Names[most]} {FrameIds[most] * TickMs:0.0} ms" : "nothing measured";
      s.Slowest.Add((DateTime.Now, ms, _frameTicks * TickMs, what));
      s.Slowest.Sort((a, b) => b.Ms.CompareTo(a.Ms));
      if (s.Slowest.Count > 6)
      {
        s.Slowest.RemoveAt(s.Slowest.Count - 1);
      }
    }
    _frameTicks = 0;
    Array.Clear(FrameIds, 0, _count);
    if (!_announced)
    {
      _announced = true;
      _nextWrite = Time.unscaledTime + 60f;
      Plugin.Logger.LogInfo($"Performance report: {FilePath} (frame times per game screen and what the mod costs there; send it with FPS reports)");
    }
    if (Time.unscaledTime >= _nextWrite)
    {
      Write();
    }
  }

  static string Minutes(double seconds) => seconds >= 60 ? $"{(int)(seconds / 60)} min {(int)(seconds % 60)} s" : $"{seconds:0} s";

  static double Percentile(long[] hist, long total, double p)
  {
    var want = total * p;
    long seen = 0;
    for (var i = 0; i < hist.Length; i++)
    {
      seen += hist[i];
      if (seen >= want)
      {
        return i + 1;
      }
    }
    return hist.Length;
  }

  /// <summary>Writes the report (main thread builds the text, a worker writes the file); returns the text.</summary>
  internal static string Write()
  {
    _nextWrite = Time.unscaledTime + 60f;
    string text;
    try
    {
      text = Report();
    }
    catch (Exception e)
    {
      text = "DoW4 Painter performance report failed: " + e;
    }
    var path = FilePath;
    var draft = text;
    ThreadPool.QueueUserWorkItem(_ =>
    {
      try
      {
        File.WriteAllText(path, draft.Replace(ProcessMark, ProcessMemory()));
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Performance report not written: " + e.Message);
      }
    });
    return text.Replace(ProcessMark, "(in the file)");
  }

  // The game process's memory: Windows answers it by listing every process on the PC, 30-200 ms (27-59 ms on Andreas's
  // PC with 459 processes). Asked on the worker that writes the file, not on the game's main thread (Dan [RC]'s report,
  // Dec 14: a 228 ms frame as the report was written).
  const string ProcessMark = "\u0001process\u0001";

  static string ProcessMemory()
  {
    try
    {
      using var p = Process.GetCurrentProcess();
      return $"{p.PrivateMemorySize64 / 1073741824.0:0.0} GB private, {p.WorkingSet64 / 1073741824.0:0.0} GB in RAM";
    }
    catch (Exception e)
    {
      return e.Message;
    }
  }

  internal static string Report()
  {
    var b = new StringBuilder();
    var now = DateTime.Now;
    b.AppendLine("DoW4 Painter performance report");
    b.AppendLine($"Written {now:yyyy-MM-dd HH:mm:ss}, the game running {Minutes((now - Started).TotalSeconds)}. Updated once a minute and after each battle.");
    b.AppendLine("Send this file (BepInEx\\DoW4Painter-performance.txt) and BepInEx\\LogOutput.log with FPS reports: Discord or dow4painter.com.");
    b.AppendLine("How to read it: \"the mod\" is the time the mod's own code took on the game's main thread. Close to 0 ms a frame:");
    b.AppendLine("the frames are spent by the game, not the mod. \"calls\" counts how often the game ran a step the mod hooks into.");
    b.AppendLine();
    Versions(b);
    b.AppendLine();
    Machine(b);
    b.AppendLine();
    BattleSettings(b);
    b.AppendLine();
    b.AppendLine("== Game screens (since the game started) ==");
    foreach (var s in Screens.Values.Where(s => s.Frames > 0).OrderByDescending(s => s.Name.StartsWith("InGame")).ThenByDescending(s => s.Seconds))
    {
      var avg = s.Seconds / s.Frames * 1000;
      b.AppendLine();
      b.AppendLine(Summary(s));
      b.AppendLine($"  {s.Frames} frames; median {Percentile(s.Hist, s.Frames, 0.5):0} ms, 95% of frames under {Percentile(s.Hist, s.Frames, 0.95):0} ms, 99% under {Percentile(s.Hist, s.Frames, 0.99):0} ms, slowest {s.Worst:0} ms; {s.Slow} frames over 50 ms");
      var used = Enumerable.Range(0, _count).Where(i => s.Calls[i] > 0).OrderByDescending(i => s.Ticks[i]).ToList();
      var own = used.Where(i => !Names[i].StartsWith(Searches.Prefix)).Take(24).ToList();
      var searches = used.Where(i => Names[i].StartsWith(Searches.Prefix)).Take(16).ToList();
      b.AppendLine(own.Count == 0 ? "  The mod ran nothing here." : "  The mod's work here, most time first (total; per frame; calls per second):");
      foreach (var i in own)
      {
        Row(b, s, i);
      }
      if (searches.Count > 0)
      {
        b.AppendLine("  Scene-wide searches here (any plugin, and the game; [Performance] TraceSearches), most time first:");
        foreach (var i in searches)
        {
          Row(b, s, i);
        }
      }
      if (s.Slowest.Count > 0)
      {
        b.AppendLine("  Slowest frames here (over 50 ms), with the mod's time in them:");
        foreach (var f in s.Slowest)
        {
          b.AppendLine($"    {f.At:HH:mm:ss}  {f.Ms,5:0} ms; the mod {f.ModMs:0.0} ms; most measured: {f.Most}");
        }
      }
    }
    b.AppendLine();
    Memory(b);
    return b.ToString();
  }

  static void Row(StringBuilder b, Stats s, int i)
  {
    var total = s.Ticks[i] * TickMs;
    b.AppendLine($"    {total,9:0.0} ms  {total / s.Frames,7:0.000} ms/frame  {s.Calls[i] / Math.Max(1, s.Seconds),9:0.0}/s  {total / s.Calls[i],7:0.00} ms each  {Names[i]}");
  }

  static void Versions(StringBuilder b)
  {
    b.AppendLine("== Versions ==");
    b.AppendLine($"Game {Application.version}, Unity {Application.unityVersion}");
    try
    {
      foreach (var p in BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins.Values.OrderBy(p => p.Metadata.GUID))
      {
        var version = p.Metadata.GetType().GetProperty("Version")?.GetValue(p.Metadata);
        b.AppendLine($"Plugin {p.Metadata.Name} {version} ({p.Metadata.GUID})");
      }
    }
    catch (Exception e)
    {
      b.AppendLine("Plugins: " + e.Message);
    }
  }

  static void Machine(StringBuilder b)
  {
    b.AppendLine("== PC ==");
    b.AppendLine($"CPU {SystemInfo.processorType} ({SystemInfo.processorCount} threads), RAM {SystemInfo.systemMemorySize / 1024.0:0.0} GB, {SystemInfo.operatingSystem}");
    b.AppendLine($"GPU {SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize / 1024.0:0.0} GB), {SystemInfo.graphicsDeviceVersion}");
    b.AppendLine($"Screen {Screen.width}x{Screen.height} {Screen.fullScreenMode}, refresh {Screen.currentResolution.refreshRateRatio.value:0} Hz, vSync {QualitySettings.vSyncCount}, frame rate cap {Application.targetFrameRate}, quality level {QualitySettings.GetQualityLevel()}");
  }

  static void BattleSettings(StringBuilder b)
  {
    var c = Plugin.Cfg;
    b.AppendLine("== Mod settings that touch battles ==");
    b.AppendLine($"Armies: CampaignOwnScheme {c.CampaignOwnScheme.Value}, CampaignOtherArmies {c.CampaignOtherArmies.Value}, AiRandomSchemes {c.AiRandomSchemes.Value}, OtherFactionUnits {c.OtherFactionUnits.Value}");
    b.AppendLine($"Battle: AnimeLook {c.BattleAnime.Value}, RimLight {c.RimLight.Value:0.00}; Studio features: Decals {c.FeatureDecals.Value}{(Session.SafeDecals ? " (off this session: safe mode after a crash in multiplayer)" : "")}; ShareDecals {c.ShareDecals.Value}; Studio CloseUpDetail {c.CloseUpDetail.Value:0.0}, SharpBake {c.SharpBake.Value} ({c.SharpBakeMaps.Value}, mipmaps {c.BakeMipmaps.Value}), CleanGameMasks {c.CleanGameMasks.Value}, SmoothPaintEdges {c.SmoothPaintEdges.Value} ({Bake.Smoothed} bakes smoothed); Dev Bridge {c.DevBridge.Value}");
    if (AppDomain.CurrentDomain.GetData("DoW4Painter.Freehand.Settings") is Func<string> freehand)
    {
      b.AppendLine("Freehand: " + freehand());
    }
  }

  static void Memory(StringBuilder b)
  {
    b.AppendLine("== Memory ==");
    var gc0 = GC.CollectionCount(0);
    var gc1 = GC.CollectionCount(1);
    var gc2 = GC.CollectionCount(2);
    var alloc = GC.GetTotalAllocatedBytes();
    b.AppendLine($"Mods' .NET memory: {GC.GetTotalMemory(false) / 1048576.0:0} MB in use, {alloc / 1048576.0:0} MB allocated since the start ({(alloc - _alloc) / 1048576.0:0.0} MB since the last report); "
      + $"collections {gc0}/{gc1}/{gc2} (+{gc0 - _gc0}/{gc1 - _gc1}/{gc2 - _gc2})");
    (_gc0, _gc1, _gc2, _alloc) = (gc0, gc1, gc2, alloc);
    try
    {
      b.AppendLine($"Game process: {ProcessMark}; game heap {Il2CppSystem.GC.GetTotalMemory(false) / 1048576.0:0} MB, game collections {Il2CppSystem.GC.CollectionCount(0)}");
    }
    catch (Exception e)
    {
      b.AppendLine("Game process: " + e.Message);
    }
  }
}
