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
        kind = weaponKind ?? (cat == Category.Beam ? Category.Beam : Category.Projectile);
        if (weaponKind != null && (cat == Category.Beam || cat == Category.Projectile))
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

    if (tr == null)
    {
      if (target == null)
      {
        return; // never coloured, nothing to put back
      }
      tr = Capture(effect, name, guid);
      All[ptr] = tr;
    }
    tr.Uses++;
    tr.Faction = faction;
    tr.Slot = ctx.Slot;
    tr.Category = cat;
    tr.Kind = kind;
    if (tr.Applied != (target?.Key ?? ""))
    {
      Apply(tr, target);
    }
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
    }
    if (vectors.Count + vectors3.Count + gradients.Count > 0)
    {
      return new VfxPart(ve, vectors, vectors3, gradients);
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

  /// <summary>Child objects whose own name is on the skip list keep their colours (blood, dust, debris in impacts).</summary>
  static bool Skipped(GameObject go, GameObject root) => go != root && SkipName(go.name);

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
