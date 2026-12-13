using System.Collections;
using System.Reflection;
using BepInEx.Unity.IL2CPP.Utils;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.VFX;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Effects for dioramas (Andreas, Dec 8: "include VFX, e.g. shooting animations, adding explosions"): the game's own
  /// effects, read from its data: impacts and explosions (ImpactVFXAssignment), unit effects such as destruction, damage
  /// and abilities (VisualEffectConfigurations), and weapon effects such as projectiles and muzzle flashes
  /// (WeaponSharedData). Placed effects are parade pieces: Arrange moves, raises and turns them; they replay in a loop
  /// until frozen.
  /// </summary>
  internal static class Effects
  {
    sealed class Entry
    {
      public string Group = "";
      public string Name = "";
      public AssetReferenceGameObject Ref = null!;
      public GameObject? Prefab;
    }

    static readonly List<Entry> Catalog = new();
    static readonly string[] Groups = { "Explosions and impacts", "Unit effects", "Weapon effects" };
    static int _group;
    static int _index;
    static bool _scanned;
    static bool _loading;

    internal static string GroupName => Groups[_group];

    static List<Entry> InGroup => Catalog.Where(e => e.Group == Groups[_group]).ToList();

    internal static string Current
    {
      get
      {
        Scan();
        var list = InGroup;
        if (list.Count == 0)
        {
          return "None found";
        }
        _index = Math.Clamp(_index, 0, list.Count - 1);
        return $"{list[_index].Name} ({_index + 1}/{list.Count})";
      }
    }

    internal static void NextGroup(int by)
    {
      Scan();
      // Groups without effects (weapon data isn't loaded in the Painter) are skipped.
      for (var i = 0; i < Groups.Length; i++)
      {
        _group = (_group + by + Groups.Length) % Groups.Length;
        if (InGroup.Count > 0)
        {
          break;
        }
      }
      _index = 0;
      Warm();
      GridChanged = true;
      if (PreviewMode)
      {
        Show();
      }
    }

    internal static void Next(int by)
    {
      Scan();
      var n = InGroup.Count;
      if (n > 0)
      {
        _index = (_index + by + n) % n;
        Warm();
        GridChanged = true;
        if (PreviewMode)
        {
          Show();
        }
      }
    }

    /// <summary>Loads the chosen effect so its real name shows.</summary>
    static void Warm()
    {
      var list = InGroup;
      if (list.Count > 0 && list[Math.Clamp(_index, 0, list.Count - 1)] is { Prefab: null } e)
      {
        Driver.Instance?.StartCoroutine(Load(e, () => { }));
      }
    }

    /// <summary>Reads the game's effect lists once (they're loaded with the game's data).</summary>
    static void Scan()
    {
      if (_scanned)
      {
        return;
      }
      _scanned = true;
      var seen = new HashSet<string>();
      void Add(string group, string name, AssetReferenceGameObject? r)
      {
        if (r == null || !r.RuntimeKeyIsValid())
        {
          return;
        }
        var key = r.RuntimeKey?.ToString() ?? "";
        if (key == "" || !seen.Add(key))
        {
          return;
        }
        Catalog.Add(new Entry { Group = group, Name = name, Ref = r });
      }
      try
      {
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<KingArt.VFX.ImpactVFXAssignment>()))
        {
          var a = o.Cast<KingArt.VFX.ImpactVFXAssignment>();
          var list = a.ImpactAssignments;
          for (var i = 0; list != null && i < list.Length; i++)
          {
            var m = list[i];
            Add(Groups[0], $"{Pretty(a.name)} · {m.MaterialType}", m.AssetReference);
            var random = m.RandomAssetReferences;
            for (var j = 0; random != null && j < random.Length; j++)
            {
              Add(Groups[0], $"{Pretty(a.name)} · {m.MaterialType} {j + 2}", random[j]);
            }
          }
        }
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<KingArt.VFX.VisualEffectConfigurations>()))
        {
          var c = o.Cast<KingArt.VFX.VisualEffectConfigurations>();
          var list = c.VisualEffectConfiguration;
          for (var i = 0; list != null && i < list.Count; i++)
          {
            var e = list[i];
            var group = e.EffectType is KingArt.VFX.EffectType.Destruction or KingArt.VFX.EffectType.Damage ? Groups[0] : Groups[1];
            Add(group, $"{Pretty(c.name)} · {e.EffectType}{(string.IsNullOrEmpty(e.Name) ? "" : " · " + e.Name)}", e.VisualEffect);
          }
        }
        // Weapon effects: from the weapons loaded now, and those read in battle earlier (WeaponsFile), by their keys.
        WeaponRefs((path, r) => Add(Groups[2], path, r));
        foreach (var (name, key) in Weapons())
        {
          Add(Groups[2], name, new AssetReferenceGameObject(key));
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Studio: effects list: " + e.Message);
      }
      Catalog.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
      Plugin.Logger.LogInfo($"Studio: {Catalog.Count} effects ({string.Join(", ", Groups.Select(g => $"{g} {Catalog.Count(e => e.Group == g)}"))})");
    }

    static readonly string WeaponsFile = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "weapon-effects.json");

    /// <summary>Weapon effects read in battle: shipped with the mod (Resources/weapon-effects.json), plus any read since.</summary>
    static IEnumerable<(string Name, string Key)> Weapons()
    {
      var all = new Dictionary<string, string>();
      void Read(Func<Stream?> open)
      {
        try
        {
          using var s = open();
          if (s != null && System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(s) is { } d)
          {
            foreach (var (k, v) in d)
            {
              all[k] = v;
            }
          }
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo("Studio: weapon effects: " + e.Message);
        }
      }
      Read(() => Assembly.GetExecutingAssembly().GetManifestResourceStream("weapon-effects.json"));
      Read(() => System.IO.File.Exists(WeaponsFile) ? System.IO.File.OpenRead(WeaponsFile) : null);
      return all.Select(kv => (kv.Key, kv.Value));
    }

    /// <summary>The effect references of the weapons loaded now: their visual weapons (muzzle flashes, tracers, beams)
    /// and projectiles.</summary>
    static void WeaponRefs(Action<string, AssetReferenceGameObject> found)
    {
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<KingArt.VisualWeapon.AbstractVisualWeapon>()))
      {
        var w = o.Cast<KingArt.VisualWeapon.AbstractVisualWeapon>();
        foreach (var list in new[] { w.ShurikenWeaponEffectConfigs, w.VFXGraphWeaponEffectConfigs })
        {
          for (var i = 0; list != null && i < list.Length; i++)
          {
            if (list[i]?.EffectReference is { } r)
            {
              found($"{Pretty(w.name)} · {list[i].WeaponEffectType}", r);
            }
          }
        }
      }
      foreach (var p in KingArt.Data.AbstractScriptableData<KingArt.Data.ProjectileData>.AllEntries())
      {
        if (p?.PuppetPrefab != null)
        {
          found(Pretty(p.name) + " · Projectile", p.PuppetPrefab);
        }
      }
    }

    /// <summary>In battle: the effects of every weapon loaded, by name and key, for the Painter's list.</summary>
    internal static string SaveWeapons()
    {
      var found = new Dictionary<string, string>();
      WeaponRefs((path, r) =>
      {
        var key = r.RuntimeKeyIsValid() ? r.RuntimeKey?.ToString() ?? "" : "";
        if (key != "")
        {
          found[path] = key;
        }
      });
      if (found.Count == 0)
      {
        return "No weapon data loaded (start a battle first).";
      }
      var all = Weapons().ToDictionary(x => x.Name, x => x.Key);
      foreach (var (k, v) in found)
      {
        all[k] = v;
      }
      Directory.CreateDirectory(Path.GetDirectoryName(WeaponsFile)!);
      System.IO.File.WriteAllText(WeaponsFile, System.Text.Json.JsonSerializer.Serialize(all.OrderBy(kv => kv.Key).ToDictionary(kv => kv.Key, kv => kv.Value), new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
      _scanned = false;
      Catalog.Clear();
      return $"{found.Count} weapon effects read, {all.Count} saved to {WeaponsFile}";
    }

    /// <summary>Every effect reference in a piece of game data, named by where it sits.</summary>
    static void Walk(object? node, string path, int depth, HashSet<IntPtr> seen, Action<string, AssetReferenceGameObject> found)
    {
      if (node == null || depth > 4)
      {
        return;
      }
      if (node is Il2CppObjectBase ob)
      {
        if (ob.Pointer == IntPtr.Zero || !seen.Add(ob.Pointer))
        {
          return;
        }
        if (ob.TryCast<AssetReferenceGameObject>() is { } r)
        {
          found(path, r);
          return;
        }
        if (ob.TryCast<AssetReference>() != null || (depth > 0 && ob.TryCast<Object>() != null))
        {
          return;
        }
      }
      var type = node.GetType();
      var count = type.GetProperty("Count");
      var item = type.GetProperty("Item");
      if (count?.PropertyType == typeof(int) && item != null)
      {
        var n = (int)count.GetValue(node)!;
        for (var i = 0; i < n && i < 8; i++)
        {
          Walk(item.GetValue(node, new object[] { i }), $"{path} {i + 1}", depth + 1, seen, found);
        }
        return;
      }
      foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
      {
        var t = p.PropertyType;
        if (p.GetIndexParameters().Length > 0 || p.Name.StartsWith("_") || p.Name.Contains("Simulation") || t.IsPrimitive || t.IsEnum || t == typeof(string) || t.Namespace?.StartsWith("System") == true)
        {
          continue;
        }
        object? v;
        try
        {
          v = p.GetValue(node);
        }
        catch (Exception)
        {
          continue;
        }
        Walk(v, path + " · " + p.Name, depth + 1, seen, found);
      }
    }

    static string Pretty(string name) => name.Replace("_", " ").Replace("(Clone)", "").Trim();

    static IEnumerator Load(Entry e, Action then)
    {
      if (e.Prefab != null && !e.Prefab.WasCollected)
      {
        then();
        yield break;
      }
      // Another load first (the name shown for < > and the preview ask for the same effect): wait for it, then use it.
      var queued = 0f;
      while (_loading && queued < 12f)
      {
        queued += Time.unscaledDeltaTime;
        yield return null;
      }
      if (e.Prefab != null && !e.Prefab.WasCollected)
      {
        then();
        yield break;
      }
      _loading = true;
      AsyncOperationHandle<GameObject>? h = null;
      try
      {
        h = e.Ref.LoadAssetAsync<GameObject>();
      }
      catch (Exception ex)
      {
        Plugin.Logger.LogInfo($"Studio: effect {e.Name} didn't load: {ex.Message}");
      }
      var waited = 0f;
      while (h is { } handle && !handle.IsDone && waited < 10f)
      {
        waited += Time.unscaledDeltaTime;
        yield return null;
      }
      _loading = false;
      if (h is { IsDone: true, Status: AsyncOperationStatus.Succeeded } done && done.Result != null)
      {
        e.Prefab = done.Result;
        e.Name = Pretty(e.Prefab.name);
        then();
      }
      else
      {
        StudioPanel.Say("That effect didn't load.");
      }
    }

    /// <summary>For the dev bridge: the effect names of the current group.</summary>
    internal static string List(int count)
    {
      Scan();
      return string.Join(" | ", InGroup.Take(count).Select(e => e.Name));
    }

    /// <summary>For the dev bridge: the first effect whose name has the text, in any group.</summary>
    internal static string Find(string text)
    {
      Scan();
      var e = Catalog.FirstOrDefault(x => x.Name.Contains(text, StringComparison.OrdinalIgnoreCase));
      if (e == null)
      {
        return "not found";
      }
      _group = Array.IndexOf(Groups, e.Group);
      _index = InGroup.IndexOf(e);
      return Current;
    }

    /// <summary>The chosen effect, next to the picked copy (or in front of the model on show).</summary>
    internal static void Place()
    {
      Scan();
      var list = InGroup;
      if (list.Count == 0)
      {
        StudioPanel.Say("No effects found in this group.");
        return;
      }
      var e = list[Math.Clamp(_index, 0, list.Count - 1)];
      // The effect on preview stays where it is.
      if (Parade.KeepPreview(Key(e)))
      {
        return;
      }
      Driver.Instance?.StartCoroutine(Load(e, () => Parade.AddEffect(e.Prefab!, e.Name, Key(e), null, 0f, true)));
    }

    // ---- Preview, grid (Andreas, Dec 13: "a 'preview' button to see what the effect does and how it appears, so you
    // don't constantly click 'place' and then 'clear' ... a scroll table like decals for the effects ... rows of 4") ----

    /// <summary>Preview on: the chosen effect plays where it would go; < >, the grid and the group arrows show the next
    /// one in its place; Place keeps it; Preview again takes it away.</summary>
    internal static bool PreviewMode { get; private set; }

    /// <summary>The grid needs building again (another group).</summary>
    internal static bool GridChanged = true;

    internal static string TogglePreview()
    {
      PreviewMode = !PreviewMode;
      if (!PreviewMode)
      {
        Parade.RemovePreview();
        return "Preview off";
      }
      Show();
      return "Preview on: < > or a name in the list shows each effect; Place keeps the one on show";
    }

    /// <summary>The chosen effect on preview (the one before goes).</summary>
    static void Show()
    {
      Scan();
      var list = InGroup;
      if (list.Count == 0)
      {
        return;
      }
      var e = list[Math.Clamp(_index, 0, list.Count - 1)];
      Parade.RemovePreview();
      Driver.Instance?.StartCoroutine(Load(e, () =>
      {
        if (PreviewMode)
        {
          Parade.RemovePreview();
          Parade.AddEffect(e.Prefab!, e.Name, Key(e), null, 0f, true, preview: true);
        }
      }));
    }

    /// <summary>The names of the group's effects, for the grid.</summary>
    internal static List<string> Names()
    {
      Scan();
      return InGroup.Select(e => e.Name).ToList();
    }

    internal static int Index => _index;

    /// <summary>A name in the grid: chosen, and shown (preview on).</summary>
    internal static void Choose(int index)
    {
      var n = InGroup.Count;
      if (index < 0 || index >= n)
      {
        return;
      }
      _index = index;
      Warm();
      if (!PreviewMode)
      {
        PreviewMode = true;
      }
      Show();
    }

    static string Key(Entry e) => e.Ref.RuntimeKey?.ToString() ?? "";

    /// <summary>A saved diorama's effect: by its key, at its place.</summary>
    internal static void PlaceAt(string key, Vector3 at, float turn, bool playing)
    {
      Scan();
      var e = Catalog.FirstOrDefault(x => Key(x) == key);
      if (e == null)
      {
        Plugin.Logger.LogInfo("Studio: a saved effect isn't in this game's list: " + key);
        return;
      }
      Driver.Instance?.StartCoroutine(Load(e, () => Parade.AddEffect(e.Prefab!, e.Name, key, at, turn, playing)));
    }
  }

  internal static partial class Parade
  {
    static bool _effectsFrozen;

    internal static bool EffectsFrozen => _effectsFrozen;

    /// <summary>An effect in the parade: placed where the picked piece or the model stands, raised a little.</summary>
    internal static void AddEffect(GameObject prefab, string name, string key, Vector3? place, float turn, bool playing, bool preview = false)
    {
      var model = Model;
      var at = place ?? (_selected != null ? _selected.Root.transform.position : model != null ? model.position + model.forward * 1.5f : Vector3.zero);
      var s = new Statue { Root = new GameObject("DoW4Painter_Effect_" + name), IsEffect = true, Placed = true, Size = 2f, Unit = name, Playing = playing, EffectKey = key };
      s.Root.transform.SetParent(Holder(), false);
      s.Root.transform.SetPositionAndRotation(at, Quaternion.Euler(0, turn, 0));
      GameObject go;
      try
      {
        go = Object.Instantiate(prefab, s.Root.transform).Cast<GameObject>();
      }
      catch (Exception ex)
      {
        Object.Destroy(s.Root);
        StudioPanel.Say("That effect couldn't be placed: " + ex.Message);
        return;
      }
      go.transform.localPosition = Vector3.zero;
      // On the model's layer: the Painter's camera leaves out the layer battle effects are on.
      var layer = model != null ? model.gameObject.layer : 0;
      foreach (var t in go.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
      {
        t.gameObject.layer = layer;
      }
      go.SetActive(true);
      if (Statues.Count == 0)
      {
        _origin = at;
      }
      Ground(s);
      Statues.Add(s);
      Replay(s);
      if (_effectsFrozen || !playing)
      {
        Freeze(s, true);
      }
      if (preview)
      {
        s.Preview = true;
        _preview = s;
        StudioPanel.Say($"Preview: {name}. Place keeps it.");
        return;
      }
      _effectPick = Statues.Count(x => x.IsEffect && !x.Preview) - 1;
      StudioPanel.Say($"Effect placed: {name}. Arrange moves it; Remove takes it away.");
    }

    static Statue? _preview;
    static int _effectPick;

    /// <summary>The effect on preview goes away.</summary>
    internal static void RemovePreview()
    {
      if (_preview == null)
      {
        return;
      }
      Statues.Remove(_preview);
      Destroy(_preview);
      if (_selected == _preview)
      {
        _selected = null;
      }
      _preview = null;
    }

    /// <summary>Place with an effect on preview: that one stays (true), placed where it plays.</summary>
    internal static bool KeepPreview(string key)
    {
      if (_preview == null || _preview.EffectKey != key)
      {
        return false;
      }
      _preview.Preview = false;
      _preview = null;
      _effectPick = Statues.Count(x => x.IsEffect && !x.Preview) - 1;
      StudioPanel.Say("Effect placed. The next one you pick shows as a preview again.");
      Effects.GridChanged = true;
      return true;
    }

    static List<Statue> PlacedEffects => Statues.Where(x => x.IsEffect && !x.Preview).ToList();

    /// <summary>"Placed: 2/5 · name": the placed effect the arrows below act on (Andreas, Dec 13: "a list of current
    /// active effects and being able to move them around - similar to the decals and spotlights").</summary>
    internal static string EffectPickedText
    {
      get
      {
        var list = PlacedEffects;
        if (list.Count == 0)
        {
          return "No effects placed";
        }
        _effectPick = Math.Clamp(_effectPick, 0, list.Count - 1);
        return $"Placed {_effectPick + 1}/{list.Count} · {list[_effectPick].Unit}";
      }
    }

    internal static void PickEffect(int by)
    {
      var n = PlacedEffects.Count;
      if (n > 0)
      {
        _effectPick = ((_effectPick + by) % n + n) % n;
        _selected = PlacedEffects[_effectPick];
      }
    }

    /// <summary>The picked effect moved (metres, along the camera's right and forward on the ground; up) or turned.</summary>
    internal static void NudgeEffect(float right, float forward, float up, float turn)
    {
      var list = PlacedEffects;
      if (list.Count == 0)
      {
        StudioPanel.Say("Place an effect first");
        return;
      }
      var s = list[Math.Clamp(_effectPick, 0, list.Count - 1)];
      var cam = Studio.Cam;
      var r = cam != null ? cam.transform.right : Vector3.right;
      var f = cam != null ? cam.transform.forward : Vector3.forward;
      r.y = 0;
      f.y = 0;
      r = r.sqrMagnitude > 1e-4f ? r.normalized : Vector3.right;
      f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
      s.Root.transform.position += r * right + f * forward + Vector3.up * up;
      if (turn != 0)
      {
        s.Root.transform.Rotate(Vector3.up, turn, Space.World);
      }
    }

    internal static void RemovePickedEffect()
    {
      var list = PlacedEffects;
      if (list.Count == 0)
      {
        return;
      }
      var s = list[Math.Clamp(_effectPick, 0, list.Count - 1)];
      Statues.Remove(s);
      Destroy(s);
      if (_selected == s)
      {
        _selected = null;
      }
      _effectPick = Math.Max(0, _effectPick - 1);
      StudioPanel.Say("Effect removed: " + s.Unit);
    }

    /// <summary>Particles that go off when they hit something (artillery shells bursting on landing) get a ground to
    /// land on at the effect's foot: the Painter's stage has nothing for them to hit. A real collider, because the
    /// game leaves only the on/off switch of particle collision in reach.</summary>
    static void Ground(Statue s)
    {
      var collides = false;
      foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<ParticleSystem>(), true))
      {
        collides |= c.Cast<ParticleSystem>().collision.enabled;
      }
      if (!collides)
      {
        return;
      }
      var ground = new GameObject("DoW4Painter_Ground");
      var layer = LayerMask.NameToLayer("Floor");
      ground.layer = layer >= 0 ? layer : 0;
      ground.transform.SetParent(s.Root.transform, false);
      ground.AddComponent<BoxCollider>().size = new Vector3(200f, 0.1f, 200f);
      ground.transform.localPosition = new Vector3(0, -0.05f, 0);
    }

    /// <summary>How long an effect runs: its longest particle system's duration and particle life (at most 10 s).</summary>
    static float EffectLength(Statue s)
    {
      var length = 0.5f;
      foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<ParticleSystem>(), true))
      {
        var main = c.Cast<ParticleSystem>().main;
        length = Mathf.Max(length, main.duration + main.startLifetimeMultiplier);
      }
      return Mathf.Min(length, 10f);
    }

    /// <summary>The effect as it is <paramref name=time/> seconds after it starts, standing still.</summary>
    static void SimulateEffect(Statue s, float time)
    {
      foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<ParticleSystem>(), true))
      {
        var ps = c.Cast<ParticleSystem>();
        // Only the top systems: they take their children (and sub-emitters) along.
        if (ps.transform.parent?.GetComponentInParent(Il2CppType.Of<ParticleSystem>()) != null)
        {
          continue;
        }
        ps.Simulate(time, true, true, true);
        ps.Pause(true);
      }
    }

    static void Replay(Statue s)
    {
      foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<ParticleSystem>(), true))
      {
        var ps = c.Cast<ParticleSystem>();
        ps.Clear(true);
        ps.Play(true);
      }
      foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<VisualEffect>(), true))
      {
        var vfx = c.Cast<VisualEffect>();
        vfx.Reinit();
        vfx.Play();
      }
    }

    static void Freeze(Statue s, bool frozen)
    {
      foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<ParticleSystem>(), true))
      {
        var ps = c.Cast<ParticleSystem>();
        if (frozen)
        {
          ps.Pause(true);
        }
        else
        {
          ps.Play(true);
        }
      }
      foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<VisualEffect>(), true))
      {
        c.Cast<VisualEffect>().pause = frozen;
      }
    }

    /// <summary>All effects stand still (for a picture) or play again.</summary>
    internal static void FreezeEffects()
    {
      _effectsFrozen = !_effectsFrozen;
      foreach (var s in Statues.Where(x => x.IsEffect))
      {
        Freeze(s, _effectsFrozen);
      }
      StudioPanel.Say(_effectsFrozen ? "Effects frozen" : "Effects play again");
    }

    internal static void ClearEffects()
    {
      foreach (var s in Statues.Where(x => x.IsEffect).ToList())
      {
        Statues.Remove(s);
        Destroy(s);
        if (_selected == s)
        {
          _selected = null;
        }
      }
    }

    /// <summary>For the dev bridge: what each placed effect holds and whether it plays.</summary>
    internal static string DescribeEffects()
    {
      var lines = new List<string>();
      foreach (var s in Statues.Where(x => x.IsEffect))
      {
        var ps = s.Root.GetComponentsInChildren(Il2CppType.Of<ParticleSystem>(), true);
        var vfx = s.Root.GetComponentsInChildren(Il2CppType.Of<VisualEffect>(), true);
        var renderers = s.Root.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
        int playing = 0, particles = 0, vfxAlive = 0;
        foreach (var c in ps)
        {
          var p = c.Cast<ParticleSystem>();
          playing += p.isPlaying ? 1 : 0;
          particles += p.particleCount;
        }
        foreach (var c in vfx)
        {
          vfxAlive += c.Cast<VisualEffect>().aliveParticleCount;
        }
        var comps = s.Root.GetComponentsInChildren(Il2CppType.Of<MonoBehaviour>(), true).Select(c => c.GetIl2CppType().Name).Distinct();
        foreach (var c in ps.Take(6))
        {
          var p = c.Cast<ParticleSystem>();
          var r = p.GetComponent(Il2CppType.Of<ParticleSystemRenderer>())?.Cast<ParticleSystemRenderer>();
          lines.Add($"  {p.name}: particles {p.particleCount} collision {p.collision.enabled} subs {p.subEmitters.subEmittersCount} speed {p.main.startSpeedMultiplier:0.#} gravity {p.main.gravityModifierMultiplier:0.#} size {p.main.startSizeMultiplier:0.###} scale {p.transform.lossyScale} space {p.main.simulationSpace} renderer {(r == null ? "none" : $"on {r.enabled} layer {r.gameObject.layer} mode {r.renderMode} shader {r.sharedMaterial?.shader?.name} bounds {r.bounds.size}")}");
        }
        lines.Add($"{s.Unit} at {s.Root.transform.position} active {s.Root.activeInHierarchy}: particle systems {ps.Length} (playing {playing}, particles {particles}), vfx graphs {vfx.Length} (alive {vfxAlive}), renderers {renderers.Length}; scripts {string.Join(", ", comps)}");
      }
      return lines.Count == 0 ? "no effects" : string.Join("\n", lines);
    }

    static float _nextEffectCheck;

    /// <summary>Twice a second: an effect that has played out starts again (unless frozen).</summary>
    static void LoopEffects()
    {
      if (_effectsFrozen || Time.unscaledTime < _nextEffectCheck)
      {
        return;
      }
      _nextEffectCheck = Time.unscaledTime + 0.5f;
      foreach (var s in Statues)
      {
        if (!s.IsEffect || !s.Playing || s.Root == null || s.Root.WasCollected)
        {
          continue;
        }
        var alive = false;
        foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<ParticleSystem>(), true))
        {
          alive |= c.Cast<ParticleSystem>().IsAlive(true);
        }
        foreach (var c in s.Root.GetComponentsInChildren(Il2CppType.Of<VisualEffect>(), true))
        {
          alive |= c.Cast<VisualEffect>().aliveParticleCount > 0;
        }
        if (!alive)
        {
          Replay(s);
        }
      }
    }
  }
}
