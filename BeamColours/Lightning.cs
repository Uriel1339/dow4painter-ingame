using Il2CppInterop.Runtime;
using KingArt.Rendering.MeshSampler;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.VFX;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace DoW4.BeamColours;

/// <summary>
/// The Necron scarab buff's crackles in the army's glow colour (Andreas, Dec 20: "still green effects ... crackles";
/// "custom shader if we need to. I wouldn't hide it, cuz its an important buff visualizer").
/// The crackles are the "Main Lightning" output of the VFX Graph Necron_Scarab_Buff_Mockup (pooled twice:
/// Necron_Scarab_Buff_Mockup and Necron_Scarab_Buff_Scarabs, both in world space at the origin). The effect's colour is
/// fixed inside it (no exposed colour, not in the VFX gradient texture, the output material's colour is ignored), so:
/// - the game's lightning is hidden through its output material's blend state (Zero, One: draws nothing; verified in
///   game Dec 20), the other outputs stay;
/// - the same arcs are drawn again as LineRenderers with the mod's additive shader DoW4BeamColours/Lightning (AssetBundle
///   "dow4-beamcolours" next to the plugin DLL), around the transforms the game feeds the effect
///   (VFXDynamicTransformManager._transforms), with the effect's own Spawnrate, Lifetime and Radius;
/// - each arc takes the glow colour of its transform's army (NecronGlow.TargetOf), stock green for an army without one.
/// Only while some Necron army of the battle has a glow colour (NecronGlow.AnyGlow) and the shader has loaded; otherwise
/// the game's own crackles stay. Multiplayer: never (NecronGlow.On).
/// </summary>
internal static class Lightning
{
  const string BundleName = "dow4-beamcolours";
  const int MaxArcs = 128;
  const int Points = 12;

  // Tuning (bridge "lightning set NAME VALUE").
  internal static float RateScale = 0.6f;
  internal static float Width = 0.1f;
  internal static float Intensity = 30f;
  internal static float Jag = 0.4f;
  internal static float Reach = 1f;
  internal static float Lift = 0.25f;
  /// <summary>Bridge "lightning stock": the game's own crackles, for comparing.</summary>
  internal static bool Disabled;

  static readonly Color StockGreen = new(0.32f, 1f, 0.18f, 1f);

  sealed class Effect
  {
    internal VisualEffect Ve = null!;
    internal VFXDynamicTransformManager? Manager;
    internal readonly Dictionary<IntPtr, float> Next = new();
  }

  sealed class Arc
  {
    internal LineRenderer Line = null!;
    internal bool Alive;
    internal float Born, Life, NextJitter;
    internal Vector3 From, To;
    internal Color Colour;
    internal string Key = "";
  }

  static readonly Dictionary<IntPtr, Effect> Effects = new();
  static readonly Dictionary<IntPtr, (Material M, float Src, float Dst)> Hidden = new();
  static readonly List<Arc> Arcs = new();
  static readonly Dictionary<string, Material> Materials = new();
  static readonly Dictionary<IntPtr, int> Slots = new();
  static readonly Vector3[] Buffer = new Vector3[Points];
  static GameObject? _root;
  static float _nextLook;
  static IntPtr _battle;
  static bool _logged;

  static AssetBundleCreateRequest? _bundleLoad;
  static AssetBundle? _bundle;
  static AssetBundleRequest? _materialLoad;
  static Material? _material;
  internal static string Failed = "";

  internal static int Drawn => Arcs.Count(a => a.Alive);

  /// <summary>Every frame (Engine.Tick).</summary>
  internal static void Tick()
  {
    var battle = Battle.Game?.Pointer ?? IntPtr.Zero;
    if (battle != _battle)
    {
      Clear();
      _battle = battle;
    }
    if (battle == IntPtr.Zero)
    {
      return;
    }
    var want = !Disabled && NecronGlow.On && NecronGlow.AnyGlow && Failed == "";
    if (want && !Loaded())
    {
      want = false;
    }
    if (Time.unscaledTime >= _nextLook)
    {
      _nextLook = Time.unscaledTime + 1f;
      Look(want);
    }
    if (!want)
    {
      if (Hidden.Count > 0)
      {
        Restore();
      }
      Animate(true);
      return;
    }
    Spawn();
    Animate(false);
  }

  /// <summary>Once a second: the scarab buff effects of the battle, their lightning hidden while ours is drawn.</summary>
  static void Look(bool want)
  {
    foreach (var obj in Object.FindObjectsByType(Il2CppType.Of<VisualEffect>(), FindObjectsSortMode.None))
    {
      var ve = obj.TryCast<VisualEffect>();
      if (ve == null || !(ve.name ?? "").Contains("Scarab_Buff") || Effects.ContainsKey(ve.Pointer))
      {
        continue;
      }
      var e = new Effect { Ve = ve, Manager = ve.GetComponent<VFXDynamicTransformManager>() };
      Effects[ve.Pointer] = e;
      if (!_logged)
      {
        _logged = true;
        Host.Logger.LogInfo($"Beam Colours: Necron lightning: {ve.name} fed by {(e.Manager != null ? "its transform manager" : "nothing found")};"
          + $" shader {(_material != null ? "loaded" : Failed == "" ? "loading" : Failed)}");
      }
    }
    foreach (var kv in Effects.ToList())
    {
      var ve = kv.Value.Ve;
      if (ve == null || ve.WasCollected)
      {
        Effects.Remove(kv.Key);
        continue;
      }
      if (want)
      {
        Hide(ve);
      }
    }
  }

  static void Hide(VisualEffect ve)
  {
    var mats = ve.GetComponent<Renderer>()?.sharedMaterials;
    for (var i = 0; mats != null && i < mats.Length; i++)
    {
      var m = mats[i];
      if (m == null || !(m.name ?? "").Contains("Lightning") || Hidden.ContainsKey(m.Pointer))
      {
        continue;
      }
      Hidden[m.Pointer] = (m, m.GetFloat("_SrcBlend"), m.GetFloat("_DstBlend"));
      m.SetFloat("_SrcBlend", (float)BlendMode.Zero);
      m.SetFloat("_DstBlend", (float)BlendMode.One);
    }
  }

  static void Restore()
  {
    foreach (var (m, src, dst) in Hidden.Values)
    {
      if (m != null && !m.WasCollected)
      {
        m.SetFloat("_SrcBlend", src);
        m.SetFloat("_DstBlend", dst);
      }
    }
    Hidden.Clear();
  }

  /// <summary>New arcs: per transform fed to an effect, at the effect's spawn rate.</summary>
  static void Spawn()
  {
    var now = Time.time;
    foreach (var e in Effects.Values)
    {
      var ve = e.Ve;
      if (ve == null || ve.WasCollected || !ve.isActiveAndEnabled || e.Manager == null || e.Manager.WasCollected)
      {
        continue;
      }
      var list = e.Manager._transforms;
      if (list == null || list.Count == 0)
      {
        continue;
      }
      var rate = Math.Max(0.05f, (ve.HasFloat("Spawnrate") ? ve.GetFloat("Spawnrate") : 3f) * RateScale);
      var life = ve.HasVector2("Lifetime") ? ve.GetVector2("Lifetime") : new Vector2(0.2f, 0.5f);
      var radius = ve.HasFloat("Radius") ? ve.GetFloat("Radius") : 4f;
      for (var i = 0; i < list.Count; i++)
      {
        var t = list[i];
        if (t == null || t.WasCollected || !t.gameObject.activeInHierarchy)
        {
          continue;
        }
        if (!e.Next.TryGetValue(t.Pointer, out var next))
        {
          e.Next[t.Pointer] = now + Random.Range(0f, 1f / rate);
          continue;
        }
        if (now < next)
        {
          continue;
        }
        e.Next[t.Pointer] = now - Mathf.Log(Mathf.Max(1e-4f, Random.value)) / rate;
        Add(t, radius, Random.Range(Math.Min(life.x, life.y), Math.Max(life.x, life.y)));
      }
    }
  }

  static void Add(Transform t, float radius, float life)
  {
    var arc = Free();
    if (arc == null)
    {
      return;
    }
    if (!Slots.TryGetValue(t.Pointer, out var slot))
    {
      Slots[t.Pointer] = slot = NecronGlow.SlotOf(t);
    }
    var target = NecronGlow.TargetOf(slot);
    var colour = target != null ? Color.HSVToRGB(target.H, Math.Max(target.S, 0.35f), 1f) : StockGreen;
    var key = target?.Key ?? "stock";
    var ground = t.root != null ? t.root.position.y : t.position.y;
    var centre = t.position;
    var r = radius * Reach;
    var a = Random.insideUnitCircle * (r * 0.45f);
    var dir = Random.insideUnitCircle.normalized;
    var len = Random.Range(0.35f, 1f) * r;
    arc.From = new Vector3(centre.x + a.x, ground + Lift * Random.Range(0.4f, 2.5f), centre.z + a.y);
    arc.To = new Vector3(arc.From.x + dir.x * len, ground + Lift * Random.Range(0.2f, 1f), arc.From.z + dir.y * len);
    arc.Born = Time.time;
    arc.Life = Math.Max(0.05f, life);
    arc.NextJitter = 0f;
    arc.Colour = colour;
    arc.Alive = true;
    if (arc.Key != key)
    {
      arc.Key = key;
      arc.Line.sharedMaterial = MaterialFor(key, target?.Intensity ?? 1f, colour);
    }
    var w = Width * Random.Range(0.7f, 1.3f);
    arc.Line.startWidth = w;
    arc.Line.endWidth = w * 0.45f;
    arc.Line.enabled = true;
  }

  static Arc? Free()
  {
    foreach (var a in Arcs)
    {
      if (!a.Alive)
      {
        return a;
      }
    }
    if (Arcs.Count >= MaxArcs)
    {
      return null;
    }
    if (_root == null || _root.WasCollected)
    {
      _root = new GameObject("Beam Colours Necron lightning");
      Object.DontDestroyOnLoad(_root);
    }
    var go = new GameObject("arc");
    go.transform.SetParent(_root.transform, false);
    var line = go.AddComponent<LineRenderer>();
    line.useWorldSpace = true;
    line.positionCount = Points;
    line.numCapVertices = 0;
    line.numCornerVertices = 0;
    line.alignment = LineAlignment.View;
    line.textureMode = LineTextureMode.Stretch;
    line.shadowCastingMode = ShadowCastingMode.Off;
    line.receiveShadows = false;
    line.enabled = false;
    var arc = new Arc { Line = line };
    Arcs.Add(arc);
    return arc;
  }

  /// <summary>Arcs flicker (new jags 20 times a second) and fade; finished ones go back to the pool.</summary>
  static void Animate(bool endAll)
  {
    var now = Time.time;
    foreach (var arc in Arcs)
    {
      if (!arc.Alive)
      {
        continue;
      }
      var age = (now - arc.Born) / arc.Life;
      if (endAll || age >= 1f || arc.Line == null || arc.Line.WasCollected)
      {
        arc.Alive = false;
        if (arc.Line != null && !arc.Line.WasCollected)
        {
          arc.Line.enabled = false;
        }
        continue;
      }
      if (now >= arc.NextJitter)
      {
        arc.NextJitter = now + 0.05f;
        Shape(arc);
      }
      var fade = (1f - age * age) * Random.Range(0.75f, 1f);
      var c = new Color(arc.Colour.r, arc.Colour.g, arc.Colour.b, fade);
      arc.Line.startColor = c;
      arc.Line.endColor = c;
    }
  }

  static void Shape(Arc arc)
  {
    var span = arc.To - arc.From;
    var side = Vector3.Cross(span, Vector3.up).normalized;
    var amp = span.magnitude * Jag * 0.25f;
    for (var i = 0; i < Points; i++)
    {
      var u = i / (float)(Points - 1);
      var p = Vector3.Lerp(arc.From, arc.To, u);
      if (i > 0 && i < Points - 1)
      {
        var bell = Mathf.Sin(u * Mathf.PI);
        p += side * (Random.Range(-1f, 1f) * amp * (0.35f + bell)) + Vector3.up * (Random.Range(-0.3f, 1f) * amp * 0.5f * bell);
      }
      Buffer[i] = p;
    }
    for (var i = 0; i < Points; i++)
    {
      arc.Line.SetPosition(i, Buffer[i]);
    }
  }

  /// <summary>Dark hues (blue, purple, red) look far dimmer than the stock green at the same strength: up to 4 times
  /// brighter, to the green's luminance.</summary>
  static float Boost(string key) => BoostOf.TryGetValue(key, out var b) ? b : 1f;
  static readonly Dictionary<string, float> BoostOf = new();

  static Material MaterialFor(string key, float intensity, Color colour)
  {
    var lum = 0.2126f * colour.r + 0.7152f * colour.g + 0.0722f * colour.b;
    var green = 0.2126f * StockGreen.r + 0.7152f * StockGreen.g + 0.0722f * StockGreen.b;
    BoostOf[key] = Mathf.Clamp(green / Math.Max(0.05f, lum), 1f, 4f);
    if (!Materials.TryGetValue(key, out var m) || m == null || m.WasCollected)
    {
      m = new Material(_material!) { name = "Beam Colours lightning " + key };
      m.hideFlags = HideFlags.DontUnloadUnusedAsset;
      Materials[key] = m;
    }
    m.SetFloat("_Intensity", Intensity * Math.Max(0.25f, intensity) * Boost(key));
    return m;
  }

  /// <summary>One step of loading the shader bundle (async: the synchronous loads fail in this game's interop); true
  /// once the material is there.</summary>
  static bool Loaded()
  {
    if (_material != null && !_material.WasCollected)
    {
      return true;
    }
    try
    {
      if (_bundle == null)
      {
        if (_bundleLoad == null)
        {
          var path = BundlePath();
          if (path == null)
          {
            Fail($"no {BundleName} next to the plugin");
            return false;
          }
          _bundleLoad = AssetBundle.LoadFromFileAsync(path, 0);
        }
        if (!_bundleLoad.isDone)
        {
          return false;
        }
        _bundle = _bundleLoad.assetBundle;
        if (_bundle == null)
        {
          Fail($"{BundleName} didn't load");
          return false;
        }
      }
      _materialLoad ??= _bundle.LoadAssetAsync("Lightning", Il2CppType.Of<Material>());
      if (!_materialLoad.isDone)
      {
        return false;
      }
      _material = _materialLoad.asset?.TryCast<Material>();
      if (_material == null || _material.shader == null || !_material.shader.isSupported)
      {
        Fail("the Lightning shader isn't there or isn't supported");
        _material = null;
        return false;
      }
      _material.hideFlags = HideFlags.DontUnloadUnusedAsset;
      Host.Logger.LogInfo("Beam Colours: Necron lightning: shader loaded");
      return true;
    }
    catch (Exception e)
    {
      Fail(e.Message);
      return false;
    }
  }

  static void Fail(string why)
  {
    Failed = why;
    Host.Logger.LogWarning("Beam Colours: Necron lightning: " + why + "; the game's own crackles stay");
  }

  /// <summary>The bundle next to the plugin's DLL (DoW4.BeamColours or DoW4Painter), else anywhere under plugins.</summary>
  static string? BundlePath()
  {
    try
    {
      var dir = Path.GetDirectoryName(typeof(Lightning).Assembly.Location);
      if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, BundleName)))
      {
        return Path.Combine(dir, BundleName);
      }
    }
    catch
    {
      // Location can be empty: look under plugins.
    }
    var found = Directory.Exists(BepInEx.Paths.PluginPath)
      ? Directory.GetFiles(BepInEx.Paths.PluginPath, BundleName, SearchOption.AllDirectories)
      : Array.Empty<string>();
    return found.Length > 0 ? found[0] : null;
  }

  /// <summary>Battle over or switched off: the game's lightning back, our arcs gone.</summary>
  internal static void Clear()
  {
    Restore();
    Animate(true);
    Effects.Clear();
    Slots.Clear();
    _logged = false;
  }

  internal static string Status() =>
    $"Necron lightning: {(Disabled ? "off (game's own)" : _material != null ? "on" : Failed != "" ? "failed: " + Failed : "shader not loaded yet")},"
    + $" {Effects.Count} buff effect(s), {Hidden.Count} hidden output(s), {Drawn} arc(s) drawn;"
    + $" rate x{RateScale}, width {Width}, intensity {Intensity}, jag {Jag}, reach {Reach}, lift {Lift}";

  /// <summary>Bridge "lightning ours|stock|status|set NAME VALUE".</summary>
  internal static string Cmd(string what, string name, string value)
  {
    switch (what)
    {
      case "ours":
        Disabled = false;
        break;
      case "stock":
        Disabled = true;
        break;
      case "set":
      {
        var v = float.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        switch (name)
        {
          case "rate": RateScale = v; break;
          case "width": Width = v; break;
          case "intensity":
            Intensity = v;
            Materials.Clear();
            foreach (var a in Arcs)
            {
              a.Key = "";
            }
            break;
          case "jag": Jag = v; break;
          case "reach": Reach = v; break;
          case "lift": Lift = v; break;
          default: return "set rate|width|intensity|jag|reach|lift VALUE";
        }
        break;
      }
    }
    return Status();
  }
}
