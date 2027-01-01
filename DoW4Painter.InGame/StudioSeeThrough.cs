using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Assets.Code.ArmyPainter;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Factions;
using KingArt.Dow.ArmyPainter;
using KingArt.Dow.Pool;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace DoW4Painter.InGame;

/// <summary>
/// See-through parts (Andreas, Dec 29: "bake in the per piece opacity select"; the first test was for Moloch's capes, Dec 28):
/// each part of a unit (or the whole unit, or the whole army) can be drawn at an opacity from 0 (gone) to 100 (solid), per scheme.
/// The game's unit shader (DoW/Models) has no transparent version, so the triangles of those parts move to a submesh of their
/// own, drawn with the game's HDRP/Lit set to transparent and the unit's own painted maps. One mesh copy per game mesh and
/// rule, one material per painted material and opacity, both shared by every unit that needs them; the game's own meshes and
/// materials stay as they are. In battles each unit gets it by the scheme it wears, as the roll cages do (RollCage), its parts
/// read from the part mask of each level of detail. Presentation only, on this screen.
///
/// Kept as a text per scheme in SchemeExtras (so it is copied, discarded, undone and shared with the scheme):
/// "1;unit:35=3.1,4.*;unit:0=*;*:50=*" = parts of a unit (body part.material type) at 35 %, "*" all of it, unit "*" every unit.
/// </summary>
[HarmonyPatch]
internal static class SeeThrough
{
  internal const string Mod = "dow4painter.seethrough";
  const string Any = "*";
  const int All = -1;

  /// <summary>What the next change is for.</summary>
  internal enum For { Parts, Unit, Army }

  internal static For Scope = For.Parts;

  /// <summary>A scheme's opacities: unit ("*": every unit) to part to percent; a part's -1 is any.</summary>
  sealed class Rules
  {
    internal readonly Dictionary<string, Dictionary<(int Body, int Mat), int>> Units = new(StringComparer.Ordinal);

    internal bool Empty => Units.Count == 0;

    internal Dictionary<(int Body, int Mat), int>? Of(string unit) =>
      Units.TryGetValue(unit, out var u) ? u : Units.TryGetValue(Any, out var a) ? a : null;
  }

  /// <summary>One unit's opacities with their key (the text), shared by everything that shows it.</summary>
  sealed class Look
  {
    internal string Key = "";
    internal Dictionary<(int Body, int Mat), int> Parts = new();
    /// <summary>The same everywhere: no part mask is needed.</summary>
    internal bool Uniform => Parts.Count == 1 && Parts.ContainsKey((All, All));

    internal int At(Vector2Int? part)
    {
      if (part is { } p)
      {
        if (Parts.TryGetValue((p.x, p.y), out var own) || Parts.TryGetValue((p.x, All), out own))
        {
          return own;
        }
      }
      return Parts.TryGetValue((All, All), out var all) ? all : 100;
    }
  }

  sealed class Split
  {
    internal Mesh Src = null!;
    internal string Name = "";
    /// <summary>Null: no triangle of this mesh is see-through, or it can't be done (Why).</summary>
    internal Mesh? Mesh;
    internal int Subs;
    /// <summary>The opacity of each submesh after the game's own.</summary>
    internal int[] Percents = Array.Empty<int>();
    internal string Why = "";
    internal readonly List<(int Stream, ulong Print)> Prints = new();
  }

  sealed class Worn
  {
    internal Renderer R = null!;
    internal Split S = null!;
  }

  static readonly Dictionary<string, (string Text, Rules R)> Parsed = new();
  static readonly Dictionary<string, Look> Looks = new();
  static readonly Dictionary<(int Src, string Look), Split> Splits = new();
  static readonly Dictionary<int, Split> ByCopy = new();
  static readonly Dictionary<(int From, int Percent), (Material From, Material See)> Materials = new();
  /// <summary>Renderers that carry a copy (Painter and battle).</summary>
  static readonly Dictionary<IntPtr, Worn> On = new();
  static readonly Dictionary<IntPtr, (ModelLODController Ctrl, ModelInstance Inst)> Units = new();
  /// <summary>Battle part masks by model data name ("spm_intercessor_LOD3"): a copy on the graphics card until it is read.</summary>
  static readonly Dictionary<string, (byte[] Part, byte[] Mat, int W, int H)> MasksRead = new();
  static readonly Dictionary<string, Texture2D> MasksDue = new();

  /// <summary>A battle mesh on its way from the graphics card. Asked for and picked up frames later, never waited for: Dec 29 a
  /// waiting read (GraphicsBuffer.GetData) while a skirmish loaded held the game's main thread until the PC froze.</summary>
  sealed class Reading
  {
    internal readonly List<(int Stream, GraphicsBuffer Buffer, AsyncGPUReadbackRequest Ask)> Due = new();
    internal readonly SortedDictionary<int, byte[]> Streams = new();
    internal byte[]? Indices;
    internal int Tries;
    internal bool Failed;
    /// <summary>The bytes of the last complete answer, and when to ask again. A mesh the game has just bound can still be on its way
    /// to the graphics card: it came back blank and the copy drew nothing (Dec 29), so two answers in a row have to agree.</summary>
    internal ulong Print;
    internal bool Sure;
    internal int Answers;
    internal float Next;
  }

  static readonly Dictionary<int, Reading> Reads = new();
  static readonly Dictionary<string, (RenderTexture Rt, AsyncGPUReadbackRequest Ask)> MasksAsked = new();
  static readonly HashSet<string> Told = new();
  static float _nextPainter, _nextBattle, _nextWear;
  static string _last = "";
  static int _swaps, _work;
  static bool? _any;

  static readonly int BaseMap = Shader.PropertyToID("_BaseColorMap"), NormalMap = Shader.PropertyToID("_NormalMap"), MaskMap = Shader.PropertyToID("_MaskMap");

  /// <summary>Dev bridge switches to compare looks in the game.</summary>
  static bool _prepass = true;

  // ---- the text ----

  static bool Active => On.Count > 0 || (_any ??= SchemeExtras.AllOf(Mod).Count > 0);

  static Rules Of(string scheme)
  {
    var text = SchemeExtras.Get(Mod, scheme) ?? "";
    if (Parsed.TryGetValue(scheme, out var have) && have.Text == text)
    {
      return have.R;
    }
    var r = Read(text);
    Parsed[scheme] = (text, r);
    return r;
  }

  /// <summary>Reads a scheme's text; it can come from a stranger's code, so anything odd in it is left out.</summary>
  static Rules Read(string text)
  {
    var r = new Rules();
    var bits = text.Split(';', StringSplitOptions.RemoveEmptyEntries);
    if (bits.Length == 0 || bits[0] != "1")
    {
      return r;
    }
    foreach (var bit in bits.Skip(1))
    {
      var colon = bit.IndexOf(':');
      var eq = bit.IndexOf('=');
      if (colon <= 0 || eq <= colon || !int.TryParse(bit[(colon + 1)..eq], NumberStyles.None, CultureInfo.InvariantCulture, out var percent) || percent >= 100 && bit[..colon] == Any)
      {
        continue;
      }
      percent = Math.Clamp(percent, 0, 100);
      var unit = bit[..colon];
      if (!r.Units.TryGetValue(unit, out var parts))
      {
        r.Units[unit] = parts = new();
      }
      foreach (var p in bit[(eq + 1)..].Split(',', StringSplitOptions.RemoveEmptyEntries))
      {
        if (p == Any)
        {
          parts[(All, All)] = percent;
          continue;
        }
        var dot = p.IndexOf('.');
        if (dot > 0 && int.TryParse(p[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out var body) && body < 32)
        {
          if (p[(dot + 1)..] == Any)
          {
            parts[(body, All)] = percent;
          }
          else if (int.TryParse(p[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var mat) && mat < 32)
          {
            parts[(body, mat)] = percent;
          }
        }
      }
      if (parts.Count == 0)
      {
        r.Units.Remove(unit);
      }
    }
    return r;
  }

  static string Write(Dictionary<(int Body, int Mat), int> parts, string unit) =>
    string.Join(";", parts.GroupBy(p => p.Value).OrderBy(g => g.Key).Select(g =>
      $"{unit}:{g.Key.ToString(CultureInfo.InvariantCulture)}=" + string.Join(",", g.Select(p => p.Key).OrderBy(k => k.Body).ThenBy(k => k.Mat)
        .Select(k => k.Body == All ? Any : k.Body.ToString(CultureInfo.InvariantCulture) + "." + (k.Mat == All ? Any : k.Mat.ToString(CultureInfo.InvariantCulture))))));

  static string Write(Rules r) => r.Empty ? "" : "1;" + string.Join(";", r.Units.OrderBy(u => u.Key, StringComparer.Ordinal).Select(u => Write(u.Value, u.Key)));

  /// <summary>A part's own opacity in a scheme's text, -1 when it has none (undo on single parts).</summary>
  internal static int At(string text, string unit, Vector2Int part) =>
    text != "" && Read(text).Units.TryGetValue(unit, out var u) && u.TryGetValue((part.x, part.y), out var v) ? v : -1;

  /// <summary>The text with these opacities on parts of a unit, -1 takes the part's own away.</summary>
  internal static string With(string text, string unit, IEnumerable<(Vector2Int Part, int Percent)> parts)
  {
    var r = Read(text);
    foreach (var (p, percent) in parts)
    {
      if (!r.Units.TryGetValue(unit, out var u))
      {
        if (percent < 0)
        {
          continue;
        }
        r.Units[unit] = u = r.Units.TryGetValue(Any, out var all) ? new(all) : new();
      }
      if (percent < 0)
      {
        u.Remove((p.x, p.y));
      }
      else
      {
        u[(p.x, p.y)] = percent;
      }
      if (u.Count == 0)
      {
        r.Units.Remove(unit);
      }
    }
    return Write(r);
  }

  static Look? LookOf(string? scheme, string unit)
  {
    if (string.IsNullOrEmpty(scheme) || unit == "" || Of(scheme).Of(unit) is not { } parts || parts.Values.All(v => v >= 100))
    {
      return null;
    }
    var key = Write(parts, "");
    if (!Looks.TryGetValue(key, out var look))
    {
      Looks[key] = look = new Look { Key = key, Parts = new(parts) };
    }
    return look;
  }

  // ---- the panel ----

  static string Unit => Studio.Scene?._archetype?.Identifier ?? "";

  const string PiecesStay = "Armoury pieces stay solid: pick a part of the unit";

  /// <summary>A part of the unit, not of an Armoury piece on it.</summary>
  static bool Ours(Vector2Int p) => Studio.ArmouryPieces.NameOf(p) == null;

  static List<Vector2Int> Selected()
  {
    var list = new List<Vector2Int>();
    if (Studio.Scene?.GetSelectedBodyParts() is { } now)
    {
      for (var i = 0; i < now.Count; i++)
      {
        list.Add(now[i]);
      }
    }
    return list;
  }

  /// <summary>The opacity of what the panel is set to; null: several.</summary>
  internal static int? Percent
  {
    get
    {
      if (SchemeExtras.Current is not { } scheme)
      {
        return 100;
      }
      var r = Of(scheme);
      if (Scope == For.Army)
      {
        return r.Units.TryGetValue(Any, out var a) && a.TryGetValue((All, All), out var v) ? v : 100;
      }
      var parts = r.Of(Unit);
      if (parts == null)
      {
        return 100;
      }
      var look = new Look { Parts = parts };
      if (Scope == For.Unit)
      {
        return parts.Count == 1 && look.Uniform ? look.At(null) : null;
      }
      var values = Selected().Select(p => look.At(p)).Distinct().Take(2).ToArray();
      return values.Length == 1 ? values[0] : values.Length == 0 ? 100 : null;
    }
  }

  internal static string ScopeText => Scope switch { For.Unit => "For: the whole unit", For.Army => "For: the whole army", _ => "For: the selected parts" };

  internal static void NextScope() => Scope = (For)(((int)Scope + 1) % 3);

  internal static string Line
  {
    get
    {
      if (SchemeExtras.Current == null)
      {
        return "Works on your own saved schemes";
      }
      if (Scope == For.Parts && Selected() is var now && !now.Any(Ours))
      {
        return now.Count == 0 ? "Select parts on the model first" : PiecesStay;
      }
      return Percent switch { null => "Several opacities", 100 => "Solid", 0 => "Gone (0 %)", var p => $"Opacity {p} %" };
    }
  }

  /// <summary>Sets what the panel is set to: 0 gone to 100 solid, in steps of 5.</summary>
  internal static string Set(int percent)
  {
    if (SchemeExtras.Current is not { } scheme)
    {
      return "See-through parts go with your own saved schemes: pick one, or save this one first";
    }
    percent = Math.Clamp((int)Math.Round(percent / 5f) * 5, 0, 100);
    var r = Read(SchemeExtras.Get(Mod, scheme) ?? "");
    var unit = Unit;
    string what;
    switch (Scope)
    {
      case For.Army:
        r.Units.Clear();
        if (percent < 100)
        {
          r.Units[Any] = new() { [(All, All)] = percent };
        }
        what = "The whole army";
        break;
      case For.Unit:
        if (unit == "")
        {
          return "No unit on show";
        }
        r.Units.Remove(unit);
        if (percent < 100 || r.Units.ContainsKey(Any))
        {
          r.Units[unit] = new() { [(All, All)] = percent };
        }
        what = "The whole unit";
        break;
      default:
      {
        var chosen = Selected();
        var picked = chosen.Where(Ours).ToList();
        if (unit == "" || picked.Count == 0)
        {
          return chosen.Count == 0 ? "Select parts on the model first" : PiecesStay;
        }
        // A unit that so far follows the whole army's setting starts from it.
        var parts = r.Units.TryGetValue(unit, out var own) ? own : r.Units.TryGetValue(Any, out var army) ? new(army) : new();
        r.Units[unit] = parts;
        // "Body part, any material" written out before one of its materials changes.
        var on = Studio.Parts.OnModelParts();
        foreach (var body in picked.Select(p => p.x).Distinct().ToList())
        {
          if (parts.Remove((body, All), out var all))
          {
            foreach (var p in on.Where(p => p.x == body))
            {
              parts.TryAdd((p.x, p.y), all);
            }
          }
        }
        foreach (var p in picked)
        {
          parts[(p.x, p.y)] = percent;
        }
        Shorten(parts, on, r.Units.ContainsKey(Any));
        if (parts.Count == 0)
        {
          r.Units.Remove(unit);
        }
        what = picked.Count == 1 ? Studio.Parts.PartName(picked[0]) : $"{picked.Count} parts";
        break;
      }
    }
    if (!SchemeExtras.Set(Mod, scheme, Write(r)))
    {
      return "Too many different see-through parts in this scheme: use the whole unit or the whole army for some of them";
    }
    _any = null;
    Now();
    return percent >= 100 ? $"{what}: solid again" : percent == 0 ? $"{what}: gone" : $"{what}: {percent} % opacity";
  }

  /// <summary>What the rest has anyway is left out, and a body part with one opacity all over becomes one entry.</summary>
  static void Shorten(Dictionary<(int Body, int Mat), int> parts, HashSet<Vector2Int> on, bool army)
  {
    var rest = parts.TryGetValue((All, All), out var a) ? a : 100;
    foreach (var body in parts.Keys.Where(k => k.Body != All && k.Mat != All).Select(k => k.Body).Distinct().ToList())
    {
      var mats = on.Where(p => p.x == body).Select(p => p.y).ToList();
      var own = parts.Where(p => p.Key.Body == body && p.Key.Mat != All).ToList();
      if (mats.Count > 1 && own.Select(p => p.Value).Distinct().Count() == 1 && mats.All(m => parts.ContainsKey((body, m))))
      {
        foreach (var p in own)
        {
          parts.Remove(p.Key);
        }
        parts[(body, All)] = own[0].Value;
      }
    }
    foreach (var k in parts.Where(p => p.Key != (All, All) && p.Value == rest && !(p.Key.Mat != All && parts.ContainsKey((p.Key.Body, All)))).Select(p => p.Key).ToList())
    {
      parts.Remove(k);
    }
    if (!army && parts.Count == 1 && rest >= 100)
    {
      parts.Remove((All, All));
    }
  }

  /// <summary>Everything in this scheme solid again.</summary>
  internal static string Clear()
  {
    if (SchemeExtras.Current is not { } scheme || SchemeExtras.Get(Mod, scheme) == null)
    {
      return "Nothing is see-through in this scheme";
    }
    SchemeExtras.Set(Mod, scheme, null);
    _any = null;
    Now();
    return "Every unit of this scheme is solid again";
  }

  static void Now()
  {
    _nextPainter = 0f;
    Tick();
  }

  // ---- showing it ----

  /// <summary>The game's (or another feature's) mesh behind a copy of ours; any other mesh as it is.</summary>
  internal static Mesh? SourceOf(Mesh? m) =>
    m != null && ByCopy.TryGetValue(m.GetInstanceID(), out var s) && s.Src != null && !s.Src.WasCollected ? s.Src : m;

  internal static void Tick()
  {
    if (!Active)
    {
      return;
    }
    var now = Time.unscaledTime;
    if (now >= _nextPainter && Driver.PainterOpen && Studio.Model is { } model)
    {
      _nextPainter = now + 0.25f;
      var look = LookOf(SchemeExtras.Current, Unit);
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true))
      {
        if (c.TryCast<Renderer>() is { } r && MeshOf(r) is { } mesh && IsUnit(r, mesh))
        {
          Show(r, look, () => Studio.Parts.PartLookupFor(r), null);
        }
      }
    }
    if (now >= _nextWear)
    {
      _nextWear = now + 0.5f;
      Wear();
    }
    if (Units.Count > 0)
    {
      if (!Driver.BattleLoads)
      {
        ReadMasks();
      }
      PickUp();
      if (now >= _nextBattle)
      {
        _nextBattle = now + 1f;
        _work = 0;
        foreach (var (key, u) in Driver.BattleLoads ? new() : Units.ToList())
        {
          if (u.Ctrl == null || u.Ctrl.WasCollected || u.Inst == null || u.Inst.WasCollected)
          {
            Units.Remove(key);
            continue;
          }
          Apply(u.Ctrl, u.Inst);
        }
        if (_work >= 4 || Reads.Values.Any(x => !x.Sure && !x.Failed))
        {
          // More to make: the next few soon.
          _nextBattle = now + 0.1f;
        }
      }
    }
  }

  static void Once(string text)
  {
    if (Told.Add(text))
    {
      Plugin.Logger.LogInfo("See-through: " + text);
    }
  }

  /// <summary>Only skins drawn with the unit shader: not lights, effects or other mods' pieces.</summary>
  static bool IsUnit(Renderer r, Mesh mesh)
  {
    if (On.ContainsKey(r.Pointer) || ByCopy.ContainsKey(mesh.GetInstanceID()))
    {
      return true;
    }
    var name = r.gameObject.name;
    return !name.StartsWith("Armoury", StringComparison.Ordinal) && r.sharedMaterial?.shader?.name == "DoW/Models";
  }

  static Mesh? MeshOf(Renderer r) => r.TryCast<SkinnedMeshRenderer>() is { } s ? s.sharedMesh : r.GetComponent<MeshFilter>() is { } f ? f.sharedMesh : null;

  static void SetMesh(Renderer r, Mesh m)
  {
    if (r.TryCast<SkinnedMeshRenderer>() is { } s)
    {
      s.sharedMesh = m;
    }
    else if (r.GetComponent<MeshFilter>() is { } f)
    {
      f.sharedMesh = m;
    }
    _swaps++;
  }

  /// <summary>One renderer as its look says: a copy with see-through submeshes, or its own mesh. False: not yet (no part mask).</summary>
  static bool Show(Renderer r, Look? look, Func<Func<Vector2, Vector2Int?>?> parts, ModelLODMeshEntry? entry)
  {
    try
    {
      On.TryGetValue(r.Pointer, out var worn);
      if (MeshOf(r) is not { } mesh || mesh == null)
      {
        // Our copy went away under it: the game's mesh again, and a new copy on the next pass.
        if (worn != null)
        {
          On.Remove(r.Pointer);
          if (worn.S.Src != null && !worn.S.Src.WasCollected)
          {
            SetMesh(r, worn.S.Src);
          }
          Once($"a copy of {worn.S.Name} was gone, unit repaired");
        }
        return true;
      }
      var src = SourceOf(mesh)!;
      // The Armoury hides parts in a copy it makes from the mesh it finds: made from ours, it has our submeshes already.
      if (worn != null && worn.S.Src != null && src == mesh && mesh.GetInstanceID() != worn.S.Src.GetInstanceID() && worn.S.Mesh != null && !worn.S.Src.WasCollected
        && mesh.subMeshCount == worn.S.Mesh.subMeshCount && mesh.vertexCount == worn.S.Mesh.vertexCount && mesh.name == worn.S.Src.name)
      {
        src = worn.S.Src;
      }
      else if (look != null && src == mesh && worn == null)
      {
        src = Pristine(mesh);
      }
      if (look == null)
      {
        if (worn != null || src != mesh)
        {
          if (src != mesh)
          {
            SetMesh(r, src);
          }
          Plain(r, src, entry);
          On.Remove(r.Pointer);
        }
        return true;
      }
      var key = (src.GetInstanceID(), look.Key);
      if (!Splits.TryGetValue(key, out var split) || split.Mesh != null && split.Mesh.WasCollected)
      {
        Func<Vector2, Vector2Int?>? partOf = _ => null;
        if (!look.Uniform && (partOf = parts()) == null)
        {
          return false;
        }
        Reading? read = null;
        if (entry != null && (read = Fetch(src)) == null)
        {
          return false;
        }
        Splits[key] = split = Make(src, look, partOf, read);
        Reads.Remove(src.GetInstanceID());
        if (split.Mesh != null)
        {
          ByCopy[split.Mesh.GetInstanceID()] = split;
        }
        _last = $"{src.name}: {(split.Mesh != null ? $"{split.Percents.Length} see-through group(s)" : split.Why)}";
        if (split.Why != "" && Told.Add(src.name + split.Why))
        {
          Plugin.Logger.LogInfo("See-through: " + _last);
        }
      }
      if (split.Src == null || split.Src.WasCollected)
      {
        // The same mesh of the game, loaded again for another battle.
        split.Src = src;
      }
      if (split.Mesh == null)
      {
        if (worn != null)
        {
          SetMesh(r, src);
          Plain(r, src, entry);
          On.Remove(r.Pointer);
        }
        return true;
      }
      if (worn == null || worn.S != split)
      {
        SetMesh(r, split.Mesh);
        On[r.Pointer] = worn = new Worn { R = r, S = split };
      }
      Dress(r, split, entry);
      return true;
    }
    catch (Exception e)
    {
      _last = $"{r?.name}: {e.Message}";
      if (Told.Add(e.Message))
      {
        Plugin.Logger.LogWarning("See-through: " + _last);
      }
      return true;
    }
  }

  /// <summary>The game's own mesh behind another mod's copy of it in the Painter (the Armoury's, with hidden parts: it hides them
  /// again in ours). A mesh from the game's files has a positive id, one made while the game runs a negative one.</summary>
  static Mesh Pristine(Mesh m)
  {
    if (!Driver.PainterOpen || m.GetInstanceID() > 0 || RollCage.IsCopy(m) || m.name.Contains("RemForge", StringComparison.Ordinal))
    {
      return m;
    }
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Mesh>()))
    {
      if (o.TryCast<Mesh>() is { } x && x.GetInstanceID() > 0 && x.vertexCount == m.vertexCount && x.subMeshCount == m.subMeshCount && x.name == m.name)
      {
        return x;
      }
    }
    return m;
  }

  /// <summary>The unit's painted material: its own when an effect (stealth) draws it with another one for now.</summary>
  static Material? Painted(Renderer r, ModelLODMeshEntry? entry)
  {
    var own = entry?._renderTexture?.Material ?? entry?._material;
    return own != null && !own.WasCollected ? own : r.sharedMaterial;
  }

  static void Dress(Renderer r, Split s, ModelLODMeshEntry? entry)
  {
    var mats = r.sharedMaterials;
    var from = Painted(r, entry);
    if (from == null || mats == null || mats.Length == 0)
    {
      return;
    }
    var want = s.Subs + s.Percents.Length;
    var right = mats.Length == want;
    for (var i = 0; right && i < s.Percents.Length; i++)
    {
      right = mats[s.Subs + i] is { } have && See(from, s.Percents[i]) is { } see && have.Pointer == see.Pointer;
    }
    if (right)
    {
      return;
    }
    var arr = new Il2CppReferenceArray<Material>(want);
    for (var i = 0; i < s.Subs; i++)
    {
      arr[i] = mats[Math.Min(i, mats.Length - 1)];
    }
    for (var i = 0; i < s.Percents.Length; i++)
    {
      arr[s.Subs + i] = See(from, s.Percents[i]) ?? from;
    }
    r.sharedMaterials = arr;
  }

  /// <summary>The game's own number of materials again.</summary>
  static void Plain(Renderer r, Mesh src, ModelLODMeshEntry? entry)
  {
    var mats = r.sharedMaterials;
    var n = Math.Max(1, src.subMeshCount);
    if (mats == null || mats.Length <= n)
    {
      return;
    }
    var arr = new Il2CppReferenceArray<Material>(n);
    for (var i = 0; i < n; i++)
    {
      arr[i] = mats[i];
    }
    r.sharedMaterials = arr;
  }

  /// <summary>The painted material's see-through twin at an opacity (null: the game hasn't loaded the shader).</summary>
  static Material? See(Material from, int percent)
  {
    var key = (from.GetInstanceID(), percent);
    if (Materials.TryGetValue(key, out var have) && have.See != null && !have.See.WasCollected && have.See.shader != null)
    {
      return have.See;
    }
    var shader = Shader.Find("HDRP/Lit");
    if (shader == null)
    {
      if (Told.Add("shader"))
      {
        Plugin.Logger.LogWarning("See-through: the game has no HDRP/Lit shader loaded, parts stay solid");
      }
      return null;
    }
    var m = new Material(shader) { name = $"DoW4Painter_see_{percent}", hideFlags = HideFlags.DontUnloadUnusedAsset };
    void F(string n, float v)
    {
      if (m.HasProperty(n))
      {
        m.SetFloat(n, v);
      }
    }
    F("_SurfaceType", 1f);
    F("_BlendMode", 0f);
    F("_ZWrite", 0f);
    F("_TransparentZWrite", 0f);
    F("_ZTestTransparent", (float)CompareFunction.LessEqual);
    F("_ReceivesSSRTransparent", 0f);
    // Only the nearest surface shows, not the insides of the armour (when the game ships that pass).
    F("_TransparentDepthPrepassEnable", _prepass ? 1f : 0f);
    F("_DoubleSidedEnable", 1f);
    // Highlights fade with the rest: HDRP keeps them at full strength on glass, which left a bright ghost at 10 %.
    F("_EnableBlendModePreserveSpecularLighting", 0f);
    // The painted map's own alpha isn't an opacity. HDRP remaps colour alpha times map alpha, so the range itself is the opacity.
    F("_AlphaRemapMin", percent / 100f);
    F("_AlphaRemapMax", percent / 100f);
    m.SetColor("_BaseColor", new Color(1f, 1f, 1f, percent / 100f));
    Maps(m, from);
    HDMaterial.ValidateMaterial(m);
    Materials[key] = (from, m);
    return m;
  }

  static void Maps(Material m, Material from)
  {
    foreach (var id in new[] { BaseMap, NormalMap, MaskMap })
    {
      var t = from.HasProperty(id) ? from.GetTexture(id) : null;
      var now = m.GetTexture(id);
      if ((t == null ? IntPtr.Zero : t.Pointer) != (now == null ? IntPtr.Zero : now.Pointer))
      {
        m.SetTexture(id, t);
      }
    }
  }

  /// <summary>Twice a second: new paint on the see-through twins, and those of materials the game let go removed.</summary>
  static void Wear()
  {
    foreach (var (key, pair) in Materials.ToList())
    {
      if (pair.From == null || pair.From.WasCollected || pair.See == null || pair.See.WasCollected)
      {
        if (pair.See != null && !pair.See.WasCollected)
        {
          UnityEngine.Object.Destroy(pair.See);
        }
        Materials.Remove(key);
        continue;
      }
      Maps(pair.See, pair.From);
    }
    foreach (var (key, w) in On.ToList())
    {
      if (w.R == null || w.R.WasCollected)
      {
        On.Remove(key);
      }
    }
    if (!Driver.PainterOpen && Units.Count == 0)
    {
      foreach (var key in Reads.Where(x => x.Value.Due.Count == 0).Select(x => x.Key).ToList())
      {
        Reads.Remove(key);
      }
    }
    foreach (var (key, s) in Splits.ToList())
    {
      // A copy a unit still wears stays: the game loads a mesh again under the same id for the next battle.
      if ((s.Src == null || s.Src.WasCollected) && !On.Values.Any(w => w.S == s))
      {
        Splits.Remove(key);
        if (s.Mesh != null && !s.Mesh.WasCollected)
        {
          ByCopy.Remove(s.Mesh.GetInstanceID());
          UnityEngine.Object.Destroy(s.Mesh);
        }
      }
    }
  }

  // ---- the mesh ----

  const MeshUpdateFlags Quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds;

  /// <summary>The mesh with its see-through triangles in submeshes of their own (0 %: collapsed). The game's meshes can't be read on
  /// the CPU: the triangle list and the texture coordinates come back from the graphics card. The copy is a clone of the game's mesh
  /// with only its triangle list in another order: a unit's skeleton binds a mesh by bone names, which only a clone keeps (Dec 29: a
  /// mesh made from scratch was invisible when it was the first one a renderer got).</summary>
  static Split Make(Mesh src, Look look, Func<Vector2, Vector2Int?> partOf, Reading? read = null)
  {
    var s = new Split { Src = src, Name = src.name, Subs = src.subMeshCount };
    Mesh? copy = null;
    try
    {
      if (read is { Failed: true })
      {
        throw new InvalidOperationException("the graphics card didn't give its mesh back, stays solid");
      }
      var n = src.vertexCount;
      Vector2[]? uv = null;
      if (!look.Uniform)
      {
        var stream = UvStream(src);
        uv = Uvs(src, read != null ? read.Streams[stream] : Bytes(src.GetVertexBuffer(stream)), n);
      }
      var wide = src.indexFormat == IndexFormat.UInt32;
      var size = wide ? 4 : 2;
      var ib = read?.Indices ?? Bytes(src.GetIndexBuffer());
      int Index(int at) => wide ? BitConverter.ToInt32(ib, at * 4) : BitConverter.ToUInt16(ib, at * 2);
      // Where each triangle goes: the game's submesh, or a new one per opacity and base vertex.
      var solid = new List<int>[s.Subs];
      var see = new SortedDictionary<(int Percent, int Base), List<int>>();
      var gone = new List<int>();
      var descs = new SubMeshDescriptor[s.Subs];
      var moved = 0;
      for (var sub = 0; sub < s.Subs; sub++)
      {
        var d = descs[sub] = src.GetSubMesh(sub);
        solid[sub] = new List<int>(d.indexCount / 3);
        if (d.topology != MeshTopology.Triangles)
        {
          throw new NotSupportedException("it isn't made of triangles, stays solid");
        }
        if ((d.indexStart + d.indexCount) * size > ib.Length)
        {
          throw new InvalidOperationException("its triangle list came back short, stays solid");
        }
        for (var i = d.indexStart; i + 2 < d.indexStart + d.indexCount; i += 3)
        {
          int a = Index(i) + d.baseVertex, b = Index(i + 1) + d.baseVertex, c = Index(i + 2) + d.baseVertex;
          if (a >= n || b >= n || c >= n)
          {
            throw new InvalidOperationException("its triangle list doesn't match its vertices, stays solid");
          }
          var percent = look.At(uv == null ? null : partOf((uv[a] + uv[b] + uv[c]) / 3f));
          if (percent >= 100)
          {
            solid[sub].Add(i);
            continue;
          }
          moved++;
          if (percent <= 0)
          {
            gone.Add(i);
            continue;
          }
          if (!see.TryGetValue((percent, d.baseVertex), out var list))
          {
            see[(percent, d.baseVertex)] = list = new List<int>();
          }
          list.Add(i);
        }
      }
      if (moved == 0)
      {
        s.Why = "none of its parts is see-through";
        return s;
      }
      var bytes = new byte[ib.Length];
      var at = 0;
      var made = new List<SubMeshDescriptor>();
      void Group(List<int> triangles, SubMeshDescriptor like, int baseVertex, bool whole)
      {
        var start = at;
        foreach (var t in triangles)
        {
          Buffer.BlockCopy(ib, t * size, bytes, at * size, 3 * size);
          at += 3;
        }
        var d = new SubMeshDescriptor(start, at - start, MeshTopology.Triangles) { baseVertex = baseVertex, bounds = whole ? src.bounds : like.bounds };
        (d.firstVertex, d.vertexCount) = whole ? (0, n) : (like.firstVertex, like.vertexCount);
        made.Add(d);
      }
      for (var sub = 0; sub < s.Subs; sub++)
      {
        Group(solid[sub], descs[sub], descs[sub].baseVertex, false);
      }
      foreach (var (key, list) in see)
      {
        Group(list, default, key.Base, true);
      }
      // Hidden triangles aren't in any submesh; the rest of the buffer stays zero.
      copy = UnityEngine.Object.Instantiate(src);
      copy.name = src.name;
      copy.hideFlags = HideFlags.DontUnloadUnusedAsset;
      var to = copy.GetIndexBuffer();
      var from = src.GetIndexBuffer();
      try
      {
        if (to == null || to.count * to.stride != ib.Length)
        {
          throw new InvalidOperationException("the copy's triangle list has another size, stays solid");
        }
        if (from == null || to.GetNativeBufferPtr() == IntPtr.Zero || to.GetNativeBufferPtr() == from.GetNativeBufferPtr())
        {
          throw new InvalidOperationException("the copy has no triangle list of its own, stays solid");
        }
        SetBytes(to, bytes, wide);
      }
      finally
      {
        to?.Dispose();
        from?.Dispose();
      }
      copy.subMeshCount = made.Count;
      for (var i = 0; i < made.Count; i++)
      {
        copy.SetSubMesh(i, made[i], Quiet);
      }
      for (var i = 0; i < made.Count; i++)
      {
        if (copy.subMeshCount != made.Count || copy.GetSubMesh(i).indexCount != made[i].indexCount || copy.GetSubMesh(i).indexStart != made[i].indexStart)
        {
          throw new InvalidOperationException("the copy didn't take its parts, stays solid");
        }
      }
      copy.bounds = src.bounds;
      s.Prints.Add((IndexStream, Print(bytes)));
      s.Mesh = copy;
      s.Percents = see.Keys.Select(k => k.Percent).ToArray();
      return s;
    }
    catch (Exception e)
    {
      if (copy != null)
      {
        UnityEngine.Object.Destroy(copy);
      }
      s.Why = e.Message;
      return s;
    }
  }

  static void SetBytes(GraphicsBuffer to, byte[] bytes, bool wide)
  {
    if (wide)
    {
      var a = new Il2CppStructArray<int>(MemoryMarshal.Cast<byte, int>(bytes).ToArray());
      to.SetData(new Il2CppSystem.Array(a.Pointer));
    }
    else
    {
      var a = new Il2CppStructArray<ushort>(MemoryMarshal.Cast<byte, ushort>(bytes).ToArray());
      to.SetData(new Il2CppSystem.Array(a.Pointer));
    }
  }

  static int UvStream(Mesh src) => src.HasVertexAttribute(VertexAttribute.TexCoord0) ? src.GetVertexAttributeStream(VertexAttribute.TexCoord0)
    : throw new NotSupportedException("it has no texture coordinates, stays solid");

  /// <summary>The first texture coordinates out of the vertex buffer, whatever format the mesh keeps them in.</summary>
  static Vector2[] Uvs(Mesh src, byte[] data, int n)
  {
    var stride = src.GetVertexBufferStride(src.GetVertexAttributeStream(VertexAttribute.TexCoord0));
    var at = src.GetVertexAttributeOffset(VertexAttribute.TexCoord0);
    var format = src.GetVertexAttributeFormat(VertexAttribute.TexCoord0);
    var (size, read) = format switch
    {
      VertexAttributeFormat.Float32 => (4, (Func<int, float>)(i => BitConverter.ToSingle(data, i))),
      VertexAttributeFormat.Float16 => (2, i => (float)BitConverter.ToHalf(data, i)),
      VertexAttributeFormat.UNorm16 => (2, i => BitConverter.ToUInt16(data, i) / 65535f),
      VertexAttributeFormat.SNorm16 => (2, i => Math.Max(-1f, BitConverter.ToInt16(data, i) / 32767f)),
      _ => throw new NotSupportedException($"its texture coordinates are {format}, stays solid"),
    };
    var uv = new Vector2[n];
    for (var i = 0; i < n; i++)
    {
      var o = i * stride + at;
      uv[i] = new Vector2(read(o), read(o + size));
    }
    return uv;
  }

  const int IndexStream = -1, MaxAsked = 6;

  /// <summary>A battle mesh's buffers when they are here (or failed for good); null: asked for, come back later.</summary>
  static Reading? Fetch(Mesh src)
  {
    var id = src.GetInstanceID();
    if (Reads.TryGetValue(id, out var r))
    {
      if (r.Failed || r.Sure)
      {
        return r;
      }
      if (r.Due.Count > 0)
      {
        return null;
      }
      if (r.Indices != null)
      {
        var print = Print(r, out var blank);
        r.Answers++;
        if (!blank && print == r.Print)
        {
          r.Sure = true;
          return r;
        }
        if (r.Answers > 1 || blank)
        {
          Once($"{src.name} ({src.vertexCount} vertices) came back {(blank ? "blank" : "different")}, asked again");
        }
        r.Print = print;
        r.Next = Time.unscaledTime + 0.4f;
        r.Indices = null;
        r.Tries = 0;
        if (r.Answers >= 25)
        {
          r.Failed = true;
          return r;
        }
      }
      if (Time.unscaledTime < r.Next)
      {
        return null;
      }
    }
    else
    {
      Reads[id] = r = new Reading();
    }
    if (Reads.Values.Count(x => x.Due.Count > 0) >= MaxAsked)
    {
      return null;
    }
    r.Tries++;
    r.Streams.Clear();
    r.Indices = null;
    if (src.HasVertexAttribute(VertexAttribute.TexCoord0))
    {
      var stream = UvStream(src);
      var b = src.GetVertexBuffer(stream);
      r.Due.Add((stream, b, AsyncGPUReadback.Request(b)));
    }
    var ib = src.GetIndexBuffer();
    r.Due.Add((IndexStream, ib, AsyncGPUReadback.Request(ib)));
    return null;
  }

  static bool _off;
  static readonly List<(string What, ulong Print, GraphicsBuffer Buffer, AsyncGPUReadbackRequest Ask, string? Said)> Checks = new();

  static ulong Print(byte[] data)
  {
    var h = 14695981039346656037UL;
    foreach (var v in MemoryMarshal.Cast<byte, ulong>(data))
    {
      h = (h ^ v) * 1099511628211UL;
    }
    return h;
  }

  static ulong Print(Reading r, out bool blank)
  {
    var h = 14695981039346656037UL;
    blank = false;
    foreach (var data in r.Streams.OrderBy(x => x.Key).Select(x => x.Value).Append(r.Indices!))
    {
      ulong any = 0;
      foreach (var v in MemoryMarshal.Cast<byte, ulong>(data))
      {
        any |= v;
        h = (h ^ v) * 1099511628211UL;
      }
      blank |= any == 0;
    }
    return h;
  }

  static byte[] Copy(AsyncGPUReadbackRequest q)
  {
    var data = new byte[q.layerDataSize];
    Marshal.Copy(q.GetDataRaw(0), data, 0, data.Length);
    return data;
  }

  /// <summary>Every frame (an answer is only there for the frame it comes in): the buffers and masks that arrived.</summary>
  static void PickUp()
  {
    for (var i = 0; i < Checks.Count; i++)
    {
      var c = Checks[i];
      if (c.Said == null && c.Ask.done)
      {
        var said = "error";
        if (!c.Ask.hasError)
        {
          var data = Copy(c.Ask);
          said = (Print(data) == c.Print ? "as made" : "DIFFERENT") + $", {data.Length} bytes, {data.Count(b => b != 0)} not zero";
        }
        c.Buffer.Dispose();
        Checks[i] = (c.What, c.Print, c.Buffer, c.Ask, said);
      }
    }
    foreach (var r in Reads.Values)
    {
      for (var i = r.Due.Count - 1; i >= 0; i--)
      {
        var (stream, buffer, ask) = r.Due[i];
        if (!ask.done)
        {
          continue;
        }
        r.Due.RemoveAt(i);
        var ok = !ask.hasError;
        if (ok && stream == IndexStream)
        {
          r.Indices = Copy(ask);
        }
        else if (ok)
        {
          r.Streams[stream] = Copy(ask);
        }
        buffer.Dispose();
        if (!ok)
        {
          foreach (var d in r.Due)
          {
            // Still on its way: the buffer has to live until it is done.
            Orphans.Add((d.Buffer, d.Ask));
          }
          r.Due.Clear();
          r.Indices = null;
          r.Failed = r.Tries >= 3;
          break;
        }
      }
    }
    for (var i = Orphans.Count - 1; i >= 0; i--)
    {
      if (Orphans[i].Ask.done)
      {
        Orphans[i].Buffer.Dispose();
        Orphans.RemoveAt(i);
      }
    }
    foreach (var (name, m) in MasksAsked.ToList())
    {
      if (!m.Ask.done)
      {
        continue;
      }
      MasksAsked.Remove(name);
      if (!m.Ask.hasError && m.Rt != null && !m.Rt.WasCollected)
      {
        Keep(name, Copy(m.Ask), m.Rt.width, m.Rt.height);
      }
      else if (Told.Add("mask read " + name))
      {
        Plugin.Logger.LogInfo($"See-through: the part mask of {name} didn't come back, the unit stays solid");
      }
      if (m.Rt != null && !m.Rt.WasCollected)
      {
        m.Rt.Release();
        UnityEngine.Object.Destroy(m.Rt);
      }
    }
  }

  static readonly List<(GraphicsBuffer Buffer, AsyncGPUReadbackRequest Ask)> Orphans = new();

  static byte[] Bytes(GraphicsBuffer b)
  {
    try
    {
      var arr = new Il2CppStructArray<byte>(b.count * b.stride);
      b.GetData(new Il2CppSystem.Array(arr.Pointer));
      return MaskClean.Bytes(arr);
    }
    finally
    {
      b.Dispose();
    }
  }

  // ---- battles ----

  static string? BattleScheme(ModelInstance inst)
  {
    if (SchemeExtras.BattleHook.Stock)
    {
      return null;
    }
    var svc = IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();
    return svc != null && inst.SchemeID is { } id && svc.TryGetScheme(id, out var data) && data != null && !string.IsNullOrEmpty(data.Identifier) ? data.Identifier : null;
  }

  static string UnitOf(ModelInstance inst) =>
    inst.Descriptor?.ArchetypeIdentifier is { Length: > 0 } a ? a : inst.SchemeID?.Archetype ?? "";

  static ModelLODController? Controller(ModelInstance inst)
  {
    var ctrl = inst._modelLODController?._controller?.TryCast<ModelLODController>();
    if (ctrl == null && inst.Instance is { } go && go != null)
    {
      ctrl = go.GetComponentInChildren<ModelLODController>(true);
    }
    return ctrl;
  }

  /// <summary>A battle unit as its scheme says. From a hook of the game's (hook) only with copies that are there already: a new one
  /// is read back from the graphics card, which waits for the next frame, and never while the battle loads.</summary>
  static void Apply(ModelLODController ctrl, ModelInstance inst, bool hook = false)
  {
    if (Driver.PainterOpen || Driver.BattleLoads || ctrl._entries is not { } entries)
    {
      return;
    }
    var look = _off ? null : LookOf(BattleScheme(inst), UnitOf(inst));
    foreach (var e in entries)
    {
      // A few new meshes per pass: each one is read back from the graphics card.
      if (e?.Target is { } r && r != null && MeshOf(r) is { } mesh && (On.ContainsKey(r.Pointer) || look != null) && (!hook && _work < 4 || look == null || Splits.ContainsKey((SourceOf(mesh)!.GetInstanceID(), look.Key))))
      {
        var made = Splits.Count;
        Show(r, look, () => BattleParts(e, r, UnitOf(inst)), e);
        _work += Splits.Count > made ? 1 : 0;
      }
    }
  }

  /// <summary>The parts on a battle renderer's texture: the mask of the model data its material is named after.</summary>
  static Func<Vector2, Vector2Int?>? BattleParts(ModelLODMeshEntry e, Renderer r, string unit)
  {
    var mat = e._material ?? r.sharedMaterial;
    var name = (mat?.name ?? "").Replace(" (Instance)", "");
    if (!MasksRead.TryGetValue(name, out var m))
    {
      var tex = mat != null && mat.HasProperty(BaseMap) ? mat.GetTexture(BaseMap)?.name?.Replace("_BaseColorMap", "") ?? "" : "";
      if (tex == "" || !MasksRead.TryGetValue(tex, out m))
      {
        if (Told.Add("mask " + name))
        {
          Plugin.Logger.LogInfo($"See-through: no part mask yet for {unit} (material '{name}', texture '{tex}'; have {string.Join(", ", MasksRead.Keys.Take(12))})");
        }
        return null;
      }
    }
    return uv =>
    {
      var x = Mathf.Clamp((int)((uv.x - Mathf.Floor(uv.x)) * m.W), 0, m.W - 1);
      var y = Mathf.Clamp((int)((uv.y - Mathf.Floor(uv.y)) * m.H), 0, m.H - 1);
      var part = m.Part[y * m.W + x];
      return part == 255 ? null : new Vector2Int(part, m.Mat[y * m.W + x]);
    };
  }

  /// <summary>Whether a battle model data ("spm_intercessor_LOD3") belongs to a unit some scheme has see-through parts on.</summary>
  static bool WantsMask(string name) =>
    SchemeExtras.AllOf(Mod).Any(s => Of(s.Scheme).Units.Any(u => u.Key != Any && name.StartsWith(u.Key + "_", StringComparison.Ordinal) && u.Value.Any(p => p.Key.Body != All)));

  /// <summary>A battle's model data is gone soon after it baked, so the bake's own command buffer draws a copy of the part mask: one
  /// per name, never drawn into again, released once it is read back.</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.RenderCallback))]
  static void Baking(ArmyPainterModelBaker __instance, CommandBuffer cmd)
  {
    if (!Active || cmd == null || Driver.PainterOpen)
    {
      return;
    }
    try
    {
      if (__instance._modelData is not { } md || md.name is not { Length: > 0 } name || MasksRead.ContainsKey(name) || MasksDue.ContainsKey(name) || MasksAsked.ContainsKey(name)
        || MasksDue.Count >= 48 || md._regionMaskTexture is not { } mask || SchemeExtras.BattleHook.Stock || !WantsMask(name))
      {
        return;
      }
      // A plain copy: a blit here would take the bake's render targets away, and the unit's paint went missing (Dec 29).
      var copy = new Texture2D(mask.width, mask.height, mask.graphicsFormat, TextureCreationFlags.None)
      {
        name = name + "_see_mask", filterMode = FilterMode.Point, hideFlags = HideFlags.DontUnloadUnusedAsset,
      };
      copy.Apply(false, true);
      cmd.CopyTexture(mask, 0, 0, copy, 0, 0);
      MasksDue[name] = copy;
    }
    catch (Exception e)
    {
      if (Told.Add("bake " + e.Message))
      {
        Plugin.Logger.LogInfo("See-through: part mask not copied: " + e.Message);
      }
    }
  }

  /// <summary>One mask a frame asked for; PickUp gets it.</summary>
  static void ReadMasks()
  {
    if (MasksDue.Count == 0)
    {
      return;
    }
    var (name, copy) = MasksDue.First();
    MasksDue.Remove(name);
    if (copy == null || copy.WasCollected)
    {
      return;
    }
    var shrink = Math.Max(1, Math.Max(copy.width, copy.height) / 1024);
    var rt = new RenderTexture(copy.width / shrink, copy.height / shrink, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
    {
      name = copy.name, filterMode = FilterMode.Point, hideFlags = HideFlags.DontUnloadUnusedAsset,
    };
    rt.Create();
    var active = RenderTexture.active;
    Graphics.Blit(copy, rt);
    RenderTexture.active = active;
    MasksAsked[name] = (rt, AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32));
    UnityEngine.Object.Destroy(copy);
  }

  static void Keep(string name, byte[] raw, int w, int h)
  {
    byte[] part = new byte[w * h], mat = new byte[w * h];
    for (var i = 0; i < part.Length; i++)
    {
      var o = i * 4;
      part[i] = raw[o + 3] < 128 ? (byte)255 : (byte)((raw[o] * 31 + 127) / 255);
      mat[i] = (byte)((raw[o + 1] * 31 + 127) / 255);
    }
    MasksRead[name] = (part, mat, w, h);
    _nextBattle = 0f;
  }

  static void Map(ModelInstance inst)
  {
    if (!Active || Driver.PainterOpen)
    {
      return;
    }
    try
    {
      if (Controller(inst) is { } ctrl)
      {
        // Units without see-through parts aren't followed; a new scheme on one comes through here again.
        if (LookOf(BattleScheme(inst), UnitOf(inst)) == null && !(ctrl._entries?.Any(e => e?.Target is { } r && r != null && On.ContainsKey(r.Pointer)) ?? false))
        {
          Units.Remove(ctrl.Pointer);
          return;
        }
        Units[ctrl.Pointer] = (ctrl, inst);
        Apply(ctrl, inst, true);
        _nextBattle = 0f;
      }
    }
    catch (Exception e)
    {
      if (Told.Add("map " + e.Message))
      {
        Plugin.Logger.LogWarning("See-through: unit: " + e.Message);
      }
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.SetupModelLODController))]
  static void SetUp(ModelInstance __instance) => Map(__instance);

  [HarmonyPostfix, HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.RefreshID), new[] { typeof(int), typeof(FactionSchemeID), typeof(string) })]
  static void Refreshed(ModelInstance __instance) => Map(__instance);

  [HarmonyPostfix, HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.RefreshID), new[] { typeof(FactionSchemeID) })]
  static void RefreshedScheme(ModelInstance __instance) => Map(__instance);

  /// <summary>A unit got another level of detail's mesh and material.</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ModelLODController), nameof(ModelLODController.Rebind))]
  static void Rebound(ModelLODController __instance)
  {
    if (Units.Count == 0 || !Units.TryGetValue(__instance.Pointer, out var u) || u.Inst == null || u.Inst.WasCollected)
    {
      return;
    }
    try
    {
      Apply(u.Ctrl, u.Inst, true);
      _nextBattle = 0f;
    }
    catch (Exception e)
    {
      if (Told.Add("rebind " + e.Message))
      {
        Plugin.Logger.LogWarning("See-through: rebind: " + e.Message);
      }
    }
  }

  /// <summary>The game's mesh and materials back before it lets go of a level.</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ModelLODController), nameof(ModelLODController.Unbind))]
  static void Unbinding(ModelLODController __instance, int index)
  {
    if (On.Count == 0)
    {
      return;
    }
    try
    {
      if (__instance._entries is { } entries && index >= 0 && index < entries.Length)
      {
        Off(entries[index]);
      }
    }
    catch (Exception e)
    {
      if (Told.Add("unbind " + e.Message))
      {
        Plugin.Logger.LogWarning("See-through: unbind: " + e.Message);
      }
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.Unbind))]
  static void Unbound(ModelInstance __instance)
  {
    if (Units.Count == 0)
    {
      return;
    }
    try
    {
      if (Controller(__instance) is { } ctrl)
      {
        foreach (var e in ctrl._entries ?? new Il2CppReferenceArray<ModelLODMeshEntry>(0))
        {
          Off(e);
        }
        Units.Remove(ctrl.Pointer);
      }
    }
    catch (Exception e)
    {
      if (Told.Add("unit " + e.Message))
      {
        Plugin.Logger.LogWarning("See-through: unit unbind: " + e.Message);
      }
    }
  }

  static void Off(ModelLODMeshEntry? e)
  {
    if (e?.Target is { } r && r != null && !r.WasCollected && On.ContainsKey(r.Pointer))
    {
      Show(r, null, () => null, e);
    }
  }

  internal static void Start() => SchemeExtras.OnChanged(Mod, _ =>
  {
    _any = null;
    _nextPainter = _nextBattle = 0f;
  });

  // ---- dev bridge ----

  /// <summary>see (what shows) | see set parts|unit|army percent | see clear | see text [text] | see prepass | see mats.</summary>
  internal static string Dev(string arg)
  {
    var a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    switch (a.Length == 0 ? "" : a[0])
    {
      case "set" when a.Length == 3:
        Scope = a[1] switch { "unit" => For.Unit, "army" => For.Army, _ => For.Parts };
        return Set(int.Parse(a[2], CultureInfo.InvariantCulture));
      case "clear":
        return Clear();
      case "text":
        return SchemeExtras.Current is not { } s ? "no saved scheme on show" : a.Length > 1 ? $"{SchemeExtras.Set(Mod, s, a[1])}" : SchemeExtras.Get(Mod, s) ?? "(none)";
      case "off":
        _off = !_off;
        foreach (var u in Units.Values.ToList())
        {
          foreach (var e in u.Ctrl?._entries ?? new Il2CppReferenceArray<ModelLODMeshEntry>(0))
          {
            Off(e);
          }
        }
        return "see-through off " + _off;
      case "remake":
        foreach (var sp in Splits.Values)
        {
          sp.Src = null!;
        }
        Splits.Clear();
        Reads.Clear();
        return "every copy is made again";
      case "bones":
        return string.Join("\n", On.Values.Where(w => w.R != null && !w.R.WasCollected).Select(w =>
        {
          var sm = w.R.TryCast<SkinnedMeshRenderer>();
          var b = sm?.bones;
          var rb = w.R.bounds;
          var src = w.S.Src;
          var me = w.S.Mesh!;
          string Subs(Mesh x) => string.Join(" ", Enumerable.Range(0, x.subMeshCount).Select(i => x.GetSubMesh(i)).Select(d => $"[{d.indexStart}+{d.indexCount} base {d.baseVertex} v {d.firstVertex}+{d.vertexCount}]"));
          return $"{w.R.name} at {w.R.transform.position.x:0.0},{w.R.transform.position.z:0.0} bounds {rb.center.x:0.0},{rb.center.y:0.0},{rb.center.z:0.0} size {rb.size.x:0.0},{rb.size.y:0.0},{rb.size.z:0.0}; root {sm?.rootBone?.name}, bones {b?.Length} ({b?.Count(x => x == null)} null), quality {sm?.quality}, offscreen {sm?.updateWhenOffscreen}, layer {w.R.gameObject.layer} mask {w.R.renderingLayerMask}, off {w.R.forceRenderingOff}, block {w.R.HasPropertyBlock()}\n"
            + $"    ours: {me.vertexCount} v {me.indexFormat} poses {me.bindposes?.Length} layout {me.skinWeightBufferLayout} target {me.vertexBufferTarget} bounds {me.bounds.size.x:0.00},{me.bounds.size.y:0.00} {Subs(me)}\n"
            + (src == null ? "    source gone" : $"    game: {src.vertexCount} v {src.indexFormat} poses {src.bindposes?.Length} layout {src.skinWeightBufferLayout} target {src.vertexBufferTarget} bounds {src.bounds.size.x:0.00},{src.bounds.size.y:0.00} {Subs(src)}");
        }));
      case "verify":
      {
        // First call asks, the next one tells: our copies' buffers against what went into them.
        if (Checks.Count == 0)
        {
          foreach (var sp in Splits.Values.Where(x => x.Mesh != null))
          {
            foreach (var (stream, print) in sp.Prints)
            {
              var b = stream == IndexStream ? sp.Mesh!.GetIndexBuffer() : sp.Mesh!.GetVertexBuffer(stream);
              Checks.Add(($"{sp.Name} {sp.Mesh!.vertexCount} v stream {stream}", print, b, AsyncGPUReadback.Request(b), null));
            }
          }
          return $"{Checks.Count} buffers asked for";
        }
        var t = string.Join("\n", Checks.Select(c => $"{c.What}: {c.Said ?? "not yet"}"));
        if (Checks.All(c => c.Said != null))
        {
          Checks.Clear();
        }
        return t;
      }
      case "worn":
        return string.Join("\n", Units.Values.Where(u => u.Ctrl != null && !u.Ctrl.WasCollected).Take(12).SelectMany(u => (u.Ctrl._entries ?? new Il2CppReferenceArray<ModelLODMeshEntry>(0)).Select((e, i) =>
        {
          if (e?.Target is not { } r || r == null)
          {
            return $"{UnitOf(u.Inst)} {i}: no renderer";
          }
          var mesh = MeshOf(r);
          On.TryGetValue(r.Pointer, out var w);
          return $"{UnitOf(u.Inst)} {i}: {(mesh == null ? "NO MESH" : $"{mesh.name} {mesh.GetInstanceID()} {mesh.vertexCount} v, {mesh.subMeshCount} sub")}, on {r.enabled} seen {r.isVisible}, {(w == null ? "plain" : $"ours {w.S.Mesh?.GetInstanceID()}, source {(w.S.Src == null ? "gone" : "there")}")}, materials {string.Join("/", r.sharedMaterials.Select(m => m?.name + (m != null && m.IsKeywordEnabled("_MODEL_STATE_B") ? " B" : "")))}";
        })));
      case "masks":
        return MasksRead.Count == 0 ? "no battle part masks read" : string.Join("\n", MasksRead.Select(m => $"{m.Key} {m.Value.W}x{m.Value.H}: " + string.Join(" ",
          m.Value.Part.Select((b, i) => (b, mt: m.Value.Mat[i])).Where(x => x.b != 255).GroupBy(x => x).OrderByDescending(g => g.Count()).Take(60).Select(g => $"{g.Key.b}.{g.Key.mt}={g.Count()}"))));
      case "prepass":
        _prepass = !_prepass;
        foreach (var p in Materials.Values)
        {
          UnityEngine.Object.Destroy(p.See);
        }
        Materials.Clear();
        Now();
        return "depth prepass " + _prepass;
      case "mats":
      {
        var l = new List<string>();
        foreach (var w in On.Values.Where(w => w.R != null && !w.R.WasCollected).Take(6))
        {
          foreach (var m in w.R.sharedMaterials)
          {
            l.Add($"{w.R.name}: {m?.name} {m?.shader?.name} q{m?.renderQueue} [{string.Join(" ", m?.shaderKeywords ?? new Il2CppStringArray(0))}] base {(m != null && m.HasProperty(BaseMap) ? m.GetTexture(BaseMap)?.name + " " + m.GetTexture(BaseMap)?.width : "-")}"
              + (m?.shader?.name == "DoW/Models" ? " props " + string.Join(",", Enumerable.Range(0, m.shader.GetPropertyCount()).Select(i => m.shader.GetPropertyName(i))) : ""));
          }
        }
        return l.Count == 0 ? "nothing see-through on screen" : string.Join("\n", l);
      }
    }
    var o = new StringBuilder();
    o.AppendLine($"scheme {SchemeExtras.Current ?? "(none)"} unit {Unit}: {(SchemeExtras.Current is { } cur ? SchemeExtras.Get(Mod, cur) ?? "(solid)" : "")}; panel {ScopeText}, {Line}");
    o.AppendLine($"on {On.Count} renderers, {Splits.Count} meshes looked at ({ByCopy.Count} copies), {Materials.Count} materials, {_swaps} swaps, battle units {Units.Count}, masks {MasksRead.Count} read {MasksDue.Count} due");
    foreach (var s in Splits.Values.Take(20))
    {
      o.AppendLine($"  {s.Src?.name}: {(s.Mesh != null ? string.Join("/", s.Percents) + " %" : s.Why)}");
    }
    o.Append("last: " + _last);
    return o.ToString();
  }
}
