using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace DoW4.Shared;

/// <summary>
/// "Mods in multiplayer" (Andreas, Dec 22: an opt-in "for ppl who wanna risk it for the biscuit"; "it shouldn't be
/// separate, each mod just should have it intrinsically for itself. and each mod on top just expands the menu"). Each mod
/// keeps its battle features stock in multiplayer unless its own [Multiplayer] setting is on (off by default); its guards
/// read that setting themselves. One row per installed mod goes into the game's own Settings, GAME tab, "Multiplayer &
/// Co-op" group (Andreas: "I figured you'd put the mod multiplayer toggles in multiplayer & co-op under the normal
/// settings menu"), with the warning in the row's description and one confirm, the game's own pop-up, the first time
/// anything goes on. The rows are the game's own setting rows (a tick box, like the group's others), so they look and
/// work like them wherever the settings open, the main menu and a match alike (MultiplayerRows.cs).
///
/// The same source is compiled into each mod (DoW4 Painter, DoW4 Beam Colours, DoW4 Armoury; Freehand only reads), so
/// each assembly has its own copy of these types. The copies meet through BCL types in AppDomain data only:
/// - "DoW4.MultiplayerMenu": a List of sections, each a Dictionary string -> object: id, order, title, about (strings,
///   int), get (Func bool: the setting), set (Action bool), active (Func bool: on this session), use (Func bool: asked by
///   a guard in a multiplayer battle, may write a crash record), note (Func string: why it's off this session, or "").
///   Since Dec 26 also, all optional: name (string: the row's whole name), warning (string: instead of the common one
///   under its text, may be empty), ask (bool: false = no confirm pop-up). A copy from before ignores them.
/// - "DoW4.MultiplayerMenu.Rows": object[] { token, long[] heartbeat }: the copy that adds the rows for every section.
///   The first copy with a section to tick takes it; another takes over when the owner stops ticking for 3 s (its mod
///   broke or never got that far), so load order and a mod failing to load don't matter.
/// - "DoW4.MultiplayerMenu.Pretend": bool[1], set by the dev bridges' "pretend": a single-player battle counts as
///   multiplayer for every guard (dev builds only, never saved).
/// A switch only changes what this PC shows, except the Painter's "decals" section (Dec 26, on by default): schemes packed
/// for the lobby keep their moved decal places, as without the mod. Nothing else goes to other players. Protocol 1: unknown keys are ignored, missing ones are skipped.
///
/// The rows themselves are in MultiplayerRows.cs, compiled into the mods that add a section (DoW4 Painter, DoW4 Beam
/// Colours, DoW4 Armoury); Freehand compiles this file only, so it needs none of the settings window's assemblies.
/// </summary>
internal static partial class MultiplayerMenu
{
  const string Key = "DoW4.MultiplayerMenu";
  const string OwnerKey = Key + ".Rows";
  const string PretendKey = Key + ".Pretend";

  /// <summary>Under each row's own text (Andreas's brief: at your own risk, may crash, only you see it, servers unknown).</summary>
  const string Warning = "At your own risk. On, the mod runs in multiplayer battles too. It may crash the game. "
    + "Only you see what this box adds; nothing of it is sent to other players. We don't know how the game's servers treat mods.";

  internal const string SafeNote = "Off for this session: your last multiplayer game closed unexpectedly with it on. It comes back at the next start.";

  static readonly string Token = typeof(MultiplayerMenu).Assembly.GetName().Name + "/" + System.Guid.NewGuid().ToString("N").Substring(0, 8);
  static readonly long[] Beat = { 0 };
  static readonly List<CrashGuard> Guards = new();
  static ManualLogSource? _log;
  static bool _mine;
  static bool _patched;
  static string _lastError = "";

  /// <summary>The first time anything goes on (any mod), one confirm click: kept in BepInEx/config.</summary>
  static string AcceptedPath => Path.Combine(Paths.ConfigPath, "DoW4-multiplayer-menu.txt");

  static List<Dictionary<string, object>> Sections
  {
    get
    {
      lock (AppDomain.CurrentDomain)
      {
        if (AppDomain.CurrentDomain.GetData(Key) is not List<Dictionary<string, object>> list)
        {
          list = new List<Dictionary<string, object>>();
          AppDomain.CurrentDomain.SetData(Key, list);
        }
        return list;
      }
    }
  }

  static List<Dictionary<string, object>> Snapshot()
  {
    lock (AppDomain.CurrentDomain)
    {
      return Sections.OrderBy(s => s.TryGetValue("order", out var o) && o is int n ? n : 100).ToList();
    }
  }

  static string Str(Dictionary<string, object> s, string key) => s.TryGetValue(key, out var v) && v is string t ? t : "";

  static int Order(Dictionary<string, object> s) => s.TryGetValue("order", out var o) && o is int n ? n : 100;

  static bool Ask(Dictionary<string, object> s, string key)
  {
    try
    {
      return s.TryGetValue(key, out var v) && v is Func<bool> f && f();
    }
    catch (Exception)
    {
      return false;
    }
  }

  static string Note(Dictionary<string, object> s)
  {
    try
    {
      return s.TryGetValue("note", out var v) && v is Func<string> f ? f() ?? "" : "";
    }
    catch (Exception)
    {
      return "";
    }
  }

  /// <summary>A mod's section (once, in its Load). get/set: its [Multiplayer] setting; active: on this session (the
  /// setting, unless a crash turned it off); use: what its guards ask in a multiplayer battle (active, and the crash
  /// record written); note: why it is off this session, or ""; name, warning, ask: see the keys above.</summary>
  internal static void Add(ManualLogSource log, string id, int order, string title, string about, Func<bool> get, Action<bool> set,
    Func<bool> active, Func<bool> use, Func<string> note, string name = "", string? warning = null, bool ask = true)
  {
    _log ??= log;
    lock (AppDomain.CurrentDomain)
    {
      var list = Sections;
      list.RemoveAll(s => Str(s, "id") == id);
      list.Add(new Dictionary<string, object>
      {
        ["id"] = id, ["order"] = order, ["title"] = title, ["about"] = about, ["get"] = get, ["set"] = set,
        ["active"] = active, ["use"] = use, ["note"] = note, ["mod"] = Token,
        ["name"] = name, ["warning"] = warning ?? Warning, ["ask"] = ask,
      });
    }
    _mine = true;
    if (!_patched)
    {
      _patched = true;
      var harmony = new Harmony(Key + "." + typeof(MultiplayerMenu).Assembly.GetName().Name);
      try
      {
        harmony.PatchAll(typeof(ScreenHook));
      }
      catch (Exception e)
      {
        log.LogWarning("Mods in multiplayer: no screen hook (crash records may stay on): " + e.Message);
      }
      PatchRows(harmony, log);
    }
    log.LogInfo($"Mods in multiplayer: section {title} ({(get() ? "on" : "off")}{(note() != "" ? ", off this session" : "")})");
  }

  /// <summary>A section's switch as its guards see it, by id, for a mod's companion DLL without a setting of its own
  /// (Freehand reads "painter"). False when no mod registered that section.</summary>
  internal static bool On(string id)
  {
    Dictionary<string, object>? s;
    lock (AppDomain.CurrentDomain)
    {
      s = Sections.FirstOrDefault(x => Str(x, "id") == id);
    }
    return s != null && Ask(s, "use");
  }

  static bool[]? _pretend;

  static bool[] PretendBox
  {
    get
    {
      if (_pretend != null)
      {
        return _pretend;
      }
      lock (AppDomain.CurrentDomain)
      {
        if (AppDomain.CurrentDomain.GetData(PretendKey) is not bool[] b)
        {
          b = new bool[1];
          AppDomain.CurrentDomain.SetData(PretendKey, b);
        }
        return _pretend = b;
      }
    }
  }

  /// <summary>Dev bridges ("pretend on"): guards treat a single-player battle as multiplayer. In memory only.</summary>
  internal static bool Pretend
  {
    get => PretendBox[0];
    set => PretendBox[0] = value;
  }

  // --- Screens ---

  /// <summary>The game's loading manager, from the main menu on (the same capture as DoW4 Painter's and Freehand's;
  /// StartGameMainMenu has no struct parameters).</summary>
  [HarmonyPatch]
  internal static class ScreenHook
  {
    internal static KingArt.Application.LoadingManager? Manager;

    [HarmonyPrefix, HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.StartGameMainMenu))]
    static void MainMenu(KingArt.Application.LoadingManager __instance) => Manager = __instance;
  }

  /// <summary>The game's screen (its UI state): "MainMenu", "Multiplayer...", "InGame", "Loading", "" before the menu.</summary>
  static string Screen()
  {
    var lm = ScreenHook.Manager;
    if (lm == null || lm.WasCollected)
    {
      return "";
    }
    try
    {
      return lm.IsLoading ? "Loading" : lm.UiStateMachine?.CurrentStateId ?? "";
    }
    catch (Exception)
    {
      return "";
    }
  }

  // --- Crash safety for mods without crash notes of their own (DoW4 Painter has Session.cs) ---

  /// <summary>
  /// BepInEx/config/DoW4.MultiplayerMenu/&lt;id&gt;.txt reads "on" from the first time the mod's guard lets a feature through
  /// in a multiplayer battle until the main menu shows again or the game quits normally. Still "on" at the next start:
  /// that session ended unexpectedly there, so this one keeps the switch off (Safe) and the row says so.
  /// </summary>
  internal sealed class CrashGuard
  {
    readonly string _path;
    bool _on;
    internal readonly bool Safe;

    internal CrashGuard(string id)
    {
      _path = Path.Combine(Paths.ConfigPath, "DoW4.MultiplayerMenu", id + ".txt");
      try
      {
        Safe = File.Exists(_path) && File.ReadAllText(_path).StartsWith("on", StringComparison.Ordinal);
      }
      catch (Exception)
      {
      }
      Write("off");
    }

    /// <summary>A guard in a multiplayer battle with the setting on: false in a safe session, else written down once.</summary>
    internal bool Use()
    {
      if (Safe)
      {
        return false;
      }
      if (!_on)
      {
        _on = true;
        Write("on " + DateTime.Now.ToString("s"));
      }
      return true;
    }

    internal void Over()
    {
      if (_on)
      {
        _on = false;
        Write("off");
      }
    }

    void Write(string text)
    {
      try
      {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, text);
      }
      catch (Exception)
      {
      }
    }
  }

  internal static CrashGuard Guard(string id)
  {
    var g = new CrashGuard(id);
    Guards.Add(g);
    return g;
  }

  /// <summary>The game quits normally (the mod's Driver.OnApplicationQuit).</summary>
  internal static void Quit()
  {
    foreach (var g in Guards)
    {
      g.Over();
    }
  }

  // --- Each frame ---

  static float _next;

  /// <summary>Every frame from each mod's driver (main thread): the heartbeat, the rows' clicks, and four times a second
  /// the rows' texts and the crash records.</summary>
  internal static void Tick()
  {
    try
    {
      var owner = Owner();
      if (owner)
      {
        RowsFrame();
      }
      if (Time.unscaledTime < _next)
      {
        return;
      }
      _next = Time.unscaledTime + 0.25f;
      if (Screen() == "MainMenu")
      {
        foreach (var g in Guards)
        {
          g.Over();
        }
      }
      if (owner)
      {
        RowsRefresh();
      }
    }
    catch (Exception e)
    {
      if (e.Message != _lastError)
      {
        _lastError = e.Message;
        _log?.LogWarning("Mods in multiplayer: " + e);
      }
    }
  }

  /// <summary>This copy adds the rows: it holds the owner key, or takes it when nobody holds it or the holder stopped
  /// ticking.</summary>
  static bool Owner()
  {
    if (!_mine)
    {
      return false;
    }
    var now = Environment.TickCount64;
    lock (AppDomain.CurrentDomain)
    {
      var o = AppDomain.CurrentDomain.GetData(OwnerKey) as object[];
      if (o is { Length: >= 2 } && o[0] as string == Token)
      {
        Beat[0] = now;
        return true;
      }
      if (o is { Length: >= 2 } && o[1] is long[] { Length: > 0 } b && now - b[0] < 3000)
      {
        return false;
      }
      AppDomain.CurrentDomain.SetData(OwnerKey, new object[] { Token, Beat });
      Beat[0] = now;
    }
    _log?.LogInfo("Mods in multiplayer: the settings rows come from " + Token);
    return true;
  }

  static bool Accepted() => File.Exists(AcceptedPath);

  // MultiplayerRows.cs (not in Freehand): the rows in the game's settings.
  static partial void PatchRows(Harmony harmony, ManualLogSource log);
  static partial void RowsFrame();
  static partial void RowsRefresh();
  static partial void RowsDescribe(ref string text);

  /// <summary>Dev bridges: who adds the rows, the sections and their values, the rows of the last settings window.</summary>
  internal static string Describe()
  {
    var o = AppDomain.CurrentDomain.GetData(OwnerKey) as object[];
    var sections = Snapshot().Select(s => $"{Str(s, "id")} ({Str(s, "title")}, from {Str(s, "mod")}): setting {Ask(s, "get")}, active {Ask(s, "active")}"
      + (Note(s) != "" ? ", safe session" : ""));
    var rows = "no rows in this copy";
    RowsDescribe(ref rows);
    return $"rows from {(o is { Length: >= 1 } ? o[0] : "nobody")} (this copy {Token}); screen '{Screen()}'; pretend {Pretend}; "
      + $"warning accepted {Accepted()}; {rows}; sections: {string.Join("; ", sections)}";
  }
}
