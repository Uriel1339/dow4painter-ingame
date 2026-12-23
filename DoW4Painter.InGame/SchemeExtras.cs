using System.Text.Json;

namespace DoW4Painter.InGame;

/// <summary>
/// Settings of other mods kept per Army Painter scheme (Andreas and CowboyJohn of Imperial Red Beams, Dec 11: beam
/// settings saved with a scheme and travelling with its code, neither mod needing the other). A mod stores a short text
/// per scheme under its own id; the Painter keeps it in BepInEx/config/DoW4Painter/mod-extras.json, sends it to
/// dow4painter.com with each scheme code the player creates (extras kind "mods") and hands it to the scheme a redeemed
/// code makes. A mod can also ask for an on/off row in the Studio panel's Mods section, set for the scheme on show.
///
/// For other plugins: everything here is static and takes strings, so a soft dependency can call it by reflection
/// (Type.GetType("DoW4Painter.InGame.SchemeExtras, DoW4Painter.InGame")). See mod/docs/scheme-extras-api.md.
/// Call from the game's main thread.
/// </summary>
public static class SchemeExtras
{
  /// <summary>Bumped when a method changes or goes; new methods keep the number.</summary>
  public const int ApiVersion = 1;

  /// <summary>What a toggle row stores for "on" (absent = off).</summary>
  public const string On = "1";

  const int MaxMods = 16;
  const int MaxBytes = 4096;

  internal sealed class Toggle
  {
    public string Mod = "";
    public string Label = "";
  }

  internal static readonly List<Toggle> Toggles = new();

  internal sealed class ColourRow
  {
    public string Mod = "";
    public string Label = "";
    public string[] Colours = Array.Empty<string>();
  }

  internal static readonly List<ColourRow> ColourRows = new();

  static readonly string FilePath = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "mod-extras.json");
  static readonly Dictionary<string, List<Action<string>>> Listeners = new();

  // Scheme id -> mod id -> text.
  static Dictionary<string, Dictionary<string, string>>? _all;

  static Dictionary<string, Dictionary<string, string>> All
  {
    get
    {
      if (_all == null)
      {
        try
        {
          _all = File.Exists(FilePath) ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(File.ReadAllText(FilePath)) : null;
        }
        catch (Exception e)
        {
          Plugin.Logger.LogWarning("Scheme extras: couldn't read " + FilePath + ": " + e.Message);
        }
        _all ??= new();
        Prune();
      }
      return _all;
    }
  }

  /// <summary>The player's own scheme the Painter shows (its save id): null outside the Painter, for the game's schemes
  /// and for a new scheme not saved yet.</summary>
  public static string? Current
  {
    get
    {
      var p = Studio.Painter;
      var id = p == null ? null : p.InEditMode ? p._workingScheme?.Identifier : p.SelectedPreset?.SchemeData?.Identifier;
      return !string.IsNullOrEmpty(id) && p!.ArmyPainterSchemeService?.GetCustomScheme(id) != null ? id : null;
    }
  }

  /// <summary>A mod's text for a scheme, or null when it has none.</summary>
  public static string? Get(string mod, string scheme) =>
    scheme != null && All.TryGetValue(scheme, out var mods) && mod != null && mods.TryGetValue(mod, out var text) ? text : null;

  /// <summary>Every scheme with a text of this mod, and the text.</summary>
  internal static List<(string Scheme, string Text)> AllOf(string mod) =>
    All.Where(p => p.Value.ContainsKey(mod)).Select(p => (p.Key, p.Value[mod])).ToList();

  /// <summary>Whether a toggle row (or a mod using the same convention) is on for a scheme.</summary>
  public static bool IsOn(string mod, string scheme) => Get(mod, scheme) == On;

  /// <summary>
  /// Stores a mod's text for a scheme (null or "" removes it). False, with the reason in the log, for a mod id outside
  /// [A-Za-z0-9_.-]{1,64}, an empty scheme id, a text over 4096 bytes, or a 17th mod on one scheme.
  /// </summary>
  public static bool Set(string mod, string scheme, string? text)
  {
    if (!Valid(mod, scheme, text, out var why))
    {
      Plugin.Logger.LogWarning($"Scheme extras: {mod} not stored for {scheme}: {why}");
      return false;
    }
    if (string.IsNullOrEmpty(text))
    {
      if (!All.TryGetValue(scheme, out var had) || !had.Remove(mod))
      {
        return true;
      }
      if (had.Count == 0)
      {
        All.Remove(scheme);
      }
    }
    else
    {
      if (!All.TryGetValue(scheme, out var mods))
      {
        All[scheme] = mods = new();
      }
      if (mods.TryGetValue(mod, out var old) && old == text)
      {
        return true;
      }
      if (!mods.ContainsKey(mod) && mods.Count >= MaxMods)
      {
        Plugin.Logger.LogWarning($"Scheme extras: {mod} not stored for {scheme}: {MaxMods} mods already");
        return false;
      }
      mods[mod] = text;
    }
    Write();
    Tell(mod, scheme);
    return true;
  }

  /// <summary>An on/off row in the Studio panel's Mods section for the scheme on show (stores On, or removes the text).</summary>
  public static void AddToggle(string mod, string label)
  {
    if (!Valid(mod, "x", null, out var why) || string.IsNullOrWhiteSpace(label))
    {
      Plugin.Logger.LogWarning($"Scheme extras: toggle of {mod} not added: {(string.IsNullOrWhiteSpace(label) ? "no label" : why)}");
      return;
    }
    Toggles.RemoveAll(t => t.Mod == mod);
    Toggles.Add(new Toggle { Mod = mod, Label = label.Length > 40 ? label[..40] : label });
    Plugin.Logger.LogInfo($"Scheme extras: toggle \"{label}\" for {mod}");
  }

  /// <summary>
  /// A colour row in the Studio panel's Mods section for the scheme on show (Dec 19, for DoW4 Beam Colours; Andreas:
  /// "purple beam necrons vs. red beam necrons"): "Stock" (removes the text) and a swatch per colour given ("#RRGGBB",
  /// up to 12); a click stores that colour as the mod's text for the scheme. Same API version: a new method.
  /// </summary>
  public static void AddColours(string mod, string label, string[] colours)
  {
    var ok = colours?.Where(c => c != null && System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9A-Fa-f]{6}$")).Take(12).ToArray() ?? Array.Empty<string>();
    if (!Valid(mod, "x", null, out var why) || string.IsNullOrWhiteSpace(label) || ok.Length == 0)
    {
      Plugin.Logger.LogWarning($"Scheme extras: colour row of {mod} not added: {(string.IsNullOrWhiteSpace(label) ? "no label" : ok.Length == 0 ? "no #RRGGBB colours" : why)}");
      return;
    }
    ColourRows.RemoveAll(t => t.Mod == mod);
    ColourRows.Add(new ColourRow { Mod = mod, Label = label.Length > 40 ? label[..40] : label, Colours = ok });
    Plugin.Logger.LogInfo($"Scheme extras: colour row \"{label}\" for {mod} ({ok.Length} colours)");
  }

  /// <summary>A colour row's click: the colour (null: stock) for the scheme on show.</summary>
  internal static void Pick(string mod, string? colour)
  {
    if (Current is { } scheme)
    {
      Set(mod, scheme, colour);
    }
    else
    {
      StudioPanel.Say("Mod settings go with your own saved schemes: pick one, or save this one first");
    }
  }

  static readonly Dictionary<string, List<Action<string, string>>> EditListeners = new();

  /// <summary>
  /// Calls back when the Painter's Edit scheme opens or ends, with the phase and the scheme id: "open" (an edit of the
  /// scheme starts), "save" (it was saved) or "discard" (it ended without a save: Discard Changes, or the Painter left).
  /// On "discard" the Painter has already put every mod's text for that scheme back as it was at "open" (and told
  /// OnChanged listeners); a mod that keeps more of its own uses this to put that back too.
  /// </summary>
  public static void OnEdit(string mod, Action<string, string> changed)
  {
    if (mod == null || changed == null)
    {
      return;
    }
    if (!EditListeners.TryGetValue(mod, out var list))
    {
      EditListeners[mod] = list = new();
    }
    list.Add(changed);
  }

  internal static void FireEdit(string phase, string scheme)
  {
    foreach (var (mod, list) in EditListeners.ToList())
    {
      foreach (var changed in list.ToList())
      {
        try
        {
          changed(phase, scheme);
        }
        catch (Exception e)
        {
          Plugin.Logger.LogWarning($"Scheme extras: {mod}'s edit handler ({phase}): {e.Message}");
        }
      }
    }
  }

  /// <summary>Every mod's text for a scheme, as a copy (null when there is none): kept when an edit opens.</summary>
  internal static Dictionary<string, string>? TextsOf(string scheme) =>
    All.TryGetValue(scheme, out var mods) && mods.Count > 0 ? new Dictionary<string, string>(mods) : null;

  /// <summary>A scheme's texts as they were (a discarded edit): written, and each mod whose text changed is told.
  /// Returns the mods put back.</summary>
  internal static List<string> PutBack(string scheme, Dictionary<string, string>? kept)
  {
    All.TryGetValue(scheme, out var now);
    var changed = new List<string>();
    foreach (var mod in (now?.Keys ?? Enumerable.Empty<string>()).Concat(kept?.Keys ?? Enumerable.Empty<string>()).Distinct().ToList())
    {
      string? a = null, b = null;
      now?.TryGetValue(mod, out a);
      kept?.TryGetValue(mod, out b);
      if (a != b)
      {
        changed.Add(mod);
      }
    }
    if (changed.Count == 0)
    {
      return changed;
    }
    if (kept == null || kept.Count == 0)
    {
      All.Remove(scheme);
    }
    else
    {
      All[scheme] = new Dictionary<string, string>(kept);
    }
    Write();
    foreach (var mod in changed)
    {
      Tell(mod, scheme);
    }
    return changed;
  }

  /// <summary>Calls back with the scheme id whenever a mod's text for a scheme changes: Set, a toggle click, a redeemed code, a copy.</summary>
  public static void OnChanged(string mod, Action<string> changed)
  {
    if (mod == null || changed == null)
    {
      return;
    }
    if (!Listeners.TryGetValue(mod, out var list))
    {
      Listeners[mod] = list = new();
    }
    list.Add(changed);
  }

  // --- Battles: which scheme each army uses (API 1, Dec 11; for Imperial Red Beams and any mod that acts in battle) ---

  internal sealed class Army
  {
    public string Slot = "";
    public string Faction = "";
    public bool Ai;
    public string Scheme = "";
  }

  static readonly List<Army> Armies = new();

  static List<Army> ReadArmies()
  {
    BattleHook.Read(false);
    return Armies;
  }
  static readonly List<Action> BattleListeners = new();
  static Assets.Code.ArmyPainter.ArmyPainterSchemeService? _service;

  /// <summary>
  /// The scheme id of the army in a battle slot (pass the slot's BattleSlotId, e.g. a unit's
  /// KingArt.BattleLib.Actors.EntityInfoActor.BattleSlotId, or its ToString()); null when unknown. Valid from the
  /// battle's setup until the next one.
  /// </summary>
  public static string? SchemeOfSlot(object battleSlotId)
  {
    var key = battleSlotId switch
    {
      null => "",
      int n => n.ToString(),
      string t => t,
      _ => int.TryParse(battleSlotId.ToString(), out var n2) ? n2.ToString() : Convert.ToInt32(battleSlotId).ToString(),
    };
    if (Armies.Count == 0)
    {
      BattleHook.Read(false);
    }
    return Armies.FirstOrDefault(a => a.Slot == key)?.Scheme is { Length: > 0 } s ? s : null;
  }

  /// <summary>The armies of the battle being set up or played, one line each: "slot|faction|ai or player|scheme id".</summary>
  public static string[] BattleArmies() => (Armies.Count == 0 ? ReadArmies() : Armies).Select(a => $"{a.Slot}|{a.Faction}|{(a.Ai ? "ai" : "player")}|{a.Scheme}").ToArray();

  /// <summary>Calls back (main thread) once a battle's armies and their schemes are known, before the battle loads.</summary>
  public static void OnBattle(Action ready)
  {
    if (ready != null)
    {
      BattleListeners.Add(ready);
    }
  }

  /// <summary>The game's scheme service (also in battles, where the Painter isn't open).</summary>
  static Assets.Code.ArmyPainter.ArmyPainterSchemeService? Service
  {
    get
    {
      try
      {
        return Assets.Code.ArmyPainter.IArmyPainterSchemeService.Instance?.TryCast<Assets.Code.ArmyPainter.ArmyPainterSchemeService>()
          ?? Studio.Painter?.ArmyPainterSchemeService;
      }
      catch (Exception)
      {
        return Studio.Painter?.ArmyPainterSchemeService;
      }
    }
  }

  /// <summary>
  /// Battle armies from the loading manager's current battle setup. LoadingManager.SetupBattleSlots doesn't run for a
  /// skirmish (Freehand's finding, Dec 9), so the manager is captured from the main menu and the battle's lighting load,
  /// which happens while a battle loads; single-player battles only. The player is the game's default player slot (the
  /// slots' AIType isn't reliable there); a slot without a chosen scheme plays its army's active scheme (the player) or
  /// the game's default (AI, reported as "").
  /// </summary>
  [HarmonyLib.HarmonyPatch]
  internal static class BattleHook
  {
    static KingArt.Application.LoadingManager? _lm;

    /// <summary>The game's loading manager (from the main menu on), or null before it.</summary>
    internal static KingArt.Application.LoadingManager? Manager => _lm != null && !_lm.WasCollected ? _lm : null;

    /// <summary>The battle being loaded or played (single-player or not), or null.</summary>
    internal static KingArt.BattleLib.Config.BattleSetup? CurrentSetup => _lm != null && !_lm.WasCollected ? _lm._currentBattleSetup : null;

    /// <summary>A battle is loading or running (the last battle's setup, still held in the main menu, isn't).</summary>
    internal static bool InBattle => CurrentSetup is { } s && s.Pointer != _stale;

    /// <summary>A multiplayer battle is loading or running (the last battle's setup, still held in the main menu, isn't).</summary>
    internal static bool Multiplayer =>
      CurrentSetup is { } s && s.Pointer != _stale && (s.ScenarioModes & KingArt.BattleLib.Config.ScenarioModes.Multiplayer) != 0;

    /// <summary>The Painter's battle features stay stock now (their guards): a multiplayer battle, by its setup or the
    /// battle's own flag (with the dev bridge's "pretend": any battle), unless [Multiplayer] Painter is on
    /// (MultiplayerSwitch, the shared Mods in multiplayer menu). Only this PC's picture changes with it.</summary>
    internal static bool Stock =>
      (Multiplayer || KingArt.BattleLib.Battle.Instance != null && KingArt.BattleLib.Battle.IsMultiplayerGame || InBattle && DoW4.Shared.MultiplayerMenu.Pretend)
      && !MultiplayerSwitch.Painter;
    static IntPtr _announced;
    // The setup still held when the main menu loads is the last battle's: not a battle being played.
    static IntPtr _stale;

    [HarmonyLib.HarmonyPrefix, HarmonyLib.HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.StartGameMainMenu))]
    static void MainMenu(KingArt.Application.LoadingManager __instance)
    {
      _lm = __instance;
      Armies.Clear();
      _announced = IntPtr.Zero;
      _stale = __instance._currentBattleSetup?.Pointer ?? IntPtr.Zero;
    }

    // Scarab paint (Units.ScarabBattle) is set up as a scenario starts, before its units look up their schemes (the
    // battle's first lookups come before LoadLighting): single-player battles get it, multiplayer ones only with
    // [Multiplayer] Painter on (the dev "pretend" makes a single-player one count as multiplayer), replays never.
    [HarmonyLib.HarmonyPrefix, HarmonyLib.HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.StartSinglePlayerScenarioInternal))]
    static void Singleplayer() => Scarabs(DoW4.Shared.MultiplayerMenu.Pretend && !MultiplayerSwitch.Painter);

    [HarmonyLib.HarmonyPrefix, HarmonyLib.HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.StartMultiplayerScenarioInternal))]
    static void MultiplayerStart() => Scarabs(!MultiplayerSwitch.Painter);

    [HarmonyLib.HarmonyPrefix, HarmonyLib.HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.LoadServerReplay))]
    static void Replay() => Scarabs(true);

    static void Scarabs(bool multiplayer)
    {
      try
      {
        Plugin.Logger.LogInfo("Units: scarabs: " + Units.ScarabBattle(multiplayer));
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Units: scarabs: " + e.Message);
      }
    }

    [HarmonyLib.HarmonyPrefix, HarmonyLib.HarmonyPatch(typeof(KingArt.Application.LoadingManager), nameof(KingArt.Application.LoadingManager.LoadLighting))]
    static void Lighting(KingArt.Application.LoadingManager __instance)
    {
      _lm = __instance;
      Read(true);
    }

    /// <summary>The current battle's armies into Armies; the OnBattle callbacks run once per battle setup.</summary>
    internal static void Read(bool announce)
    {
      try
      {
        var setup = _lm != null && !_lm.WasCollected ? _lm._currentBattleSetup : null;
        if (setup == null || setup.Pointer == _stale)
        {
          return;
        }
        var modes = setup.ScenarioModes;
        // Multiplayer (or the dev "pretend"): the armies only with [Multiplayer] Painter on. Other battles that aren't
        // single player (replays): never.
        var online = (modes & KingArt.BattleLib.Config.ScenarioModes.Multiplayer) != 0;
        if ((online || DoW4.Shared.MultiplayerMenu.Pretend) && !MultiplayerSwitch.Painter
          || !online && (modes & KingArt.BattleLib.Config.ScenarioModes.Singleplayer) == 0)
        {
          return;
        }
        var player = (int)KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID;
        var svc = Service;
        // Random schemes for AI armies (ArmyColours) are picked before the armies are told.
        if (svc != null)
        {
          ArmyColours.AssignRandom(svc, setup);
        }
        var campaign = ArmyColours.Story(setup);
        Armies.Clear();
        var slots = setup.Slots;
        for (var i = 0; slots != null && i < slots.Count; i++)
        {
          var sl = slots[i];
          if (sl == null)
          {
            continue;
          }
          // Map objects (Neutral, Destructibles) aren't armies.
          if ((int)sl.BattleSlotId <= 0)
          {
            continue;
          }
          var isPlayer = (int)sl.BattleSlotId == player;
          var scheme = sl.SetSchemeIdentifier ?? "";
          // Campaign battles: your scheme where Armies in your colours puts one, else the mission's.
          if (campaign && svc != null)
          {
            scheme = ArmyColours.CampaignScheme(svc, setup, (int)sl.BattleSlotId, sl.ChosenFaction)?.Identifier ?? scheme;
          }
          // (Online the default player slot needn't be this PC's player: no guess there.)
          else if (scheme == "" && isPlayer && !online && svc != null)
          {
            try
            {
              scheme = svc.GetScheme(sl.ChosenFaction)?.Identifier ?? "";
            }
            catch (Exception)
            {
            }
          }
          Armies.Add(new Army { Slot = ((int)sl.BattleSlotId).ToString(), Faction = sl.ChosenFaction.ToString(), Ai = !isPlayer, Scheme = scheme });
        }
        if (!announce || setup.Pointer == _announced)
        {
          return;
        }
        _announced = setup.Pointer;
        Plugin.Logger.LogInfo($"Scheme extras: battle armies ({modes}) " + string.Join("; ", BattleArmies()));
        foreach (var ready in BattleListeners.ToList())
        {
          try
          {
            ready();
          }
          catch (Exception e)
          {
            Plugin.Logger.LogWarning("Scheme extras: battle handler: " + e.Message);
          }
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Scheme extras: battle armies: " + e.Message);
      }
    }
  }

  /// <summary>The mods' texts of a scheme as a JSON object (mod -> text) for the site; null when there are none.</summary>
  internal static string? Export(string scheme)
  {
    var mods = All.TryGetValue(scheme, out var kept) ? new Dictionary<string, string>(kept) : new Dictionary<string, string>();
    // Squad looks name this PC's scheme ids: they travel as the extras kind "squad" (SquadLooks.Export) instead.
    mods.Remove(SquadLooks.Mod);
    if (MarkVII(scheme) is { } helmets)
    {
      mods[MarkVIIKey] = helmets;
    }
    return mods.Count > 0 ? JsonSerializer.Serialize(mods) : null;
  }

  /// <summary>Rem-Forge Mark VII on a scheme, under this id in the site's "mods" block.</summary>
  internal const string MarkVIIKey = "dow4painter.compat.markvii";

  /// <summary>Rem-Forge Mark VII's helmets on a scheme (until that mod stores its own setting with the site): read from
  /// its selection files, never written. {"v":1,"off":[models left out]}, or null when the mod isn't loaded or the
  /// scheme doesn't use it.</summary>
  internal static string? MarkVII(string scheme)
  {
    try
    {
      if (!BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins.ContainsKey("remforge.dow4.markvii"))
      {
        return null;
      }
      var dir = Path.Combine(BepInEx.Paths.ConfigPath, "RemForge");
      var on = Path.Combine(dir, "MarkVII.json");
      if (!File.Exists(on) || new FileInfo(on).Length > 1 << 20
        || JsonSerializer.Deserialize<string[]>(File.ReadAllText(on)) is not { } schemes || !schemes.Contains(scheme))
      {
        return null;
      }
      var off = Array.Empty<string>();
      var models = Path.Combine(dir, "MarkVII.models.json");
      if (File.Exists(models) && new FileInfo(models).Length <= 1 << 20
        && JsonSerializer.Deserialize<Dictionary<string, string[]>>(File.ReadAllText(models)) is { } filters
        && filters.TryGetValue(scheme, out var left))
      {
        off = left;
      }
      return JsonSerializer.Serialize(new { v = 1, off });
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Scheme extras: Rem-Forge Mark VII selection: " + e.Message);
      return null;
    }
  }

  /// <summary>The site's texts for a redeemed code, kept for its new scheme. Returns the mods stored.</summary>
  internal static int Import(string scheme, JsonElement data)
  {
    if (data.ValueKind != JsonValueKind.Object || string.IsNullOrEmpty(scheme))
    {
      return 0;
    }
    var got = new List<string>();
    foreach (var p in data.EnumerateObject())
    {
      // Another PC's look ids mean nothing here (the "squad" kind brings the looks themselves).
      if (p.Name == SquadLooks.Mod)
      {
        continue;
      }
      if (p.Value.ValueKind == JsonValueKind.String && Set(p.Name, scheme, p.Value.GetString()))
      {
        got.Add(p.Name);
      }
    }
    if (got.Count > 0)
    {
      Plugin.Logger.LogInfo($"Scheme extras: {string.Join(", ", got)} from the site for {scheme}");
    }
    return got.Count;
  }

  /// <summary>Every mod's text of one scheme onto another (a scheme copy).</summary>
  internal static void Copy(string from, string to)
  {
    if (All.TryGetValue(from, out var mods))
    {
      foreach (var (mod, text) in mods.ToList())
      {
        Set(mod, to, text);
      }
    }
  }

  /// <summary>A toggle row clicked: flips it for the scheme on show.</summary>
  internal static void Flip(string mod)
  {
    if (Current is { } scheme)
    {
      Set(mod, scheme, IsOn(mod, scheme) ? null : On);
    }
    else
    {
      StudioPanel.Say("Mod settings go with your own saved schemes: pick one, or save this one first");
    }
  }

  static bool Valid(string mod, string scheme, string? text, out string why)
  {
    why = mod == null || !System.Text.RegularExpressions.Regex.IsMatch(mod, "^[A-Za-z0-9_.-]{1,64}$") ? "mod id must match [A-Za-z0-9_.-]{1,64}"
      : string.IsNullOrEmpty(scheme) ? "no scheme id"
      : text != null && System.Text.Encoding.UTF8.GetByteCount(text) > MaxBytes ? $"text over {MaxBytes} bytes"
      : "";
    return why == "";
  }

  static void Tell(string mod, string scheme)
  {
    if (!Listeners.TryGetValue(mod, out var list))
    {
      return;
    }
    foreach (var changed in list.ToList())
    {
      try
      {
        changed(scheme);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning($"Scheme extras: {mod}'s change handler: {e.Message}");
      }
    }
  }

  /// <summary>Texts of schemes whose save file is gone (deleted in the game) are dropped.</summary>
  static void Prune()
  {
    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DawnOfWar4", "Schemes");
    if (!Directory.Exists(dir))
    {
      return;
    }
    var gone = _all!.Keys.Where(id => !File.Exists(Path.Combine(dir, id + ".scheme"))).ToList();
    foreach (var id in gone)
    {
      _all.Remove(id);
    }
    if (gone.Count > 0)
    {
      Write();
      Plugin.Logger.LogInfo($"Scheme extras: dropped the texts of {gone.Count} deleted scheme(s)");
    }
  }

  static void Write()
  {
    try
    {
      Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
      File.WriteAllText(FilePath, JsonSerializer.Serialize(_all));
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Scheme extras: couldn't write " + FilePath + ": " + e.Message);
    }
  }
}
