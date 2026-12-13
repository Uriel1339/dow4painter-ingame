using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Anime look (Andreas, Dec 11: "a celshade shader for units to make them 'anime-like'"; then "anime look affects
  /// everything, any way we can limit it to just the models? any other shaders we can do?"): the shader AnimeLook
  /// (mod/shaders, built into the AssetBundle "dow4painter-shaders" next to this DLL) as HDRP full-screen custom passes
  /// before post-processing, on a global CustomPassVolume of our own (a hidden object):
  /// - "AnimeLook" multiplies the picture: the key light's shading in hard bands (normal buffer and the scene's
  ///   strongest directional light), dark ink outlines (depth and normal edges), optional comic dots in the shadows;
  /// - "AnimeRim" adds a rim of light along the silhouettes (optional).
  /// Both act only on the models: the mod sends the world boxes of the unit on show and of the parade copies twice a
  /// second, and the shader skips every pixel whose surface lies outside them ("Whole picture" lifts that).
  /// The passes can't read the picture: a custom pass reads the camera colour as black in this game (Dec 11), at every
  /// injection point and also through HDRP's RegisterGlobalCustomPass. The bundle loads the way the game's Addressables
  /// load theirs (LoadFromFileAsync, LoadAssetAsync): the synchronous AssetBundle.LoadFromFile / LoadFromMemory /
  /// LoadAsset fail in this game's interop ("Method not found: ReadOnlySpan.GetPinnableReference": the game never
  /// calls them, so their glue was rebuilt without that method). On in the Painter only, off when it closes.
  /// </summary>
  internal static class Anime
  {
    const string BundleName = "dow4painter-shaders";
    const int MaxBoxes = 16;
    internal static CustomPassInjectionPoint Point = CustomPassInjectionPoint.BeforePostProcess;

    static AssetBundleCreateRequest? _bundleLoad;
    static AssetBundle? _bundle;
    static AssetBundleRequest? _assetLoad;
    static Material? _material;
    static FullScreenCustomPass? _shade;
    static FullScreenCustomPass? _rim;
    static GameObject? _volumeObject;
    static CustomPassVolume? _volume;
    static string _failed = "";
    static bool _wanted;

    internal static bool On { get; private set; }
    internal static bool Comic { get; private set; }
    internal static bool RimLight { get; private set; }
    internal static bool WholePicture { get; private set; }

    internal static string Label => On ? "Anime look: on" : _wanted ? "Anime look: loading" : "Anime look: off";
    internal static string ComicLabel => Comic ? "Comic dots: on" : "Comic dots";
    internal static string RimLabel => RimLight ? "Rim light: on" : "Rim light";
    internal static string ScopeLabel => WholePicture ? "Whole picture" : "Models only";

    static string BundlePath => Path.Combine(Plugin.Folder, BundleName);

    /// <summary>The Studio's button.</summary>
    internal static string Toggle()
    {
      if (On || _wanted)
      {
        _wanted = false;
        Off();
        return "Anime look off";
      }
      if (_failed != "")
      {
        return "Anime look unavailable: " + _failed;
      }
      if (!File.Exists(BundlePath))
      {
        return "Anime look: the shader file is missing (dow4painter-shaders next to the mod's DLL).";
      }
      _wanted = true;
      Tick();
      return On ? OnText : "Anime look: loading the shader...";
    }

    static string OnText => "Anime look on: bands of light and outlines on the models (F7 pictures keep it)";

    internal static string ToggleComic()
    {
      Comic = !Comic;
      Apply();
      return Comic ? "Comic dots in the shadows" : "No comic dots";
    }

    internal static string ToggleRim()
    {
      RimLight = !RimLight;
      Apply();
      return RimLight ? "Rim light along the silhouettes" : "No rim light";
    }

    internal static string ToggleScope()
    {
      WholePicture = !WholePicture;
      Boxes();
      return WholePicture ? "The look on the whole picture" : "The look on the models only";
    }

    /// <summary>Twice a second with the Studio: the bundle and material load step by step, then the passes go on; once
    /// on, the light direction and the model boxes follow the scene.</summary>
    internal static void Tick()
    {
      if (On)
      {
        Light();
        Boxes();
        return;
      }
      if (!_wanted)
      {
        return;
      }
      try
      {
        if (_material == null || _material.WasCollected)
        {
          if (!Load())
          {
            return;
          }
        }
        Volume().SetActive(true);
        On = true;
        _wanted = false;
        Apply();
        Light();
        Boxes();
        Plugin.Logger.LogInfo($"Anime look on (shader {_material!.shader?.name}, supported {_material.shader?.isSupported})");
        StudioPanel.Say(OnText);
      }
      catch (Exception e)
      {
        Fail(e.Message);
      }
    }

    /// <summary>The mod's shader material, loaded step by step (null until it is there); the photo studio's background
    /// uses its "Backdrop" pass.</summary>
    internal static Material? Shaders()
    {
      if (_material != null && !_material.WasCollected)
      {
        return _material;
      }
      if (_failed != "" || !File.Exists(BundlePath))
      {
        return null;
      }
      try
      {
        return Load() ? _material : null;
      }
      catch (Exception e)
      {
        Fail(e.Message);
        return null;
      }
    }

    /// <summary>One step of loading; true once the material is there.</summary>
    static bool Load()
    {
      if (_bundle == null)
      {
        _bundleLoad ??= AssetBundle.LoadFromFileAsync(BundlePath, 0);
        if (!_bundleLoad.isDone)
        {
          return false;
        }
        _bundle = _bundleLoad.assetBundle;
        if (_bundle == null)
        {
          Fail("the bundle didn't load (built for another Unity version?)");
          return false;
        }
        Plugin.Logger.LogInfo("Anime look: bundle loaded");
      }
      _assetLoad ??= _bundle.LoadAssetAsync("AnimeLook", Il2CppType.Of<Material>());
      if (!_assetLoad.isDone)
      {
        return false;
      }
      _material = _assetLoad.asset?.TryCast<Material>();
      if (_material == null)
      {
        Fail("no AnimeLook material in the bundle");
        return false;
      }
      _material.hideFlags = HideFlags.DontUnloadUnusedAsset;
      return true;
    }

    /// <summary>The options onto the material and the rim pass.</summary>
    static void Apply()
    {
      if (_material == null || _material.WasCollected)
      {
        return;
      }
      _material.SetFloat("_Halftone", Comic ? 1f : 0f);
      _material.SetFloat("_RimStrength", RimLight ? 2f : 0f);
      if (_rim != null)
      {
        _rim.enabled = RimLight;
      }
    }

    /// <summary>The direction to the key light (the scene's strongest directional light) for the banding.</summary>
    static void Light()
    {
      try
      {
        if (_material != null && !_material.WasCollected && BattleLight.Sun() is { } sun)
        {
          var toLight = -sun.transform.forward;
          _material.SetVector("_LightDir", new Vector4(toLight.x, toLight.y, toLight.z, 0));
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Anime look light: " + e.Message);
      }
    }

    /// <summary>The world boxes of the models (the unit on show, the parade copies), a little larger than their
    /// renderers' bounds so the animation never leaves them between updates; none for the whole picture.</summary>
    static void Boxes()
    {
      if (_material == null || _material.WasCollected)
      {
        return;
      }
      var boxes = new List<Bounds>();
      if (!WholePicture)
      {
        if (Model is { } model && Bounds(model.gameObject) is { } b)
        {
          boxes.Add(b);
        }
        foreach (var root in Parade.Roots())
        {
          if (boxes.Count < MaxBoxes && Bounds(root) is { } pb)
          {
            boxes.Add(pb);
          }
        }
      }
      var min = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>(MaxBoxes);
      var max = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>(MaxBoxes);
      for (var i = 0; i < boxes.Count; i++)
      {
        min[i] = boxes[i].min;
        max[i] = boxes[i].max;
      }
      _material.SetVectorArray("_BoxMin", min);
      _material.SetVectorArray("_BoxMax", max);
      // No model found with "models only": nothing to draw on (a box far away), rather than the whole picture.
      if (!WholePicture && boxes.Count == 0)
      {
        min[0] = max[0] = new Vector4(1e6f, 1e6f, 1e6f, 0);
        _material.SetVectorArray("_BoxMin", min);
        _material.SetVectorArray("_BoxMax", max);
        _material.SetFloat("_BoxCount", 1);
        return;
      }
      _material.SetFloat("_BoxCount", boxes.Count);
    }

    static Bounds? Bounds(GameObject go)
    {
      Bounds? all = null;
      foreach (var r in go.GetComponentsInChildren<Renderer>(false))
      {
        if (r == null || !r.enabled)
        {
          continue;
        }
        if (all is { } a)
        {
          a.Encapsulate(r.bounds);
          all = a;
        }
        else
        {
          all = r.bounds;
        }
      }
      if (all is not { } box)
      {
        return null;
      }
      box.Expand(box.size * 0.08f + Vector3.one * 0.05f);
      // Not below the model's feet: the ground it stands on stays as it is (Dec 11, a dotted strip under the feet).
      var floor = go.transform.position.y + 0.03f;
      if (box.min.y < floor && box.max.y > floor)
      {
        box.SetMinMax(new Vector3(box.min.x, floor, box.min.z), box.max);
      }
      return box;
    }

    static void Fail(string why)
    {
      _failed = why;
      _wanted = false;
      Plugin.Logger.LogWarning("Anime look: " + why);
      StudioPanel.Say("Anime look unavailable: " + why);
    }

    static FullScreenCustomPass Pass(Material m, string passName)
    {
      var pass = CustomPass.CreateFullScreenPass(m, CustomPass.TargetBuffer.Camera, CustomPass.TargetBuffer.Camera);
      pass.name = "DoW4Painter " + passName;
      pass.materialPassName = passName;
      // The passes blend onto the picture (multiply, add): no copy of the camera's colour needed.
      pass.fetchColorBuffer = false;
      return pass;
    }

    /// <summary>Our volume object (made once, kept across scenes), holding the passes.</summary>
    static GameObject Volume()
    {
      if (_volumeObject != null && !_volumeObject.WasCollected && _volume != null && !_volume.WasCollected)
      {
        return _volumeObject;
      }
      _shade = Pass(_material!, "AnimeLook");
      _rim = Pass(_material!, "AnimeRim");
      _volumeObject = new GameObject("DoW4Painter_AnimeLook");
      UnityEngine.Object.DontDestroyOnLoad(_volumeObject);
      _volumeObject.SetActive(false);
      _volume = _volumeObject.AddComponent(Il2CppType.Of<CustomPassVolume>()).Cast<CustomPassVolume>();
      _volume.isGlobal = true;
      _volume.injectionPoint = Point;
      _volume.priority = 100;
      _volume.customPasses.Add(_shade);
      _volume.customPasses.Add(_rim);
      return _volumeObject;
    }

    /// <summary>Dev bridge: where in the frame the passes run (BeforePostProcess, AfterPostProcess, ...).</summary>
    internal static string SetPoint(string name)
    {
      if (!Enum.TryParse<CustomPassInjectionPoint>(name, true, out var p))
      {
        return "points: " + string.Join(", ", Enum.GetNames(typeof(CustomPassInjectionPoint)));
      }
      Point = p;
      if (_volume != null && !_volume.WasCollected)
      {
        _volume.injectionPoint = p;
      }
      return "anime passes at " + p;
    }

    internal static void Off()
    {
      if (!On)
      {
        return;
      }
      On = false;
      try
      {
        if (_volumeObject != null && !_volumeObject.WasCollected)
        {
          _volumeObject.SetActive(false);
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Anime look off: " + e.Message);
      }
    }

    /// <summary>A setting of the look (dev bridge: anime set &lt;name&gt; &lt;value&gt;, e.g. _Bands 3).</summary>
    internal static string Set(string name, float value)
    {
      if (_material == null || _material.WasCollected)
      {
        return "the shader isn't loaded yet";
      }
      if (!_material.HasProperty(name))
      {
        return "no property " + name;
      }
      _material.SetFloat(name, value);
      return $"{name} = {value}";
    }
  }
}
