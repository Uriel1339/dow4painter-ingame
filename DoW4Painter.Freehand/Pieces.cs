using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.Freehand;

/// <summary>
/// The Armoury's pieces (DoW4.Armoury, Andreas, Dec 16: "limit free hand to the selected accessory from armoury mod").
/// A piece is a mesh of its own ("Armoury_&lt;pack id&gt;", a child of one of the unit's bones) with a baker of its own
/// (model data "Armoury_&lt;pack id&gt;"), baked by the Armoury after each Painter bake. Freehand paints it like Rem-Forge's
/// helmet: its own paint, drawn when its baker bakes, kept under a key of its own per unit and piece (md5 of
/// "Armoury|&lt;unit's first model GUID&gt;|&lt;pack id&gt;", 32 hex digits, so scheme codes carry it like any part's paint).
/// A stroke stays on the object it starts on (a piece or the unit), and while the Armoury names a piece as picked for
/// painting (PieceParts.Selected, ApiVersion 2) every stroke goes on that piece alone, never on the armour under it.
/// Read by reflection only: without the Armoury nothing here does anything.
/// </summary>
internal static class Pieces
{
  internal const string Prefix = "Armoury_";

  // DoW4.Armoury.PieceParts, looked for once and then every 30 s while it's missing.
  static Type? _api;
  static int _version;
  static float _lookedAt = -100f;
  static MethodInfo? _selected, _rebake, _unpick, _nameOf, _units;
  static float _selectedAt = -1f;
  static string? _selectedNow;

  static Type? Api
  {
    get
    {
      if (_api != null || Time.realtimeSinceStartup - _lookedAt < 30f)
      {
        return _api;
      }
      _lookedAt = Time.realtimeSinceStartup;
      try
      {
        var t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("DoW4.Armoury.PieceParts", false)).FirstOrDefault(x => x != null);
        if (t == null)
        {
          return null;
        }
        _version = t.GetField("ApiVersion", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is int v ? v : 0;
        // ApiVersion 2 (Armoury agent, Dec 16): public static string? Selected(), the pack id of the piece picked for
        // painting (its panel switch "Freehand: this piece only", or every selected pair the piece's own), else null; and
        // public static bool Rebake(string pack), that piece baked again now.
        _selected = _version >= 2 ? Method(t, "Selected", typeof(string), Type.EmptyTypes) : null;
        _rebake = _version >= 2 ? Method(t, "Rebake", typeof(bool), new[] { typeof(string) }) : null;
        // ApiVersion 3 (Armoury agent, Dec 16): public static void Unpick(), the panel's "Freehand: this piece only" off;
        // public static string NameOfPack(string pack), the piece's name for players ("Purity Seal A").
        _unpick = _version >= 3 ? Method(t, "Unpick", typeof(void), Type.EmptyTypes) : null;
        _nameOf = _version >= 3 ? Method(t, "NameOfPack", typeof(string), new[] { typeof(string) }) : null;
        // ApiVersion 5 (Dec 27): public static string[] PaintUnits(IntPtr modelData), the baker ids of the unit a battle bakes
        // a piece for.
        _units = _version >= 5 ? Method(t, "PaintUnits", typeof(string[]), new[] { typeof(IntPtr) }) : null;
        _api = t;
        Plugin.Logger.LogInfo($"Freehand: Armoury pieces found (PieceParts ApiVersion {_version}; picked piece {(_selected != null ? "yes" : "no")}, piece bake {(_rebake != null ? "yes" : "no")})");
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Freehand: Armoury lookup: " + e.Message);
      }
      return _api;
    }
  }

  static MethodInfo? Method(Type t, string name, Type ret, Type[] args)
  {
    var m = t.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, args, null);
    return m != null && m.ReturnType == ret ? m : null;
  }

  /// <summary>The pack id of a piece's mesh, or null for the unit's own meshes. Rigid pieces are MeshRenderers on the
  /// unit's bones; skinned ones (helmets, heads, hoods, arms; Dec 19) SkinnedMeshRenderers beside the model (Surfaces).</summary>
  internal static string? PackOf(Renderer r)
  {
    var n = r.name;
    return n.Length > Prefix.Length && n.StartsWith(Prefix, StringComparison.Ordinal) && (r.TryCast<MeshRenderer>() != null || r.TryCast<SkinnedMeshRenderer>() != null) ? n[Prefix.Length..] : null;
  }

  /// <summary>A baker of the Armoury's (a piece's), by its model data's name.</summary>
  internal static bool Is(ArmyPainterModelBaker? baker)
  {
    if (baker == null || baker.WasCollected)
    {
      return false;
    }
    // Unity's == sees a destroyed model data (the piece was taken off); ?. doesn't.
    var data = baker._modelData;
    return data != null && (data.name ?? "").StartsWith(Prefix, StringComparison.Ordinal);
  }

  static string PackOf(ArmyPainterModelBaker baker) => (baker._modelData?.name ?? "")[Prefix.Length..];

  // The baker each piece baked with last in the Painter, by pack id, and its model data: the Armoury makes both again when
  // the piece's part map changes (Armoury agent, Dec 16), so the latest bake always replaces what is kept here.
  static readonly Dictionary<string, ArmyPainterModelBaker> Seen = new();
  static readonly Dictionary<string, IntPtr> DataOf = new();
  static readonly Dictionary<string, string> Keys = new();

  /// <summary>The bake hook saw a piece bake while the Painter is open. New model data (a new part map): the piece's
  /// masks are read again before the next stroke ("In part", decals over paint).</summary>
  internal static void Baked(ArmyPainterModelBaker baker)
  {
    var pack = PackOf(baker);
    Seen[pack] = baker;
    var data = baker._modelData;
    var ptr = data != null ? data.Pointer : IntPtr.Zero;
    if (DataOf.TryGetValue(pack, out var was) && was != ptr && Key(pack) is { Length: > 0 } key)
    {
      ModelMaps.Forget(key);
      foreach (var mp in Store.InMemory.Where(m => m.Model == key))
      {
        mp.Maps = null;
      }
    }
    DataOf[pack] = ptr;
  }

  /// <summary>The baker of a piece on show, once it baked.</summary>
  internal static ArmyPainterModelBaker? BakerOf(string pack)
  {
    if (Seen.TryGetValue(pack, out var b))
    {
      if (Is(b) && PackOf(b) == pack)
      {
        return b;
      }
      Seen.Remove(pack);
    }
    return null;
  }

  /// <summary>The paint key of a piece of the pack on the unit on show ("" while the unit has no Painter baker).</summary>
  internal static string Key(string pack)
  {
    var unit = Game.Bakers().Select(b => b.AssetGUID ?? "").FirstOrDefault(g => g != "") ?? "";
    return KeyOf(unit, pack);
  }

  static string KeyOf(string unit, string pack)
  {
    if (unit == "" || pack == "")
    {
      return "";
    }
    var text = "Armoury|" + unit + "|" + pack;
    if (Keys.TryGetValue(text, out var key))
    {
      return key;
    }
    key = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    Keys[text] = key;
    return key;
  }

  /// <summary>The key of the paint a piece baker draws ("" for none).</summary>
  internal static string Key(ArmyPainterModelBaker baker) => Is(baker) ? Key(PackOf(baker)) : "";

  /// <summary>Read by the Armoury (by name): this Freehand paints pieces in battle too, so their bakes get its marker.</summary>
  public const bool PaintsInBattle = true;

  /// <summary>The paint of a piece a battle bakes (booni1993, Dec 27: painted pauldrons showed their own colours in
  /// battle): kept under the unit's first model and the pack, as in the Painter. The Armoury names the unit's models;
  /// null without paint there.</summary>
  internal static ModelPaint? BattlePaintOf(string scheme, ArmyPainterModelBaker baker, out string note)
  {
    note = "no unit known";
    if (Api == null || _units == null || baker._modelData is not { } data)
    {
      return null;
    }
    var units = _units.Invoke(null, new object[] { data.Pointer }) as string[] ?? Array.Empty<string>();
    foreach (var unit in units)
    {
      if (Store.Get(scheme, KeyOf(unit, PackOf(baker)), false) is { Empty: false } mp)
      {
        note = "paint of unit " + unit;
        return mp;
      }
    }
    note = $"no paint for {units.Length} unit model(s)";
    return null;
  }

  /// <summary>The pack id of the piece the Armoury has picked for painting (ApiVersion 2), or null.</summary>
  internal static string? Selected()
  {
    if (Api == null || _selected == null)
    {
      return null;
    }
    // Asked by the bar every frame: read at most four times a second.
    if (Time.unscaledTime - _selectedAt < 0.25f)
    {
      return _selectedNow;
    }
    _selectedAt = Time.unscaledTime;
    try
    {
      return _selectedNow = _selected.Invoke(null, null) as string is { Length: > 0 } s ? s : null;
    }
    catch (Exception e)
    {
      Quiet("picked piece: " + (e.InnerException ?? e).Message);
      return null;
    }
  }

  /// <summary>The Armoury's pick for painting alone switched off (ApiVersion 3); false without that call.</summary>
  internal static bool Unpick()
  {
    if (Api == null || _unpick == null)
    {
      return false;
    }
    try
    {
      _unpick.Invoke(null, null);
      _selectedAt = -1f;
      _selectedNow = null;
      return true;
    }
    catch (Exception e)
    {
      Quiet("unpick: " + (e.InnerException ?? e).Message);
      return false;
    }
  }

  static readonly Dictionary<string, string> Names = new();

  /// <summary>A piece's name for players (ApiVersion 3), else its pack id.</summary>
  internal static string NameOf(string pack)
  {
    if (Names.TryGetValue(pack, out var n))
    {
      return n;
    }
    n = pack;
    if (Api != null && _nameOf != null)
    {
      try
      {
        n = _nameOf.Invoke(null, new object[] { pack }) as string is { Length: > 0 } s ? s : pack;
      }
      catch (Exception e)
      {
        Quiet("piece name: " + (e.InnerException ?? e).Message);
      }
      Names[pack] = n;
    }
    return n;
  }

  /// <summary>One piece baked again now (ApiVersion 2); false: the caller asks the Painter for a bake, the Armoury
  /// bakes its pieces after it.</summary>
  internal static bool Rebake(string pack)
  {
    if (Api == null || _rebake == null)
    {
      return false;
    }
    try
    {
      return _rebake.Invoke(null, new object[] { pack }) is true;
    }
    catch (Exception e)
    {
      Quiet("piece bake: " + (e.InnerException ?? e).Message);
      return false;
    }
  }

  static string _told = "";

  static void Quiet(string message)
  {
    if (message != _told)
    {
      _told = message;
      Plugin.Logger.LogInfo("Freehand: Armoury " + message);
    }
  }

  /// <summary>For the dev bridge.</summary>
  internal static string Describe()
  {
    var api = Api == null ? "Armoury not loaded" : $"PieceParts ApiVersion {_version}, picked piece {Selected() ?? "none"}";
    var seen = Seen.Count == 0 ? "no piece baked in the Painter yet" : string.Join(", ", Seen.Keys.Select(p => $"{p} ({(BakerOf(p) == null ? "gone" : Key(p))})"));
    var parts = string.Join(", ", Mesh3D.Current.Where(p => p.Piece != null).Select(p => $"{p.Name}: {(p.PieceBaker != null ? p.Key : "no bake seen yet")}"));
    return $"{api}; {seen}; meshes: {(parts == "" ? "none" : parts)}";
  }
}
