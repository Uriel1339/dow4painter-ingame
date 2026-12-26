using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Photo studio (Andreas, Dec 12: "create custom lights and move them around - like a photo studio", "Greenscreen
  /// entire background all around the models and characters for implementing custom backgrounds", "sliders/controls
  /// for the lightbox").
  /// - Lights of your own, up to four: copies of the Painter's own lights (its strongest spot and point lights), so they
  ///   come with the game's light units and shadows. Each sits around the middle of the model on show by turn (from
  ///   behind the camera, like the sun's slider), height (degrees above the ground) and distance, aimed at it, with a
  ///   colour and a strength (times the copied light's). "From camera" puts the picked light where the camera is. The
  ///   Painter's lights can be turned off, leaving yours.
  /// - Background: the model's and the parade copies' renderers move to a layer nothing else uses and the camera draws
  ///   only that layer (the backdrop isn't made of renderers that can be switched off one by one, and its rocks share
  ///   the model's layer, Dec 12; colliders keep their layer, so picking parts still works), and every pixel with
  ///   nothing drawn on it is painted one colour after post-processing (pass "Backdrop" of the mod's shader bundle), so
  ///   exposure, colour grading and the vignette leave it even, for keying out in a picture editor.
  ///   "Transparent" (Andreas, Dec 12: "we should support both to allow different workflows"): grey on screen; the F7
  ///   picture is taken twice, over black and over white, and each pixel's opacity is what the background change did to
  ///   it (difference matting), so soft edges, glow and outlines keep their real see-through amount. The game's
  ///   pictures have no alpha of their own (HDRP draws into a colour buffer without it).
  /// Everything goes when the Painter closes.
  /// </summary>
  internal static class PhotoStudio
  {
    internal sealed class Lamp
    {
      public GameObject Go = null!;
      public Light Light = null!;
      /// <summary>The copied light's strength over its distance squared: at Strength 1 the copy lights the model as the
      /// original did from where it stands (a copy at the original's strength, closer, washed the model out white).</summary>
      public float BaseIntensity;
      public bool Spot;
      public float Turn = -45f, Height = 35f, Distance = 3f, Strength = 0.15f;
      public int Colour;
    }

    const int MaxLamps = 4;
    internal static readonly List<Lamp> Lamps = new();
    static int _picked = -1;

    internal static readonly (string Name, Color Color)[] Colours =
    {
      ("White", Color.white), ("Warm", new Color(1f, 0.8f, 0.58f)), ("Cool", new Color(0.66f, 0.8f, 1f)),
      ("Red", new Color(1f, 0.18f, 0.12f)), ("Orange", new Color(1f, 0.5f, 0.1f)), ("Yellow", new Color(1f, 0.9f, 0.3f)),
      ("Green", new Color(0.3f, 1f, 0.35f)), ("Cyan", new Color(0.3f, 0.95f, 1f)), ("Blue", new Color(0.2f, 0.4f, 1f)),
      ("Purple", new Color(0.7f, 0.3f, 1f)), ("Pink", new Color(1f, 0.4f, 0.75f)),
    };

    // Keying colours: chroma green and blue as video uses them.
    internal static readonly (string Name, Color Color)[] Backgrounds =
    {
      ("Scene", Color.clear), ("Green screen", new Color(0f, 0.694f, 0.251f)), ("Blue screen", new Color(0f, 0.278f, 0.733f)),
      ("Black", Color.black), ("White", Color.white), ("Grey", new Color(0.5f, 0.5f, 0.5f)),
      ("Transparent", new Color(0.5f, 0.5f, 0.5f)),
    };

    static int _background;
    static Camera? _maskedCam;
    static int _cullingMask;
    static float _nextHide;
    static int _layer = -1;
    // The model's renderer objects moved to the studio layer: object -> its layer before.
    static readonly Dictionary<IntPtr, (GameObject Go, int Layer)> Moved = new();
    static GameObject? _volumeObject;
    static CustomPassVolume? _volume;
    static FullScreenCustomPass? _fill;

    // The Painter's lights while turned off: light -> its strength before.
    static readonly Dictionary<IntPtr, (Light Light, float Intensity)> Dimmed = new();

    internal static bool PainterLightsOff { get; private set; }

    internal static Lamp? Picked => _picked >= 0 && _picked < Lamps.Count ? Lamps[_picked] : null;

    internal static bool IsLamp(Light l) => Lamps.Any(x => x.Light.Pointer == l.Pointer);

    /// <summary>A Painter light's strength, also while the photo studio has it turned off.</summary>
    internal static float Strength(Light l) => Dimmed.TryGetValue(l.Pointer, out var d) ? d.Intensity : l.intensity;

    internal static string PickedText => Picked is { } l ? $"{(l.Spot ? "Spot" : "Light")} {_picked + 1} of {Lamps.Count}" : "No lights of yours";
    internal static string ColourText => Picked is { } l ? "Colour: " + Colours[l.Colour].Name : "Colour";
    internal static string BackgroundText => "Background: " + Backgrounds[_background].Name;

    /// <summary>The F7 picture gets a see-through background.</summary>
    internal static bool Transparent => Backgrounds[_background].Name == "Transparent";

    /// <summary>The picture over black and over white, then each pixel's opacity and colour from the two: the PNG
    /// bytes with alpha, or null when the two pictures came out the same (the fill didn't change between them).</summary>
    internal static byte[]? TransparentPng(Func<Texture2D?> capture)
    {
      if (_fill == null || _volumeObject == null || _volumeObject.WasCollected || !_volumeObject.activeSelf)
      {
        return null;
      }
      var m = _fill.fullscreenPassMaterial;
      Texture2D? dark = null, light = null;
      try
      {
        m.SetColor("_FillColor", Color.black);
        dark = capture();
        m.SetColor("_FillColor", Color.white);
        light = capture();
      }
      finally
      {
        m.SetColor("_FillColor", Backgrounds[_background].Color);
      }
      if (dark == null || light == null || dark.width != light.width || dark.height != light.height)
      {
        return null;
      }
      var w = dark.width;
      var h = dark.height;
      var b = dark.GetPixels32();
      var l = light.GetPixels32();
      var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
      var px = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color32>(w * h);
      var changed = 0;
      for (var i = 0; i < px.Length; i++)
      {
        var k = b[i];
        var s = l[i];
        // Over white a pixel shows (1 - alpha) more of the background than over black, per channel.
        var diff = Math.Max(s.r - k.r, Math.Max(s.g - k.g, s.b - k.b));
        // The two pictures differ by a few steps inside the model too (alpha 251 there, Dec 12): that's noise.
        if (diff <= 4)
        {
          diff = 0;
        }
        if (diff > 0)
        {
          changed++;
        }
        var a = Math.Clamp(255 - diff, 0, 255);
        if (a == 0)
        {
          px[i] = new Color32(0, 0, 0, 0);
          continue;
        }
        // The colour without the black under it: what was drawn, at full strength.
        px[i] = new Color32((byte)Math.Min(255, k.r * 255 / a), (byte)Math.Min(255, k.g * 255 / a), (byte)Math.Min(255, k.b * 255 / a), (byte)a);
      }
      Object.Destroy(dark);
      Object.Destroy(light);
      if (changed == 0)
      {
        Object.Destroy(outTex);
        return null;
      }
      outTex.SetPixels32(px);
      outTex.Apply(false);
      var png = ImageConversion.EncodeToPNG(outTex).ToArray();
      Object.Destroy(outTex);
      return png;
    }
    /// <summary>The background's name now (a studio setup keeps it).</summary>
    internal static string BackgroundName => Backgrounds[_background].Name;

    /// <summary>A background by its name (a studio setup); unknown names leave it as it is.</summary>
    internal static void UseBackground(string name)
    {
      var i = Array.FindIndex(Backgrounds, b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
      if (i < 0 || i == _background || Scene == null)
      {
        return;
      }
      _background = i;
      if (i == 0)
      {
        ShowBackdrop();
        return;
      }
      HideBackdrop();
      Fill();
    }

    /// <summary>The Painter's own lights off or on (a studio setup).</summary>
    internal static void SetPainterLights(bool off)
    {
      if (off != PainterLightsOff)
      {
        TogglePainterLights();
      }
    }

    /// <summary>Every light of yours removed (before a studio setup puts its own).</summary>
    internal static void ClearLamps()
    {
      foreach (var l in Lamps)
      {
        if (l.Go != null && !l.Go.WasCollected)
        {
          Object.Destroy(l.Go);
        }
      }
      Lamps.Clear();
      _picked = -1;
    }

    internal static string PainterLightsText => PainterLightsOff ? "Painter lights: off" : "Painter lights: on";

    // ---------------------------------------------------------------------------------------------------------------
    // Lights

    internal static void Add(bool spot)
    {
      if (Scene == null)
      {
        StudioPanel.Say("Open the Painter first.");
        return;
      }
      if (Lamps.Count >= MaxLamps)
      {
        StudioPanel.Say($"Up to {MaxLamps} lights of your own.");
        return;
      }
      var source = Source(spot);
      if (source == null)
      {
        StudioPanel.Say("No Painter light to copy.");
        return;
      }
      var go = Object.Instantiate(source.gameObject);
      go.name = "DoW4Painter studio light";
      // Only the light: no children or other parts of the copied object.
      for (var i = go.transform.childCount - 1; i >= 0; i--)
      {
        Object.Destroy(go.transform.GetChild(i).gameObject);
      }
      go.SetActive(true);
      var light = go.GetComponent(Il2CppType.Of<Light>()).Cast<Light>();
      light.enabled = true;
      light.useColorTemperature = false;
      var away = Mathf.Max(0.5f, Vector3.Distance(source.transform.position, Centre()));
      var lamp = new Lamp { Go = go, Light = light, BaseIntensity = Strength(source) / (away * away), Spot = spot };
      // A second, third light on the other side, higher.
      lamp.Turn = Lamps.Count switch { 0 => -45f, 1 => 45f, 2 => 180f, _ => 0f };
      lamp.Height = Lamps.Count == 2 ? 50f : 35f;
      lamp.Distance = Math.Max(2f, Size() * 1.5f);
      Lamps.Add(lamp);
      _picked = Lamps.Count - 1;
      Place(lamp);
      Plugin.Logger.LogInfo($"Photo studio: light {Lamps.Count} copies {source.name} ({source.type}, {Strength(source):0} at {away:0.0} m)");
      StudioPanel.Say($"{PickedText} added. Move it with the sliders.");
    }

    /// <summary>The Painter's light to copy: the spot or point light that lights the model most (strength over distance
    /// squared; the strongest spot by itself was a building's light 250 m away), not ours.</summary>
    static Light? Source(bool spot)
    {
      Light? best = null;
      var bestIntensity = -1f;
      var centre = Centre();
      foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Light>(), FindObjectsSortMode.None))
      {
        var l = o.Cast<Light>();
        if (l.type != (spot ? LightType.Spot : LightType.Point) || Lamps.Any(x => x.Light.Pointer == l.Pointer))
        {
          continue;
        }
        var away = Mathf.Max(0.5f, Vector3.Distance(l.transform.position, centre));
        var intensity = Strength(l) / (away * away);
        if (intensity > bestIntensity)
        {
          best = l;
          bestIntensity = intensity;
        }
      }
      return best;
    }

    internal static void Remove()
    {
      if (Picked is not { } l)
      {
        StudioPanel.Say("No light picked.");
        return;
      }
      Object.Destroy(l.Go);
      Lamps.RemoveAt(_picked);
      _picked = Math.Min(_picked, Lamps.Count - 1);
      StudioPanel.Say("Light removed.");
    }

    internal static void Pick(int by)
    {
      if (Lamps.Count > 0)
      {
        _picked = ((_picked + by) % Lamps.Count + Lamps.Count) % Lamps.Count;
      }
    }

    internal static void NextColour()
    {
      if (Picked is { } l)
      {
        l.Colour = (l.Colour + 1) % Colours.Length;
        Place(l);
      }
    }

    /// <summary>The picked light where the camera is, aimed at the model.</summary>
    internal static void FromCamera()
    {
      if (Picked is not { } l || Cam == null)
      {
        StudioPanel.Say("Add a light first.");
        return;
      }
      var to = Cam.transform.position - Centre();
      l.Distance = Mathf.Clamp(to.magnitude, 0.5f, 30f);
      l.Height = Mathf.Asin(Mathf.Clamp(to.y / Mathf.Max(to.magnitude, 0.001f), -1f, 1f)) * Mathf.Rad2Deg;
      l.Turn = 0f;
      Place(l);
    }

    /// <summary>A slider moved: the picked light to its place.</summary>
    internal static void Adjusted()
    {
      if (Picked is { } l)
      {
        Place(l);
      }
    }

    static void Place(Lamp l)
    {
      if (l.Go == null || l.Go.WasCollected)
      {
        return;
      }
      var centre = Centre();
      var yaw = ((Cam != null ? Cam.transform.eulerAngles.y : 0f) + l.Turn) * Mathf.Deg2Rad;
      var el = l.Height * Mathf.Deg2Rad;
      // Turn 0: behind the camera, i.e. lighting the side the camera sees.
      var dir = new Vector3(-Mathf.Sin(yaw) * Mathf.Cos(el), Mathf.Sin(el), -Mathf.Cos(yaw) * Mathf.Cos(el));
      l.Go.transform.position = centre + dir * l.Distance;
      l.Go.transform.rotation = Quaternion.LookRotation(-dir);
      l.Light.color = Colours[l.Colour].Color;
      l.Light.intensity = l.BaseIntensity * l.Distance * l.Distance * l.Strength;
    }

    /// <summary>The middle of the model on show (its renderers' bounds), else a little above the Painter's stage.</summary>
    static Vector3 Centre() => ModelBounds() is { } b ? b.center : (Model != null ? Model.position + Vector3.up : Vector3.up);

    static float Size() => ModelBounds() is { } b ? b.size.magnitude : 2f;

    static Bounds? ModelBounds()
    {
      if (Model == null)
      {
        return null;
      }
      Bounds? all = null;
      foreach (var r in Model.GetComponentsInChildren<Renderer>(false))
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
      return all;
    }

    /// <summary>The Painter's own lights off (yours stay), or back on.</summary>
    internal static void TogglePainterLights()
    {
      PainterLightsOff = !PainterLightsOff;
      if (PainterLightsOff)
      {
        Dim();
      }
      else
      {
        Undim();
      }
      StudioPanel.Say(PainterLightsOff ? "The Painter's lights are off: only yours light the model (and the sky's light)." : "The Painter's lights are on again.");
    }

    /// <summary>The Painter's lights to 0 (again after a light preset set them).</summary>
    internal static void Dim()
    {
      if (!PainterLightsOff)
      {
        return;
      }
      foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Light>(), FindObjectsSortMode.None))
      {
        var l = o.Cast<Light>();
        if (Lamps.Any(x => x.Light.Pointer == l.Pointer))
        {
          continue;
        }
        if (!Dimmed.ContainsKey(l.Pointer) || l.intensity > 0)
        {
          Dimmed[l.Pointer] = (l, l.intensity);
        }
        l.intensity = 0;
      }
    }

    static void Undim()
    {
      foreach (var (light, intensity) in Dimmed.Values)
      {
        if (light != null && !light.WasCollected)
        {
          light.intensity = intensity;
        }
      }
      Dimmed.Clear();
      // A light preset may be on: it sets the Painter's lights as it wants them.
      Lighting.Apply(Lighting.Current);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // Background

    internal static void NextBackground()
    {
      if (Scene == null)
      {
        StudioPanel.Say("Open the Painter first.");
        return;
      }
      _background = (_background + 1) % Backgrounds.Length;
      if (_background == 0)
      {
        ShowBackdrop();
        StudioPanel.Say("The scene's backdrop again.");
        return;
      }
      HideBackdrop();
      Fill();
      StudioPanel.Say($"{Backgrounds[_background].Name}: the backdrop is hidden, the background one even colour (F7 for a picture).");
    }

    /// <summary>With the Studio, twice a second: the fill pass once the shader is there, and backdrop parts that
    /// appeared since hidden too.</summary>
    internal static void Tick()
    {
      if (_background == 0)
      {
        return;
      }
      Fill();
      if (Time.unscaledTime >= _nextHide)
      {
        HideBackdrop();
      }
    }

    static void Fill()
    {
      try
      {
        if (Anime.Shaders() is not { } m)
        {
          return;
        }
        if (_volumeObject == null || _volumeObject.WasCollected || _volume == null || _volume.WasCollected)
        {
          // Its own material: the colour doesn't touch the anime look's.
          var fillMaterial = new Material(m) { hideFlags = HideFlags.DontUnloadUnusedAsset };
          _fill = CustomPass.CreateFullScreenPass(fillMaterial, CustomPass.TargetBuffer.Camera, CustomPass.TargetBuffer.Camera);
          _fill.name = "DoW4Painter Backdrop";
          _fill.materialPassName = "Backdrop";
          _fill.fetchColorBuffer = false;
          _volumeObject = new GameObject("DoW4Painter_Backdrop");
          Object.DontDestroyOnLoad(_volumeObject);
          _volumeObject.SetActive(false);
          _volume = _volumeObject.AddComponent(Il2CppType.Of<CustomPassVolume>()).Cast<CustomPassVolume>();
          _volume.isGlobal = true;
          _volume.injectionPoint = CustomPassInjectionPoint.AfterPostProcess;
          _volume.priority = 101;
          _volume.customPasses.Add(_fill);
        }
        // The picture after post-processing is already gamma-encoded (a linear value came out darker, Dec 12): the
        // colour as it should show.
        _fill!.fullscreenPassMaterial.SetColor("_FillColor", Backgrounds[_background].Color);
        _volumeObject.SetActive(true);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Photo studio background: " + e.Message);
      }
    }

    /// <summary>The plain background's layer move done now, not at the next half-second tick (Poster shots: a unit's
    /// Armoury pieces arrive after the unit).</summary>
    internal static void Refresh()
    {
      if (_background != 0)
      {
        HideBackdrop();
      }
    }

    static void HideBackdrop()
    {
      _nextHide = Time.unscaledTime + 1f;
      var cam = Cam;
      if (cam == null)
      {
        return;
      }
      if (_layer < 0)
      {
        // The highest layer without a name: the game doesn't draw anything on it.
        for (var i = 31; i >= 8 && _layer < 0; i--)
        {
          if (LayerMask.LayerToName(i) == "")
          {
            _layer = i;
          }
        }
        if (_layer < 0)
        {
          StudioPanel.Say("No free layer for the plain background.");
          return;
        }
      }
      var roots = new List<Transform>();
      if (Model != null)
      {
        roots.Add(Model);
      }
      roots.AddRange(Parade.Roots().Select(g => g.transform));
      // DoW4 Armoury pieces that ride the unit's bones sit beside the model, not under it (its Mount parents them to the
      // model's parent): the studio layer missed them and Poster shots came out without helmets (Dec 25).
      var seen = new HashSet<IntPtr>(roots.Select(t => t.Pointer));
      foreach (var root in roots.ToList())
      {
        var parent = root.parent;
        for (var i = 0; parent != null && i < parent.childCount; i++)
        {
          var c = parent.GetChild(i);
          if (c != null && c.name.StartsWith("Armoury_", StringComparison.Ordinal) && seen.Add(c.Pointer))
          {
            roots.Add(c);
          }
        }
      }
      foreach (var root in roots)
      {
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
          var go = r != null ? r.gameObject : null;
          if (go != null && go.layer != _layer)
          {
            Moved[go.Pointer] = (go, go.layer);
            go.layer = _layer;
          }
        }
      }
      if (_maskedCam == null || _maskedCam.WasCollected || _maskedCam.Pointer != cam.Pointer)
      {
        ShowBackdrop(false);
        _maskedCam = cam;
        _cullingMask = cam.cullingMask;
      }
      if (cam.cullingMask != 1 << _layer)
      {
        cam.cullingMask = 1 << _layer;
        Plugin.Logger.LogInfo($"Photo studio: the camera draws layer {_layer} only ({Moved.Count} model parts moved there; was {Layers(_cullingMask)})");
      }
    }

    static string Layers(int mask) => string.Join(",", Enumerable.Range(0, 32).Where(i => (mask & (1 << i)) != 0).Select(i => LayerMask.LayerToName(i) is { Length: > 0 } n ? n : i.ToString()));

    static void ShowBackdrop(bool fillOff = true)
    {
      if (_maskedCam != null && !_maskedCam.WasCollected)
      {
        _maskedCam.cullingMask = _cullingMask;
      }
      _maskedCam = null;
      // Parade copies are clones of the model: one made while the model sat on the studio layer has it too (they
      // stayed invisible on the scene again, Dec 12), so the studio layer goes back to the model's own.
      var home = Moved.Values.Select(v => v.Layer).Where(l => l != _layer).DefaultIfEmpty(0).First();
      foreach (var (go, layer) in Moved.Values)
      {
        if (go != null && !go.WasCollected)
        {
          go.layer = layer == _layer ? home : layer;
        }
      }
      Moved.Clear();
      if (_layer >= 0)
      {
        foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Renderer>(), FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
          var go = o.Cast<Renderer>().gameObject;
          if (go.layer == _layer)
          {
            go.layer = home;
          }
        }
      }
      if (!fillOff)
      {
        return;
      }
      if (_volumeObject != null && !_volumeObject.WasCollected)
      {
        _volumeObject.SetActive(false);
      }
    }

    /// <summary>The Painter closed: the lights of your own go, the Painter's come back, the backdrop shows again.</summary>
    internal static void Off()
    {
      try
      {
        foreach (var l in Lamps)
        {
          if (l.Go != null && !l.Go.WasCollected)
          {
            Object.Destroy(l.Go);
          }
        }
        Lamps.Clear();
        _picked = -1;
        if (PainterLightsOff)
        {
          PainterLightsOff = false;
          foreach (var (light, intensity) in Dimmed.Values)
          {
            if (light != null && !light.WasCollected)
            {
              light.intensity = intensity;
            }
          }
          Dimmed.Clear();
        }
        _background = 0;
        ShowBackdrop();
      }
      catch (Exception e)
      {
        Plugin.Logger.LogWarning("Photo studio off: " + e.Message);
      }
    }
  }
}
