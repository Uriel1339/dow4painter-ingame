using System.Diagnostics;
using System.Runtime.InteropServices;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// The game's memory during a screenshot run. A run of 138 codes ended in "System out of memory!" (Dec 8): every redeem
/// rebuilds the Painter's scheme list, which loads a picture for every scheme the player has, and the old ones stay
/// until something frees them. Tidy() frees what nothing uses any more; High says when to stop and restart the game.
/// </summary>
internal static class Memory
{
  [StructLayout(LayoutKind.Sequential)]
  struct MemoryStatus
  {
    public uint Length;
    public uint Load;
    public ulong TotalPhys;
    public ulong AvailPhys;
    public ulong TotalPageFile;
    public ulong AvailPageFile;
    public ulong TotalVirtual;
    public ulong AvailVirtual;
    public ulong AvailExtendedVirtual;
  }

  [DllImport("kernel32.dll", SetLastError = true)]
  static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

  /// <summary>The game's private memory in MB.</summary>
  internal static long UsedMb()
  {
    using var p = Process.GetCurrentProcess();
    return p.PrivateMemorySize64 / (1024 * 1024);
  }

  /// <summary>Physical memory in use on the whole PC, in percent (0 when Windows doesn't say).</summary>
  internal static int SystemLoad()
  {
    var s = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
    return GlobalMemoryStatusEx(ref s) ? (int)s.Load : 0;
  }

  /// <summary>Time to stop the run and restart the game: the PC's memory is nearly full, or the game holds more than the limit.</summary>
  internal static bool High => SystemLoad() >= 90 || UsedMb() >= Plugin.Cfg.RunMemoryLimitMb.Value;

  static float _lastTidy = -100f;

  /// <summary>
  /// Frees what nothing uses any more: the game's own garbage first (old scheme list entries hold their pictures), then
  /// Unity's unused textures. At most every 5 seconds. Unity thread.
  /// </summary>
  internal static void Tidy(string why)
  {
    if (Time.unscaledTime - _lastTidy < 5f)
    {
      return;
    }
    _lastTidy = Time.unscaledTime;
    var before = UsedMb();
    Il2CppSystem.GC.Collect();
    Resources.UnloadUnusedAssets();
    GC.Collect();
    Plugin.Logger.LogInfo($"Memory: tidied ({why}); the game used {before} MB, the PC is {SystemLoad()}% full");
  }
}
