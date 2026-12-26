using System.IO.Compression;
using System.Text.Json;
using BepInEx.Unity.IL2CPP.Utils;
using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Serialization;
using Assets.Code.Entities;
using HarmonyLib;
using KingArt.BattleLib.Factions;
using KingArt.Dow.Pool;

namespace DoW4Painter.InGame;

/// <summary>
/// Squad looks (Andreas, Dec 21: "what if you could paint a whole squad of intercessors or ork boyz individually?";
/// research dev_docs/research/2026-12-21_squad-variants.md). A look is a full scheme of the same army, made from the
/// base scheme with the Copy box and edited in the game's Painter like any scheme. The base scheme's mod text
/// (SchemeExtras, mod id dow4painter.squads) lists its looks per unit type:
/// {"v":1,"units":{"spm_intercessor":{"order":"fixed","looks":["&lt;scheme id&gt;",...]}}}. The base itself is look 1.
/// Andreas's rules (Dec 21): looks per unit type; In order or Random is the scheme creator's switch per unit type (In
/// order by default); the sergeant is in the rotation like any member; one code carries every look ("army" code, the
/// site's extras kind "squad"). Dec 25 (a player: "Can we also force for the sergeant to always have different shoulders?";
/// Andreas: the same picker as the Armoury's "Apply clicks to"): each look can be for the whole unit (default), its
/// troopers or its sergeants (Unit.Roles). A model whose role has looks of its own takes only those; otherwise the
/// whole-unit looks (the base when none is left).
/// In battle each model of a unit type with looks gets one look when it spawns (ModelInstance.RefreshID) and keeps it:
/// the game calls RefreshID again on living models, and every later call gets the same pick. In order: a new model takes
/// the look its squad's living members have least of (a reinforcement refills the lost one); each new squad starts one
/// look further on, so single-model units take turns. Random: a hash of the battle and the model, stable for its life.
/// Single-player only; multiplayer and replays stay stock.
/// For DoW4 Painter Freehand (by reflection): BasesOf(look id) lists the base schemes a look belongs to.
/// </summary>
[HarmonyPatch]
public static class SquadLooks
{
  internal const string Mod = "dow4painter.squads";
  internal const int MaxLooks = 8;

  internal sealed class Unit
  {
    public string Order { get; set; } = "fixed";
    public List<string> Looks { get; set; } = new();
    /// <summary>Dec 25: per scheme id (the base or a look) "troopers" or "sergeants"; missing = the whole unit. Older
    /// versions of the mod ignore it (every look for everyone).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Roles { get; set; }
  }

  internal const string Troopers = "troopers", Sergeants = "sergeants";

  /// <summary>A sergeant's model (its identifier, "spm_infiltratsgt_boltcarbine"), as the Armoury tells them.</summary>
  static readonly System.Text.RegularExpressions.Regex SergeantName = new("sgt(_|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

  internal static bool IsSergeant(string identifier) => SergeantName.IsMatch(identifier ?? "");

  static string RoleOf(Unit? u, string id) => u?.Roles != null && u.Roles.TryGetValue(id, out var r) && (r == Troopers || r == Sergeants) ? r : "";

  /// <summary>The looks (indexes into keys or ids) a model of this role may take: its role's own looks if it has any,
  /// else the whole-unit looks, else the base alone.</summary>
  static int[] Pool(string[] roles, bool sergeant)
  {
    var mine = sergeant ? Sergeants : Troopers;
    var own = Enumerable.Range(0, roles.Length).Where(i => roles[i] == mine).ToArray();
    if (own.Length > 0)
    {
      return own;
    }
    var all = Enumerable.Range(0, roles.Length).Where(i => roles[i] == "").ToArray();
    return all.Length > 0 ? all : new[] { 0 };
  }

  internal sealed class Record
  {
    public int V { get; set; } = 1;
    /// <summary>A look-only scheme (made by + New look, or a look from an army code): kept out of the Painter's scheme
    /// list (Andreas, Dec 22: his list filled up with "(Intercessor 4)" copies); Look schemes lists them.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Look { get; set; }
    public Dictionary<string, Unit> Units { get; set; } = new();
  }

  static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

  /// <summary>A base scheme's looks (null when it has none or the text can't be read).</summary>
  internal static Record? Read(string? scheme)
  {
    if (string.IsNullOrEmpty(scheme) || SchemeExtras.Get(Mod, scheme) is not { } text)
    {
      return null;
    }
    try
    {
      var r = JsonSerializer.Deserialize<Record>(text, Json);
      if (r?.Units == null)
      {
        return null;
      }
      foreach (var u in r.Units.Values)
      {
        u.Looks ??= new();
        u.Order = u.Order == "random" ? "random" : "fixed";
      }
      return r;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo($"Squad looks: {scheme}'s list unreadable: {e.Message}");
      return null;
    }
  }

  /// <summary>Stores a base scheme's looks (units without looks are dropped; nothing left, and no look-only flag, removes
  /// the text).</summary>
  internal static bool Write(string scheme, Record r)
  {
    foreach (var k in r.Units.Where(p => p.Value.Looks.Count == 0).Select(p => p.Key).ToList())
    {
      r.Units.Remove(k);
    }
    return SchemeExtras.Set(Mod, scheme, r.Units.Count == 0 && !r.Look ? null : JsonSerializer.Serialize(r, Json));
  }

  // Look id -> base scheme ids listing it, and the look-only schemes; rebuilt after any change to a squads text.
  static Dictionary<string, List<string>>? _bases;
  static HashSet<string>? _lookOnly;
  static bool _listening;

  static void Index()
  {
    if (!_listening)
    {
      _listening = true;
      SchemeExtras.OnChanged(Mod, _ =>
      {
        _bases = null;
        _lookOnly = null;
      });
    }
    if (_bases != null && _lookOnly != null)
    {
      return;
    }
    var bases = new Dictionary<string, List<string>>();
    var only = new HashSet<string>();
    foreach (var (scheme, _) in SchemeExtras.AllOf(Mod))
    {
      var r = Read(scheme);
      if (r?.Look == true)
      {
        only.Add(scheme);
      }
      foreach (var u in r?.Units.Values ?? Enumerable.Empty<Unit>())
      {
        foreach (var id in u.Looks)
        {
          if (!bases.TryGetValue(id, out var list))
          {
            bases[id] = list = new();
          }
          if (!list.Contains(scheme))
          {
            list.Add(scheme);
          }
        }
      }
    }
    _bases = bases;
    _lookOnly = only;
  }

  /// <summary>The base schemes a look belongs to (empty when the scheme is no look). Public for DoW4 Painter Freehand,
  /// which reads it by reflection to paint a look of the player's scheme in battle.</summary>
  public static string[] BasesOf(string look)
  {
    if (string.IsNullOrEmpty(look))
    {
      return Array.Empty<string>();
    }
    Index();
    return _bases!.TryGetValue(look, out var found) ? found.ToArray() : Array.Empty<string>();
  }

  /// <summary>A look-only scheme (+ New look, or from an army code): its tile stays out of your scheme list.</summary>
  internal static bool IsLookOnly(string? id)
  {
    if (string.IsNullOrEmpty(id))
    {
      return false;
    }
    Index();
    return _lookOnly!.Contains(id);
  }

  // The top bar's scheme arrows (< >) skip look-only schemes: their tiles are folded out of the list, so the arrows
  // shouldn't land on them either (Andreas, Dec 22).
  static bool _skipping;

  [HarmonyPostfix, HarmonyPatch(typeof(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterViewModel), nameof(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterViewModel.NextScheme))]
  static void NextSkipsLooks(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterViewModel __instance) => SkipLooks(__instance, true);

  [HarmonyPostfix, HarmonyPatch(typeof(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterViewModel), nameof(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterViewModel.PreviousScheme))]
  static void PreviousSkipsLooks(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterViewModel __instance) => SkipLooks(__instance, false);

  static void SkipLooks(Assets.Code.UI.com.kingart.dow.ui.ViewModels.ArmyPainterViewModel vm, bool next)
  {
    if (_skipping)
    {
      return;
    }
    _skipping = true;
    try
    {
      string? Shown() => vm.SelectedPreset?._schemeData?.Identifier;
      var start = Shown();
      for (var i = 0; i < 64 && IsLookOnly(Shown()); i++)
      {
        if (next)
        {
          vm.NextScheme();
        }
        else
        {
          vm.PreviousScheme();
        }
        if (Shown() == start)
        {
          break;
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Squad looks: skipping look schemes: " + e.Message);
    }
    finally
    {
      _skipping = false;
    }
  }

  /// <summary>Sets or clears a scheme's look-only flag (its own looks, if any, stay).</summary>
  static void MarkLook(string id, bool on)
  {
    var r = Read(id) ?? new Record();
    r.Look = on;
    Write(id, r);
  }

  // --- Battles ---

  sealed class Plan
  {
    public FactionSchemeID[] Keys = Array.Empty<FactionSchemeID>();
    /// <summary>Per key: "" (whole unit), "troopers" or "sergeants".</summary>
    public string[] Roles = Array.Empty<string>();
    public bool Random;
    public string Base = "";
  }

  static IntPtr _setup;
  static uint _seed;
  // Model entity -> (the key it came with, its look's index, the look's key).
  static readonly Dictionary<int, (int Came, int Index, FactionSchemeID Key)> Picks = new();
  // ModelInstance -> its entity (RefreshID(FactionSchemeID) carries none).
  static readonly Dictionary<IntPtr, int> EntityOf = new();
  static readonly Dictionary<int, ModelInstance> Instances = new();
  static readonly Dictionary<(int, string), Plan?> Plans = new();
  // Squad entity -> where its order starts, and the models picked in it.
  static readonly Dictionary<int, int> SquadStart = new();
  static readonly Dictionary<int, List<int>> SquadModels = new();
  // (base key, unit type) -> new squads (or models without a squad) so far.
  static readonly Dictionary<(int, string), int> Counter = new();
  static int _logged;

  static ArmyPainterSchemeService? Svc() => IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();

  /// <summary>A single-player battle (or a multiplayer one with [Multiplayer] Painter on) is loading or running; the
  /// battle's state is reset when a new one starts.</summary>
  static bool InBattle()
  {
    var setup = SchemeExtras.BattleHook.CurrentSetup;
    if (setup == null || !SchemeExtras.BattleHook.InBattle || SchemeExtras.BattleHook.Stock)
    {
      return false;
    }
    if (setup.Pointer != _setup)
    {
      _setup = setup.Pointer;
      _seed = (uint)Environment.TickCount;
      Picks.Clear();
      EntityOf.Clear();
      Instances.Clear();
      Plans.Clear();
      SquadStart.Clear();
      SquadModels.Clear();
      Counter.Clear();
      _logged = 0;
    }
    return true;
  }

  /// <summary>Every model as it gets its entity and scheme: after Armies in your colours' swap (Priority.Low).</summary>
  [HarmonyPrefix, HarmonyPriority(Priority.Low), HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.RefreshID), new[] { typeof(int), typeof(FactionSchemeID), typeof(string) })]
  static void Refresh(ModelInstance __instance, int entityId, ref FactionSchemeID schemeID, string identifier)
  {
    if (!Plugin.Cfg.SquadLooks.Value || entityId <= 0)
    {
      return;
    }
    using var perf = Perf.Measure(Perf.SquadKey);
    try
    {
      if (!InBattle())
      {
        return;
      }
      EntityOf[__instance.Pointer] = entityId;
      Instances[entityId] = __instance;
      schemeID = Pick(entityId, schemeID, Archetype(__instance), identifier);
    }
    catch (Exception e)
    {
      Warn(e);
    }
  }

  /// <summary>A living model's key set again without its entity: the pick it already has.</summary>
  [HarmonyPrefix, HarmonyPriority(Priority.Low), HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.RefreshID), new[] { typeof(FactionSchemeID) })]
  static void RefreshScheme(ModelInstance __instance, ref FactionSchemeID schemeID)
  {
    if (!Plugin.Cfg.SquadLooks.Value || Picks.Count == 0)
    {
      return;
    }
    using var perf = Perf.Measure(Perf.SquadKey);
    try
    {
      if (InBattle() && EntityOf.TryGetValue(__instance.Pointer, out var e) && Picks.TryGetValue(e, out var p) && (int)schemeID == p.Came)
      {
        schemeID = p.Key;
      }
    }
    catch (Exception ex)
    {
      Warn(ex);
    }
  }

  static int _warned;

  static void Warn(Exception e) => Plugin.Logger.LogWarning("Squad looks: " + (_warned++ == 0 ? e.ToString() : e.Message));

  static string Archetype(ModelInstance m)
  {
    try
    {
      if (m.Descriptor.ArchetypeIdentifier is { Length: > 0 } a)
      {
        return a;
      }
    }
    catch (Exception)
    {
    }
    return m.SchemeID.Archetype ?? "";
  }

  static FactionSchemeID Pick(int entity, FactionSchemeID key, string arch, string identifier)
  {
    var came = (int)key;
    var known = Picks.TryGetValue(entity, out var had);
    if (known && (came == had.Came || came == (int)had.Key))
    {
      return had.Key;
    }
    if (arch == "" || PlanFor(key, arch) is not { } plan)
    {
      return key;
    }
    var n = plan.Keys.Length;
    var pool = Pool(plan.Roles, IsSergeant(identifier));
    int index;
    int? squad = null;
    if (plan.Random)
    {
      index = pool[(int)(Mix(_seed ^ (uint)entity) % (uint)pool.Length)];
    }
    else
    {
      squad = SquadOf(entity);
      index = squad is { } u ? InOrder(entity, u, came, arch, n, pool) : pool[Next(came, arch) % pool.Length];
    }
    var look = plan.Keys[index];
    Picks[entity] = (came, index, look);
    if (squad is { } sq && !known)
    {
      if (!SquadModels.TryGetValue(sq, out var list))
      {
        SquadModels[sq] = list = new();
      }
      list.Add(entity);
    }
    if (_logged++ < 120)
    {
      Plugin.Logger.LogInfo($"Squad looks: model {entity} '{identifier}' ({arch}) squad {(squad?.ToString() ?? (plan.Random ? "-" : "not known"))}: look {index + 1} of {n} (key {came} -> {(int)look})");
    }
    return look;
  }

  static int Next(int came, string arch)
  {
    Counter.TryGetValue((came, arch), out var c);
    Counter[(came, arch)] = c + 1;
    return c;
  }

  /// <summary>The look of the pool (the model's role's) the squad's living members have least of, counting from the
  /// squad's start on a tie.</summary>
  static int InOrder(int entity, int squad, int came, string arch, int n, int[] pool)
  {
    if (!SquadStart.TryGetValue(squad, out var start))
    {
      SquadStart[squad] = start = Next(came, arch) % n;
    }
    var counts = new int[n];
    var living = Living(squad);
    if (SquadModels.TryGetValue(squad, out var mine))
    {
      foreach (var m in mine)
      {
        if (m != entity && (living == null || living.Contains(m)) && Picks.TryGetValue(m, out var p) && p.Index < n)
        {
          counts[p.Index]++;
        }
      }
    }
    var first = start % pool.Length;
    var best = pool[first];
    for (var k = 0; k < pool.Length; k++)
    {
      var i = pool[(first + k) % pool.Length];
      if (counts[i] < counts[best])
      {
        best = i;
      }
    }
    return best;
  }

  static KingArt.BattleLib.Actors.UnitSystemActor? Units()
  {
    try
    {
      return VisualPuppetResolverService.Instance?.EntityService?._game?.BattleView?.UnitSystemActor;
    }
    catch (Exception)
    {
      return null;
    }
  }

  static int? SquadOf(int model)
  {
    try
    {
      return Units() is { } us && us.TryGetUnitEntityId(model, out var u) && u > 0 ? u : null;
    }
    catch (Exception)
    {
      return null;
    }
  }

  /// <summary>The squad's members as the game lists them now; null when it lists none yet (a squad still spawning).</summary>
  static HashSet<int>? Living(int squad)
  {
    try
    {
      if (Units() is { } us && us.IsUnit(squad, out var uid) && us.GetUnitActor(uid)?.MemberIds is { Count: > 0 } ids)
      {
        var set = new HashSet<int>();
        for (var i = 0; i < ids.Count; i++)
        {
          set.Add(ids[i]);
        }
        return set;
      }
    }
    catch (Exception)
    {
    }
    return null;
  }

  static uint Mix(uint x)
  {
    x ^= x >> 16;
    x *= 0x7feb352d;
    x ^= x >> 15;
    x *= 0x846ca68b;
    x ^= x >> 16;
    return x;
  }

  /// <summary>The looks of a unit type for a model's key (cached per battle): null when its scheme has none.</summary>
  static Plan? PlanFor(FactionSchemeID key, string arch)
  {
    var k = ((int)key, arch);
    if (Plans.TryGetValue(k, out var cached))
    {
      return cached;
    }
    Plan? plan = null;
    var svc = Svc();
    if (svc != null && svc.TryGetScheme(new ModelSchemeID(key, ""), out var d) && d?.Identifier is { Length: > 0 } id
      && Read(id) is { } r && r.Units.TryGetValue(arch, out var unit))
    {
      var keys = new List<FactionSchemeID> { key };
      var roles = new List<string> { RoleOf(unit, id) };
      foreach (var look in unit.Looks)
      {
        var fs = svc.GetSchemeIdentifier(look);
        if (fs.Index >= 0 && svc.GetCustomScheme(look) != null)
        {
          keys.Add(fs);
          roles.Add(RoleOf(unit, look));
        }
        else
        {
          Plugin.Logger.LogInfo($"Squad looks: look {look} of {id} ({arch}) is gone; left out");
        }
      }
      if (keys.Count > 1)
      {
        plan = new Plan { Keys = keys.ToArray(), Roles = roles.ToArray(), Random = unit.Order == "random", Base = id };
        var split = roles.Any(r => r != "") ? $" (roles {string.Join(",", roles.Select(r => r == "" ? "unit" : r))})" : "";
        Plugin.Logger.LogInfo($"Squad looks: {d.Title} ({id}), {arch}: {keys.Count} looks, {(plan.Random ? "random" : "in order")}{split}");
      }
    }
    Plans[k] = plan;
    return plan;
  }

  /// <summary>Dev bridge: where a model stands ("x,z"), or "?".</summary>
  static string At(int model)
  {
    try
    {
      if (VisualPuppetResolverService.Instance?.SpatialService is { } sp && sp.TryGetFloorPosition(model, out var at))
      {
        return FormattableString.Invariant($"{at.x:0.0},{at.z:0.0}");
      }
    }
    catch (Exception)
    {
    }
    return "?";
  }

  /// <summary>Dev bridge: where a squad's first living member stands ("x,z"), or "?".</summary>
  static string Where(int squad)
  {
    try
    {
      var sp = VisualPuppetResolverService.Instance?.SpatialService;
      foreach (var m in Living(squad) ?? new HashSet<int>())
      {
        if (sp != null && sp.TryGetFloorPosition(m, out var at))
        {
          return FormattableString.Invariant($"{at.x:0.0},{at.z:0.0}");
        }
      }
    }
    catch (Exception)
    {
    }
    return "?";
  }

  /// <summary>Dev bridge: the picks of this battle by squad, and models whose key no longer is their pick.</summary>
  internal static string Status()
  {
    var lines = new List<string> { $"{Picks.Count} models picked, {Plans.Count(p => p.Value != null)} unit types with looks" };
    var wrong = new List<string>();
    foreach (var (e, p) in Picks)
    {
      if (Instances.TryGetValue(e, out var m) && m != null && !m.WasCollected && EntityOf.TryGetValue(m.Pointer, out var now) && now == e
        && (int)m.SchemeID.FactionScheme != (int)p.Key)
      {
        wrong.Add($"{e} wears key {(int)m.SchemeID.FactionScheme}, picked {(int)p.Key}");
      }
    }
    foreach (var (squad, models) in SquadModels)
    {
      var living = Living(squad);
      lines.Add($"squad {squad} (start {SquadStart.GetValueOrDefault(squad) + 1}) at {Where(squad)}: " + string.Join(" ", models.Select(m => $"{m}:{Picks[m].Index + 1}{(living != null && !living.Contains(m) ? "x" : "")}")));
    }
    lines.Add(wrong.Count == 0 ? "every tracked model wears its pick" : "NOT their pick: " + string.Join("; ", wrong));
    return string.Join("\n", lines);
  }
  // --- The Painter: the Studio panel's Squad looks section ---

  // Which look the arrows point at: 0 = the base scheme itself.
  static int _shown;

  static ArmyPainterSchemeService? PainterSvc => Studio.Painter?.ArmyPainterSchemeService;

  /// <summary>The unit on show in the Painter (its archetype, as battles name it).</summary>
  static string Arch => Studio.Parade.Archetype;

  /// <summary>"spm_intercessor" -> "Intercessor".</summary>
  internal static string UnitName(string arch)
  {
    var words = System.Text.RegularExpressions.Regex.Replace(arch, "(?<=[a-z])cpt$", "_captain").Split('_', StringSplitOptions.RemoveEmptyEntries).Skip(arch.Contains('_') ? 1 : 0)
      .Select(w => w.Length > 0 ? char.ToUpperInvariant(w[0]) + w[1..] : w).ToArray();
    return words.Length == 0 ? arch : string.Join(" ", words);
  }

  static string TitleOf(string id) => PainterSvc?.GetCustomScheme(id)?.Title ?? id;

  /// <summary>The base scheme for the scheme on show (itself, or the base of the look it is; a base that lists it for
  /// the unit on show first), and the look on show (null when the scheme on show is a base).</summary>
  static string? BaseOfShown(out string? look)
  {
    look = null;
    var cur = SchemeExtras.Current;
    if (cur == null)
    {
      return null;
    }
    var bases = BasesOf(cur);
    if (bases.Length == 0)
    {
      return cur;
    }
    look = cur;
    var arch = Arch;
    return bases.FirstOrDefault(b => Read(b) is { } r && r.Units.TryGetValue(arch, out var u) && u.Looks.Contains(cur)) ?? bases[0];
  }

  /// <summary>The base scheme and the looks of the unit on show: [base, look 2, ...]; null without a base.</summary>
  static List<string>? Ids(out string? baseId, out Unit? unit)
  {
    unit = null;
    baseId = BaseOfShown(out _);
    if (baseId == null)
    {
      return null;
    }
    var ids = new List<string> { baseId };
    if (Read(baseId) is { } r && r.Units.TryGetValue(Arch, out unit))
    {
      ids.AddRange(unit.Looks);
    }
    return ids;
  }

  /// <summary>The section's main line.</summary>
  internal static string Line
  {
    get
    {
      if (Arch == "")
      {
        return "No unit on show";
      }
      if (Ids(out _, out _) is not { } ids)
      {
        return "Pick or save one of your schemes";
      }
      _shown = Math.Clamp(_shown, 0, ids.Count - 1);
      return ids.Count == 1 ? $"{UnitName(Arch)}: no looks yet" : $"Look {_shown + 1} of {ids.Count}: {TitleOf(ids[_shown])}";
    }
  }

  internal static string OrderLabel => Ids(out _, out var u) != null && u?.Order == "random" ? "Random" : "In order";

  /// <summary>Dec 25: the button naming who the look on show is for.</summary>
  internal static string RoleLabel
  {
    get
    {
      if (Ids(out _, out var u) is not { } ids || ids.Count < 2)
      {
        return "For: whole unit";
      }
      var r = RoleOf(u, ids[Math.Clamp(_shown, 0, ids.Count - 1)]);
      return r == Sergeants ? "For: sergeants" : r == Troopers ? "For: troopers" : "For: whole unit";
    }
  }

  /// <summary>Dec 25: the look on show goes to the whole unit, then its troopers, then its sergeants.</summary>
  internal static void ToggleRole()
  {
    if (Ids(out var baseId, out var unit) is not { } ids || baseId == null)
    {
      return;
    }
    if (unit == null || unit.Looks.Count == 0)
    {
      StudioPanel.Say("Make a look first (+ New look)");
      return;
    }
    var r = Read(baseId)!;
    var u = r.Units[Arch];
    var id = ids[Math.Clamp(_shown, 0, ids.Count - 1)];
    var next = RoleOf(u, id) switch { "" => Troopers, Troopers => Sergeants, _ => "" };
    u.Roles ??= new();
    if (next == "")
    {
      u.Roles.Remove(id);
    }
    else
    {
      u.Roles[id] = next;
    }
    if (u.Roles.Count == 0)
    {
      u.Roles = null;
    }
    Write(baseId, r);
    StudioPanel.Say(next == Sergeants ? $"Look {_shown + 1} is for sergeants: sergeants take only sergeant looks"
      : next == Troopers ? $"Look {_shown + 1} is for troopers: sergeants won't wear it"
      : $"Look {_shown + 1} is for the whole unit");
  }

  /// <summary>"Look 2 of 3 of Blood Ravens, Intercessor" while a look is on show, else null.</summary>
  internal static string? LookOnShow(out string back)
  {
    back = "";
    var baseId = BaseOfShown(out var look);
    if (baseId == null || look == null)
    {
      return null;
    }
    back = "Back to " + TitleOf(baseId);
    var unit = Read(baseId)?.Units.FirstOrDefault(p => p.Value.Looks.Contains(look));
    if (unit?.Value is not { } u)
    {
      return null;
    }
    return $"Look {u.Looks.IndexOf(look) + 2} of {u.Looks.Count + 1} of {TitleOf(baseId)}, {UnitName(unit.Value.Key)}";
  }

  internal static void Step(int by)
  {
    if (Ids(out _, out _) is { } ids)
    {
      _shown = (_shown + by + ids.Count) % ids.Count;
    }
  }

  static bool Editing()
  {
    if (Studio.Painter?.InEditMode == true)
    {
      StudioPanel.Say("Save or discard the scheme you're editing first");
      return true;
    }
    return false;
  }

  /// <summary>Shows a scheme from the Painter's list, as a click on its tile does.</summary>
  internal static bool Show(string id)
  {
    var vm = Studio.Painter;
    var all = new Il2CppSystem.Collections.Generic.List<Assets.Code.UI.com.kingart.dow.ui.ArmyPainter.ArmyPainterSchemeViewModel>();
    vm?.SchemesManager?.GetFullList(all);
    for (var i = 0; i < all.Count; i++)
    {
      if (all[i]?._schemeData?.Identifier == id)
      {
        vm!.SelectScheme(all[i]);
        return true;
      }
    }
    return false;
  }

  /// <summary>Edit: the look the arrows point at goes on show; the game's Edit scheme changes it.</summary>
  internal static void Edit()
  {
    if (Editing() || Ids(out _, out _) is not { } ids)
    {
      return;
    }
    _shown = Math.Clamp(_shown, 0, ids.Count - 1);
    StudioPanel.Say(!Show(ids[_shown]) ? "That scheme isn't in your list any more"
      : _shown == 0 ? "The base scheme is on show" : $"Look {_shown + 1} is on show: Edit scheme changes it, Back returns to the base");
  }

  internal static void Back()
  {
    if (!Editing() && BaseOfShown(out _) is { } b)
    {
      Show(b);
    }
  }

  /// <summary>+ New look: a copy of the scheme on show becomes the next look of the unit on show.</summary>
  internal static void NewLook()
  {
    if (Editing())
    {
      return;
    }
    var arch = Arch;
    var baseId = BaseOfShown(out var look);
    var svc = PainterSvc;
    if (arch == "" || baseId == null || svc == null)
    {
      StudioPanel.Say("Squad looks go with your own saved schemes: pick one, or save this one first");
      return;
    }
    var r = Read(baseId) ?? new Record();
    var count = r.Units.TryGetValue(arch, out var u) ? u.Looks.Count : 0;
    if (count >= MaxLooks)
    {
      StudioPanel.Say($"{UnitName(arch)} has {MaxLooks + 1} looks, the most a unit type can have");
      return;
    }
    var source = svc.GetCustomScheme(look ?? baseId);
    if (source == null)
    {
      return;
    }
    var title = $"{TitleOf(baseId)} ({UnitName(arch)} {count + 2})";
    StudioPanel.Say(SchemeCopy.Copy(source, title, id =>
    {
      var rec = Read(baseId) ?? new Record();
      if (!rec.Units.TryGetValue(arch, out var unit))
      {
        rec.Units[arch] = unit = new Unit();
      }
      unit.Looks.Add(id);
      // A look lists no looks of its own (the copy took the base's list), and stays out of your scheme list.
      Write(id, new Record { Look = true });
      Write(baseId, rec);
      _shown = unit.Looks.Count;
      // Showing the copy puts the Painter on the army's first unit: back to the unit the look is for.
      Driver.Instance?.StartCoroutine(Studio.Parade.BackAfterReset(arch));
      Plugin.Logger.LogInfo($"Squad looks: {id} \"{title}\" is look {unit.Looks.Count + 1} of {baseId}, {arch}");
      StudioPanel.Say($"Look {unit.Looks.Count + 1} of {UnitName(arch)} made and on show: Edit scheme paints it");
    }));
  }

  /// <summary>Remove: the look the arrows point at leaves the unit's looks; its scheme stays in your list.</summary>
  internal static void Remove()
  {
    if (Ids(out var baseId, out _) is not { } ids || baseId == null)
    {
      return;
    }
    _shown = Math.Clamp(_shown, 0, ids.Count - 1);
    if (_shown == 0)
    {
      StudioPanel.Say(ids.Count == 1 ? "No looks to remove" : "Look 1 is the scheme itself: pick a look with the arrows");
      return;
    }
    var id = ids[_shown];
    var r = Read(baseId)!;
    r.Units[Arch].Looks.Remove(id);
    if (r.Units[Arch].Roles is { } roles && roles.Remove(id) && roles.Count == 0)
    {
      r.Units[Arch].Roles = null;
    }
    Write(baseId, r);
    _shown--;
    // A look-only scheme no base lists any more goes back into your scheme list (else nothing would reach it).
    var back = IsLookOnly(id) && BasesOf(id).Length == 0;
    if (back)
    {
      MarkLook(id, false);
    }
    StudioPanel.Say($"\"{TitleOf(id)}\" is no look of {UnitName(Arch)} any more; the scheme {(back ? "is back in" : "stays in")} your list");
  }

  internal static void ToggleOrder()
  {
    if (Ids(out var baseId, out var unit) is null || baseId == null)
    {
      return;
    }
    if (unit == null || unit.Looks.Count == 0)
    {
      StudioPanel.Say("Make a look first (+ New look)");
      return;
    }
    var r = Read(baseId)!;
    var u = r.Units[Arch];
    u.Order = u.Order == "random" ? "fixed" : "random";
    Write(baseId, r);
    StudioPanel.Say(u.Order == "random" ? "Random: each model takes one of the looks at random" : "In order: a squad's models take the looks in turn");
  }

  /// <summary>Preview squad: parade copies, one per squad slot, in the look each would wear (a squad of 5, or one copy per
  /// look when there are more).</summary>
  internal static void Preview()
  {
    // Pressed again: the preview copies go (Andreas, Dec 22).
    if (_preview != null)
    {
      if (!Studio.Parade.Busy)
      {
        ClearPreview("Squad preview cleared");
      }
      return;
    }
    if (Editing() || Ids(out var baseId, out var unit) is not { } ids || baseId == null)
    {
      return;
    }
    if (ids.Count == 1)
    {
      StudioPanel.Say("Make a look first (+ New look)");
      return;
    }
    var n = Math.Max(5, ids.Count);
    var seed = (uint)Environment.TickCount;
    // Dec 25: with roles, the first copy stands in for the sergeant, the rest for troopers (each from its role's pool).
    var roles = ids.Select(id => RoleOf(unit, id)).ToArray();
    var sgt = Pool(roles, true);
    var trp = Pool(roles, false);
    var split = roles.Any(r => r != "");
    var order = Enumerable.Range(0, n).Select(i =>
    {
      var pool = split ? (i == 0 ? sgt : trp) : Enumerable.Range(0, ids.Count).ToArray();
      var k = split && i > 0 ? i - 1 : i;
      return ids[unit?.Order == "random" ? pool[(int)(Mix(seed ^ (uint)i) % (uint)pool.Length)] : pool[k % pool.Length]];
    }).ToList();
    if (split)
    {
      StudioPanel.Say("Squad preview: the first copy wears the sergeant's look");
    }
    var home = SchemeExtras.Current ?? baseId;
    Studio.Parade.Squad(order, home);
    _preview = (home, Arch);
  }

  // The squad preview on show: the scheme and unit it was made for (another scheme or unit clears it).
  static (string Scheme, string Arch)? _preview;

  internal static string PreviewLabel => _preview != null ? "Clear preview" : "Preview squad";

  static void ClearPreview(string? say)
  {
    _preview = null;
    Studio.Parade.Clear();
    if (say != null)
    {
      StudioPanel.Say(say);
    }
  }

  /// <summary>Twice a second with the Painter: the squad preview goes when the scheme or unit on show changes (or the
  /// parade was cleared), and the list closes when the base or unit it was made for is gone.</summary>
  internal static void Watch()
  {
    if (_preview is { } p && !Studio.Parade.Busy)
    {
      if (Studio.Parade.Count == 0)
      {
        _preview = null;
      }
      else if (SchemeExtras.Current != p.Scheme || Arch != p.Arch)
      {
        ClearPreview(null);
      }
    }
    if (PickMode == "link" && _pickFor != (BaseOfShown(out _) ?? "", Arch))
    {
      PickClose();
    }
  }

  // --- The section's list: Use existing (link a scheme you have as a look) and Look schemes (show a look-only one) ---

  internal const int PickRows = 8;
  internal static string PickMode { get; private set; } = "";
  internal static readonly List<(string Id, string Label)> PickItems = new();
  internal static int PickPage { get; private set; }
  static (string Base, string Arch) _pickFor;

  internal static string PickTitle => PickMode == "link" ? $"Link as a look of {UnitName(Arch)} (no copy: it stays in your list):"
    : PickMode == "show" ? "Look schemes (kept out of your scheme list):" : "";

  internal static int PickPages => Math.Max(1, (PickItems.Count + PickRows - 1) / PickRows);

  internal static void PickClose()
  {
    PickMode = "";
    PickItems.Clear();
    PickPage = 0;
  }

  internal static void PickStep(int by) => PickPage = (PickPage + by + PickPages) % PickPages;

  /// <summary>Your schemes of the army of a scheme (every army without one).</summary>
  static List<ArmyPainterSchemeData> Customs(ArmyPainterSchemeData? like)
  {
    var list = new List<ArmyPainterSchemeData>();
    var all = PainterSvc?._customSchemes;
    for (var i = 0; all != null && i < all.Count; i++)
    {
      var d = all[i];
      if (d != null && !string.IsNullOrEmpty(d.Identifier) && (like == null || d.Faction == like.Faction))
      {
        list.Add(d);
      }
    }
    return list;
  }

  /// <summary>Use existing: a list of your schemes of the same army (look schemes first) to link as the next look of the
  /// unit on show, without a copy (Andreas, Dec 22). One look scheme can serve several unit types this way.</summary>
  internal static void UseExisting()
  {
    if (PickMode == "link")
    {
      PickClose();
      return;
    }
    if (Editing())
    {
      return;
    }
    var arch = Arch;
    if (arch == "" || Ids(out var baseId, out _) is not { } ids || baseId == null || PainterSvc?.GetCustomScheme(baseId) is not { } b)
    {
      StudioPanel.Say("Squad looks go with your own saved schemes: pick one, or save this one first");
      return;
    }
    if (ids.Count - 1 >= MaxLooks)
    {
      StudioPanel.Say($"{UnitName(arch)} has {MaxLooks + 1} looks, the most a unit type can have");
      return;
    }
    PickItems.Clear();
    foreach (var d in Customs(b).Where(d => !ids.Contains(d.Identifier)).OrderBy(d => IsLookOnly(d.Identifier) ? 0 : 1).ThenBy(d => d.Title))
    {
      PickItems.Add((d.Identifier, (IsLookOnly(d.Identifier) ? "Look: " : "") + d.Title));
    }
    if (PickItems.Count == 0)
    {
      StudioPanel.Say("No other schemes of this army to link");
      return;
    }
    PickMode = "link";
    PickPage = 0;
    _pickFor = (baseId, arch);
  }

  /// <summary>Look schemes: the look-only schemes of the army on show (they're out of the game's list), to put one on
  /// show.</summary>
  internal static void LookSchemes()
  {
    if (PickMode == "show")
    {
      PickClose();
      return;
    }
    var on = SchemeExtras.Current is { } c ? PainterSvc?.GetCustomScheme(c) : null;
    PickItems.Clear();
    foreach (var d in Customs(on).Where(d => IsLookOnly(d.Identifier)).OrderBy(d => d.Title))
    {
      var of = BasesOf(d.Identifier);
      PickItems.Add((d.Identifier, d.Title + (of.Length == 0 ? " (not linked)" : $" (of {TitleOf(of[0])})")));
    }
    if (PickItems.Count == 0)
    {
      StudioPanel.Say("No look schemes yet: + New look makes one");
      return;
    }
    PickMode = "show";
    PickPage = 0;
  }

  /// <summary>A click on a row of the list.</summary>
  internal static void Pick(int row)
  {
    var k = PickPage * PickRows + row;
    if (k < 0 || k >= PickItems.Count)
    {
      return;
    }
    var id = PickItems[k].Id;
    var mode = PickMode;
    PickClose();
    if (Editing())
    {
      return;
    }
    if (mode == "show")
    {
      StudioPanel.Say(Show(id) ? $"\"{TitleOf(id)}\" is on show" : "That scheme isn't in your list any more");
      return;
    }
    var arch = Arch;
    if (mode != "link" || BaseOfShown(out _) is not { } baseId || arch == "")
    {
      return;
    }
    var r = Read(baseId) ?? new Record();
    if (!r.Units.TryGetValue(arch, out var u))
    {
      r.Units[arch] = u = new Unit();
    }
    if (id == baseId || u.Looks.Contains(id))
    {
      StudioPanel.Say("That scheme is a look of this unit already");
      return;
    }
    if (u.Looks.Count >= MaxLooks)
    {
      StudioPanel.Say($"{UnitName(arch)} has {MaxLooks + 1} looks, the most a unit type can have");
      return;
    }
    u.Looks.Add(id);
    Write(baseId, r);
    _shown = u.Looks.Count;
    Plugin.Logger.LogInfo($"Squad looks: {id} linked as look {u.Looks.Count + 1} of {baseId}, {arch}");
    StudioPanel.Say($"\"{TitleOf(id)}\" is look {u.Looks.Count + 1} of {UnitName(arch)} now (linked, not copied)");
  }
  // --- Army codes: the looks travel with the base scheme's code (site extras kind "squad") ---

  /// <summary>The "squad" extras of a base scheme for its code: {"v":1,"units":{arch:{"order","looks":[index]}},
  /// "looks":[{"title","scheme" (the game's packed scheme, base64, as a code carries it),"decals","mods" (JSON texts or
  /// null)}]}; null without looks. Looks' Freehand paint doesn't travel yet.</summary>
  internal static string? Export(string scheme)
  {
    var svc = PainterSvc ?? Svc();
    if (Read(scheme) is not { } r || svc == null)
    {
      return null;
    }
    var looks = new List<Dictionary<string, string?>>();
    var index = new Dictionary<string, int>();
    var units = new Dictionary<string, object>();
    foreach (var (arch, u) in r.Units)
    {
      var picked = new List<int>();
      foreach (var id in u.Looks)
      {
        if (!index.TryGetValue(id, out var k))
        {
          if (svc.GetCustomScheme(id) is not { } d || svc.GetCompressedSchemeAsBytes(d) is not { } packed)
          {
            continue;
          }
          var bytes = (byte[])packed;
          if (bytes.Length == 0)
          {
            continue;
          }
          looks.Add(new Dictionary<string, string?>
          {
            ["title"] = d.Title ?? "",
            ["scheme"] = Convert.ToBase64String(bytes),
            ["decals"] = Studio.DecalStore.Export(id),
            ["mods"] = SchemeExtras.Export(id),
          });
          index[id] = k = looks.Count - 1;
        }
        picked.Add(k);
      }
      if (picked.Count > 0)
      {
        units[arch] = new { order = u.Order, looks = picked };
      }
    }
    return looks.Count == 0 ? null : JsonSerializer.Serialize(new { v = 1, units, looks });
  }

  // --- Army codes v2: the looks' Freehand paint rides in the base scheme's paint pack (Dec 22), each look's files under
  // "look<k>/" (k: the look's index in the code's "looks" list); the site's paint check takes those folders too ---

  // Base scheme -> its looks by code index, from the last redeem; look paint that came first waits for them.
  static readonly Dictionary<string, List<string?>> MadeFor = new();
  static readonly Dictionary<string, Dictionary<int, byte[]>> PaintWaiting = new();

  /// <summary>The looks a code carries, in Export's order (the index each gets in "looks").</summary>
  static List<string> PackedIds(Record r, ArmyPainterSchemeService svc)
  {
    var ids = new List<string>();
    foreach (var u in r.Units.Values)
    {
      foreach (var id in u.Looks)
      {
        if (!ids.Contains(id) && svc.GetCustomScheme(id) is { } d && svc.GetCompressedSchemeAsBytes(d) is { } packed && ((byte[])packed).Length > 0)
        {
          ids.Add(id);
        }
      }
    }
    return ids;
  }

  /// <summary>The paint pack for a base scheme's code: its own paint (as Freehand packs it) plus each look's under
  /// "look&lt;k&gt;/"; just its own when no look has paint.</summary>
  internal static byte[]? PaintPack(string scheme, byte[]? own)
  {
    try
    {
      var svc = PainterSvc ?? Svc();
      if (svc == null || Read(scheme) is not { } r)
      {
        return own;
      }
      var ids = PackedIds(r, svc);
      var parts = new List<(string Prefix, byte[] Zip)>();
      for (var k = 0; k < ids.Count; k++)
      {
        if (Studio.DecalShare.Freehand.Export(ids[k]) is { } z)
        {
          parts.Add(($"look{k}/", z));
        }
      }
      if (parts.Count == 0)
      {
        return own;
      }
      using var ms = new MemoryStream();
      using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
      {
        if (own != null)
        {
          CopyEntries(own, "", zip);
        }
        foreach (var (prefix, z) in parts)
        {
          CopyEntries(z, prefix, zip);
        }
      }
      Plugin.Logger.LogInfo($"Squad looks: paint pack of {scheme}: {(own == null ? "no paint of its own" : "its paint")} and {parts.Count} look{(parts.Count == 1 ? "" : "s")}' ({ms.Length / 1024} KB)");
      return ms.ToArray();
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Squad looks: paint pack: " + e.Message);
      return own;
    }
  }

  static void CopyEntries(byte[] from, string prefix, ZipArchive to)
  {
    using var src = new ZipArchive(new MemoryStream(from), ZipArchiveMode.Read);
    foreach (var e in src.Entries)
    {
      if (e.FullName.EndsWith("/"))
      {
        continue;
      }
      // PNGs are packed already.
      var entry = to.CreateEntry(prefix + e.FullName, e.FullName.EndsWith(".png") ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
      using var read = e.Open();
      using var write = entry.Open();
      read.CopyTo(write);
    }
  }

  /// <summary>A code's paint pack on redeem: the scheme's own part to it, each look's part to the look made from the
  /// code (now, or once the code's squad looks are stored). Returns what happened.</summary>
  internal static string ImportPaint(string scheme, byte[] zip)
  {
    var groups = new SortedDictionary<int, List<(string Name, byte[] Data)>>();
    try
    {
      using var src = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
      foreach (var e in src.Entries)
      {
        if (e.FullName.EndsWith("/"))
        {
          continue;
        }
        var m = System.Text.RegularExpressions.Regex.Match(e.FullName, "^look([0-9]{1,2})/(.+)$");
        var k = m.Success ? int.Parse(m.Groups[1].Value) : -1;
        using var read = e.Open();
        using var buf = new MemoryStream();
        read.CopyTo(buf);
        if (!groups.TryGetValue(k, out var list))
        {
          groups[k] = list = new();
        }
        list.Add((m.Success ? m.Groups[2].Value : e.FullName, buf.ToArray()));
      }
    }
    catch (Exception e)
    {
      return "couldn't unpack: " + e.Message;
    }
    if (groups.Keys.All(k => k < 0))
    {
      return Studio.DecalShare.Freehand.Import(scheme, zip);
    }
    var said = groups.TryGetValue(-1, out var own) ? Studio.DecalShare.Freehand.Import(scheme, Zip(own)) : "";
    var looks = groups.Where(g => g.Key >= 0).ToDictionary(g => g.Key, g => Zip(g.Value));
    PaintWaiting[scheme] = looks;
    var n = ApplyWaitingPaint(scheme);
    return (said == "" ? "" : said + "; ") + (n > 0 ? $"paint for {n} look{(n == 1 ? "" : "s")}" : $"paint for {looks.Count} look{(looks.Count == 1 ? "" : "s")} once they're stored");
  }

  static byte[] Zip(List<(string Name, byte[] Data)> files)
  {
    using var ms = new MemoryStream();
    using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
    {
      foreach (var (name, data) in files)
      {
        using var w = zip.CreateEntry(name, name.EndsWith(".png") ? CompressionLevel.NoCompression : CompressionLevel.Optimal).Open();
        w.Write(data, 0, data.Length);
      }
    }
    return ms.ToArray();
  }

  /// <summary>Look paint waiting for a base scheme's looks, laid on those stored; the count laid.</summary>
  static int ApplyWaitingPaint(string scheme)
  {
    if (!PaintWaiting.TryGetValue(scheme, out var looks) || !MadeFor.TryGetValue(scheme, out var made))
    {
      return 0;
    }
    PaintWaiting.Remove(scheme);
    var n = 0;
    foreach (var (k, z) in looks)
    {
      if (k < made.Count && made[k] is { } id)
      {
        var said = Studio.DecalShare.Freehand.Import(id, z);
        Plugin.Logger.LogInfo($"Squad looks: Freehand paint for look {k} ({id}) of {scheme}: {said}");
        n++;
      }
    }
    return n;
  }

  // Looks stored from a redeemed code, waiting to be listed by the game: (look, base to show again, until).
  static readonly List<(ArmyPainterSchemeData Look, string Base, float Until)> Arriving = new();

  /// <summary>A redeemed code's "squad" extras: each look stored as a scheme of yours (as the game stores a redeemed
  /// scheme), with its decals and mod settings, and listed as a look of the new base scheme. Returns what happened.</summary>
  internal static string Import(string scheme, JsonElement data)
  {
    var svc = PainterSvc ?? Svc();
    if (svc == null || string.IsNullOrEmpty(scheme) || data.ValueKind != JsonValueKind.Object
      || !data.TryGetProperty("looks", out var looks) || looks.ValueKind != JsonValueKind.Array
      || !data.TryGetProperty("units", out var units) || units.ValueKind != JsonValueKind.Object)
    {
      return "nothing to read";
    }
    var made = new List<string?>();
    foreach (var l in looks.EnumerateArray())
    {
      string? id = null;
      try
      {
        if (l.ValueKind == JsonValueKind.Object && l.TryGetProperty("scheme", out var packed) && packed.ValueKind == JsonValueKind.String
          && svc.GetDecompressedArmyPainterScheme((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)Convert.FromBase64String(packed.GetString()!)) is { } look)
        {
          look.Identifier = NewId();
          look.Title = l.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } title ? title : "Squad look";
          look.ShortId = "";
          svc.StoreSharedScheme(look);
          id = look.Identifier;
          if (l.TryGetProperty("decals", out var decals) && decals.ValueKind == JsonValueKind.String)
          {
            Studio.DecalStore.Import(id, decals.GetString()!);
          }
          if (l.TryGetProperty("mods", out var mods) && mods.ValueKind == JsonValueKind.String)
          {
            using var doc = JsonDocument.Parse(mods.GetString()!);
            SchemeExtras.Import(id, doc.RootElement);
          }
          // Made only to be a look: out of your scheme list, like + New look's.
          Write(id, new Record { Look = true });
          Arriving.Add((look, scheme, UnityEngine.Time.unscaledTime + 15f));
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Squad looks: a look of the code couldn't be stored: " + e.Message);
      }
      made.Add(id);
    }
    var r = new Record();
    foreach (var u in units.EnumerateObject())
    {
      if (u.Value.ValueKind != JsonValueKind.Object || !u.Value.TryGetProperty("looks", out var picks) || picks.ValueKind != JsonValueKind.Array)
      {
        continue;
      }
      var unit = new Unit { Order = u.Value.TryGetProperty("order", out var o) && o.ValueKind == JsonValueKind.String && o.GetString() == "random" ? "random" : "fixed" };
      foreach (var p in picks.EnumerateArray())
      {
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var k) && k >= 0 && k < made.Count && made[k] is { } id && !unit.Looks.Contains(id) && unit.Looks.Count < MaxLooks)
        {
          unit.Looks.Add(id);
        }
      }
      r.Units[u.Name] = unit;
    }
    Write(scheme, r);
    MadeFor[scheme] = made;
    ApplyWaitingPaint(scheme);
    var n = made.Count(m => m != null);
    Plugin.Logger.LogInfo($"Squad looks: {n} looks for {r.Units.Count} unit types of {scheme} from the code");
    return $"{n} look{(n == 1 ? "" : "s")} for {r.Units.Count} unit type{(r.Units.Count == 1 ? "" : "s")}";
  }

  /// <summary>Twice a second with the Painter: stored looks go into the Painter's list once the game has them, then the
  /// base scheme is on show again.</summary>
  internal static void Tick()
  {
    if (Arriving.Count == 0)
    {
      return;
    }
    var vm = Studio.Painter;
    var now = UnityEngine.Time.unscaledTime;
    string? home = null;
    for (var i = Arriving.Count - 1; i >= 0; i--)
    {
      var (look, b, until) = Arriving[i];
      if (vm?.ArmyPainterSchemeService?.GetCustomScheme(look.Identifier) != null)
      {
        try
        {
          // Not a redeem: a redeem code still waiting (a failed one) mustn't lay its site extras on the look.
          Studio.DecalShare.ForgetRedeem();
          vm.OnSchemeDownloaded(look);
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo("Squad looks: listing a look: " + e.Message);
        }
        home = b;
        Arriving.RemoveAt(i);
      }
      else if (now > until)
      {
        Plugin.Logger.LogWarning($"Squad looks: {look.Identifier} never showed up in your schemes");
        Arriving.RemoveAt(i);
      }
    }
    if (home != null && Arriving.Count == 0 && !Editing())
    {
      Show(home);
    }
  }

  /// <summary>A scheme id in the game's form (as SchemeCopy makes them).</summary>
  static string NewId() => Convert.ToBase64String(Guid.NewGuid().ToByteArray()).Replace("+", "").Replace("/", "").TrimEnd('=');

  /// <summary>Dev bridge "squadlooks ...": status (battle picks), line, step N, edit, new, remove, order, preview, back,
  /// list [scheme], pack &lt;scheme&gt; &lt;file&gt;, redeem &lt;scheme&gt; &lt;file&gt; (a code's round trip without the site).</summary>
  internal static string Dev(string verb, string rest)
  {
    var w = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    switch (verb)
    {
      case "status":
        return Status();
      case "cam":
      {
        // cam <squad> [zoom]: the battle camera on a squad (status lists them)
        var at = w.Length > 0 && int.TryParse(w[0], out var sq) ? Where(sq) : "?";
        return at == "?" ? "squad not found" : DevBattle.Cam(at + (w.Length > 1 ? " " + w[1] : ""));
      }
      case "line":
        return $"{Line} | {OrderLabel} | {LookOnShow(out var back) ?? "(a base on show)"} | {back} | unit {Arch} | on show {SchemeExtras.Current}";
      case "step":
        Step(w.Length > 0 && int.TryParse(w[0], out var by) ? by : 1);
        return Line;
      case "edit":
        Edit();
        return "ok";
      case "new":
        NewLook();
        return "ok";
      case "remove":
        Remove();
        return "ok";
      case "order":
        ToggleOrder();
        return OrderLabel;
      case "role":
        // role: the "For:" button (whole unit, troopers, sergeants), Dec 25
        ToggleRole();
        return RoleLabel + " | " + Line;
      case "preview":
        Preview();
        return "ok";
      case "back":
        Back();
        return "ok";
      case "copy":
      {
        // copy <scheme> <title>: a test scheme copied under a title
        var d = w.Length > 1 ? PainterSvc?.GetCustomScheme(w[0]) : null;
        return d == null ? "squadlooks copy <own scheme id> <title>" : SchemeCopy.Copy(d, string.Join(" ", w.Skip(1)));
      }
      case "link":
      {
        // link <base> <unit> <look id>... : the unit's looks set as given (none: removed)
        if (w.Length < 2)
        {
          return "squadlooks link <base> <unit> <look id>...";
        }
        var r = Read(w[0]) ?? new Record();
        r.Units[w[1]] = new Unit { Order = r.Units.TryGetValue(w[1], out var had) ? had.Order : "fixed", Looks = w.Skip(2).ToList() };
        Write(w[0], r);
        return SchemeExtras.Get(Mod, w[0]) ?? "(none)";
      }
      case "setorder":
      {
        // setorder <base> <unit> fixed|random
        var r = w.Length > 2 ? Read(w[0]) : null;
        if (r == null || !r.Units.TryGetValue(w[1], out var u))
        {
          return "squadlooks setorder <base> <unit> fixed|random";
        }
        u.Order = w[2] == "random" ? "random" : "fixed";
        Write(w[0], r);
        return SchemeExtras.Get(Mod, w[0]) ?? "(none)";
      }
      case "list":
        return SchemeExtras.Get(Mod, w.Length > 0 ? w[0] : BaseOfShown(out _) ?? "") ?? "(none)";
      case "kill":
      {
        // kill <squad>: one living member of a squad dies through the game's own kill request (dev only: the
        // reinforcement refill test)
        if (w.Length < 1 || !int.TryParse(w[0], out var sq) || Living(sq) is not { Count: > 0 } living)
        {
          return "squadlooks kill <squad> (status lists them)";
        }
        var game = VisualPuppetResolverService.Instance?.EntityService?._game;
        if (game == null)
        {
          return "no game";
        }
        var victim = living.Max();
        game.RequestKillEntity(KingArt.BattleLib.Entities.EntityType.Model, victim);
        return $"kill requested: model {victim} of squad {sq}, look {(Picks.TryGetValue(victim, out var pk) ? pk.Index + 1 : 0)}";
      }
      case "spawn":
      {
        // spawn <unit identifier> [slot] [dx dz]: a unit of the slot (default 1) next to the first tracked squad (dev only:
        // the Mark VII test with Intercessors)
        var game = VisualPuppetResolverService.Instance?.EntityService?._game;
        // Next to a tracked squad, else next to any model with a pick (Random looks track no squads).
        var near = SquadModels.Keys.Select(Where).FirstOrDefault(p => p != "?") ?? Picks.Keys.Select(At).FirstOrDefault(p => p != "?");
        if (game == null || w.Length < 1 || near == null)
        {
          return "squadlooks spawn <unit identifier> [slot] [dx dz] (needs a tracked squad to stand next to)";
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var xz = near.Split(',').Select(v => float.Parse(v, inv)).ToArray();
        var dx = w.Length > 3 ? float.Parse(w[2], inv) : 6f;
        var dz = w.Length > 3 ? float.Parse(w[3], inv) : 6f;
        game.SpawnUnit(w[0], (BattleSlotId)(w.Length > 1 ? int.Parse(w[1]) : 1), 0, new Vectrics.Vector2D(xz[0] + dx, xz[1] + dz), 0f, 3f,
          KingArt.BattleLib.Messages.Public.EntitySpawnedSource.Debug, 1f);
        return $"spawn requested: {w[0]} at {xz[0] + dx:0.0},{xz[1] + dz:0.0}";
      }
      case "existing":
        UseExisting();
        return PickMode + ": " + string.Join(" | ", PickItems.Select((p, i) => $"{i} {p.Label} ({p.Id})"));
      case "lookschemes":
        LookSchemes();
        return PickMode + ": " + string.Join(" | ", PickItems.Select((p, i) => $"{i} {p.Label} ({p.Id})"));
      case "pick":
        // pick N: row N of the list's page
        Pick(w.Length > 0 && int.TryParse(w[0], out var row) ? row : 0);
        return "ok";
      case "lookonly":
      {
        // lookonly <id> 0|1: the look-only flag (test schemes made before Dec 22 have none)
        if (w.Length < 2)
        {
          return "squadlooks lookonly <id> 0|1";
        }
        MarkLook(w[0], w[1] == "1");
        return SchemeExtras.Get(Mod, w[0]) ?? "(none)";
      }
      case "delete":
      {
        // delete <id>...: test schemes deleted, as the game's delete does; kept when a base lists it as a look, it's on
        // show, or it isn't one of your schemes
        var vm = Studio.Painter;
        var svc = PainterSvc;
        if (vm?.SchemesManager == null || svc == null)
        {
          return "no Painter";
        }
        var lines = new List<string>();
        foreach (var id in w)
        {
          if (svc.GetCustomScheme(id) == null)
          {
            lines.Add($"{id}: not one of your schemes");
          }
          else if (BasesOf(id) is { Length: > 0 } of)
          {
            lines.Add($"{id}: a look of {string.Join(", ", of)}, kept");
          }
          else if (SchemeExtras.Current == id)
          {
            lines.Add($"{id}: on show, kept");
          }
          else
          {
            var title = TitleOf(id);
            vm.SchemesManager.DeleteScheme(id);
            SchemeExtras.Set(Mod, id, null);
            // The game asks first (its Delete Scheme popup, one per scheme): Confirm deletes it.
            lines.Add($"{id} \"{title}\": {(svc.GetCustomScheme(id) == null ? "deleted" : "asked: confirm the game's popup")}");
            Plugin.Logger.LogInfo($"Squad looks: test scheme {id} \"{title}\" to delete (the game's popup asks)");
          }
        }
        return string.Join("\n", lines);
      }
      case "pack":
        if (w.Length < 2)
        {
          return "squadlooks pack <scheme> <file>";
        }
        var text = Export(w[0]);
        if (text == null)
        {
          return "no looks";
        }
        File.WriteAllText(w[1], text);
        // The code's paint pack next to it (the scheme's own paint and its looks').
        var pack = PaintPack(w[0], Studio.DecalShare.Freehand.Export(w[0]));
        if (pack != null)
        {
          File.WriteAllBytes(w[1] + ".paint.zip", pack);
        }
        return $"{text.Length} bytes to {w[1]}" + (pack != null ? $", paint pack {pack.Length / 1024} KB" : ", no paint");
      case "redeem":
        if (w.Length < 2)
        {
          return "squadlooks redeem <scheme> <file>";
        }
        using (var doc = JsonDocument.Parse(File.ReadAllText(w[1])))
        {
          var got = Import(w[0], doc.RootElement);
          return File.Exists(w[1] + ".paint.zip") ? got + "; " + ImportPaint(w[0], File.ReadAllBytes(w[1] + ".paint.zip")) : got;
        }
    }
    return "squadlooks status | line | step N | edit | new | remove | order | preview | back | list [scheme] | pack <scheme> <file> | redeem <scheme> <file>";
  }
}
