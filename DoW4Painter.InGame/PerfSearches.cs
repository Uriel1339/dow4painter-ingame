using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Scene-wide searches timed for the performance report ([Performance] TraceSearches, off by default): every
/// FindObjectsByType / FindObjectsOfType / GameObject.Find / Resources.FindObjectsOfTypeAll, by the plugin that asked
/// (or the game). One search in a battle takes ~57 ms (Dec 14, skirmish on Cinder's Pit): a plugin searching on a timer
/// is the usual cause of a rhythmic stutter (Bloomer's half-second stutter, Dec 13, was the mod's own scans).
/// </summary>
internal static class Searches
{
  internal const string Prefix = "Search by ";
  static readonly Dictionary<(Assembly?, MethodBase), int> Ids = new();
  static readonly Dictionary<Assembly, string?> Plugins = new();
  static readonly string PluginDir = Path.GetFullPath(BepInEx.Paths.PluginPath);

  internal static void Patch(Harmony harmony)
  {
    var pre = new HarmonyMethod(typeof(Searches), nameof(Pre));
    var post = new HarmonyMethod(typeof(Searches), nameof(Post));
    int done = 0, failed = 0;
    foreach (var t in new[] { typeof(UnityEngine.Object), typeof(GameObject), typeof(Resources) })
    {
      foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
      {
        if (!m.Name.StartsWith("Find") || m.IsGenericMethodDefinition)
        {
          continue;
        }
        try
        {
          harmony.Patch(m, prefix: pre, postfix: post);
          done++;
        }
        catch (Exception e)
        {
          failed++;
          Plugin.Logger.LogInfo($"Search trace: {t.Name}.{m.Name} not traced ({e.Message})");
        }
      }
    }
    Plugin.Logger.LogInfo($"Search trace on: {done} search methods timed ({failed} not)");
  }

  static void Pre(out long __state) => __state = Stopwatch.GetTimestamp();

  static void Post(long __state, MethodBase __originalMethod)
  {
    try
    {
      var who = Caller();
      int id;
      lock (Ids)
      {
        if (!Ids.TryGetValue((who, __originalMethod), out id))
        {
          var name = who == null ? "the game" : Plugins[who] ?? who.GetName().Name;
          id = Perf.Id($"{Prefix}{name}: {__originalMethod.DeclaringType?.Name}.{__originalMethod.Name}");
          Ids[(who, __originalMethod)] = id;
        }
      }
      Perf.EndOther(id, __state);
    }
    catch (Exception)
    {
      // Never in the way of the search itself.
    }
  }

  /// <summary>The plugin whose code asked (the first frame of an assembly in BepInEx/plugins), or null: the game.</summary>
  static Assembly? Caller()
  {
    var st = new StackTrace(1, false);
    for (var i = 0; i < st.FrameCount; i++)
    {
      var a = st.GetFrame(i)?.GetMethod()?.DeclaringType?.Assembly;
      if (a == null || a == typeof(Searches).Assembly && st.GetFrame(i)!.GetMethod()!.DeclaringType == typeof(Searches))
      {
        continue;
      }
      string? name;
      bool known;
      lock (Ids)
      {
        known = Plugins.TryGetValue(a, out name);
      }
      if (!known)
      {
        name = null;
        try
        {
          var loc = a.IsDynamic ? "" : a.Location;
          if (loc != "" && Path.GetFullPath(loc).StartsWith(PluginDir, StringComparison.OrdinalIgnoreCase))
          {
            name = a.GetName().Name;
          }
        }
        catch (Exception)
        {
        }
        lock (Ids)
        {
          Plugins[a] = name;
        }
      }
      if (name != null)
      {
        return a;
      }
    }
    return null;
  }
}
