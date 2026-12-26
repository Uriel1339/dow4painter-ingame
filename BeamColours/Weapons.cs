using KingArt.BattleLib.Config;
using KingArt.Config;
using KingArt.VFX;
using KingArt.VisualWeapon;
using UnityEngine.AddressableAssets;

namespace DoW4.BeamColours;

/// <summary>A visual weapon seen firing: its kind, the armies seen using it, and its effect GUIDs.</summary>
internal sealed class WeaponInfo
{
  internal string Name = "";
  internal Category Kind;
  internal bool Melee;
  /// <summary>A flamer (by its name, or one of its effects is a flamethrower's): Category.Flame, not its beam.</summary>
  internal bool Flame;
  internal readonly HashSet<Faction> Factions = new();
  internal readonly HashSet<string> Guids = new();
}

/// <summary>An effect prefab (by Addressables GUID): what it is for, which weapons and armies use it.</summary>
internal sealed class EffectInfo
{
  internal string Guid = "";
  internal string Name = "";
  internal Category Category;
  internal Category Kind;
  /// <summary>Seen as a flamer's effect (Category.Flame for spawns with no weapon context).</summary>
  internal bool Flame;
  internal readonly HashSet<Faction> Factions = new();
  internal readonly HashSet<string> Weapons = new();
}

/// <summary>
/// Learns which effect belongs to which weapon category and army from the game's own visual weapon assets
/// (AbstractVisualWeapon: weapon effect configs and impact assignments), as weapons fire. Read only.
/// </summary>
internal static class Weapons
{
  internal static readonly Dictionary<IntPtr, WeaponInfo> ByWeapon = new();
  internal static readonly Dictionary<string, EffectInfo> ByGuid = new();
  /// <summary>By object pointer; the wrapper is kept so the object (and its pointer) cannot be reused meanwhile.</summary>
  static readonly Dictionary<IntPtr, (AssetReference Ref, string Guid)> GuidCache = new();

  /// <summary>The GUID of an asset reference (cached by object; the references live in long-lived assets).</summary>
  internal static string GuidOf(AssetReference? r)
  {
    if (r == null)
    {
      return "";
    }
    var p = r.Pointer;
    if (GuidCache.TryGetValue(p, out var c))
    {
      return c.Guid;
    }
    string g;
    try
    {
      g = r.AssetGUID ?? "";
    }
    catch (Exception)
    {
      g = "";
    }
    if (GuidCache.Count > 20000)
    {
      GuidCache.Clear();
    }
    GuidCache[p] = (r, g);
    return g;
  }

  /// <summary>Registers a weapon's effects; with a known army, adds the army to the weapon and its effects.</summary>
  internal static WeaponInfo? Register(AbstractVisualWeapon? w, Faction faction)
  {
    if (w == null)
    {
      return null;
    }
    if (!ByWeapon.TryGetValue(w.Pointer, out var info))
    {
      info = Build(w);
      ByWeapon[w.Pointer] = info;
    }
    if (faction > Faction.Neutral && info.Factions.Add(faction))
    {
      foreach (var g in info.Guids)
      {
        if (ByGuid.TryGetValue(g, out var e))
        {
          e.Factions.Add(faction);
        }
      }
    }
    return info;
  }

  /// <summary>Adds the effects of an impact assignment the event carries itself (area-of-effect impacts).</summary>
  internal static void RegisterImpacts(ImpactVFXAssignment? a, WeaponInfo? weapon, Faction faction)
  {
    if (a == null)
    {
      return;
    }
    var kind = weapon?.Kind ?? Category.Projectile;
    foreach (var g in ImpactGuids(a))
    {
      var e = Add(g, Category.Impact, kind, weapon?.Name ?? "area effect");
      weapon?.Guids.Add(g);
      if (faction > Faction.Neutral)
      {
        e.Factions.Add(faction);
      }
    }
  }

  static WeaponInfo Build(AbstractVisualWeapon w)
  {
    var info = new WeaponInfo { Name = SafeName(w) };
    if (w.TryCast<VisualWeaponMelee>() != null)
    {
      // Melee weapons keep their stock look (power weapon glows are not part of this mod).
      info.Melee = true;
      return info;
    }
    info.Kind = w.TryCast<VisualWeaponBeam>() != null ? Category.Beam : Category.Projectile;
    info.Flame = FlameName(info.Name);
    foreach (var list in new[] { w.ShurikenWeaponEffectConfigs, w.VFXGraphWeaponEffectConfigs })
    {
      if (list == null)
      {
        continue;
      }
      for (var i = 0; i < list.Length; i++)
      {
        var c = list[i];
        if (c?.EffectReference == null)
        {
          continue;
        }
        var cat = CategoryOf(c.WeaponEffectType, info.Kind);
        if (cat == null)
        {
          continue;
        }
        var g = GuidOf(c.EffectReference);
        if (g != "")
        {
          Add(g, cat.Value, info.Kind, info.Name).Flame |= info.Flame;
          info.Guids.Add(g);
        }
      }
    }
    // The target's own save effect (InvulnerabilitySaveImpactAssignments) and scorch decals are not the weapon's colour.
    foreach (var a in new[] { w.ShurikenImpactEffectsAssignments, w.VisualEffectImpactAssignments, w.AdditionalImpactAssignments })
    {
      foreach (var g in ImpactGuids(a))
      {
        Add(g, Category.Impact, info.Kind, info.Name).Flame |= info.Flame;
        info.Guids.Add(g);
      }
    }
    return info;
  }

  static IEnumerable<string> ImpactGuids(ImpactVFXAssignment? a)
  {
    var list = new List<string>();
    var arr = a?.ImpactAssignments;
    if (arr == null)
    {
      return list;
    }
    for (var i = 0; i < arr.Length; i++)
    {
      var m = arr[i];
      if (m == null)
      {
        continue;
      }
      var g = GuidOf(m.AssetReference);
      if (g != "")
      {
        list.Add(g);
      }
      var rnd = m.RandomAssetReferences;
      for (var j = 0; rnd != null && j < rnd.Length; j++)
      {
        var r = GuidOf(rnd[j]);
        if (r != "")
        {
          list.Add(r);
        }
      }
    }
    return list;
  }

  static Category? CategoryOf(WeaponEffectType t, Category kind) => t switch
  {
    WeaponEffectType.Projectile => kind,
    WeaponEffectType.ProjectileMiss => kind,
    WeaponEffectType.MuzzleFlash => Category.Muzzle,
    WeaponEffectType.Charging => Category.Muzzle,
    WeaponEffectType.Overheat => Category.Muzzle,
    _ => null, // shell and clip ejection, reload
  };

  static EffectInfo Add(string guid, Category cat, Category kind, string weapon)
  {
    if (!ByGuid.TryGetValue(guid, out var e))
    {
      e = new EffectInfo { Guid = guid, Category = cat, Kind = kind };
      ByGuid[guid] = e;
    }
    e.Weapons.Add(weapon);
    return e;
  }

  /// <summary>A flamer's weapon asset name (flamer, burna, skorcha, pyre, inferno, incinerator); not rocket exhausts.</summary>
  internal static bool FlameName(string name)
  {
    var n = name.ToLowerInvariant();
    return !n.Contains("rocket") && (n.Contains("flame") || n.Contains("burna") || n.Contains("skorcha") || n.Contains("pyre")
      || n.Contains("inferno") || n.Contains("incinerat"));
  }

  /// <summary>A flamethrower effect prefab (Fire_Flamethrower_Flamer, _HeavyFlamer, _Skorcha, _Pyreblaster, _Heatray,
  /// _PhosphorTorch). Not "flame" alone: MuzzleFlash_Bolter_Flame is a bolter's flash.</summary>
  internal static bool FlameEffect(string name) => name.Contains("flamethrower", StringComparison.OrdinalIgnoreCase);

  /// <summary>Marks a weapon a flamer, and its effects with it.</summary>
  internal static void MarkFlame(WeaponInfo w)
  {
    if (w.Flame)
    {
      return;
    }
    w.Flame = true;
    foreach (var g in w.Guids)
    {
      if (ByGuid.TryGetValue(g, out var e))
      {
        e.Flame = true;
      }
    }
    Host.Logger.LogInfo($"Beam Colours: {w.Name} is a flamer (own flamer colour, else stock)");
  }

  /// <summary>The one army known to use a weapon, else Neutral.</summary>
  internal static Faction OnlyFaction(WeaponInfo? w) => w != null && w.Factions.Count == 1 ? w.Factions.First() : Faction.Neutral;

  internal static Faction OnlyFaction(EffectInfo? e) => e != null && e.Factions.Count == 1 ? e.Factions.First() : Faction.Neutral;

  static string SafeName(UnityEngine.Object o)
  {
    try
    {
      return o.name ?? "";
    }
    catch (Exception)
    {
      return "";
    }
  }
}
