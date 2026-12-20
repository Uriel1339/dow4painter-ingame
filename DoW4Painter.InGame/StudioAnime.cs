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
    // The shader holds 128 boxes (16 until Dec 13: battles need one per model on screen).
    internal const int MaxBoxes = 128;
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

    /// <summary>On, or loading to be on (a studio setup keeps it).</summary>
    internal static bool Wanted => On || _wanted;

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

    /// <summary>One step of opening the bundle; true once it is open. say: a failure shows in the Studio panel.</summary>
    static bool Bundle(bool say)
    {
      if (_bundle != null)
      {
        return true;
      }
      _bundleLoad ??= AssetBundle.LoadFromFileAsync(BundlePath, 0);
      if (!_bundleLoad.isDone)
      {
        return false;
      }
      _bundle = _bundleLoad.assetBundle;
      if (_bundle == null)
      {
        const string why = "the bundle didn't load (built for another Unity version?)";
        if (say)
        {
          Fail(why);
        }
        else
        {
          _failed = why;
          Plugin.Logger.LogWarning("Shader bundle: " + why);
        }
        return false;
      }
      Plugin.Logger.LogInfo("Shader bundle loaded");
      return true;
    }

    static readonly Dictionary<string, AssetBundleRequest> ExtraLoads = new();
    static readonly Dictionary<string, Material> Extras = new();

    /// <summary>Another material of the bundle (EdgeSmooth for the Painter's bakes), loaded step by step like
    /// AnimeLook: null until it is there, and once it can't be, why in failed.</summary>
    internal static Material? Extra(string name, out string failed)
    {
      failed = "";
      if (Extras.TryGetValue(name, out var m) && m != null && !m.WasCollected)
      {
        return m;
      }
      if (_failed != "")
      {
        failed = _failed;
        return null;
      }
      if (!File.Exists(BundlePath))
      {
        failed = "the shader file is missing (dow4painter-shaders next to the mod's DLL)";
        return null;
      }
      try
      {
        if (!Bundle(false))
        {
          failed = _failed;
          return null;
        }
        if (!ExtraLoads.TryGetValue(name, out var load))
        {
          ExtraLoads[name] = load = _bundle!.LoadAssetAsync(name, Il2CppType.Of<Material>());
        }
        if (!load.isDone)
        {
          return null;
        }
        m = load.asset?.TryCast<Material>();
        if (m == null)
        {
          // An older bundle: the rest of it (AnimeLook) still works.
          failed = $"no {name} material in dow4painter-shaders (an older copy of the file?)";
          return null;
        }
        m.hideFlags = HideFlags.DontUnloadUnusedAsset;
        Extras[name] = m;
        return m;
      }
      catch (Exception e)
      {
        failed = e.Message;
        return null;
      }
    }

    /// <summary>One step of loading; true once the material is there.</summary>
    static bool Load()
    {
      if (!Bundle(true))
      {
        return false;
      }
      _assetLoad ??= _bundle!.LoadAssetAsync("AnimeLook", Il2CppType.Of<Material>());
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
      _material.SetFloat("_ScreenBoxes", 0f);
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

    // ---- Battles (Andreas, Dec 13: the anime look in battles, models only - "make it so") ----

    internal static bool InBattle { get; private set; }
    static (bool Comic, bool Rim, bool Whole) _painterLook;

    /// <summary>A battle frame: the look on (loading the shader over a few frames), its options and the models' boxes.
    /// Returns false while the shader is still loading.</summary>
    internal static bool BattleTick(List<Bounds> boxes, bool comic, bool rim, bool whole = false)
    {
      if (_failed != "")
      {
        return false;
      }
      try
      {
        if (_material == null || _material.WasCollected)
        {
          if (!Load())
          {
            return false;
          }
        }
        if (!On)
        {
          Volume().SetActive(true);
          On = true;
          InBattle = true;
          _painterLook = (Comic, RimLight, WholePicture);
          Plugin.Logger.LogInfo($"Anime look on in battle (comic {comic}, rim {rim})");
        }
        Comic = comic;
        RimLight = rim;
        WholePicture = false;
        Apply();
        Light();
        _battleBoxes = boxes;
        _battleWhole = whole;
        BattleFrame();
        return true;
      }
      catch (Exception e)
      {
        Fail(e.Message);
        return false;
      }
    }

    static List<Bounds> _battleBoxes = new();
    static bool _battleWhole;

    /// <summary>Dev: y counted from the bottom in the shader's screen boxes (1) or not (0).</summary>
    internal static float FlipY = 1f;

    /// <summary>Battle boxes: 1 = screen rectangles with a depth range (the default), 2 = world boxes against the position
    /// rebuilt from the depth with the camera's own matrices. In battles the depth this pass reads doesn't hold the units
    /// (drawn by the entity system after it; Dec 13 test: world boxes, HDRP's and ours alike, reached only the units'
    /// lower halves), so world boxes miss them; the screen rectangles take some ground around the units with them.</summary>
    internal static int BoxMode = 1;

    /// <summary>Dev: the GPU projection as for a render texture (true) or the screen (false).</summary>
    internal static bool IntoTexture = true;

    /// <summary>Every battle frame: the units' boxes as screen rectangles with their depth range (the camera moves).</summary>
    internal static void BattleFrame()
    {
      if (!InBattle || _material == null || _material.WasCollected)
      {
        return;
      }
      if (_battleWhole)
      {
        _material.SetFloat("_BoxCount", 0);
        return;
      }
      var cam = Camera.main;
      if (cam == null)
      {
        return;
      }
      var min = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>(MaxBoxes);
      var max = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector4>(MaxBoxes);
      var n = 0;
      if (BoxMode == 2)
      {
        foreach (var b in _battleBoxes)
        {
          if (n >= MaxBoxes)
          {
            break;
          }
          min[n] = b.min;
          max[n] = b.max;
          n++;
        }
        if (n == 0)
        {
          min[0] = max[0] = new Vector4(1e6f, 1e6f, 1e6f, 0);
          n = 1;
        }
        var vp = GL.GetGPUProjectionMatrix(cam.projectionMatrix, IntoTexture) * cam.worldToCameraMatrix;
        _material.SetMatrix("_ModInvViewProj", vp.inverse);
        _material.SetVectorArray("_BoxMin", min);
        _material.SetVectorArray("_BoxMax", max);
        _material.SetFloat("_BoxCount", n);
        _material.SetFloat("_ScreenBoxes", 2f);
        _material.SetFloat("_ScreenFlipY", FlipY);
        return;
      }
      foreach (var b in _battleBoxes)
      {
        if (n >= MaxBoxes)
        {
          break;
        }
        var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        var hi = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        for (var c = 0; c < 8; c++)
        {
          var corner = new Vector3((c & 1) == 0 ? b.min.x : b.max.x, (c & 2) == 0 ? b.min.y : b.max.y, (c & 4) == 0 ? b.min.z : b.max.z);
          var sp = cam.WorldToScreenPoint(corner);
          lo = Vector3.Min(lo, sp);
          hi = Vector3.Max(hi, sp);
        }
        if (hi.z <= 0.05f)
        {
          continue;
        }
        // The depth this pass reads holds the ground behind a unit, not the unit: the range reaches 6 m past the box.
        min[n] = new Vector4(lo.x, lo.y, lo.z - 1f, 0);
        max[n] = new Vector4(hi.x, hi.y, hi.z + 6f, 0);
        n++;
      }
      if (n == 0)
      {
        min[0] = max[0] = new Vector4(-1e6f, -1e6f, -1e6f, 0);
        n = 1;
      }
      _material.SetVectorArray("_BoxMin", min);
      _material.SetVectorArray("_BoxMax", max);
      _material.SetFloat("_BoxCount", n);
      _material.SetFloat("_ScreenBoxes", 1f);
      _material.SetFloat("_ScreenFlipY", FlipY);
    }

    internal static void BattleOff()
    {
      if (InBattle)
      {
        InBattle = false;
        Off();
        // The Studio's own choices back for the Painter.
        (Comic, RimLight, WholePicture) = _painterLook;
        Plugin.Logger.LogInfo("Anime look off (battle over)");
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
