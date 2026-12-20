using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using BepInEx;

namespace DoW4Painter.InGame;

/// <summary>
/// The battle watch (Andreas, Dec 20: a 4-player skirmish froze the game and then the whole PC as its loading screen
/// closed; every log ended without an error). From a battle's loading screen to the end of the battle, a thread of its
/// own writes a line a second to BepInEx/DoW4Painter-battle-watch.txt, straight to disk so a hard hang can't lose it:
/// the game's memory, the PC's free memory, the GPU's used memory (NVIDIA cards), whether the game's main thread is
/// still making frames (and which of the mod's measures it is stuck in when not), and the measures that took the most
/// time that second. The previous battle's file is kept as DoW4Painter-battle-watch.prev.txt.
/// </summary>
internal static class BattleWatch
{
  internal static string FilePath => Path.Combine(Paths.BepInExRootPath, "DoW4Painter-battle-watch.txt");
  static string PrevPath => Path.Combine(Paths.BepInExRootPath, "DoW4Painter-battle-watch.prev.txt");

  static long _beat = Stopwatch.GetTimestamp();
  static volatile string _screen = "";
  static volatile bool _on;
  static Thread? _thread;
  static readonly double TickS = 1.0 / Stopwatch.Frequency;

  /// <summary>Each frame, main thread: the game is still making frames.</summary>
  internal static void Beat() => Interlocked.Exchange(ref _beat, Stopwatch.GetTimestamp());

  /// <summary>The game screen changed (Perf.SetScreen): on for a battle's loading screen and the battle.</summary>
  internal static void Screen(string name)
  {
    _screen = name;
    var battle = name == "Loading" || name.StartsWith("InGame", StringComparison.Ordinal);
    if (battle && !_on)
    {
      Start();
    }
    else if (!battle && _on)
    {
      _on = false; // the thread writes a last line and stops
    }
  }

  static void Start()
  {
    try
    {
      if (File.Exists(FilePath))
      {
        File.Copy(FilePath, PrevPath, true);
      }
      File.WriteAllText(FilePath, $"DoW4 Painter battle watch, started {DateTime.Now:yyyy-MM-dd HH:mm:ss}: a line a second "
        + "from the loading screen to the end of the battle. \"main thread\": whether the game still makes frames. "
        + "\"busiest\": the mod's measured work that second (Painter, Freehand, Beam Colours).\n");
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Battle watch not started: " + e.Message);
      return;
    }
    _on = true;
    if (_thread is { IsAlive: true })
    {
      return;
    }
    _thread = new Thread(Run) { IsBackground = true, Name = "DoW4Painter battle watch", Priority = ThreadPriority.AboveNormal };
    _thread.Start();
  }

  static void Run()
  {
    var prev = new long[256];
    object? screen = null;
    var gpu = new Gpu();
    using var proc = Process.GetCurrentProcess();
    while (true)
    {
      var last = !_on;
      try
      {
        var line = Line(proc, prev, ref screen, gpu) + (last ? " (battle over, watch stopped)" : "") + "\n";
        // Opened, written and flushed to the disk each time: nothing waits in a cache when the PC hangs.
        using var f = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.WriteThrough);
        f.Write(Encoding.UTF8.GetBytes(line));
        f.Flush(true);
      }
      catch
      {
        // a missed line; try again next second
      }
      if (last)
      {
        return;
      }
      Thread.Sleep(1000);
    }
  }

  static string Line(Process proc, long[] prev, ref object? screen, Gpu gpu)
  {
    proc.Refresh();
    var now = Stopwatch.GetTimestamp();
    var age = (now - Interlocked.Read(ref _beat)) * TickS;
    string main;
    if (age < 0.5)
    {
      main = "running";
    }
    else
    {
      var inside = Perf.Inside;
      main = $"NO FRAME FOR {age:F1} s" + (inside < 0 ? " (not in the Painter's measured work)"
        : $", in {Perf.NameOf(inside)} for {(now - Interlocked.Read(ref Perf.InsideSince)) * TickS:F1} s");
    }
    var ms = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
    var pc = GlobalMemoryStatusEx(ref ms) ? $"{ms.AvailPhys >> 20} MB free of {ms.TotalPhys >> 20} MB" : "?";
    return $"{DateTime.Now:HH:mm:ss} {_screen}; main thread {main}; game {proc.PrivateMemorySize64 >> 20} MB private, "
      + $"{proc.WorkingSet64 >> 20} MB in RAM, {proc.HandleCount} handles; PC RAM {pc}; GPU {gpu.Used()}; "
      + $"mod managed {GC.GetTotalMemory(false) >> 20} MB; busiest: {Perf.Busiest(prev, ref screen)}";
  }

  /// <summary>The GPU's used memory through nvidia-smi, every 5 s (NVIDIA cards; "n/a" elsewhere).</summary>
  sealed class Gpu
  {
    string _last = "n/a";
    DateTime _next;
    bool _off;

    internal string Used()
    {
      if (_off || DateTime.Now < _next)
      {
        return _last;
      }
      _next = DateTime.Now.AddSeconds(5);
      try
      {
        using var p = Process.Start(new ProcessStartInfo("nvidia-smi", "--query-gpu=memory.used,memory.total,utilization.gpu --format=csv,noheader")
        {
          RedirectStandardOutput = true,
          UseShellExecute = false,
          CreateNoWindow = true,
        });
        if (p == null)
        {
          _off = true;
          return _last;
        }
        if (!p.WaitForExit(1500))
        {
          p.Kill();
          return _last + " (nvidia-smi slow)";
        }
        _last = p.StandardOutput.ReadToEnd().Trim().Replace(", ", " / ", StringComparison.Ordinal);
      }
      catch
      {
        _off = true;
      }
      return _last;
    }
  }

  [StructLayout(LayoutKind.Sequential)]
  struct MemoryStatus
  {
    internal uint Length;
    internal uint MemoryLoad;
    internal ulong TotalPhys;
    internal ulong AvailPhys;
    internal ulong TotalPageFile;
    internal ulong AvailPageFile;
    internal ulong TotalVirtual;
    internal ulong AvailVirtual;
    internal ulong AvailExtendedVirtual;
  }

  [DllImport("kernel32.dll", SetLastError = true)]
  static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
