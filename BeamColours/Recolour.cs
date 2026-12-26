using KingArt.BattleLib.Config;
using KingArt.Vfx.Code.Util.AraTrails;
using KingArt.VFX.Pooling;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.VFX;

namespace DoW4.BeamColours;

/// <summary>One pooled effect instance seen with a colour: its recolourable parts and what it shows now.</summary>
internal sealed class Tracked
{
  internal AbstractPooledVFX Effect = null!;
  internal string Name = "";
  internal string Guid = "";
  internal readonly List<Part> Parts = new();

  /// <summary>Key of the colour applied now ("" = stock).</summary>
  internal string Applied = "";

  internal Faction Faction;
  internal int Slot = -1;
  internal Category? Category;
  internal Category Kind;
  internal int Uses;

  /// <summary>Coloured as a Necron unit's or building's own effect (NecronGlow), not by a weapon.</summary>
  internal bool Glow;
}

/// <summary>
/// Recolours pooled effect instances as the pool hands them out (and puts them back to stock when the next user is
/// another army, an unknown source or a melee hit). Per instance, so shared effects show each army's own colour.
/// </summary>
internal static class Recolour
{
  /// <summary>Parts less saturated than this are not tracked at all (white cores, grey smoke).</summary>
  const float CaptureSat = 0.05f;

  static readonly Dictionary<IntPtr, Tracked> All = new();
  /// <summary>"asset | colour key" -> what was recoloured; each logged once. The bridge "list" command shows these.</summary>
  internal static readonly Dictionary<string, string> Done = new();

  internal static int Count => All.Count;

  internal static void OnRetrieved(AssetReferenceGameObject? reference, AbstractPooledVFX? effect)
  {
    if (effect == null)
    {
      return;
    }
    using var measured = new Measured(Measured.Retrieved);
    var ptr = effect.Pointer;
    if (All.TryGetValue(ptr, out var tr) && (tr.Effect.WasCollected || tr.Effect == null))
    {
      All.Remove(ptr);
      tr = null;
    }
    if (tr != null)
    {
      tr.Glow = false; // a new user: its own colour from here (NecronGlow colours it again if it is a Necron's own effect)
    }
    if (!(Colours.AnyActive || SchemeColours.Active) || Battle.Blocked)
    {
      if (tr != null && tr.Applied != "")
      {
        Apply(tr, null);
      }
      return;
    }

    var ctx = Context.Current;
    var guid = Weapons.GuidOf(reference ?? effect.AssetReference);
    Weapons.ByGuid.TryGetValue(guid, out var info);
    var name = tr?.Name ?? NameOf(effect);
    Target? target = null;
    Category? cat = null;
    var kind = Category.Projectile;
    var faction = Faction.Neutral;
    if (!ctx.Suppress)
    {
      cat = ctx.Hint ?? info?.Category ?? NameCategory(name);
      if (cat != null)
      {
        var weaponKind = ctx.Weapon?.Kind ?? info?.Kind;
        // Flamers are beam weapons to the game (Dec 25): their own kind, its colour or stock.
        if (ctx.Weapon is { } w && !w.Flame && Weapons.FlameEffect(name))
        {
          Weapons.MarkFlame(w);
        }
        if (ctx.Weapon != null ? ctx.Weapon.Flame : info?.Flame == true || Weapons.FlameEffect(name))
        {
          weaponKind = Category.Flame;
        }
        kind = weaponKind ?? (cat == Category.Beam ? Category.Beam : Category.Projectile);
        if (weaponKind != null && (cat == Category.Beam || cat == Category.Projectile || cat == Category.Flame))
        {
          // The weapon's own shot: a beam weapon's effects follow its beam colour, a gun's its projectile colour.
          cat = weaponKind;
        }
        faction = ctx.Faction;
        if (faction <= Faction.Neutral)
        {
          faction = Weapons.OnlyFaction(ctx.Weapon);
        }
        if (faction <= Faction.Neutral)
        {
          faction = Weapons.OnlyFaction(info);
        }
        if (faction > Faction.Neutral)
        {
          target = Colours.Resolve(faction, ctx.Slot, cat.Value, kind);
        }
      }
    }
    var slot = ctx.Slot;
    // Flamers without a colour count too, so the fire they leave keeps the game's.
    if (kind == Category.Flame && faction > Faction.Neutral && ctx.Weapon != null)
    {
      NoteFlame(effect, faction, slot);
    }
    // Round 19 (flamer fire on targets): the big fire on a flamer's target is the target's own burning effect
    // (Unit_Burning_Status), handed out with no weapon context; it wears the colour of the flamer that fired last near it.
    if (target == null && !ctx.Suppress && ctx.Weapon == null && BurnName(name))
    {
      // Handed out before the game moves it: its position is still the last target's, so the first choice goes by time
      // alone and Tick checks the distance once it has moved (Dec 26; a burn reused from far away used to stay stock).
      Burns.RemoveAll(b => b.Fx.Pointer == ptr);
      // One effect draws the fire on several bodies: handed out again while it burns, it keeps its colour as long as that
      // army's flamer is still firing.
      if (((tr is { Applied: not "" } ? FlameOf(tr.Slot) : null) ?? FlameNear(null)) is { } src)
      {
        cat = Category.Flame;
        kind = Category.Flame;
        faction = src.Faction;
        slot = src.Slot;
        target = Colours.Resolve(faction, slot, Category.Flame, Category.Flame);
        Burns.Add((Time.time, Time.frameCount, effect, Place(effect)));
      }
    }

    if (Seen.On)
    {
      Seen.Note(effect, name, guid, ctx.Weapon?.Name ?? (info != null ? "info:" + string.Join("/", info.Weapons.Take(2)) : ""),
        $"{cat?.ToString() ?? "none"}/{kind}{(ctx.Weapon?.Flame == true || info?.Flame == true ? " flame" : "")}", target?.Key ?? "stock", faction, ctx.Slot);
    }
    if (tr == null)
    {
      if (target == null)
      {
        return; // never coloured, nothing to put back
      }
      // Round 19: a flamer's effect also counts its colour-mapped materials (the big fire on targets).
      Clones.FlameCapture = kind == Category.Flame;
      try
      {
        tr = Capture(effect, name, guid);
      }
      finally
      {
        Clones.FlameCapture = false;
      }
      All[ptr] = tr;
    }
    tr.Uses++;
    tr.Faction = faction;
    tr.Slot = slot;
    tr.Category = cat;
    tr.Kind = kind;
    if (tr.Applied != (target?.Key ?? ""))
    {
      Apply(tr, target);
    }
  }

  /// <summary>Round 19: flamer effects handed out lately (time order), for the burning they leave on their targets.</summary>
  static readonly List<(float Time, AbstractPooledVFX Fx, Faction Faction, int Slot)> Flames = new();

  static void NoteFlame(AbstractPooledVFX fx, Faction faction, int slot)
  {
    Flames.Add((Time.time, fx, faction, slot));
    if (Flames.Count > 64)
    {
      Flames.RemoveAt(0);
    }
  }

  /// <summary>A burning unit's own effect (Unit_Burning_Status, and Unit_Burning_Death on one that burns to death), not
  /// burning buildings or scenery.</summary>
  internal static bool BurnName(string name) => name.Contains("Unit_Burning", StringComparison.OrdinalIgnoreCase);

  // Burning effects coloured by time alone, until the game has put them on their target (Tick).
  static readonly List<(float Time, int Frame, AbstractPooledVFX Fx, Vector3 From)> Burns = new();

  static Vector3 Place(AbstractPooledVFX fx)
  {
    try
    {
      return fx.transform.position;
    }
    catch (Exception)
    {
      return Vector3.zero;
    }
  }

  /// <summary>Each frame: burning effects handed out just now, once on their target: the nearest flamer's colour, or the
  /// game's when no flamer fired near it. One that never moves (drawn from a list of bodies) keeps its first colour.</summary>
  internal static void Tick()
  {
    for (var i = Burns.Count - 1; i >= 0; i--)
    {
      var (since, frame, fx, from) = Burns[i];
      if (Time.frameCount == frame)
      {
        continue;
      }
      if (fx == null || fx.WasCollected || Battle.Blocked)
      {
        Burns.RemoveAt(i);
        continue;
      }
      var at = Place(fx);
      var still = at.sqrMagnitude <= 1f || (at - from).sqrMagnitude < 0.01f;
      if (still && Time.time - since <= 0.3f)
      {
        continue;
      }
      Burns.RemoveAt(i);
      // Dec 26 (game test): a burning Terminator took his own squad's flamer colour, the nearest one. Nobody burns from
      // his own army's flamer, so the burning unit's own slot doesn't count.
      var victim = Battle.SlotAt(at, 6f);
      if (Seen.On)
      {
        Host.Logger.LogInfo($"Beam Colours: burn {NameOf(fx)} at ({at.x:0.0}, {at.z:0.0}) from ({from.x:0.0}, {from.z:0.0}) still {still}, on slot {victim}, flamers {string.Join(" ", Flames.Where(f => Time.time - f.Time < 5f).GroupBy(f => f.Slot).Select(g => $"{g.Key}:{g.Count()}"))}");
      }
      if (still && victim < 0)
      {
        continue; // never moved and stands on nobody: the first choice stays
      }
      var src = FlameNear(at, victim);
      var target = src is { } s ? Colours.Resolve(s.Faction, s.Slot, Category.Flame, Category.Flame) : null;
      if (!All.TryGetValue(fx.Pointer, out var tr))
      {
        if (target == null)
        {
          continue;
        }
        Clones.FlameCapture = true;
        try
        {
          tr = Capture(fx, NameOf(fx), Weapons.GuidOf(fx.AssetReference));
        }
        finally
        {
          Clones.FlameCapture = false;
        }
        tr.Category = tr.Kind = Category.Flame;
        All[fx.Pointer] = tr;
      }
      if (src is { } by)
      {
        tr.Faction = by.Faction;
        tr.Slot = by.Slot;
      }
      if (tr.Applied != (target?.Key ?? ""))
      {
        Apply(tr, target);
      }
    }
  }

  /// <summary>The army in a slot when one of its flamers fired in the last 5 s.</summary>
  static (Faction Faction, int Slot)? FlameOf(int slot)
  {
    for (var i = Flames.Count - 1; i >= 0 && Time.time - Flames[i].Time <= 5f; i--)
    {
      if (Flames[i].Slot == slot)
      {
        return (Flames[i].Faction, slot);
      }
    }
    return null;
  }

  /// <summary>The army of the flamer that fired last (5 s) and, with a position, nearest (80 m).</summary>
  static (Faction Faction, int Slot)? FlameNear(Vector3? at, int notSlot = -1)
  {
    var now = Time.time;
    (Faction, int)? best = null;
    var bestScore = float.MaxValue;
    for (var i = Flames.Count - 1; i >= 0; i--)
    {
      var (t, fx, f, s) = Flames[i];
      if (now - t > 5f)
      {
        break;
      }
      if (notSlot >= 0 && s == notSlot)
      {
        continue;
      }
      var score = now - t;
      if (at != null && fx != null && !fx.WasCollected)
      {
        try
        {
          var d = Vector3.Distance(fx.transform.position, at.Value);
          if (d > 80f)
          {
            continue;
          }
          score += d / 10f;
        }
        catch (Exception)
        {
          // a destroyed flamer effect: time only
        }
      }
      if (score < bestScore)
      {
        bestScore = score;
        best = (f, s);
      }
    }
    return best;
  }

  /// <summary>The effect shows a weapon shot's colour now (handed out for a shot, not a Necron glow).</summary>
  internal static bool ByWeapon(AbstractPooledVFX effect) =>
    All.TryGetValue(effect.Pointer, out var tr) && !tr.Glow && tr.Applied != "";

  /// <summary>An effect a Necron unit or building spawned for itself (NecronGlow): its owner's glow colour.</summary>
  internal static void Force(AbstractPooledVFX effect, Faction faction, int slot, Target target, string why)
  {
    var ptr = effect.Pointer;
    if (!All.TryGetValue(ptr, out var tr) || tr.Effect == null || tr.Effect.WasCollected)
    {
      tr = Capture(effect, NameOf(effect), why);
      All[ptr] = tr;
    }
    tr.Uses++;
    tr.Glow = true;
    tr.Faction = faction;
    tr.Slot = slot;
    tr.Category = Category.Beam;
    tr.Kind = Category.Beam;
    if (tr.Applied != target.Key)
    {
      Apply(tr, target);
    }
  }

  static void Apply(Tracked tr, Target? t)
  {
    var minSat = Colours.File.MinSaturation;
    var set = new List<string>();
    foreach (var p in tr.Parts)
    {
      try
      {
        if (!p.Alive)
        {
          continue;
        }
        p.Set(t, minSat);
        set.Add(p.What);
      }
      catch (Exception e)
      {
        Engine.Told(e);
      }
    }
    tr.Applied = t?.Key ?? "";
    if (t != null)
    {
      var key = $"{tr.Name} | {t.Key}";
      if (!Done.ContainsKey(key))
      {
        var what = set.Count == 0
          ? "nothing colourable found"
          : string.Join(", ", set.GroupBy(s => s).Select(g => g.Count() > 1 ? $"{g.Count()} x {g.Key}" : g.Key));
        var line = $"{tr.Name} [{tr.Guid}] as {tr.Faction} {tr.Category}: {what}";
        Done[key] = line;
        Host.Logger.LogInfo("Beam Colours: recoloured " + line + " -> " + t.Key);
        if (set.Count == 0)
        {
          try
          {
            var go = tr.Effect?.gameObject;
            if (go != null)
            {
              foreach (var ve in go.GetComponentsInChildren<VisualEffect>(true))
              {
                Host.Logger.LogInfo($"Beam Colours: VFX Graph of {tr.Name}: {VfxDump(ve)}");
              }
            }
          }
          catch (Exception e)
          {
            Engine.Told(e);
          }
        }
      }
    }
  }

  static Tracked Capture(AbstractPooledVFX effect, string name, string guid)
  {
    using var measured = new Measured(Measured.Capture);
    var tr = new Tracked { Effect = effect, Name = name, Guid = guid };
    var root = effect.gameObject;
    if (root != null)
    {
      PartsOf(root, tr.Parts);
    }
    return tr;
  }

  /// <summary>The recolourable parts of an effect object and its children (also used for effects built into Necron
  /// buildings, NecronGlow).</summary>
  internal static void PartsOf(GameObject root, List<Part> parts)
  {
    var tr = new { Parts = parts };
    var file = Colours.File;

    foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
    {
      if (ps == null || Skipped(ps.gameObject, root))
      {
        continue;
      }
      try
      {
        if (file.ModuleColours && !Modules.Tested)
        {
          Modules.Test(ps);
        }
        var g = Grad.Read(ps.main.startColor);
        if (g.MaxSaturation() >= CaptureSat)
        {
          tr.Parts.Add(new StartColourPart(ps, g));
        }
        if (file.ModuleColours && Modules.Ready)
        {
          foreach (var slot in Modules.All)
          {
            var mg = Modules.Read(ps, slot);
            if (mg != null && mg.MaxSaturation() >= CaptureSat)
            {
              tr.Parts.Add(new ModulePart(ps, slot, mg));
            }
          }
        }
      }
      catch (Exception e)
      {
        Engine.Told(e);
      }
    }

    foreach (var r in root.GetComponentsInChildren<Renderer>(true))
    {
      if (r == null || Skipped(r.gameObject, root))
      {
        continue;
      }
      try
      {
        // VFX Graph renderers: their colours come through the exposed properties below.
        if (r.GetIl2CppType().Name.Contains("VFX"))
        {
          continue;
        }
        var mats = r.sharedMaterials;
        if (mats == null || mats.Length == 0)
        {
          continue;
        }
        var stock = new Material?[mats.Length];
        var any = false;
        for (var i = 0; i < mats.Length; i++)
        {
          stock[i] = mats[i];
          any |= mats[i] != null && Clones.MayRecolour(mats[i], CaptureSat);
        }
        if (any)
        {
          tr.Parts.Add(new MaterialPart(r, stock));
        }
        var line = r.TryCast<LineRenderer>();
        var trail = line == null ? r.TryCast<TrailRenderer>() : null;
        if (line != null || trail != null)
        {
          var snap = GradSnap.Read(line != null ? line.colorGradient : trail!.colorGradient);
          if (snap != null && snap.MaxSaturation() >= CaptureSat)
          {
            tr.Parts.Add(new LinePart(line, trail, snap));
          }
        }
      }
      catch (Exception e)
      {
        Engine.Told(e);
      }
    }

    foreach (var l in root.GetComponentsInChildren<Light>(true))
    {
      if (l != null && !Skipped(l.gameObject, root) && Hue.Saturation(l.color) >= CaptureSat)
      {
        tr.Parts.Add(new LightPart(l));
      }
    }

    foreach (var a in root.GetComponentsInChildren<AraTrail>(true))
    {
      try
      {
        if (a == null || Skipped(a.gameObject, root))
        {
          continue;
        }
        var part = new AraPart(a);
        if (part.Coloured(CaptureSat))
        {
          tr.Parts.Add(part);
        }
      }
      catch (Exception e)
      {
        Engine.Told(e);
      }
    }

    if (file.VfxGraph)
    {
      foreach (var ve in root.GetComponentsInChildren<VisualEffect>(true))
      {
        try
        {
          var part = VfxOf(ve);
          if (part != null)
          {
            tr.Parts.Add(part);
          }
        }
        catch (Exception e)
        {
          Engine.Told(e);
        }
      }
    }
  }

  static VfxPart? VfxOf(VisualEffect? ve)
  {
    var asset = ve != null ? ve.visualEffectAsset : null;
    if (ve == null || asset == null)
    {
      return null;
    }
    var list = new Il2CppSystem.Collections.Generic.List<VFXExposedProperty>();
    asset.GetExposedProperties(list);
    var vectors = new List<(int, Vector4)>();
    var vectors3 = new List<(int, Vector3)>();
    var gradients = new List<(int, GradSnap)>();
    var maps = new List<(int, Texture)>();
    for (var i = 0; i < list.Count; i++)
    {
      var p = list[i];
      var name = p.name ?? "";
      var type = p.type?.Name ?? "";
      var id = Shader.PropertyToID(name);
      if (type == "Gradient" && ve.HasGradient(id))
      {
        var snap = GradSnap.Read(ve.GetGradient(id));
        if (snap != null && snap.MaxSaturation() >= CaptureSat)
        {
          gradients.Add((id, snap));
        }
      }
      else if (type == "Vector4" && LooksLikeColour(name) && ve.HasVector4(id))
      {
        var v = ve.GetVector4(id);
        if (Hue.Saturation(new Color(v.x, v.y, v.z, v.w)) >= CaptureSat)
        {
          vectors.Add((id, v));
        }
      }
      else if (type == "Vector3" && LooksLikeColour(name) && ve.HasVector3(id))
      {
        var v = ve.GetVector3(id);
        if (Hue.Saturation(new Color(v.x, v.y, v.z, 1f)) >= CaptureSat)
        {
          vectors3.Add((id, v));
        }
      }
      else if (Clones.FlameCapture && type.StartsWith("Texture", StringComparison.Ordinal) && Clones.ColourMap(name) && ve.HasTexture(id)
        && ve.GetTexture(id) is { } tex && tex.TryCast<Texture2D>() != null)
      {
        maps.Add((id, tex));
      }
    }
    if (vectors.Count + vectors3.Count + gradients.Count + maps.Count > 0)
    {
      return new VfxPart(ve, vectors, vectors3, gradients, null, maps);
    }
    // A Necron effect with nothing colourable but a glow switch: its built-in green glow goes off while recoloured.
    if ((asset.name ?? "").IndexOf("Necron", StringComparison.OrdinalIgnoreCase) >= 0)
    {
      var glow = new List<int>();
      for (var i = 0; i < list.Count; i++)
      {
        var name = list[i].name ?? "";
        var id = Shader.PropertyToID(name);
        if ((list[i].type?.Name ?? "") == "Boolean" && name.IndexOf("glow", StringComparison.OrdinalIgnoreCase) >= 0
          && ve.HasBool(id) && ve.GetBool(id))
        {
          glow.Add(id);
        }
      }
      // The buff's "Main Lightning" strips stay green: their colour is set inside the effect (a tint on the output
      // material's _EmissionColor changed nothing, Dec 20 test).
      if (glow.Count > 0)
      {
        return new VfxPart(ve, vectors, vectors3, gradients, glow);
      }
    }
    return null;
  }

  /// <summary>Every exposed property of a VFX Graph with its value, for the log (to find colours the name filter
  /// misses).</summary>
  internal static string VfxDump(VisualEffect ve)
  {
    var asset = ve.visualEffectAsset;
    if (asset == null)
    {
      return "no asset";
    }
    var list = new Il2CppSystem.Collections.Generic.List<VFXExposedProperty>();
    asset.GetExposedProperties(list);
    var parts = new List<string>();
    for (var i = 0; i < list.Count && parts.Count < 40; i++)
    {
      var name = list[i].name ?? "";
      var type = list[i].type?.Name ?? "?";
      var id = Shader.PropertyToID(name);
      string value;
      try
      {
        value = type switch
        {
          "Vector4" when ve.HasVector4(id) => Hex(ve.GetVector4(id)),
          "Vector3" when ve.HasVector3(id) => Hex(ve.GetVector3(id)),
          "Single" when ve.HasFloat(id) => ve.GetFloat(id).ToString("0.###"),
          "Gradient" when ve.HasGradient(id) => GradSnap.Read(ve.GetGradient(id)) is { } g ? $"gradient sat {g.MaxSaturation():0.##}" : "gradient",
          "Texture" or "Texture2D" when ve.HasTexture(id) => ve.GetTexture(id) is { } tex ? tex.name : "none",
          _ => "",
        };
      }
      catch (Exception)
      {
        value = "?";
      }
      parts.Add($"{name}:{type}{(value != "" ? "=" + value : "")}");
    }
    return $"{asset.name}: " + (parts.Count > 0 ? string.Join(", ", parts) : "no exposed properties");
  }

  static string Hex(Vector4 v) => $"({v.x:0.##},{v.y:0.##},{v.z:0.##},{v.w:0.##})";

  static string Hex(Vector3 v) => $"({v.x:0.##},{v.y:0.##},{v.z:0.##})";

  static bool LooksLikeColour(string name)
  {
    var n = name.ToLowerInvariant();
    return n.Contains("col") || n.Contains("tint") || n.Contains("emiss") || n.Contains("glow");
  }

  /// <summary>Child objects whose own name is on the skip list keep their colours (blood, dust, debris in impacts).
  /// A flamer's "FireSmoke" is its fire (the skorcha's big flame stayed red, Dec 26), not smoke.</summary>
  static bool Skipped(GameObject go, GameObject root) =>
    go != root && SkipName(go.name) && !(Clones.FlameCapture && go.name.Contains("Fire", StringComparison.OrdinalIgnoreCase));

  internal static bool SkipName(string? name) =>
    !string.IsNullOrEmpty(name) && Colours.File.SkipNames.Any(s => s.Length > 0 && name.Contains(s, StringComparison.OrdinalIgnoreCase));

  internal static string NameOf(AbstractPooledVFX e)
  {
    try
    {
      var n = e.CachedGameObjectName;
      if (string.IsNullOrEmpty(n))
      {
        n = e.gameObject.name;
      }
      return (n ?? "").Replace("(Clone)", "").Trim();
    }
    catch (Exception)
    {
      return "";
    }
  }

  /// <summary>Category from the prefab name, for effects spawned with no weapon data.</summary>
  internal static Category? NameCategory(string name)
  {
    var n = name.ToLowerInvariant();
    if (n.Contains("muzzle") || n.Contains("charge") || n.Contains("cooldown") || n.Contains("cool_down"))
    {
      return Category.Muzzle;
    }
    if (n.StartsWith("beam"))
    {
      return Category.Beam;
    }
    if (n.StartsWith("projectile") || n.StartsWith("trail") || n.StartsWith("tracer"))
    {
      return Category.Projectile;
    }
    if (n.StartsWith("impact") || n.StartsWith("explosion"))
    {
      return Category.Impact;
    }
    return null;
  }

  /// <summary>After a config change: every tracked instance shows the colour its last user now resolves to.</summary>
  internal static string ReapplyAll()
  {
    Clones.ForgetPlans();
    var changed = 0;
    foreach (var tr in All.Values.ToList())
    {
      if (tr.Effect == null || tr.Effect.WasCollected)
      {
        continue;
      }
      Target? t = null;
      if (tr.Glow)
      {
        t = NecronGlow.TargetOf(tr.Slot);
      }
      else if (Colours.AnyActive && tr.Category != null && tr.Faction > Faction.Neutral)
      {
        t = Colours.Resolve(tr.Faction, tr.Slot, tr.Category.Value, tr.Kind);
      }
      if (tr.Applied != (t?.Key ?? ""))
      {
        Apply(tr, t);
        changed++;
      }
    }
    return $"{changed} of {All.Count} tracked effect instances updated";
  }

  /// <summary>Every tracked instance back to stock, then the copies freed.</summary>
  internal static string RestoreAll()
  {
    var n = 0;
    foreach (var tr in All.Values)
    {
      if (tr.Effect != null && !tr.Effect.WasCollected && tr.Applied != "")
      {
        Apply(tr, null);
        n++;
      }
    }
    All.Clear();
    Done.Clear();
    Clones.Clear();
    return $"{n} instances back to stock; copies freed";
  }

  internal static void Prune()
  {
    foreach (var kv in All.Where(kv => kv.Value.Effect == null || kv.Value.Effect.WasCollected).ToList())
    {
      All.Remove(kv.Key);
    }
  }

  internal static IEnumerable<Tracked> Instances => All.Values;
}

/// <summary>Round 19 (flamer fire on targets): dev diagnostics behind the bridge. "seen on" notes every effect the pool
/// hands out (name, weapon, category, colour); "dump" lists one live instance's particle systems, renderers and VFX
/// graphs; "scan" lists playing particle systems in the scene by root (pooled or not). Read only.</summary>
internal static class Seen
{
  internal static bool On;

  sealed class Entry
  {
    internal float Time;
    internal string Name = "";
    internal string Guid = "";
    internal string Weapon = "";
    internal string Cat = "";
    internal string Target = "";
    internal Faction Faction;
    internal int Slot;
    internal AbstractPooledVFX? Effect;
  }

  static readonly List<Entry> Recent = new();

  internal static void Note(AbstractPooledVFX effect, string name, string guid, string weapon, string cat, string target, Faction faction, int slot)
  {
    Recent.Add(new Entry { Time = UnityEngine.Time.time, Name = name, Guid = guid, Weapon = weapon, Cat = cat, Target = target, Faction = faction, Slot = slot, Effect = effect });
    if (Recent.Count > 400)
    {
      Recent.RemoveRange(0, Recent.Count - 400);
    }
  }

  internal static string List(string filter)
  {
    var rows = Recent.Where(e => filter == "" || (e.Name + " " + e.Weapon + " " + e.Cat).Contains(filter, StringComparison.OrdinalIgnoreCase))
      .GroupBy(e => $"{e.Name} [{e.Guid}] weapon '{e.Weapon}' {e.Cat} {e.Faction} slot {e.Slot} -> {e.Target}")
      .Select(g => $"{g.Count()}x {g.Key}")
      .ToList();
    return $"{rows.Count} kinds ({Recent.Count} noted, on {On}):\n" + string.Join("\n", rows);
  }

  static string Col(Color c) => $"#{(int)(Mathf.Clamp01(c.r) * 255):X2}{(int)(Mathf.Clamp01(c.g) * 255):X2}{(int)(Mathf.Clamp01(c.b) * 255):X2} s{Hue.Saturation(c):0.00} a{c.a:0.00}";

  static string Path(Transform t, Transform root)
  {
    var parts = new List<string>();
    for (var x = t; x != null && x.Pointer != root.Pointer; x = x.parent)
    {
      parts.Add(x.name);
    }
    parts.Reverse();
    return parts.Count == 0 ? "(root)" : string.Join("/", parts);
  }

  static string Mat(Material? m)
  {
    if (m == null)
    {
      return "no material";
    }
    var sb = new System.Text.StringBuilder();
    sb.Append($"mat '{m.name}' shader '{(m.shader != null ? m.shader.name : "")}'");
    try
    {
      var tex = m.mainTexture;
      sb.Append($" tex '{(tex != null ? tex.name : "")}'");
    }
    catch (Exception)
    {
    }
    foreach (var prop in new[] { "_Color", "_BaseColor", "_TintColor", "_EmissiveColor", "_EmissionColor", "_ColorTint", "_MainColor" })
    {
      if (m.HasProperty(prop))
      {
        sb.Append($" {prop} {Col(m.GetColor(prop))}");
      }
    }
    try
    {
      var names = m.GetTexturePropertyNames();
      for (var i = 0; names != null && i < names.Length; i++)
      {
        var t = m.GetTexture(names[i]);
        if (t != null)
        {
          sb.Append($" {names[i]}='{t.name}'");
        }
      }
    }
    catch (Exception)
    {
    }
    return sb.ToString();
  }

  /// <summary>One live instance (newest noted one whose name matches): every part with its colours and materials.</summary>
  internal static string Dump(string filter)
  {
    var e = Enumerable.Reverse(Recent).FirstOrDefault(x => x.Effect != null && !x.Effect.WasCollected && x.Name.Contains(filter, StringComparison.OrdinalIgnoreCase));
    if (e?.Effect == null)
    {
      return "no live noted effect matches '" + filter + "'";
    }
    var root = e.Effect.gameObject;
    return $"{e.Name} [{e.Guid}] weapon '{e.Weapon}' {e.Cat} -> {e.Target}\n" + Describe(root);
  }

  internal static string Describe(GameObject root)
  {
    var sb = new System.Text.StringBuilder();
    foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
    {
      if (ps == null)
      {
        continue;
      }
      var main = ps.main;
      var sc = main.startColor;
      string start;
      try
      {
        start = $"{sc.m_Mode} {Col(sc.m_ColorMax)} min {Col(sc.m_ColorMin)} sat {Grad.Read(sc).MaxSaturation():0.00}";
      }
      catch (Exception)
      {
        start = "?";
      }
      var col = "";
      if (Modules.Ready)
      {
        foreach (var slot in Modules.All)
        {
          try
          {
            var mg = Modules.Read(ps, slot);
            if (mg != null)
            {
              col += $" {slot} sat {mg.MaxSaturation():0.00}";
            }
          }
          catch (Exception)
          {
          }
        }
      }
      var pr = ps.GetComponent<ParticleSystemRenderer>();
      sb.AppendLine($"ps {Path(ps.transform, root.transform)} active {ps.gameObject.activeInHierarchy} playing {ps.isPlaying} n {ps.particleCount} start {start}{col}; {(pr != null ? pr.renderMode + " " + Mat(pr.sharedMaterial) : "no renderer")}");
    }
    foreach (var r in root.GetComponentsInChildren<Renderer>(true))
    {
      if (r == null || r.TryCast<ParticleSystemRenderer>() != null)
      {
        continue;
      }
      var mats = r.sharedMaterials;
      sb.AppendLine($"renderer {r.GetIl2CppType().Name} {Path(r.transform, root.transform)} enabled {r.enabled}: " + string.Join(" | ", (mats ?? new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(0)).Select(Mat)));
    }
    foreach (var ve in root.GetComponentsInChildren<VisualEffect>(true))
    {
      if (ve == null)
      {
        continue;
      }
      var asset = ve.visualEffectAsset;
      var list = new Il2CppSystem.Collections.Generic.List<VFXExposedProperty>();
      asset?.GetExposedProperties(list);
      var props = new List<string>();
      for (var i = 0; i < list.Count; i++)
      {
        var p = list[i];
        var id = Shader.PropertyToID(p.name ?? "");
        var type = p.type?.Name ?? "";
        var v = type switch
        {
          "Vector4" when ve.HasVector4(id) => Col((Color)ve.GetVector4(id)),
          "Vector3" when ve.HasVector3(id) => Col(new Color(ve.GetVector3(id).x, ve.GetVector3(id).y, ve.GetVector3(id).z)),
          "Gradient" when ve.HasGradient(id) => "grad " + string.Join(",", ve.GetGradient(id).colorKeys.Select(k => Col(k.color).Split(' ')[0])),
          "Texture2D" when ve.HasTexture(id) => "tex '" + (ve.GetTexture(id)?.name ?? "") + "'",
          _ => type,
        };
        props.Add($"{p.name}={v}");
      }
      sb.AppendLine($"vfx {Path(ve.transform, root.transform)} asset '{asset?.name}' alive {ve.aliveParticleCount}: {string.Join("; ", props)}");
    }
    foreach (var l in root.GetComponentsInChildren<Light>(true))
    {
      sb.AppendLine($"light {Path(l.transform, root.transform)} {Col(l.color)} intensity {l.intensity:0.0}");
    }
    return sb.ToString();
  }

  /// <summary>Every playing particle system and VFX graph in the scene, grouped by its root object's name.</summary>
  internal static string Scan(string filter)
  {
    var groups = new Dictionary<string, int>();
    foreach (var ps in UnityEngine.Object.FindObjectsOfType<ParticleSystem>())
    {
      if (ps == null || !ps.isPlaying || ps.particleCount == 0)
      {
        continue;
      }
      var root = ps.transform.root.name + " > " + ps.name;
      if (filter == "" || root.Contains(filter, StringComparison.OrdinalIgnoreCase))
      {
        groups[root] = groups.TryGetValue(root, out var n) ? n + 1 : 1;
      }
    }
    foreach (var ve in UnityEngine.Object.FindObjectsOfType<VisualEffect>())
    {
      if (ve == null || ve.aliveParticleCount == 0)
      {
        continue;
      }
      var root = "vfx " + ve.transform.root.name + " > " + ve.name + " (" + (ve.visualEffectAsset != null ? ve.visualEffectAsset.name : "") + ")";
      if (filter == "" || root.Contains(filter, StringComparison.OrdinalIgnoreCase))
      {
        groups[root] = groups.TryGetValue(root, out var n) ? n + 1 : 1;
      }
    }
    return $"{groups.Count} playing:\n" + string.Join("\n", groups.OrderBy(g => g.Key).Select(g => $"{g.Value}x {g.Key}"));
  }

  /// <summary>The first scene object whose name matches (active only): Describe.</summary>
  internal static string Find(string filter)
  {
    foreach (var ps in UnityEngine.Object.FindObjectsOfType<ParticleSystem>())
    {
      if (ps != null && ps.isPlaying && ps.particleCount > 0 && (ps.transform.root.name + " > " + ps.name).Contains(filter, StringComparison.OrdinalIgnoreCase))
      {
        var root = ps.transform.root.gameObject;
        return root.name + "\n" + Describe(root);
      }
    }
    return "nothing playing matches '" + filter + "'";
  }
}
