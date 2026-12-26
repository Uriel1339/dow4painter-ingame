using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using BepInEx;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Crash notes (Dec 14, GreyMagno: 0.10.0 "crashes every time I try to enter multiplayer"; his game log and
/// LogOutput.log both stop as the battle starts, with no error and no crash section). BepInEx buffers its log, so a hard
/// crash loses the last seconds, and a crash in the .NET runtime (coreclr.dll) never reaches Unity's crash handler.
/// - Steps: BepInEx/DoW4Painter-session.txt gets a line, written at once, for each step the game reaches (game screen,
///   multiplayer, battle running 10 s / 1 min / every 5 min, schemes packed or read for other players) and "exit clean"
///   when the game quits normally.
/// - Errors no hook catches: an unhandled .NET exception on any thread (the mod's workers: website calls, the
///   performance report) goes into that file before .NET ends the game.
/// - The .NET runtime's last words: an access violation in .NET code (any BepInEx plugin, or the interop layer) is a
///   "corrupted state": .NET prints "Fatal error." and the failing call stack to the error output and ends the game
///   (exceptionhandling.cpp:1036 in .NET 6.0.7, coreclr.dll +0x1d1fdd: Andreas's crashes of Dec 11 and Dec 14 at a
///   battle's start). Nobody sees that output (the BepInEx console closes with the game), so the error output goes to
///   BepInEx/DoW4Painter-fatal.txt, read at the next start.
/// - At the next start, a session without "exit clean" gets a crash note in LogOutput.log: when, its last step, and
///   what Windows recorded (Application log: the faulting module and exception code, a hang, a .NET exception), with
///   user names taken out of paths. Notes are kept in DoW4Painter-crashes.txt (the last 30).
/// - Safe mode: a session that ended unexpectedly in multiplayer makes the next one run with decals off (no decal hooks,
///   schemes as the game saved them; the Studio panel says so). One session only, and its outcome goes into the notes.
///   [Diagnostics] SafeModeAfterCrash = false turns it off.
/// - The Mods in multiplayer switches (MultiplayerSwitch, Dec 22): a switch that let a feature through in a multiplayer
///   battle (or the dev "pretend") is a step; a session that ended unexpectedly before the main menu came back turns
///   that switch off for the next session (SwitchSafe; the menu says so). Also under SafeModeAfterCrash.
/// Nothing leaves the PC: players send LogOutput.log as before.
/// </summary>
internal static class Session
{
  internal static string FilePath => Path.Combine(Paths.BepInExRootPath, "DoW4Painter-session.txt");
  static string FatalPath => Path.Combine(Paths.BepInExRootPath, "DoW4Painter-fatal.txt");
  static string HistoryPath => Path.Combine(Paths.BepInExRootPath, "DoW4Painter-crashes.txt");

  /// <summary>Decals off this session: the last one ended unexpectedly in multiplayer.</summary>
  internal static bool SafeDecals;

  /// <summary>Multiplayer switches off this session (MultiplayerSwitch names): the last session ended unexpectedly with
  /// them on in a multiplayer battle.</summary>
  static readonly HashSet<string> SafeSwitches = new();
  internal static bool SwitchSafe(string name) => SafeSwitches.Contains(name);
  const string SwitchStep = "multiplayer switch on: ";
  internal const string SafeNote = "Decals are off for this session: your last multiplayer game closed unexpectedly. They come back at the next start.";

  static StreamWriter? _w;
  /// <summary>The error output's file, open for the game's whole life (the runtime writes to its handle).</summary>
  static FileStream? _err;
  static readonly object Lock = new();
  static bool _mp;
  static string _screen = "";
  static float _screenAt;
  static int _battleMarks;
  static readonly HashSet<string> Once = new();

  /// <summary>First thing at load: reads the last session's steps, starts this one's.</summary>
  internal static void Start()
  {
    Past? past = null;
    try
    {
      if (File.Exists(FilePath))
      {
        past = Past.Read(File.ReadAllLines(FilePath));
        if (past != null && File.Exists(FatalPath))
        {
          past.Fatal = LastWords(File.ReadAllText(FatalPath));
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Crash notes: the last session's steps are unreadable: " + e.Message);
    }
    try
    {
      _w = new StreamWriter(new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)) { AutoFlush = true };
      _w.WriteLine($"start {Plugin.Version} {DateTime.UtcNow:o}");
      CaptureErrorOutput();
      AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
      TaskScheduler.UnobservedTaskException += OnUnobserved;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Crash notes unavailable: " + e.Message);
    }
    if (past == null)
    {
      return;
    }
    try
    {
      Judge(past);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Crash notes: " + e.Message);
    }
  }

  static void Judge(Past past)
  {
    var safeAllowed = Plugin.Cfg.SafeModeAfterCrash.Value && Plugin.Cfg.FeatureDecals.Value;
    var head = $"the last session ({past.Version}, started {past.StartLocal:MMM d HH:mm})";
    if (past.Clean)
    {
      if (past.Safe)
      {
        var how = past.MpBattleFine ? "a multiplayer battle ran a minute or more with decals off" : "no multiplayer battle with decals off";
        Note($"Crash notes: {head} ran in safe mode and closed normally: {how}.");
      }
      foreach (var e in past.Errors)
      {
        Note("Crash notes: an error no hook caught last session: " + e);
      }
      return;
    }
    var lines = new List<string> { $"Crash note: {head} closed without a clean exit. Last step: {past.Last}." };
    lines.AddRange(past.Errors.Select(e => "Crash note: an error no hook caught: " + e));
    if (past.Fatal != "")
    {
      lines.Add("Crash note: the .NET runtime's last words: " + past.Fatal);
    }
    if (past.LastMp && past.Safe)
    {
      lines.Add("Crash note: it closed in multiplayer with decals off too, so the decal code isn't the cause.");
    }
    else if (past.LastMp && safeAllowed)
    {
      SafeDecals = true;
      lines.Add("Crash note: it was in multiplayer, so decals are off for this session (safe mode; [Diagnostics] SafeModeAfterCrash).");
      Mark("safe mode: decals off");
    }
    if (past.SwitchesOn.Count > 0 && Plugin.Cfg.SafeModeAfterCrash.Value)
    {
      SafeSwitches.UnionWith(past.SwitchesOn);
      var names = string.Join(", ", past.SwitchesOn.OrderBy(n => n));
      lines.Add($"Crash note: it was in a multiplayer battle with Mods in multiplayer on ({names}), so that is off for this session.");
      // Not "safe mode..." (that step means decals off): this one is the switches'.
      Mark("switch safe: off this session: " + names);
    }
    foreach (var l in lines)
    {
      Plugin.Logger.LogWarning(l);
    }
    // What Windows recorded: a worker (the event log is read in tens of ms, the game is still starting).
    var since = past.StartUtc;
    ThreadPool.QueueUserWorkItem(_ =>
    {
      var found = new List<string>();
      try
      {
        found = WindowsRecords(since);
      }
      catch (Exception e)
      {
        found.Add("Windows' records unreadable: " + e.Message);
      }
      if (found.Count == 0)
      {
        found.Add("Windows recorded no crash or hang of DawnOfWar4.exe then (closed from the Task Manager or by Steam, a PC shutdown, or a crash Windows didn't catch).");
      }
      foreach (var f in found)
      {
        Plugin.Logger.LogWarning("Crash note: " + f);
      }
      History(lines.Select(l => l.Replace("Crash note: ", "")).Concat(found));
    });
  }

  static void Note(string line)
  {
    Plugin.Logger.LogInfo(line);
    History(new[] { line.Replace("Crash notes: ", "") });
  }

  /// <summary>The kept notes: one line each, dated, the last 30.</summary>
  static void History(IEnumerable<string> notes)
  {
    try
    {
      var old = File.Exists(HistoryPath) ? File.ReadAllLines(HistoryPath).ToList() : new List<string>();
      var stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
      old.AddRange(notes.Select(n => stamp + "  " + n));
      File.WriteAllLines(HistoryPath, old.Skip(Math.Max(0, old.Count - 30)));
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Crash notes not kept: " + e.Message);
    }
  }

  // --- Steps ---

  internal static void Mark(string what)
  {
    lock (Lock)
    {
      if (_w == null)
      {
        return;
      }
      try
      {
        _w.WriteLine($"{DateTime.Now:HH:mm:ss.fff}\t{(_mp ? "mp" : "")}\t{what}");
      }
      catch
      {
        // a full disk: the game goes on
      }
    }
  }

  /// <summary>A step once per game screen (hooks that run per unit or per scheme).</summary>
  internal static void MarkOnce(string key, string what)
  {
    bool first;
    lock (Lock)
    {
      first = Once.Add(key);
    }
    if (first)
    {
      Mark(what);
    }
  }

  /// <summary>The game screen changed (Perf.SetScreen): "MultiplayerLobby", "Loading", "InGame (multiplayer)", ...</summary>
  internal static void Screen(string name)
  {
    if (name.Contains("LobbyBrowser"))
    {
      // Dec 26: only looking at the list: nothing of the mod reaches a match, so closing the game there is no reason to
      // turn decals off at the next start.
      _mp = false;
    }
    else if (name.Contains("ultiplayer"))
    {
      _mp = true;
    }
    else if (name.StartsWith("MainMenu") || name.StartsWith("ArmyPainter") || name.StartsWith("InGame ("))
    {
      _mp = false;
    }
    _screen = name;
    _screenAt = Time.unscaledTime;
    _battleMarks = 0;
    lock (Lock)
    {
      Once.Clear();
    }
    Mark("screen " + name);
  }

  static readonly float[] BattleAt = { 10, 60 };

  /// <summary>Twice a second (Driver): a battle still running after 10 s, 1 min and every 5 min.</summary>
  internal static void Tick()
  {
    KeepErrorOutput();
    if (!_screen.StartsWith("InGame"))
    {
      return;
    }
    var t = Time.unscaledTime - _screenAt;
    var due = _battleMarks < BattleAt.Length ? BattleAt[_battleMarks] : 300f * (_battleMarks - 1);
    if (t >= due)
    {
      _battleMarks++;
      Mark(due < 60 ? $"battle running {due:0} s" : $"battle running {due / 60:0} min");
    }
  }

  /// <summary>The game quits normally (Driver.OnApplicationQuit).</summary>
  internal static void End()
  {
    Mark("exit clean");
    lock (Lock)
    {
      try
      {
        _w?.Dispose();
      }
      catch
      {
      }
      _w = null;
    }
  }

  const int StdErrorHandle = -12;

  [DllImport("kernel32.dll", SetLastError = true)]
  static extern bool SetStdHandle(int which, IntPtr handle);

  [DllImport("kernel32.dll", SetLastError = true)]
  static extern IntPtr GetStdHandle(int which);

  [DllImport("kernel32.dll", SetLastError = true)]
  static extern bool WriteFile(IntPtr file, byte[] buffer, int count, out int written, IntPtr overlapped);

  [DllImport("kernel32.dll", SetLastError = true)]
  static extern IntPtr VirtualAlloc(IntPtr at, UIntPtr size, uint type, uint protect);

  static bool _toldTaken;

  /// <summary>Twice a second (Driver): the BepInEx console points the error output back at its window after the
  /// plugins load (Dec 14 test: our handle replaced by the console's); it goes back to the file.</summary>
  internal static void KeepErrorOutput()
  {
    if (_err == null)
    {
      return;
    }
    var ours = _err.SafeFileHandle.DangerousGetHandle();
    var now = GetStdHandle(StdErrorHandle);
    if (now == ours)
    {
      return;
    }
    SetStdHandle(StdErrorHandle, ours);
    if (!_toldTaken)
    {
      _toldTaken = true;
      Plugin.Logger.LogInfo("Crash notes: the .NET runtime's last words go to " + FatalPath + " (read at the next start)");
    }
  }

  /// <summary>Dev: where the error output goes now, and a line written to it the way the runtime writes.</summary>
  internal static string ErrorOutput()
  {
    var now = GetStdHandle(StdErrorHandle);
    var ours = _err?.SafeFileHandle.DangerousGetHandle() ?? IntPtr.Zero;
    var line = Encoding.ASCII.GetBytes($"error output test {DateTime.Now:HH:mm:ss}\n");
    var ok = WriteFile(now, line, line.Length, out var written, IntPtr.Zero);
    return $"error output {now} (ours {ours}, {(now == ours ? "same" : "different")}); test line {(ok ? written + " bytes" : "failed " + Marshal.GetLastWin32Error())}";
  }

  /// <summary>Dev: an access violation in .NET code (reads a page that forbids reading): the runtime ends the game.</summary>
  internal static void AccessViolation()
  {
    var page = VirtualAlloc(IntPtr.Zero, (UIntPtr)4096, 0x3000, 0x01);
    Plugin.Logger.LogWarning("Crash test: reading " + page);
    Marshal.ReadInt32(page);
  }

  /// <summary>The process's error output into DoW4Painter-fatal.txt (emptied each start).</summary>
  static void CaptureErrorOutput()
  {
    try
    {
      _err = new FileStream(FatalPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
      if (!SetStdHandle(StdErrorHandle, _err.SafeFileHandle.DangerousGetHandle()))
      {
        Plugin.Logger.LogWarning("Crash notes: the error output stays where it was (" + Marshal.GetLastWin32Error() + ")");
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Crash notes: no error output file: " + e.Message);
    }
  }

  /// <summary>The runtime's "Fatal error." and the call stack after it, on one line, user names out.</summary>
  static string LastWords(string text)
  {
    var at = text.LastIndexOf("Fatal error.", StringComparison.Ordinal);
    if (at < 0)
    {
      at = text.LastIndexOf("Process terminated.", StringComparison.Ordinal);
    }
    if (at < 0)
    {
      at = text.LastIndexOf("Stack overflow.", StringComparison.Ordinal);
    }
    if (at < 0)
    {
      return "";
    }
    var rows = text.Substring(at).Split('\n').Select(r => r.TrimEnd('\r')).Where(r => r.Trim() != "").Take(40);
    return Scrub(OneLine(string.Join("\n", rows), 4000));
  }

  static void OnUnhandled(object? sender, UnhandledExceptionEventArgs e)
  {
    try
    {
      var text = Scrub(e.ExceptionObject?.ToString() ?? "?");
      Mark("unhandled error" + (e.IsTerminating ? " (ends the game)" : "") + ": " + OneLine(text, 2000));
      Plugin.Logger.LogError("Unhandled error: " + text);
    }
    catch
    {
    }
  }

  static void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
  {
    try
    {
      var inner = e.Exception?.InnerException ?? e.Exception;
      var text = Scrub($"{inner?.GetType().Name}: {inner?.Message}");
      MarkOnce("task " + text, "task error: " + OneLine(text, 400));
      e.SetObserved();
    }
    catch
    {
    }
  }

  static string OneLine(string s, int max)
  {
    var one = Regex.Replace(s, @"\s*\r?\n\s*", " | ");
    return one.Length > max ? one.Substring(0, max) + " ..." : one;
  }

  /// <summary>User names out of paths (C:\Users\name\... becomes %USERPROFILE%\...).</summary>
  internal static string Scrub(string s) => Regex.Replace(s, @"(?i)\b[a-z]:\\users\\[^\\\s'""]+", "%USERPROFILE%");

  // --- The last session ---

  sealed class Past
  {
    internal string Version = "?";
    internal DateTime StartUtc = DateTime.UtcNow.AddDays(-1);
    internal DateTime StartLocal => StartUtc.ToLocalTime();
    internal bool Clean;
    internal string Last = "none written";
    internal bool LastMp;
    internal bool Safe;
    internal bool MpBattleFine;
    internal string Fatal = "";
    internal readonly List<string> Errors = new();
    /// <summary>Multiplayer switches that let something through since the main menu last showed.</summary>
    internal readonly HashSet<string> SwitchesOn = new();

    internal static Past Read(string[] lines)
    {
      var p = new Past();
      var menu = false;
      foreach (var line in lines)
      {
        if (line.StartsWith("start "))
        {
          var parts = line.Split(' ');
          p.Version = parts.Length > 1 ? parts[1] : "?";
          if (parts.Length > 2 && DateTime.TryParse(parts[2], null, System.Globalization.DateTimeStyles.RoundtripKind, out var at))
          {
            p.StartUtc = at.ToUniversalTime();
          }
          continue;
        }
        var cells = line.Split('\t');
        if (cells.Length < 3)
        {
          continue;
        }
        var mp = cells[1] == "mp";
        var what = cells[2];
        if (what == "exit clean")
        {
          p.Clean = true;
          continue;
        }
        if (what.StartsWith("safe mode"))
        {
          p.Safe = true;
        }
        // A switch counts from a battle until the main menu. One asked while the menu shows (the last battle's guards,
        // in the moment before the game lets go of its setup) doesn't.
        if (what.StartsWith(SwitchStep) && !menu)
        {
          p.SwitchesOn.Add(what.Substring(SwitchStep.Length));
        }
        else if (what.StartsWith("screen "))
        {
          menu = what.StartsWith("screen MainMenu");
          if (menu)
          {
            p.SwitchesOn.Clear();
          }
        }
        if (mp && (what.StartsWith("battle running") && !what.EndsWith(" s")))
        {
          p.MpBattleFine = true;
        }
        if (what.StartsWith("unhandled") || what.StartsWith("task error"))
        {
          p.Errors.Add(what);
        }
        p.Last = $"{cells[0].Split('.')[0]} {what}{(mp ? " (multiplayer)" : "")}";
        p.LastMp = mp;
      }
      return p;
    }
  }

  // --- What Windows recorded (Application log) ---

  [DllImport("wevtapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
  static extern IntPtr EvtQuery(IntPtr session, string path, string query, int flags);

  [DllImport("wevtapi.dll", SetLastError = true)]
  static extern bool EvtNext(IntPtr resultSet, int size, [Out] IntPtr[] events, int timeout, int flags, out int returned);

  [DllImport("wevtapi.dll", SetLastError = true)]
  static extern bool EvtRender(IntPtr context, IntPtr fragment, int flags, int bufferSize, IntPtr buffer, out int used, out int props);

  [DllImport("wevtapi.dll")]
  static extern bool EvtClose(IntPtr handle);

  /// <summary>DawnOfWar4.exe's crashes, hangs and .NET errors in Windows' Application log since a time, oldest first.</summary>
  internal static string LastWordsOf(string text) => LastWords(text);

  internal static List<string> WindowsRecords(DateTime sinceUtc)
  {
    var ms = (long)Math.Min(7 * 86400000.0, Math.Max(60000, (DateTime.UtcNow - sinceUtc).TotalMilliseconds + 60000));
    var query = "*[System[(Provider[@Name='Application Error'] or Provider[@Name='Application Hang'] or Provider[@Name='.NET Runtime'])"
      + $" and TimeCreated[timediff(@SystemTime) <= {ms}]]]";
    var found = new List<string>();
    var results = EvtQuery(IntPtr.Zero, "Application", query, 0x1);
    if (results == IntPtr.Zero)
    {
      throw new InvalidOperationException("event log query failed (" + Marshal.GetLastWin32Error() + ")");
    }
    try
    {
      var handles = new IntPtr[16];
      while (found.Count < 20 && EvtNext(results, handles.Length, handles, 2000, 0, out var n))
      {
        for (var i = 0; i < n; i++)
        {
          try
          {
            if (Describe(Render(handles[i]), sinceUtc) is { } line)
            {
              found.Add(line);
            }
          }
          finally
          {
            EvtClose(handles[i]);
          }
        }
      }
    }
    finally
    {
      EvtClose(results);
    }
    return found;
  }

  static string Render(IntPtr evt)
  {
    EvtRender(IntPtr.Zero, evt, 1, 0, IntPtr.Zero, out var used, out _);
    var buffer = Marshal.AllocHGlobal(used);
    try
    {
      if (!EvtRender(IntPtr.Zero, evt, 1, used, buffer, out used, out _))
      {
        return "";
      }
      return Marshal.PtrToStringUni(buffer) ?? "";
    }
    finally
    {
      Marshal.FreeHGlobal(buffer);
    }
  }

  /// <summary>One line for an event of DawnOfWar4.exe, null for other programs'.</summary>
  internal static string? Describe(string xml, DateTime sinceUtc)
  {
    if (xml == "" || !xml.Contains("DawnOfWar4", StringComparison.OrdinalIgnoreCase))
    {
      return null;
    }
    var doc = new XmlDocument();
    doc.LoadXml(xml);
    var ns = new XmlNamespaceManager(doc.NameTable);
    ns.AddNamespace("e", "http://schemas.microsoft.com/win/2004/08/events/event");
    var provider = doc.SelectSingleNode("/e:Event/e:System/e:Provider/@Name", ns)?.Value ?? "";
    var whenText = doc.SelectSingleNode("/e:Event/e:System/e:TimeCreated/@SystemTime", ns)?.Value;
    var parsed = DateTime.TryParse(whenText, null, System.Globalization.DateTimeStyles.RoundtripKind, out var w);
    // The query reaches a minute further back than the session's start: earlier sessions' records stay out.
    if (parsed && w.ToUniversalTime() < sinceUtc.AddSeconds(-5))
    {
      return null;
    }
    var when = parsed ? w.ToLocalTime().ToString("MMM d HH:mm:ss") : "?";
    var data = new List<(string Name, string Text)>();
    foreach (XmlNode d in doc.SelectNodes("/e:Event/e:EventData/e:Data", ns)!)
    {
      data.Add((d.Attributes?["Name"]?.Value ?? "", d.InnerText ?? ""));
    }
    string Get(string name, int index) =>
      data.FirstOrDefault(d => d.Name == name).Text ?? (index < data.Count && data[index].Name == "" ? data[index].Text : "");
    if (provider == "Application Error")
    {
      if (!Get("AppName", 0).Equals("DawnOfWar4.exe", StringComparison.OrdinalIgnoreCase))
      {
        return null;
      }
      var module = Get("ModuleName", 3);
      var code = Get("ExceptionCode", 6);
      var offset = Get("FaultingOffset", 7).TrimStart('0');
      return $"Windows recorded at {when}: a crash in {module}{Explain(module)}, exception {code}{Explain(code)}, offset {(offset == "" ? "0" : offset)}.";
    }
    if (provider == "Application Hang")
    {
      return Get("AppName", 0).Equals("DawnOfWar4.exe", StringComparison.OrdinalIgnoreCase)
        ? $"Windows recorded at {when}: the game stopped responding and was closed."
        : null;
    }
    if (provider == ".NET Runtime")
    {
      var text = string.Join("\n", data.Select(d => d.Text));
      if (!text.Contains("Application: DawnOfWar4.exe", StringComparison.OrdinalIgnoreCase))
      {
        return null;
      }
      var rows = text.Split('\n').Select(r => r.Trim()).ToList();
      var start = rows.FindIndex(r => r.StartsWith("Exception Info:"));
      var exception = start < 0 ? rows.FirstOrDefault(r => r.StartsWith("Description:")) ?? "" : string.Join(" | ", rows.Skip(start).Take(5));
      return $"Windows recorded at {when}: a .NET error ended the game: {Scrub(OneLine(exception, 800))}";
    }
    return null;
  }

  static string Explain(string what) => what.ToLowerInvariant() switch
  {
    "coreclr.dll" or "clrjit.dll" => " (the .NET runtime the BepInEx mods run on)",
    "gameassembly.dll" => " (the game's own code)",
    "unityplayer.dll" => " (the Unity engine)",
    "nvwgf2umx.dll" or "nvd3dumx.dll" or "nvoglv64.dll" or "nvlddmkm.sys" => " (the NVIDIA graphics driver)",
    "amdxx64.dll" or "amdxc64.dll" or "atidxx64.dll" or "atiumd64.dll" => " (the AMD graphics driver)",
    "ntdll.dll" => " (Windows itself; often memory that was already freed)",
    "kernelbase.dll" => " (Windows itself; often an error raised on purpose)",
    "c0000005" => " (memory access violation)",
    "c00000fd" => " (stack overflow)",
    "c0000409" => " (fail-fast: a program ended itself)",
    "e0434352" => " (.NET exception)",
    "80000003" => " (breakpoint)",
    _ when what.StartsWith("igd", StringComparison.OrdinalIgnoreCase) => " (the Intel graphics driver)",
    _ => "",
  };
}
