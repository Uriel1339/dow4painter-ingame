using System.Collections;
using Assets.Code.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using BepInEx.Unity.IL2CPP.Utils;
using Il2CppInterop.Runtime;
using KingArt.Animations;
using KingArt.Dow.Pool;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// The Studio (Andreas, Dec 8, after Gundam Breaker 4's diorama mode): photo tools for the Painter, shown on its right
/// side by StudioPanel. A free camera, the unit's animations (pause, frame by frame), lighting presets with a
/// battlefield view, a parade of posed copies, and hiding the Painter's UI for a clean shot. Unity thread only.
/// </summary>
internal static partial class Studio
{
  internal static ArmyPainterViewModel? Painter => SharingHooks.Painter;

  internal static ArmyPainterSceneManager? Scene
  {
    get
    {
      var s = Painter?._armyPainterSceneManager;
      return s != null && !s.WasCollected ? s : null;
    }
  }

  /// <summary>The Painter's camera.</summary>
  internal static Camera? Cam
  {
    get
    {
      var c = Scene?._armyPainterCameraController?._camera?.Camera;
      return c != null && !c.WasCollected ? c : null;
    }
  }

  /// <summary>The model on show.</summary>
  internal static Transform? Model
  {
    get
    {
      var t = Scene?._animation?._model?.transform;
      return t != null && !t.WasCollected ? t : null;
    }
  }

  static Vector3? _stage;

  /// <summary>
  /// Every frame: the Painter shows units and vehicles on one stage and buildings (Drop Pod...) on another, 120 m away
  /// (Andreas, Dec 8: with the free camera the Drop Pod "didn't render", and buildings added to the parade stood out of
  /// view). When the model moves to the other stage, the free camera and the parade move with it.
  /// </summary>
  internal static void FollowStage()
  {
    var root = Model?.parent;
    if (root == null)
    {
      return;
    }
    OnBattlefield(root);
    var p = root.position;
    if (_stage is { } last && (p - last).sqrMagnitude > 1f)
    {
      var d = p - last;
      FreeCam.Shift(d);
      Parade.Shift(d);
      Plugin.Logger.LogInfo($"Studio: the model is on another stage ({root.name}); camera and parade moved by {d}");
    }
    _stage = p;
    // A new model (once it has settled): the free camera mustn't be inside it.
    var id = Model!.GetInstanceID();
    if (id != _modelId)
    {
      _modelId = id;
      _settleAt = Time.unscaledTime + 0.8f;
    }
    else if (_settleAt > 0 && Time.unscaledTime >= _settleAt)
    {
      _settleAt = 0;
      FreeCam.KeepOutside();
    }
  }

  static int _modelId;
  static float _settleAt;
  static Vector3? _structureHome;

  /// <summary>
  /// Buildings on the battlefield (Andreas, Dec 13: the Thunderhawk stood "waaaay away from the battlefield", while the
  /// parade's units stood on it): the stage the Painter shows the Thunderhawk and the Drop Pod on stands where the units'
  /// stage is, so they load there and the camera frames them there. Setting: Studio StructuresOnBattlefield.
  /// </summary>
  static void OnBattlefield(Transform modelRoot)
  {
    if (Scene is not { } sc || sc._rootStructure is not { } rs || sc._root is not { } units || rs.WasCollected || units.WasCollected)
    {
      return;
    }
    if (Plugin.Cfg.StructuresOnBattlefield.Value)
    {
      _structureHome ??= rs.position;
      if ((rs.position - units.position).sqrMagnitude > 1f)
      {
        rs.position = units.position;
        Plugin.Logger.LogInfo($"Studio: the buildings' stage ({rs.name}) moved onto the units' stage ({units.name}) at {units.position}");
      }
    }
    else if (_structureHome is { } home && (rs.position - home).sqrMagnitude > 1f)
    {
      rs.position = home;
    }
  }

  /// <summary>The buildings' stage back where the game had it (the Painter closing).</summary>
  static void StructuresHome()
  {
    if (_structureHome is { } home && Scene?._rootStructure is { WasCollected: false } rs)
    {
      rs.position = home;
    }
    _structureHome = null;
  }

  /// <summary>Puts everything back when the Painter closes (camera, lights); parade copies are removed.</summary>
  internal static void PainterClosed()
  {
    Scenes.Closed(Scene);
    StructuresHome();
    _stage = null;
    FreeCam.Off();
    PhotoStudio.Off();
    Lighting.Restore();
    Anime.Off();
    HideUi.Show();
    Parade.Clear();
  }

  // ---------------------------------------------------------------------------------------------------------------

  /// <summary>
  /// A free camera: WASD to move, Q / E down and up, right mouse to look around, Shift faster, Ctrl slower. The game's
  /// camera keeps working underneath; the free camera overrides it after the game's update every frame.
  /// </summary>
  internal static class FreeCam
  {
    const int VkRButton = 0x02, VkShift = 0x10, VkCtrl = 0x11;
    static Vector3 _pos;
    static float _yaw, _pitch;
    static Vector2? _lastCursor;
    static Vector3 _homePos;
    static Quaternion _homeRot;
    internal static bool On { get; private set; }
    internal static float Speed = 2f;
    static int _startModel;

    /// <summary>The Painter's own framing of the model on show, at its distance for this model.</summary>
    internal static void Reframe(string why)
    {
      var scene = Scene;
      if (scene == null)
      {
        return;
      }
      try
      {
        scene.SetCameraDistanceImmediate(scene._currentCameraDistance);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Studio: camera framing ({why}): {e.Message}");
      }
    }

    internal static void Toggle()
    {
      if (On)
      {
        Off();
      }
      else
      {
        Start(null, null);
      }
    }

    /// <summary>Takes over the camera where it is (or at the given pose).</summary>
    internal static void Start(Vector3? at, Quaternion? look)
    {
      var c = Cam;
      if (c == null)
      {
        return;
      }
      if (!On)
      {
        _homePos = c.transform.position;
        _homeRot = c.transform.rotation;
      }
      _pos = at ?? c.transform.position;
      _startModel = Model?.GetInstanceID() ?? 0;
      var e = (look ?? c.transform.rotation).eulerAngles;
      _yaw = e.y;
      _pitch = e.x > 180f ? e.x - 360f : e.x;
      On = true;
      InBattlefield = false;
      Blur.Hide();
      Plugin.Logger.LogInfo("Studio: free camera on");
    }

    /// <summary>The free camera at a point looking at another (camera moves for recordings).</summary>
    internal static void Place(Vector3 at, Vector3 target)
    {
      _pos = at;
      var e = Quaternion.LookRotation(target - at).eulerAngles;
      _yaw = e.y;
      _pitch = e.x > 180f ? e.x - 360f : e.x;
    }

    internal static void Off()
    {
      if (!On)
      {
        return;
      }
      On = false;
      InBattlefield = false;
      if (!Plugin.Cfg.NoBlur.Value)
      {
        Blur.Show();
      }
      var c = Cam;
      if (c != null)
      {
        c.transform.SetPositionAndRotation(_homePos, _homeRot);
      }
      // The Painter moves its camera only when it frames a new model: where it was can be too close to a bigger model
      // chosen since (Andreas, Dec 8: the Drop Pod vanished). Then the Painter frames the model on show again.
      if (Model != null && Model.GetInstanceID() != _startModel)
      {
        Reframe("off");
      }
      Plugin.Logger.LogInfo("Studio: free camera off");
    }

    /// <summary>The model moved to another stage: the free camera keeps its place relative to it.</summary>
    internal static void Shift(Vector3 d)
    {
      _homePos += d;
      if (On)
      {
        _pos += d;
      }
    }

    /// <summary>A bigger model than the last: if the free camera is inside its bounds, it backs out along its view until
    /// the whole model fits.</summary>
    internal static void KeepOutside()
    {
      var c = Cam;
      var m = Scene?._animation?._model;
      if (!On || c == null || m == null)
      {
        return;
      }
      var b = ModelInstance.GetBounds(m);
      var grown = b;
      grown.Expand(0.5f);
      if (!grown.Contains(_pos))
      {
        return;
      }
      var forward = Quaternion.Euler(_pitch, _yaw, 0f) * Vector3.forward;
      var fit = b.extents.magnitude / Mathf.Sin(Mathf.Deg2Rad * c.fieldOfView / 2f);
      _pos = b.center - forward * fit;
      Plugin.Logger.LogInfo("Studio: free camera backed out of the new model");
    }

    /// <summary>After the game's update: moves the camera by the keys and the mouse.</summary>
    internal static void LateUpdate()
    {
      if (!On)
      {
        return;
      }
      var c = Cam;
      if (c == null)
      {
        On = false;
        return;
      }
      var dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
      var focused = Native.GameFocused() && !StudioPanel.Typing;
      if (focused && Native.KeyHeld(VkRButton))
      {
        var p = Native.CursorInGame();
        if (_lastCursor is { } last)
        {
          _yaw += (p.x - last.x) * 0.2f;
          // Game coordinates grow downwards, as the camera's pitch does.
          _pitch = Mathf.Clamp(_pitch + (p.y - last.y) * 0.2f, -89f, 89f);
          InBattlefield &= p == last;
        }
        _lastCursor = p;
      }
      else
      {
        _lastCursor = null;
      }
      var rot = Quaternion.Euler(_pitch, _yaw, 0f);
      if (focused)
      {
        var move = Vector3.zero;
        move.z += Native.KeyHeld('W') ? 1 : 0;
        move.z -= Native.KeyHeld('S') ? 1 : 0;
        move.x += Native.KeyHeld('D') ? 1 : 0;
        move.x -= Native.KeyHeld('A') ? 1 : 0;
        var up = (Native.KeyHeld('E') ? 1 : 0) - (Native.KeyHeld('Q') ? 1 : 0);
        var speed = Speed * (Native.KeyHeld(VkShift) ? 4f : 1f) * (Native.KeyHeld(VkCtrl) ? 0.25f : 1f);
        _pos += (rot * move + Vector3.up * up) * speed * dt;
        // Moved by hand: the view stays where the player put it.
        InBattlefield &= move == Vector3.zero && up == 0;
      }
      c.transform.SetPositionAndRotation(_pos, rot);
    }

    /// <summary>On while the camera is where Battlefield put it: the view follows the parade as it grows.</summary>
    internal static bool InBattlefield { get; private set; }

    /// <summary>The view from an RTS camera: high above and behind, about 55 degrees down, as a battle shows it. It fits
    /// the model and every parade copy between the Painter's menus (Andreas, Dec 8: a Redemptor added in this view stood
    /// outside it).</summary>
    internal static void BattlefieldView()
    {
      if (Fit(55f, null, 0.42f))
      {
        InBattlefield = true;
      }
    }

    /// <summary>The camera <paramref name="elevation"/> degrees above the parade (and the model, unless hidden), from
    /// <paramref name="from"/>'s side (else the camera's), backed off until everything fits in
    /// <paramref name="widthShare"/> of the screen's width (0.42: between the Painter's menus).</summary>
    internal static bool Fit(float elevation, Vector3? from, float widthShare)
    {
      var c = Cam;
      var model = Model;
      var m = Scene?._animation?._model;
      if (c == null || model == null || m == null)
      {
        return false;
      }
      Bounds? all = Parade.ModelHidden ? null : ModelInstance.GetBounds(m);
      if (Parade.Bounds() is { } p)
      {
        if (all is { } a)
        {
          a.Encapsulate(p);
          all = a;
        }
        else
        {
          all = p;
        }
      }
      var b = all ?? new Bounds(model.position, Vector3.one * 2f);
      var back = (from ?? (On ? _homePos : c.transform.position)) - b.center;
      back.y = 0;
      back = back.sqrMagnitude < 0.01f ? Vector3.back : back.normalized;
      // The narrower of the camera's height and the free middle of the screen (the Painter's menus cover the sides).
      var vfov = c.fieldOfView;
      var hfov = Camera.VerticalToHorizontalFieldOfView(vfov, c.aspect);
      var half = Mathf.Min(vfov, hfov * widthShare) / 2f;
      var dist = Mathf.Max(2f, b.extents.magnitude) / Mathf.Sin(half * Mathf.Deg2Rad) * 1.05f;
      var dir = (back * Mathf.Cos(elevation * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(elevation * Mathf.Deg2Rad)).normalized;
      var pos = b.center + dir * dist;
      Start(pos, Quaternion.LookRotation(b.center - pos, Vector3.up));
      return true;
    }

    /// <summary>The parade changed: a battlefield view frames it again.</summary>
    internal static void FollowParade()
    {
      if (On && InBattlefield)
      {
        BattlefieldView();
      }
    }
  }

  // ---------------------------------------------------------------------------------------------------------------

  /// <summary>
  /// Lighting presets: the Painter's own, and looks closer to a battle (daylight, overcast, dusk, night). Painters noticed
  /// their schemes look different in battle: these change the Painter's lights, ambient light and the key light's angle.
  /// </summary>
  internal static class Lighting
  {
    sealed record Saved(Light Light, Color Color, float Intensity, Quaternion Rotation, float Temperature, bool UsesTemperature);

    static readonly List<Saved> Original = new();
    static Color _ambient;
    static float _ambientIntensity;
    internal static string Current = "Painter";

    // name, key light colour, key strength, others' strength, ambient colour, ambient strength, key light's angle above the ground (0: as is)
    internal static readonly (string Name, Color Key, float KeyMul, float FillMul, Color Ambient, float AmbientMul, float Elevation)[] Presets =
    {
      ("Painter", Color.white, 1f, 1f, Color.white, 1f, 0f),
      ("Daylight", new Color(1f, 0.96f, 0.9f), 1.25f, 0.6f, new Color(0.75f, 0.8f, 0.9f), 1.1f, 55f),
      ("Cloudy", new Color(0.85f, 0.9f, 1f), 0.6f, 0.9f, new Color(0.8f, 0.82f, 0.86f), 1.5f, 70f),
      ("Dusk", new Color(1f, 0.62f, 0.36f), 0.85f, 0.45f, new Color(0.55f, 0.45f, 0.6f), 0.8f, 15f),
      ("Night", new Color(0.55f, 0.65f, 1f), 0.4f, 0.3f, new Color(0.25f, 0.3f, 0.45f), 0.6f, 35f),
    };

    // The sliders (Andreas, Dec 9: "more manual controls on brightness, etc."), on top of any light: picture brightness
    // in stops, colour saturation and warmth (HDRP's colour adjustments and white balance), the sun's strength (times),
    // height (degrees above the ground) and turn (degrees from behind the camera; NaN: as the light has it).
    internal static float Brightness, Saturation, Warmth;
    internal static float SunStrength = 1f, SunHeight = float.NaN, SunTurn = float.NaN;

    static Light? _key;
    static float _keyIntensity;
    static Quaternion _keyRotation;

    static void Capture()
    {
      if (Original.Count > 0 && Original.All(s => s.Light != null && !s.Light.WasCollected && s.Light.isActiveAndEnabled))
      {
        return;
      }
      Original.Clear();
      foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Light>(), FindObjectsSortMode.None))
      {
        var l = o.Cast<Light>();
        // The photo studio's lights aren't the Painter's; a Painter light it turned off keeps its real strength.
        if (l.isActiveAndEnabled && !PhotoStudio.IsLamp(l))
        {
          Original.Add(new Saved(l, l.color, PhotoStudio.Strength(l), l.transform.rotation, l.colorTemperature, l.useColorTemperature));
        }
      }
      _ambient = RenderSettings.ambientLight;
      _ambientIntensity = RenderSettings.ambientIntensity;
      Plugin.Logger.LogInfo("Studio: lights " + string.Join(", ", Original.Select(s => $"{s.Light.name} {s.Light.type} {s.Intensity:0.##}")));
    }

    /// <summary>The light presets, then the battles' lights.</summary>
    internal static IEnumerable<string> Names => Presets.Select(p => p.Name).Concat(BattleLight.List.Select(f => BattleLight.Prefix + f.Name));

    internal static void Apply(string name)
    {
      var battle = name.StartsWith(BattleLight.Prefix) ? BattleLight.List.FirstOrDefault(f => BattleLight.Prefix + f.Name == name) : null;
      var p = Presets.FirstOrDefault(x => x.Name == name);
      // The Painter's lights only (elsewhere the menu's world map has its own sun).
      if ((p.Name == null && battle == null) || Scene == null)
      {
        return;
      }
      Capture();
      if (Original.Count == 0)
      {
        StudioPanel.Say("No lights found in the Painter.");
        return;
      }
      // The key light: the strongest directional light (else the strongest light).
      var key = Original.Where(s => s.Light.type == LightType.Directional).OrderByDescending(s => s.Intensity).FirstOrDefault()
        ?? Original.OrderByDescending(s => s.Intensity).First();
      foreach (var s in Original)
      {
        if (s.Light == null || s.Light.WasCollected)
        {
          continue;
        }
        var isKey = ReferenceEquals(s, key);
        s.Light.colorTemperature = s.Temperature;
        s.Light.useColorTemperature = s.UsesTemperature;
        if (battle != null)
        {
          // A battle has its sun and nothing else: the Painter's other lights go dark.
          s.Light.color = isKey ? new Color(battle.SunColor[0], battle.SunColor[1], battle.SunColor[2], battle.SunColor[3]) : s.Color;
          s.Light.intensity = isKey ? battle.SunIntensity : 0f;
          if (isKey)
          {
            s.Light.colorTemperature = battle.SunTemperature;
            s.Light.useColorTemperature = battle.SunUsesTemperature;
            s.Light.transform.rotation = Quaternion.Euler(battle.SunHeight, CameraYaw() + battle.SunTurn, 0);
          }
          else
          {
            s.Light.transform.rotation = s.Rotation;
          }
          continue;
        }
        s.Light.color = isKey ? s.Color * p.Key : s.Color;
        s.Light.intensity = s.Intensity * (isKey ? p.KeyMul : p.FillMul);
        if (isKey && p.Elevation > 0)
        {
          var e = s.Rotation.eulerAngles;
          s.Light.transform.rotation = Quaternion.Euler(p.Elevation, e.y, e.z);
        }
        else
        {
          s.Light.transform.rotation = s.Rotation;
        }
      }
      if (battle == null)
      {
        RenderSettings.ambientLight = name == "Painter" ? _ambient : _ambient * p.Ambient;
        RenderSettings.ambientIntensity = _ambientIntensity * p.AmbientMul;
      }
      _key = key.Light;
      _keyIntensity = key.Light.intensity;
      _keyRotation = key.Light.transform.rotation;
      Current = name;
      BattleLight.Use(battle);
      Tweak();
    }

    static float CameraYaw() => Cam != null ? Cam.transform.eulerAngles.y : 0f;

    /// <summary>The key light's angle above the ground and its turn from behind the camera, as it shines now.</summary>
    internal static (float Height, float Turn) SunAngles
    {
      get
      {
        if (_key == null || _key.WasCollected)
        {
          return (float.IsNaN(SunHeight) ? 45f : SunHeight, float.IsNaN(SunTurn) ? 0f : SunTurn);
        }
        var e = _key.transform.eulerAngles;
        return (e.x > 180 ? e.x - 360 : e.x, Mathf.DeltaAngle(CameraYaw(), e.y));
      }
    }

    /// <summary>The sliders' sun on the key light as the light set it.</summary>
    static void Tweak()
    {
      if (_key == null || _key.WasCollected)
      {
        return;
      }
      _key.intensity = _keyIntensity * SunStrength;
      var e = _keyRotation.eulerAngles;
      _key.transform.rotation = Quaternion.Euler(float.IsNaN(SunHeight) ? e.x : SunHeight, float.IsNaN(SunTurn) ? e.y : CameraYaw() + SunTurn, 0);
      // The photo studio turned the Painter's lights off: they stay off.
      PhotoStudio.Dim();
    }

    /// <summary>A slider moved: the sun now, the picture's settings in the light's volume.</summary>
    internal static void Adjusted(bool picture)
    {
      if (_key == null || _key.WasCollected)
      {
        Apply(Current);
        return;
      }
      Tweak();
      if (picture)
      {
        BattleLight.Build();
      }
    }

    /// <summary>The sliders back to neutral.</summary>
    internal static void ResetSliders()
    {
      Brightness = Saturation = Warmth = 0;
      SunStrength = 1;
      SunHeight = SunTurn = float.NaN;
      Adjusted(true);
    }

    internal static void Restore()
    {
      if (Current != "Painter" && Original.Count > 0)
      {
        Apply("Painter");
      }
      Original.Clear();
      Current = "Painter";
      _key = null;
      // Nothing of the Painter's light goes into battle (the light's volume outlives the Painter's scene).
      Brightness = Saturation = Warmth = 0;
      SunStrength = 1;
      SunHeight = SunTurn = float.NaN;
      BattleLight.Use(null);
    }
  }

  // ---------------------------------------------------------------------------------------------------------------

  /// <summary>
  /// A picture without any UI: the Painter's own capture (the one it makes scheme thumbnails with) from the camera as it
  /// is (free camera included), at the screen's size, without the dark band the Painter puts behind its menus. Saved to
  /// Pictures\DoW4 Painter and copied to the clipboard (Andreas, Dec 8: players expect to paste it straight away).
  /// </summary>
  internal static class Photo
  {
    internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DoW4 Painter");

    internal static void Save()
    {
      var scene = Scene;
      if (scene == null)
      {
        StudioPanel.Say("Open the Painter first.");
        return;
      }
      var folder = Folder;
      Directory.CreateDirectory(folder);
      var title = Painter?.SelectedPreset?.SchemeData?.Title ?? "Scheme";
      var bad = Path.GetInvalidFileNameChars();
      var safe = new string(title.Select(ch => bad.Contains(ch) ? '_' : ch).ToArray()).Trim();
      var name = $"{(safe == "" ? "Scheme" : safe)} {DateTime.Now:yyyy-MM-dd HH-mm-ss}";
      if (PhotoStudio.Transparent && SaveTransparent(scene, folder, name))
      {
        return;
      }
      var wasOff = Vignettes.Hidden;
      Vignettes.Hide();
      Texture2D? tex;
      try
      {
        tex = scene.CaptureScreenShotNoFraming(Screen.width, Screen.height, name, folder);
      }
      finally
      {
        if (!wasOff)
        {
          Vignettes.Show();
        }
      }
      var file = Path.Combine(folder, name + ".png");
      // The game saves the file itself; if it didn't, the picture is written here.
      if (!File.Exists(file) && tex != null)
      {
        File.WriteAllBytes(file, ImageConversion.EncodeToPNG(tex).ToArray());
      }
      var copied = false;
      try
      {
        copied = tex != null && Native.CopyImage(Dib(tex), File.Exists(file) ? File.ReadAllBytes(file) : null);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Studio: clipboard: " + e.Message);
      }
      if (tex != null)
      {
        Object.Destroy(tex);
      }
      StudioPanel.Say(!File.Exists(file) ? "The picture couldn't be saved."
        : $"Saved to Pictures\\DoW4 Painter{(copied ? " and copied to the clipboard" : "")}: {name}.png");
    }

    /// <summary>The photo studio's transparent background: the picture with alpha, as "<name> (transparent).png". False
    /// when it couldn't be made (then the ordinary picture is saved).</summary>
    static bool SaveTransparent(ArmyPainterSceneManager scene, string folder, string name)
    {
      var temp = Path.Combine(Path.GetTempPath(), "DoW4Painter");
      Directory.CreateDirectory(temp);
      var wasOff = Vignettes.Hidden;
      Vignettes.Hide();
      byte[]? png;
      var n = 0;
      try
      {
        png = PhotoStudio.TransparentPng(() =>
        {
          var tmp = "studio-" + DateTime.Now.Ticks + "-" + n++;
          var tex = scene.CaptureScreenShotNoFraming(Screen.width, Screen.height, tmp, temp);
          try
          {
            File.Delete(Path.Combine(temp, tmp + ".png"));
          }
          catch (Exception)
          {
          }
          return tex;
        });
      }
      finally
      {
        if (!wasOff)
        {
          Vignettes.Show();
        }
      }
      if (png == null)
      {
        Plugin.Logger.LogWarning("Studio: the transparent picture couldn't be made (the two pictures were the same); saving the plain one.");
        return false;
      }
      var file = Path.Combine(folder, name + " (transparent).png");
      File.WriteAllBytes(file, png);
      StudioPanel.Say($"Saved with a transparent background to Pictures\\DoW4 Painter: {Path.GetFileName(file)}");
      return true;
    }

    /// <summary>A picture of the screen without the UI, as PNG bytes (the screenshot run's group shots).</summary>
    internal static byte[]? Png()
    {
      var scene = Scene;
      if (scene == null)
      {
        return null;
      }
      var folder = Path.Combine(Path.GetTempPath(), "DoW4Painter");
      Directory.CreateDirectory(folder);
      var name = "run-" + DateTime.Now.Ticks;
      var wasOff = Vignettes.Hidden;
      Vignettes.Hide();
      Texture2D? tex;
      try
      {
        tex = scene.CaptureScreenShotNoFraming(Screen.width, Screen.height, name, folder);
      }
      finally
      {
        if (!wasOff)
        {
          Vignettes.Show();
        }
      }
      var file = Path.Combine(folder, name + ".png");
      var png = File.Exists(file) ? File.ReadAllBytes(file) : tex != null ? ImageConversion.EncodeToPNG(tex).ToArray() : null;
      try
      {
        File.Delete(file);
      }
      catch (Exception)
      {
      }
      if (tex != null)
      {
        Object.Destroy(tex);
      }
      return png;
    }

    /// <summary>The picture as a Windows bitmap (CF_DIB): a 40-byte header and bottom-up BGRA rows, as Unity keeps them.</summary>
    static byte[] Dib(Texture2D tex)
    {
      int w = tex.width, h = tex.height;
      var raw = tex.GetRawTextureData().ToArray();
      var px = w * h;
      // Bytes per pixel and where red, green, blue sit in the texture's format.
      var (bpp, r, g, b) = tex.format switch
      {
        TextureFormat.RGBA32 => (4, 0, 1, 2),
        TextureFormat.ARGB32 => (4, 1, 2, 3),
        TextureFormat.BGRA32 => (4, 2, 1, 0),
        TextureFormat.RGB24 => (3, 0, 1, 2),
        _ => (0, 0, 0, 0),
      };
      var dib = new byte[40 + px * 4];
      BitConverter.GetBytes(40).CopyTo(dib, 0);
      BitConverter.GetBytes(w).CopyTo(dib, 4);
      BitConverter.GetBytes(h).CopyTo(dib, 8);
      BitConverter.GetBytes((short)1).CopyTo(dib, 12);
      BitConverter.GetBytes((short)32).CopyTo(dib, 14);
      BitConverter.GetBytes(px * 4).CopyTo(dib, 20);
      if (bpp == 0 || raw.Length < px * bpp)
      {
        // Any other format: through Unity's colour reader.
        var colors = tex.GetPixels32();
        for (var i = 0; i < px; i++)
        {
          var c = colors[i];
          var o = 40 + i * 4;
          dib[o] = c.b;
          dib[o + 1] = c.g;
          dib[o + 2] = c.r;
          dib[o + 3] = 255;
        }
        return dib;
      }
      for (var i = 0; i < px; i++)
      {
        var s = i * bpp;
        var o = 40 + i * 4;
        dib[o] = raw[s + b];
        dib[o + 1] = raw[s + g];
        dib[o + 2] = raw[s + r];
        dib[o + 3] = 255;
      }
      return dib;
    }

    internal static void OpenFolder()
    {
      Directory.CreateDirectory(Folder);
      System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{Folder}\"") { UseShellExecute = true });
    }
  }
}
