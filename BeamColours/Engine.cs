using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace DoW4.BeamColours;

/// <summary>
/// The plugin that runs Beam Colours (Andreas, Dec 19: "standalone AND baked into the painter mod"): the standalone
/// DoW4 Beam Colours or DoW4 Painter, never both. The same source builds into each (this folder); the host sets these
/// before Engine.Start.
/// </summary>
internal static class Host
{
  internal static ManualLogSource Logger = null!;
  /// <summary>Patches and colours on (the host's Enabled setting).</summary>
  internal static Func<bool> Enabled = () => false;
  /// <summary>The dev bridge (BepInEx/config/DoW4.BeamColours/dev-cmd.txt) on.</summary>
  internal static Func<bool> Bridge = () => false;
  internal static string Version = "";
  /// <summary>"DoW4 Beam Colours" or "DoW4 Painter" (logs, bridge status).</summary>
  internal static string Name = "";

  /// <summary>colours.json and the dev bridge files; the same folder for both hosts.</summary>
  internal static string Folder => Path.Combine(Paths.ConfigPath, "DoW4.BeamColours");

  /// <summary>The host's performance report (DoW4 Painter's; the standalone plugin has none): an id per measure name,
  /// then begin and end around the work. -1: not measured.</summary>
  internal static Func<string, int> PerfId = _ => -1;
  internal static Func<int, long> PerfBegin = _ => 0;
  internal static Action<int, long> PerfEnd = (_, _) => { };

  /// <summary>The host's Necron glow switch (colours.json "necronGlow" must be on too).</summary>
  internal static Func<bool> NecronGlow = () => true;

  /// <summary>The host's [Multiplayer] switch (its section of the shared Mods in multiplayer menu), asked only in a
  /// multiplayer battle: true lets the colours run there too (on this PC only), false keeps them stock. Off by default;
  /// the host turns it off for a session after a crash with it on.</summary>
  internal static Func<bool> Multiplayer = () => false;

  /// <summary>The standalone plugin's file: when it is installed, DoW4 Painter leaves Beam Colours to it.</summary>
  internal static bool StandaloneInstalled =>
    File.Exists(Path.Combine(Paths.PluginPath, "DoW4.BeamColours", "DoW4.BeamColours.dll"))
    || Directory.Exists(Paths.PluginPath) && Directory.GetFiles(Paths.PluginPath, "DoW4.BeamColours.dll", SearchOption.AllDirectories).Length > 0;
}

/// <summary>using var _ = new Measured(Measured.X); around work the host's performance report should show.</summary>
internal readonly struct Measured : IDisposable
{
  static int _tick = -2, _retrieved = -2, _capture = -2, _glow = -2;
  internal static int Glow => _glow != -2 ? _glow
    : _glow = Host.PerfId("Hook (Beam Colours): Necron glow (buildings, units, their own effects, phase materials)");
  internal static int Tick => _tick != -2 ? _tick : _tick = Host.PerfId("Per frame (Beam Colours): bridge, scheme colours, colours.json watch, prune");
  internal static int Retrieved => _retrieved != -2 ? _retrieved
    : _retrieved = Host.PerfId("Hook (Beam Colours): effect handed out by its pool (colour lookup, apply)");
  internal static int Capture => _capture != -2 ? _capture
    : _capture = Host.PerfId("Hook (Beam Colours): first sight of a pooled effect (its renderers and materials read)");

  readonly int _id;
  readonly long _t0;

  internal Measured(int id)
  {
    _id = id;
    _t0 = id < 0 ? 0 : Host.PerfBegin(id);
  }

  public void Dispose()
  {
    if (_id >= 0)
    {
      Host.PerfEnd(_id, _t0);
    }
  }
}

/// <summary>Start and the per-frame work, called by the host (its own Driver, or the Painter's).</summary>
internal static class Engine
{
  internal static bool Started { get; private set; }
  static string _lastError = "";
  static float _nextWatch;
  static float _nextPrune;
  static float _nextBattle;

  internal static void Start(string harmonyId)
  {
    if (Started)
    {
      return;
    }
    Colours.Load();
    if (Host.Enabled())
    {
      // Off means no patches at all, not just stock colours.
      Hooks.Install(new Harmony(harmonyId));
    }
    Started = true;
    Host.Logger.LogInfo($"Beam Colours {Host.Version} in {Host.Name} ({(Host.Enabled() ? "on" : "off")}); {Colours.Summary()}");
  }

  /// <summary>Every frame on the main thread.</summary>
  internal static void Tick()
  {
    if (!Started)
    {
      return;
    }
    using var measured = new Measured(Measured.Tick);
    try
    {
      // Spawn contexts live only inside one handler call; anything left over (a handler that threw) is dropped here.
      Context.Reset();
      if (Time.unscaledTime >= _nextBattle)
      {
        _nextBattle = Time.unscaledTime + 0.25f;
        Battle.Tick();
      }
      Bridge.Tick();
      Recolour.Tick();
      SchemeColours.Tick();
      NecronGlow.Tick();
      Lightning.Tick();
      if (Time.unscaledTime >= _nextWatch)
      {
        _nextWatch = Time.unscaledTime + 2f;
        if (Colours.ChangedOnDisk())
        {
          Host.Logger.LogInfo("colours.json changed: " + Colours.Load() + "; " + Recolour.ReapplyAll());
          NecronGlow.ReapplyAll();
        }
      }
      if (Time.unscaledTime >= _nextPrune)
      {
        _nextPrune = Time.unscaledTime + 30f;
        Recolour.Prune();
        Battle.Tick();
      }
    }
    catch (Exception e)
    {
      Told(e);
    }
  }

  internal static void Told(Exception e)
  {
    if (e.Message != _lastError)
    {
      _lastError = e.Message;
      Host.Logger.LogWarning("Beam Colours: " + e);
    }
  }
}
