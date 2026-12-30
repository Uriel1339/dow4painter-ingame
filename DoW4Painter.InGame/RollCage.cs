using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Assets.Code.ArmyPainter;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.BattleLib.Factions;
using KingArt.Dow.Pool;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// Roll cages off per scheme: the Invictor Tactical Warsuit's (Andreas, Dec 19: "disable tactical warsuit 'roll cage'
/// (with a saved setting that keeps it off in-game)") and the Scout Sentinel's (Dec 19). The first version folded the
/// cage away in the game's own meshes, so every Warsuit lost it; now it goes with the scheme (Andreas, Dec 19: per
/// scheme). Each cage is part of its vehicle's one mesh; its triangles in every render mesh were listed from the game's
/// files (Resources/invictor-cage.json: incendium and twin autocannon, LOD0-5, the tubes and clamps of Painter part
/// "casket"; Resources/sentinel-cage.json: multilas, missile and plasma cannon, LOD0-5, the tube hoop over the cab with
/// its front pillars, rear stubs and padding; the side frames, seat, dashboard and stick stay). For a listed mesh a
/// copy is made once (its vertex and index buffers read back from the graphics card, the game's meshes can't be read on
/// the CPU) with the cage's triangles folded to a point, and a renderer whose scheme has the cage off gets the copy:
/// in the Painter the unit on show with the Painter's scheme, in battles each Warsuit or Sentinel with the scheme its
/// army wears (the scheme the game bakes it with, ArmyPainterSchemeService.TryGetScheme of the unit's ModelSchemeID).
/// The game's own meshes stay as they are. Presentation only, on your screen. A mesh that doesn't match the list (a
/// game update) is left alone and logged. The schemes are kept in BepInEx/config/DoW4Painter/roll-cages.json.
/// </summary>
[HarmonyPatch]
internal static class RollCage
{
  internal enum Kind { Warsuit, Sentinel }

  sealed class Entry
  {
    public Kind Kind;
    public string Name = "";
    public string What = "";
    public int Vertices, Indices;
    public bool Sixteen;
    public ulong Hash;
    public int[][] Runs = Array.Empty<int[]>();
  }

  sealed class Copy
  {
    public Mesh Src = null!;
    public Mesh Mesh = null!;
    public Entry E = null!;
  }

  static readonly string FilePath = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "roll-cages.json");
  static readonly string[] Keys = { "warsuit", "sentinel" };
  static readonly string[] Names = { "Tactical Warsuit", "Scout Sentinel" };

  static List<Entry>? _list;
  static readonly HashSet<int> Counts = new();
  /// <summary>Per kind, the schemes (identifiers) with the cage off.</summary>
  static HashSet<string>[]? _off;
  /// <summary>Meshes looked at (instance id): their list entry, or null when not listed or not matching.</summary>
  static readonly Dictionary<int, Entry?> Seen = new();
  /// <summary>Copies without the cage, by the game mesh's instance id; and the game mesh's id by the copy's.</summary>
  static readonly Dictionary<int, Copy> BySource = new();
  static readonly Dictionary<int, int> ByCopy = new();
  /// <summary>Battle LOD controllers that showed a listed mesh, and each controller's unit.</summary>
  static readonly Dictionary<IntPtr, ModelLODController> Tracked = new();
  static readonly Dictionary<IntPtr, (ModelLODController Ctrl, ModelInstance Inst)> Owners = new();
  static float _nextPainter, _nextBattle, _nextClean, _nextScheme;
  static string? _painterScheme;
  static string _painterTitle = "";
  static int _swaps;
  static string _last = "";

  static HashSet<string>[] Off => _off ??= Load();

  /// <summary>Nothing to do while no scheme has a cage off and no copy was made.</summary>
  static bool Active => Off[0].Count > 0 || Off[1].Count > 0 || BySource.Count > 0;

  /// <summary>Whether the scheme on show in the Painter has this cage off.</summary>
  internal static bool Hidden(Kind k) => Scheme() is { } s && Off[(int)k].Contains(s);

  internal static string Label(Kind k) => (k == Kind.Warsuit ? "Warsuit cage: " : "Sentinel cage: ") + (Hidden(k) ? "off" : "on");

  /// <summary>The cage on or off for the scheme on show in the Painter.</summary>
  internal static void Toggle(Kind k)
  {
    _nextScheme = 0f;
    var id = Scheme();
    if (id == null)
    {
      StudioPanel.Say("Save the scheme first: the roll cage goes on or off per scheme");
      return;
    }
    var set = Off[(int)k];
    var hide = !set.Contains(id);
    if (hide)
    {
      set.Add(id);
    }
    else
    {
      set.Remove(id);
    }
    Save();
    _nextPainter = _nextBattle = 0f;
    Tick();
    var title = _painterTitle == "" ? id : _painterTitle;
    _last = $"{Names[(int)k]} cage {(hide ? "off" : "on")} for {title} ({id})";
    Plugin.Logger.LogInfo("Roll cage: " + _last);
    StudioPanel.Say(hide ? $"{Names[(int)k]} roll cage off for {title}: in the Painter and in battles of armies in this scheme"
      : $"{Names[(int)k]} roll cage back on for {title}");
  }

  /// <summary>For the dev bridge: the schemes with a cage off, the copies made and the units tracked in battles.</summary>
  internal static string Describe()
  {
    var lines = new List<string>
    {
      $"Painter scheme {Scheme() ?? "(none or not saved)"} '{_painterTitle}': warsuit cage {(Hidden(Kind.Warsuit) ? "off" : "on")}, sentinel cage {(Hidden(Kind.Sentinel) ? "off" : "on")}",
      $"warsuit cage off for: {string.Join(", ", Off[0])}",
      $"sentinel cage off for: {string.Join(", ", Off[1])}",
      $"list: {List().Count} meshes; seen {Seen.Count} mesh(es), {Seen.Values.Count(e => e != null)} listed; {_swaps} mesh swap(s)",
    };
    foreach (var c in BySource.Values)
    {
      lines.Add($"copy {c.E.Kind} {c.E.What} ({c.E.Name}, {c.E.Vertices} vertices): game mesh {(c.Src == null || c.Src.WasCollected ? "gone" : c.Src.GetInstanceID().ToString())}, copy {(c.Mesh == null || c.Mesh.WasCollected ? "gone" : c.Mesh.GetInstanceID().ToString())}");
    }
    var shown = 0;
    foreach (var ctrl in Tracked.Values)
    {
      if (ctrl == null || ctrl.WasCollected || shown++ >= 20)
      {
        continue;
      }
      var inst = Owners.TryGetValue(ctrl.Pointer, out var o) ? o.Inst : null;
      var meshes = new List<string>();
      foreach (var entry in ctrl._entries ?? new Il2CppReferenceArray<ModelLODMeshEntry>(0))
      {
        var mesh = entry?.Target is { } r ? MeshOf(r) : null;
        if (mesh != null)
        {
          var id = mesh.GetInstanceID();
          meshes.Add($"{mesh.name}{(ByCopy.ContainsKey(id) ? " (copy, no cage)" : Seen.TryGetValue(id, out var e) && e != null ? " (game's, cage)" : "")}");
        }
      }
      lines.Add($"battle unit {ctrl.gameObject?.name}: scheme {(inst != null ? BattleScheme(inst) ?? "unknown" : "no unit found")}, {string.Join(", ", meshes)}");
    }
    lines.Add("last: " + _last);
    return string.Join("\n", lines);
  }

  static HashSet<string>[] Load()
  {
    var off = new[] { new HashSet<string>(), new HashSet<string>() };
    try
    {
      if (File.Exists(FilePath))
      {
        using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
        for (var k = 0; k < Keys.Length; k++)
        {
          if (doc.RootElement.TryGetProperty(Keys[k], out var ids) && ids.ValueKind == JsonValueKind.Array)
          {
            foreach (var id in ids.EnumerateArray())
            {
              if (id.GetString() is { Length: > 0 } s)
              {
                off[k].Add(s);
              }
            }
          }
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Roll cage: settings unreadable: " + e.Message);
    }
    return off;
  }

  static void Save()
  {
    try
    {
      Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
      var data = new Dictionary<string, string[]>();
      for (var k = 0; k < Keys.Length; k++)
      {
        data[Keys[k]] = Off[k].OrderBy(s => s, StringComparer.Ordinal).ToArray();
      }
      File.WriteAllText(FilePath, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Roll cage: settings not saved: " + e.Message);
    }
  }

  static List<Entry> List()
  {
    if (_list != null)
    {
      return _list;
    }
    _list = new List<Entry>();
    foreach (var (file, kind) in new[] { ("invictor-cage.json", Kind.Warsuit), ("sentinel-cage.json", Kind.Sentinel) })
    {
      try
      {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(file);
        if (s == null)
        {
          continue;
        }
        using var doc = JsonDocument.Parse(s);
        foreach (var e in doc.RootElement.EnumerateArray())
        {
          var entry = new Entry
          {
            Kind = kind,
            Name = e.GetProperty("name").GetString() ?? "",
            What = $"{e.GetProperty("variant").GetString()} LOD{e.GetProperty("lod").GetInt32()}",
            Vertices = e.GetProperty("vertices").GetInt32(),
            Indices = e.GetProperty("indices").GetInt32(),
            Sixteen = e.GetProperty("format").GetString() == "u16",
            Hash = Convert.ToUInt64(e.GetProperty("hash").GetString(), 16),
            Runs = e.GetProperty("triangles").EnumerateArray().Select(r => new[] { r[0].GetInt32(), r[1].GetInt32() }).ToArray(),
          };
          _list.Add(entry);
          Counts.Add(entry.Vertices);
        }
      }
      catch (Exception ex)
      {
        Plugin.Logger.LogWarning($"Roll cage: {file} unreadable: {ex.Message}");
      }
    }
    return _list;
  }

  /// <summary>The scheme the Painter shows (its identifier; null outside the Painter and for a scheme not saved yet),
  /// looked up at most four times a second.</summary>
  static string? Scheme()
  {
    if (Time.unscaledTime < _nextScheme)
    {
      return _painterScheme;
    }
    _nextScheme = Time.unscaledTime + 0.25f;
    var p = Driver.PainterOpen ? Studio.Painter : null;
    var data = p == null ? null : p.InEditMode ? p._workingScheme : p.SelectedPreset?.SchemeData;
    _painterScheme = string.IsNullOrEmpty(data?.Identifier) ? null : data!.Identifier;
    _painterTitle = data?.Title ?? "";
    return _painterScheme;
  }

  /// <summary>The scheme a battle unit wears: what the game bakes it with.</summary>
  static string? BattleScheme(ModelInstance inst)
  {
    try
    {
      // Multiplayer battles keep every unit as the game draws it (Andreas, Dec 19: "all painter customization stuff in
      // multiplayer should be turned off and turned to default"): no scheme, so no cage comes off. Unless [Multiplayer]
      // Painter is on (Dec 22, the Mods in multiplayer menu).
      if (SchemeExtras.BattleHook.Stock)
      {
        return null;
      }
      var svc = IArmyPainterSchemeService.Instance?.TryCast<ArmyPainterSchemeService>();
      return svc != null && svc.TryGetScheme(inst.SchemeID, out var data) && data != null && !string.IsNullOrEmpty(data.Identifier) ? data.Identifier : null;
    }
    catch
    {
      return null;
    }
  }

  static bool IsOff(Kind k, string? scheme) => scheme != null && Off[(int)k].Contains(scheme);

  /// <summary>Every frame (cheap): while a cage is off somewhere, the Painter's unit twice a second and the battle
  /// units that showed a Warsuit or Sentinel mesh every 2 seconds.</summary>
  internal static void Tick()
  {
    if (!Active)
    {
      return;
    }
    var now = Time.unscaledTime;
    if (now >= _nextClean)
    {
      _nextClean = now + 30f;
      Clean();
    }
    if (now >= _nextPainter)
    {
      _nextPainter = now + 0.5f;
      if (Driver.PainterOpen && Studio.Model is { } model)
      {
        var scheme = Scheme();
        foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true))
        {
          var r = c.TryCast<Renderer>();
          if (r != null)
          {
            Swap(r, () => scheme);
          }
        }
      }
    }
    if (now >= _nextBattle && Tracked.Count > 0)
    {
      _nextBattle = now + 2f;
      foreach (var ctrl in Tracked.Values.ToList())
      {
        Apply(ctrl);
      }
    }
  }

  /// <summary>Forgets units and copies the game has done with.</summary>
  static void Clean()
  {
    foreach (var k in Tracked.Where(t => t.Value == null || t.Value.WasCollected).Select(t => t.Key).ToList())
    {
      Tracked.Remove(k);
    }
    foreach (var k in Owners.Where(o => o.Value.Ctrl == null || o.Value.Ctrl.WasCollected || o.Value.Inst == null || o.Value.Inst.WasCollected).Select(o => o.Key).ToList())
    {
      Owners.Remove(k);
    }
    foreach (var (id, c) in BySource.ToList())
    {
      if (c.Src == null || c.Src.WasCollected || c.Mesh == null || c.Mesh.WasCollected)
      {
        // The game released its mesh (its LOD isn't loaded any more): the copy goes too.
        BySource.Remove(id);
        ByCopy.Remove(ByCopy.FirstOrDefault(b => b.Value == id).Key);
        if (c.Mesh != null && !c.Mesh.WasCollected)
        {
          UnityEngine.Object.Destroy(c.Mesh);
        }
      }
    }
  }

  /// <summary>A battle unit's renderers: the copy without the cage when its scheme has it off, the game's mesh
  /// otherwise. In the Painter the Painter's scheme counts.</summary>
  static void Apply(ModelLODController ctrl)
  {
    if (ctrl == null || ctrl.WasCollected || ctrl._entries is not { } entries)
    {
      return;
    }
    if (Driver.BattleLoads)
    {
      Tracked[ctrl.Pointer] = ctrl;
      _nextBattle = 0f;
      return;
    }
    string? scheme = null;
    var known = false;
    string? SchemeOnce()
    {
      if (!known)
      {
        known = true;
        scheme = SchemeOf(ctrl);
      }
      return scheme;
    }
    foreach (var entry in entries)
    {
      if (entry?.Target is { } r && Swap(r, SchemeOnce))
      {
        Tracked[ctrl.Pointer] = ctrl;
      }
    }
  }

  static string? SchemeOf(ModelLODController ctrl)
  {
    if (Driver.PainterOpen && Studio.Model is { } model && ctrl.transform.IsChildOf(model))
    {
      return Scheme();
    }
    return Owners.TryGetValue(ctrl.Pointer, out var o) && o.Inst != null && !o.Inst.WasCollected ? BattleScheme(o.Inst) : null;
  }

  static Mesh? MeshOf(Renderer r)
  {
    if (r.TryCast<SkinnedMeshRenderer>() is { } smr)
    {
      return smr.sharedMesh;
    }
    return r.GetComponent<MeshFilter>() is { } mf ? mf.sharedMesh : null;
  }

  static void SetMesh(Renderer r, Mesh m)
  {
    if (r.TryCast<SkinnedMeshRenderer>() is { } smr)
    {
      smr.sharedMesh = m;
    }
    else if (r.GetComponent<MeshFilter>() is { } mf)
    {
      mf.sharedMesh = m;
    }
    _swaps++;
  }

  internal static bool IsCopy(Mesh m) => ByCopy.ContainsKey(m.GetInstanceID());

  /// <summary>One renderer: true when it shows a Warsuit or Sentinel mesh (the game's or a copy). With see-through parts
  /// (SeeThrough) the mesh behind that copy counts; it is split again after a swap here.</summary>
  static bool Swap(Renderer r, Func<string?> scheme)
  {
    try
    {
      var mesh = SeeThrough.SourceOf(MeshOf(r));
      if (mesh == null)
      {
        return false;
      }
      var id = mesh.GetInstanceID();
      if (ByCopy.TryGetValue(id, out var srcId) && BySource.TryGetValue(srcId, out var made))
      {
        if (!IsOff(made.E.Kind, scheme()) && made.Src != null && !made.Src.WasCollected)
        {
          SetMesh(r, made.Src);
        }
        return true;
      }
      if (EntryOf(mesh, id) is not { } e)
      {
        return false;
      }
      if (IsOff(e.Kind, scheme()) && CopyOf(mesh, id, e) is { } copy)
      {
        SetMesh(r, copy);
      }
      return true;
    }
    catch (Exception ex)
    {
      _last = $"{r?.name}: {ex.Message}";
      Plugin.Logger.LogWarning("Roll cage: " + _last);
      return false;
    }
  }

  /// <summary>The game mesh's original back on a renderer showing a copy.</summary>
  static void Restore(Renderer? r)
  {
    if (r == null || r.WasCollected || SeeThrough.SourceOf(MeshOf(r)) is not { } mesh)
    {
      return;
    }
    if (ByCopy.TryGetValue(mesh.GetInstanceID(), out var srcId) && BySource.TryGetValue(srcId, out var made) && made.Src != null && !made.Src.WasCollected)
    {
      SetMesh(r, made.Src);
    }
  }

  static Entry? EntryOf(Mesh m, int id)
  {
    if (Seen.TryGetValue(id, out var known))
    {
      return known;
    }
    Entry? found = null;
    var list = List();
    if (Counts.Contains(m.vertexCount))
    {
      var name = m.name;
      var indices = 0;
      for (var s = 0; s < m.subMeshCount; s++)
      {
        indices += (int)m.GetIndexCount(s);
      }
      var sixteen = m.indexFormat == UnityEngine.Rendering.IndexFormat.UInt16;
      var candidates = list.Where(e => e.Name == name && e.Vertices == m.vertexCount && e.Indices == indices && e.Sixteen == sixteen).ToList();
      if (candidates.Count > 0)
      {
        var hash = Fnv(ReadIndices(m), indices * (sixteen ? 2 : 4));
        found = candidates.FirstOrDefault(e => e.Hash == hash);
        if (found == null)
        {
          _last = $"{name} ({m.vertexCount} vertices) looks like a {Names[(int)candidates[0].Kind]} mesh but its triangles differ (hash {hash:x16}): left as it is";
          Plugin.Logger.LogWarning("Roll cage: " + _last);
        }
      }
    }
    Seen[id] = found;
    return found;
  }

  const UnityEngine.Rendering.MeshUpdateFlags Quiet = UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices
    | UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds;

  /// <summary>The game mesh's copy without the cage, made the first time it's needed (null when it can't be made: the
  /// reason is logged once and the renderer keeps the game's mesh).</summary>
  static Mesh? CopyOf(Mesh src, int id, Entry e)
  {
    if (BySource.TryGetValue(id, out var made))
    {
      return made.Mesh != null && !made.Mesh.WasCollected ? made.Mesh : null;
    }
    Mesh? copy = null;
    try
    {
      if (src.blendShapeCount > 0)
      {
        throw new NotSupportedException("it has blend shapes");
      }
      var n = src.vertexCount;
      var size = e.Sixteen ? 2 : 4;
      var attrs = src.GetVertexAttributes();
      var fresh = new Mesh { name = src.name, hideFlags = HideFlags.DontUnloadUnusedAsset };
      copy = fresh;
      copy.vertexBufferTarget = src.vertexBufferTarget;
      copy.indexBufferTarget = src.indexBufferTarget;
      copy.SetVertexBufferParams(n, attrs);
      var streams = new SortedSet<int>();
      var skinned = false;
      foreach (var a in attrs)
      {
        streams.Add(a.stream);
        skinned |= a.attribute == UnityEngine.Rendering.VertexAttribute.BlendIndices;
      }
      var hashes = new Dictionary<int, ulong>();
      foreach (var s in streams)
      {
        var stride = src.GetVertexBufferStride(s);
        if (copy.GetVertexBufferStride(s) != stride)
        {
          throw new InvalidOperationException($"stream {s}: stride {copy.GetVertexBufferStride(s)} against the game's {stride}");
        }
        var data = Read(src.GetVertexBuffer(s));
        if (data.Length < n * stride)
        {
          throw new InvalidOperationException($"stream {s}: {data.Length} bytes read, {n * stride} wanted");
        }
        hashes[s] = Fnv(data, n * stride);
        Pinned(data, p => fresh.InternalSetVertexBufferData(s, p, 0, 0, n, stride, Quiet));
      }
      var ib = ReadIndices(src);
      if (Fnv(ib, e.Indices * size) != e.Hash)
      {
        throw new InvalidOperationException("its triangles changed");
      }
      var folded = 0;
      foreach (var run in e.Runs)
      {
        for (var t = run[0]; t < run[0] + run[1]; t++)
        {
          Fold(ib, t, e.Sixteen);
          folded++;
        }
      }
      copy.SetIndexBufferParams(e.Indices, src.indexFormat);
      Pinned(ib, p => fresh.InternalSetIndexBufferData(p, 0, 0, e.Indices, size, Quiet));
      copy.subMeshCount = src.subMeshCount;
      for (var i = 0; i < src.subMeshCount; i++)
      {
        copy.SetSubMesh(i, src.GetSubMesh(i), Quiet);
      }
      var poses = src.bindposes;
      if (skinned && (poses == null || poses.Length == 0))
      {
        throw new InvalidOperationException("its bind poses can't be read");
      }
      if (poses != null && poses.Length > 0)
      {
        copy.bindposes = poses;
      }
      copy.bounds = src.bounds;
      copy.UploadMeshData(true);
      // The graphics card has what was given: the vertex streams as the game's, the index buffer with the cage folded.
      foreach (var (s, h) in hashes)
      {
        if (Fnv(Read(copy.GetVertexBuffer(s)), n * src.GetVertexBufferStride(s)) != h)
        {
          throw new InvalidOperationException($"stream {s} didn't reach the graphics card");
        }
      }
      if (Fnv(ReadIndices(copy), e.Indices * size) != Fnv(ib, e.Indices * size))
      {
        throw new InvalidOperationException("the folded triangles didn't reach the graphics card");
      }
      if (copy.skinWeightBufferLayout != src.skinWeightBufferLayout)
      {
        throw new InvalidOperationException($"skin weights {copy.skinWeightBufferLayout} against the game's {src.skinWeightBufferLayout}");
      }
      BySource[id] = new Copy { Src = src, Mesh = copy, E = e };
      ByCopy[copy.GetInstanceID()] = id;
      _last = $"{Names[(int)e.Kind]} {e.What} ({src.name}): copy made, {folded} triangles hidden";
      Plugin.Logger.LogInfo("Roll cage: " + _last);
      return copy;
    }
    catch (Exception ex)
    {
      if (copy != null)
      {
        UnityEngine.Object.Destroy(copy);
      }
      // Not tried again: the renderer keeps the game's mesh, with the cage.
      Seen[id] = null;
      _last = $"{Names[(int)e.Kind]} {e.What} ({src.name}): no copy, {ex.Message}";
      Plugin.Logger.LogWarning("Roll cage: " + _last);
      return null;
    }
  }

  static void Pinned(byte[] data, Action<IntPtr> use)
  {
    var h = GCHandle.Alloc(data, GCHandleType.Pinned);
    try
    {
      use(h.AddrOfPinnedObject());
    }
    finally
    {
      h.Free();
    }
  }

  /// <summary>A triangle folded onto its first corner: it covers nothing and isn't drawn.</summary>
  static void Fold(byte[] ib, int triangle, bool sixteen)
  {
    var size = sixteen ? 2 : 4;
    var at = triangle * 3 * size;
    if (at + 3 * size > ib.Length)
    {
      return;
    }
    for (var k = 1; k < 3; k++)
    {
      Buffer.BlockCopy(ib, at, ib, at + k * size, size);
    }
  }

  static byte[] ReadIndices(Mesh m) => Read(m.GetIndexBuffer());

  static byte[] Read(GraphicsBuffer b)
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

  /// <summary>FNV-1a 64 of the first bytes of a buffer (the lists' hashes are of the game's index buffers).</summary>
  static ulong Fnv(byte[] data, int length)
  {
    var h = 0xcbf29ce484222325UL;
    var end = Math.Min(length, data.Length);
    for (var i = 0; i < end; i++)
    {
      h = (h ^ data[i]) * 0x100000001b3UL;
    }
    return h;
  }

  // Battle units. A unit's LOD controller gets each LOD's mesh through Rebind; the unit (ModelInstance) knows the
  // scheme the unit wears. The mapping from controller to unit is made when the unit sets its controller up and again
  // when its scheme is set (RefreshID, which ArmyColours also hooks, as a prefix).

  [HarmonyPostfix, HarmonyPatch(typeof(ModelLODController), nameof(ModelLODController.Rebind))]
  static void Rebound(ModelLODController __instance, int index, Mesh mesh)
  {
    if (mesh == null || !Active)
    {
      return;
    }
    using var perf = Perf.Measure(Perf.RollCageHook);
    try
    {
      if (EntryOf(mesh, mesh.GetInstanceID()) != null || ByCopy.ContainsKey(mesh.GetInstanceID()))
      {
        Apply(__instance);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Roll cage: rebind: " + e.Message);
    }
  }

  /// <summary>The game's mesh back before the controller lets go of a LOD (the game knows its meshes, not our copies).</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ModelLODController), nameof(ModelLODController.Unbind))]
  static void Unbinding(ModelLODController __instance, int index)
  {
    if (BySource.Count == 0)
    {
      return;
    }
    try
    {
      var entries = __instance._entries;
      if (entries != null && index >= 0 && index < entries.Length)
      {
        Restore(entries[index]?.Target);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Roll cage: unbind: " + e.Message);
    }
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.SetupModelLODController))]
  static void SetUp(ModelInstance __instance) => Map(__instance, false);

  [HarmonyPostfix, HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.RefreshID), new[] { typeof(int), typeof(FactionSchemeID), typeof(string) })]
  static void Refreshed(ModelInstance __instance) => Map(__instance, true);

  [HarmonyPostfix, HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.RefreshID), new[] { typeof(FactionSchemeID) })]
  static void RefreshedScheme(ModelInstance __instance) => Map(__instance, true);

  /// <summary>A unit going back to the pool: the game's meshes back on its renderers.</summary>
  [HarmonyPrefix, HarmonyPatch(typeof(ModelInstance), nameof(ModelInstance.Unbind))]
  static void Unbound(ModelInstance __instance)
  {
    if (BySource.Count == 0)
    {
      return;
    }
    try
    {
      if (Controller(__instance) is { } ctrl && ctrl._entries is { } entries)
      {
        foreach (var entry in entries)
        {
          Restore(entry?.Target);
        }
        Tracked.Remove(ctrl.Pointer);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Roll cage: unit unbind: " + e.Message);
    }
  }

  static ModelLODController? Controller(ModelInstance inst)
  {
    var ctrl = inst._modelLODController?._controller?.TryCast<ModelLODController>();
    if (ctrl == null && inst.Instance is { } go && go != null)
    {
      ctrl = go.GetComponentInChildren<ModelLODController>(true);
    }
    return ctrl;
  }

  static void Map(ModelInstance inst, bool apply)
  {
    // Cages only go off in the Painter, so a battle that starts with none off stays so: no bookkeeping.
    if (!Active)
    {
      return;
    }
    try
    {
      if (Controller(inst) is not { } ctrl)
      {
        return;
      }
      Owners[ctrl.Pointer] = (ctrl, inst);
      if (apply && Tracked.ContainsKey(ctrl.Pointer))
      {
        Apply(ctrl);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Roll cage: unit: " + e.Message);
    }
  }

  /// <summary>The retired global setting ([Units] WarsuitRollCage, Dec 19 dev build) out of the config file: the cage
  /// is per scheme now and starts on everywhere.</summary>
  internal static void Retire(BepInEx.Configuration.ConfigFile c)
  {
    try
    {
      // OrphanedEntries isn't public in BepInEx 6.
      var orphans = typeof(BepInEx.Configuration.ConfigFile).GetProperty("OrphanedEntries", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(c)
        as Dictionary<BepInEx.Configuration.ConfigDefinition, string>;
      if (orphans != null && orphans.Remove(new BepInEx.Configuration.ConfigDefinition("Units", "WarsuitRollCage")))
      {
        c.Save();
        Plugin.Logger.LogInfo("Roll cage: the old setting [Units] WarsuitRollCage removed (the cage is per scheme now)");
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Roll cage: old setting not removed: " + e.Message);
    }
  }
}
