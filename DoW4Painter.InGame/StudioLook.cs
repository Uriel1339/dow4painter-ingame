using System.Globalization;
using System.Reflection;
using System.Text.Json;
using BepInEx;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// A battle's light in the Painter (Andreas, Dec 9: "the lighting is way off... it doesn't look like in-game at all...
  /// The whole point is to have a realistic in-game setup as simulator in the paint menu"). Read in battle: the sun and
  /// every setting the battle camera renders with (HDRP's resolved volume stack: exposure, colour grading, fog,
  /// shadows...), saved as a file. In the Painter it's laid over the Painter's own settings as one volume above them,
  /// the Painter's fill lights go dark and its key light becomes the sun, turned to fall on the model as the sun falls
  /// on units seen from the battle camera. Files: BepInEx/config/DoW4Painter/lights; built-in ones ship with the mod
  /// (Resources/lights).
  /// </summary>
  internal static class BattleLight
  {
    internal sealed class File
    {
      public string Name { get; set; } = "";
      public string Scenes { get; set; } = "";
      /// <summary>The sun's angle above the ground and its turn from the camera's (0: from behind the camera).</summary>
      public float SunHeight { get; set; }
      public float SunTurn { get; set; }
      public float[] SunColor { get; set; } = { 1, 1, 1, 1 };
      public float SunIntensity { get; set; }
      public float SunTemperature { get; set; }
      public bool SunUsesTemperature { get; set; }
      public Dictionary<string, Dictionary<string, string>> Settings { get; set; } = new();

      /// <summary>The Painter backdrop of the map's biome (its scenes are named after it: Highlands_..., Iceland_...,
      /// DesertWasteland_...), or "".</summary>
      public string Backdrop() =>
        Scenes.Contains("Highlands_") ? "Highland" : Scenes.Contains("Iceland_") ? "Iceland" : Scenes.Contains("Wasteland_") ? "Wasteland" : "";
    }

    internal const string Prefix = "Battle: ";
    static readonly string Dir = Path.Combine(Paths.ConfigPath, "DoW4Painter", "lights");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // Left as the Painter has them: the sky (a battle's sky textures can't be saved) and the depth of field the Painter
    // blurs its background with.
    static readonly HashSet<string> Kept = new()
    {
      "VisualEnvironment", "HDRISky", "PhysicallyBasedSky", "GradientSky", "CloudLayer", "VolumetricClouds", "DepthOfField",
    };

    static List<File>? _list;

    internal static List<File> List
    {
      get
      {
        if (_list != null)
        {
          return _list;
        }
        _list = new();
        var asm = Assembly.GetExecutingAssembly();
        foreach (var res in asm.GetManifestResourceNames().Where(n => n.StartsWith("lights/")).OrderBy(n => n))
        {
          try
          {
            using var s = asm.GetManifestResourceStream(res)!;
            if (JsonSerializer.Deserialize<File>(s, Json) is { } f)
            {
              _list.Add(f);
            }
          }
          catch (Exception e)
          {
            Plugin.Logger.LogInfo($"Battle light: {res}: {e.Message}");
          }
        }
        if (Directory.Exists(Dir))
        {
          foreach (var path in Directory.GetFiles(Dir, "*.json").OrderBy(p => p))
          {
            try
            {
              if (JsonSerializer.Deserialize<File>(System.IO.File.ReadAllText(path), Json) is { } f && _list.All(x => x.Name != f.Name))
              {
                _list.Add(f);
              }
            }
            catch (Exception e)
            {
              Plugin.Logger.LogInfo($"Battle light: {Path.GetFileName(path)}: {e.Message}");
            }
          }
        }
        return _list;
      }
    }

    // -------------------------------------------------------------------------------------------------------------
    // Reading a battle's light

    /// <summary>Saves the light the camera renders with now (in battle) under <paramref name="name"/>.</summary>
    internal static string Save(string name)
    {
      var cam = Camera.main;
      var stack = cam == null ? null : HDCamera.GetOrCreate(cam).volumeStack;
      if (cam == null || stack?.components == null)
      {
        return "No camera to read the light from.";
      }
      var f = new File
      {
        Name = name,
        Scenes = string.Join(", ", Enumerable.Range(0, SceneManager.sceneCount).Select(i => SceneManager.GetSceneAt(i).name)),
      };
      foreach (var kv in stack.components)
      {
        var c = kv.Value;
        var w = c == null ? null : Wrap(c);
        if (w == null)
        {
          continue;
        }
        var values = new Dictionary<string, string>();
        foreach (var (param, p) in Params(w))
        {
          if (Encode(Get(p)) is { } s)
          {
            values[param] = s;
          }
        }
        f.Settings[c!.GetIl2CppType().FullName] = values;
      }
      if (Sun() is { } sun)
      {
        var e = sun.transform.eulerAngles;
        f.SunHeight = e.x > 180 ? e.x - 360 : e.x;
        f.SunTurn = Mathf.DeltaAngle(cam.transform.eulerAngles.y, e.y);
        f.SunColor = new[] { sun.color.r, sun.color.g, sun.color.b, sun.color.a };
        f.SunIntensity = sun.intensity;
        f.SunTemperature = sun.colorTemperature;
        f.SunUsesTemperature = sun.useColorTemperature;
      }
      Directory.CreateDirectory(Dir);
      var bad = Path.GetInvalidFileNameChars();
      var file = Path.Combine(Dir, new string(name.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()) + ".json");
      System.IO.File.WriteAllText(file, JsonSerializer.Serialize(f, Json));
      _list = null;
      return $"Saved {f.Settings.Count} settings and the sun ({f.SunIntensity:0.#}, {f.SunHeight:0}° high) to {file}";
    }

    /// <summary>The strongest active directional light.</summary>
    internal static Light? Sun() =>
      Object.FindObjectsByType(Il2CppType.Of<Light>(), FindObjectsSortMode.None).Select(o => o.Cast<Light>())
        .Where(l => l.isActiveAndEnabled && l.type == LightType.Directional).OrderByDescending(l => l.intensity).FirstOrDefault();

    // -------------------------------------------------------------------------------------------------------------
    // The volume over the Painter's

    static GameObject? _holder;
    static VolumeProfile? _profile;
    static File? _on;

    internal static File? On => _on;

    /// <summary>The battle's settings over the Painter's (null: the Painter's own again).</summary>
    internal static void Use(File? f)
    {
      _on = f;
      Build();
    }

    /// <summary>The volume again: the battle's settings (if one is on) and the sliders' changes.</summary>
    internal static void Build()
    {
      if (_profile != null && !_profile.WasCollected)
      {
        foreach (var c in _profile.components)
        {
          Object.Destroy(c);
        }
        _profile.components.Clear();
      }
      var tuned = Lighting.Brightness != 0 || Lighting.Saturation != 0 || Lighting.Warmth != 0;
      if (_on == null && !tuned)
      {
        if (_holder != null && !_holder.WasCollected)
        {
          _holder.SetActive(false);
        }
        return;
      }
      if (_holder == null || _holder.WasCollected)
      {
        // On the Painter's own volume layer (the camera only reads volumes on its layers), above its priority.
        var painter = Volumes().FirstOrDefault();
        _holder = new GameObject("DoW4Painter_Light");
        Object.DontDestroyOnLoad(_holder);
        _holder.layer = painter?.gameObject.layer ?? 0;
        var volume = _holder.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 1000;
        volume.weight = 1;
        _profile = ScriptableObject.CreateInstance(Il2CppType.Of<VolumeProfile>()).Cast<VolumeProfile>();
        _profile.name = "DoW4Painter_Light";
        Object.DontDestroyOnLoad(_profile);
        volume.sharedProfile = _profile;
      }
      _holder.SetActive(true);
      if (_on != null)
      {
        foreach (var (type, values) in _on.Settings)
        {
          if (!Kept.Contains(type.Split('.').Last()))
          {
            Add(type, values);
          }
        }
      }
      // The sliders: on top of the battle's values, or of the Painter's own.
      Tune("UnityEngine.Rendering.HighDefinition.ColorAdjustments", "postExposure", Lighting.Brightness);
      Tune("UnityEngine.Rendering.HighDefinition.ColorAdjustments", "saturation", Lighting.Saturation);
      Tune("UnityEngine.Rendering.HighDefinition.WhiteBalance", "temperature", Lighting.Warmth);
      _profile!.isDirty = true;
    }

    /// <summary>A component in the volume, every setting it has from <paramref name="values"/> (the rest as their
    /// defaults: in battle no one had set them).</summary>
    static object? Add(string type, Dictionary<string, string>? values)
    {
      var t = Managed(type);
      if (t == null || _profile == null)
      {
        return null;
      }
      var existing = _profile.components.ToArray().FirstOrDefault(c => c.GetIl2CppType().FullName == type);
      if (existing != null)
      {
        return Wrap(existing);
      }
      var comp = ScriptableObject.CreateInstance(Il2CppType.From(t)).Cast<VolumeComponent>();
      comp.name = t.Name;
      comp.active = true;
      Object.DontDestroyOnLoad(comp);
      var w = Activator.CreateInstance(t, comp.Pointer)!;
      foreach (var (param, p) in Params(w))
      {
        if (values == null)
        {
          continue;
        }
        if (values.TryGetValue(param, out var s) && Value(p) is { } prop && Decode(s, prop.PropertyType) is { } v)
        {
          try
          {
            prop.SetValue(p, v);
          }
          catch (Exception e)
          {
            Plugin.Logger.LogInfo($"Battle light: {t.Name}.{param}: {e.Message}");
            continue;
          }
        }
        // Battle settings: all of them, so the Painter's own don't show through.
        p.overrideState = values.ContainsKey(param);
      }
      _profile.components.Add(comp);
      return w;
    }

    static void Tune(string type, string param, float by)
    {
      if (by == 0)
      {
        return;
      }
      var w = Add(type, null);
      var p = w == null ? null : Params(w).FirstOrDefault(x => x.Name == param).Param;
      var prop = p == null ? null : Value(p);
      if (p == null || prop == null)
      {
        return;
      }
      var baseValue = _on?.Settings.GetValueOrDefault(type)?.GetValueOrDefault(param) is { } s ? float.Parse(s, Inv) : PainterValue(type, param);
      prop.SetValue(p, baseValue + by);
      p.overrideState = true;
    }

    /// <summary>A setting as the Painter's own volumes have it (0 when none sets it).</summary>
    static float PainterValue(string type, string param)
    {
      var value = 0f;
      foreach (var v in Volumes().OrderBy(v => v.priority))
      {
        var profile = v.sharedProfile;
        for (var i = 0; profile?.components != null && i < profile.components.Count; i++)
        {
          var c = profile.components[i];
          if (c.GetIl2CppType().FullName != type || Wrap(c) is not { } w)
          {
            continue;
          }
          var p = Params(w).FirstOrDefault(x => x.Name == param).Param;
          if (p != null && p.overrideState && Get(p) is float f)
          {
            value = f;
          }
        }
      }
      return value;
    }

    /// <summary>The Painter's active global volumes (not ours).</summary>
    static IEnumerable<Volume> Volumes() =>
      Object.FindObjectsByType(Il2CppType.Of<Volume>(), FindObjectsSortMode.None).Select(o => o.Cast<Volume>())
        .Where(v => v.isActiveAndEnabled && v.isGlobal && v.gameObject != _holder);

    // -------------------------------------------------------------------------------------------------------------
    // Settings by reflection: a component's parameters are fields of HDRP's own types (ClampedFloatParameter...).

    static readonly Dictionary<string, Type?> Types = new();

    static Type? Managed(string il2cppName)
    {
      if (!Types.TryGetValue(il2cppName, out var t))
      {
        t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(il2cppName, false)).FirstOrDefault(x => x != null && typeof(VolumeComponent).IsAssignableFrom(x));
        Types[il2cppName] = t;
      }
      return t;
    }

    static object? Wrap(VolumeComponent c)
    {
      var t = Managed(c.GetIl2CppType().FullName);
      return t == null ? null : Activator.CreateInstance(t, c.Pointer);
    }

    static IEnumerable<(string Name, VolumeParameter Param)> Params(object component)
    {
      foreach (var prop in component.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
      {
        if (!typeof(VolumeParameter).IsAssignableFrom(prop.PropertyType) || prop.GetIndexParameters().Length > 0)
        {
          continue;
        }
        object? v = null;
        try
        {
          v = prop.GetValue(component);
        }
        catch (Exception)
        {
        }
        if (v is VolumeParameter p)
        {
          yield return (prop.Name, p);
        }
      }
    }

    static PropertyInfo? Value(VolumeParameter p)
    {
      for (var t = p.GetType(); t != null; t = t.BaseType)
      {
        if (t.GetProperty("value", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly) is { } prop && prop.GetIndexParameters().Length == 0)
        {
          return prop;
        }
      }
      return null;
    }

    static object? Get(VolumeParameter p)
    {
      try
      {
        return Value(p)?.GetValue(p);
      }
      catch (Exception)
      {
        return null;
      }
    }

    static string F(float f) => f.ToString("R", Inv);

    /// <summary>A setting as text; null for what can't be saved (textures, curves).</summary>
    static string? Encode(object? v) => v switch
    {
      bool b => b ? "true" : "false",
      int i => i.ToString(Inv),
      float f => F(f),
      Color c => $"{F(c.r)} {F(c.g)} {F(c.b)} {F(c.a)}",
      Vector2 v2 => $"{F(v2.x)} {F(v2.y)}",
      Vector3 v3 => $"{F(v3.x)} {F(v3.y)} {F(v3.z)}",
      Vector4 v4 => $"{F(v4.x)} {F(v4.y)} {F(v4.z)} {F(v4.w)}",
      Enum e => Convert.ToInt64(e, Inv).ToString(Inv),
      _ => null,
    };

    static object? Decode(string s, Type t)
    {
      try
      {
        float[] N() => s.Split(' ').Select(x => float.Parse(x, Inv)).ToArray();
        if (t == typeof(bool))
        {
          return s == "true";
        }
        if (t == typeof(int))
        {
          return int.Parse(s, Inv);
        }
        if (t == typeof(float))
        {
          return float.Parse(s, Inv);
        }
        if (t.IsEnum)
        {
          return Enum.ToObject(t, long.Parse(s, Inv));
        }
        var n = N();
        if (t == typeof(Color))
        {
          return new Color(n[0], n[1], n[2], n[3]);
        }
        if (t == typeof(Vector2))
        {
          return new Vector2(n[0], n[1]);
        }
        if (t == typeof(Vector3))
        {
          return new Vector3(n[0], n[1], n[2]);
        }
        if (t == typeof(Vector4))
        {
          return new Vector4(n[0], n[1], n[2], n[3]);
        }
      }
      catch (Exception)
      {
      }
      return null;
    }

    /// <summary>For the dev bridge: the settings the camera renders with now, as saved (filtered by component name).</summary>
    internal static string Describe(string filter)
    {
      var cam = Camera.main;
      var stack = cam == null ? null : HDCamera.GetOrCreate(cam).volumeStack;
      if (stack?.components == null)
      {
        return "no stack";
      }
      var lines = new List<string>();
      if (Sun() is { } sun)
      {
        lines.Add($"sun {sun.name}: intensity {sun.intensity} colour {sun.color} temperature {sun.colorTemperature} (used {sun.useColorTemperature}) angles {sun.transform.eulerAngles} camera yaw {cam!.transform.eulerAngles.y:0}");
      }
      foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Light>(), FindObjectsSortMode.None))
      {
        var l = o.Cast<Light>();
        if (l.isActiveAndEnabled)
        {
          lines.Add($"light {l.name} {l.type} {l.intensity:0.##} {l.color}");
        }
      }
      foreach (var kv in stack.components)
      {
        var c = kv.Value;
        var name = c?.GetIl2CppType().Name ?? "";
        if (c == null || (filter != "" && !name.Contains(filter, StringComparison.OrdinalIgnoreCase)) || Wrap(c) is not { } w)
        {
          continue;
        }
        lines.Add(name + ": " + string.Join(", ", Params(w).Select(x => $"{x.Name}={Encode(Get(x.Param)) ?? "?"}")));
      }
      return string.Join("\n", lines);
    }
  }
}
