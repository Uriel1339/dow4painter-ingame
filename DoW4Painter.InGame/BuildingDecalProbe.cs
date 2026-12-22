using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// Dev only (bridge "bdecal"): can a decal sit on a building at all? Units take decals through the game's decal bake
/// (DecalBaker into the unit's textures); buildings have no bake, but their shader (GPBuilding) reads HDRP's decal buffer,
/// so an HDRP DecalProjector should draw on them. "bdecal on [size]" puts a test decal (a red ring) on the building on
/// show, projected from the camera's side onto the middle of the building; "bdecal off" takes it away; "bdecal info"
/// says what was found (decal shader, the building's renderers and their rendering layers).
/// </summary>
internal static class BuildingDecalProbe
{
  static GameObject? _go;
  static GameObject? _cube;
  static Texture2D? _tex;

  static Shader? DecalShader()
  {
    var s = Shader.Find("HDRP/Decal");
    if (s != null)
    {
      return s;
    }
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Shader>()))
    {
      var sh = o.TryCast<Shader>();
      if (sh != null && sh.name == "HDRP/Decal")
      {
        return sh;
      }
    }
    return null;
  }

  static Texture2D Ring()
  {
    if (_tex != null && !_tex.WasCollected)
    {
      return _tex;
    }
    const int n = 256;
    var t = new Texture2D(n, n, TextureFormat.RGBA32, true);
    var px = new Color32[n * n];
    for (var y = 0; y < n; y++)
    {
      for (var x = 0; x < n; x++)
      {
        var d = Vector2.Distance(new Vector2(x, y), new Vector2(n / 2f, n / 2f)) / (n / 2f);
        var ring = d is > 0.62f and < 0.92f;
        var dot = d < 0.22f;
        px[y * n + x] = ring || dot ? new Color32(220, 30, 30, 255) : new Color32(0, 0, 0, 0);
      }
    }
    t.SetPixels32(px);
    t.Apply(true);
    t.wrapMode = TextureWrapMode.Clamp;
    return _tex = t;
  }

  static Transform? Root()
  {
    var sm = Studio.Scene;
    return sm?._model?.transform ?? Studio.Model ?? sm?._rootStructure;
  }

  /// <summary>The camera's frame settings as HDRP renders with them (aggregated: asset defaults, the camera's own, sanitised).</summary>
  static string Seen(Camera c)
  {
    try
    {
      var fs = HDCamera.GetOrCreate(c, 0).frameSettings;
      return $"renders with decals {fs.IsEnabled(FrameSettingsField.Decals)}, decal layers {fs.IsEnabled(FrameSettingsField.DecalLayers)}";
    }
    catch (Exception e)
    {
      return "HDCamera: " + e.Message;
    }
  }

  internal static string Run(string verb, string rest)
  {
    if (verb == "off")
    {
      if (_cube != null && !_cube.WasCollected)
      {
        Object.Destroy(_cube);
      }
      _cube = null;
      if (_go != null && !_go.WasCollected)
      {
        Object.Destroy(_go);
      }
      _go = null;
      return "test decal off";
    }
    if (verb == "cam")
    {
      // bdecal cam on|off: decals in the Painter camera's own frame settings (Dec 22 probe: they're off there; the
      // pipeline has them on)
      var c = Studio.Scene?._armyPainterCameraController?._camera?.Camera ?? Camera.main;
      var hd = c != null ? c.GetComponent<HDAdditionalCameraData>() : null;
      if (hd == null)
      {
        return "no HDRP camera data";
      }
      var on = rest.Trim() != "off";
      var notes = new List<string>();
      try
      {
        var bits = hd.renderingPathCustomFrameSettingsOverrideMask.mask;
        notes.Add($"override bit was {bits[(uint)FrameSettingsField.Decals]}");
        bits[(uint)FrameSettingsField.Decals] = true;
        bits[(uint)FrameSettingsField.DecalLayers] = true;
        var mask = hd.renderingPathCustomFrameSettingsOverrideMask;
        mask.mask = bits;
        hd.renderingPathCustomFrameSettingsOverrideMask = mask;
      }
      catch (Exception e)
      {
        notes.Add("mask: " + e.Message);
      }
      if (rest.Trim() == "default")
      {
        hd.customRenderingSettings = false;
        return $"camera {c!.name}: custom frame settings off; " + Seen(c);
      }
      // The interop's ref property hands back a copy: write the field itself.
      var fs = hd.m_RenderingPathCustomFrameSettings;
      fs.SetEnabled(FrameSettingsField.Decals, on);
      fs.SetEnabled(FrameSettingsField.DecalLayers, on);
      hd.m_RenderingPathCustomFrameSettings = fs;
      return $"camera {c!.name} custom decals {hd.m_RenderingPathCustomFrameSettings.IsEnabled(FrameSettingsField.Decals)}; {string.Join(", ", notes)}; " + Seen(c);
    }
    var root = Root();
    if (root == null)
    {
      return "no model on show";
    }
    if (verb == "prefab")
    {
      // bdecal prefab [n]: the game's own decal projectors (prefabs and pooled VFX decals, loaded or not shown) listed,
      // and the n-th put on the building as it is (its material, layers and settings), facing it from the camera's side
      var all = Resources.FindObjectsOfTypeAll(Il2CppType.Of<DecalProjector>());
      var found = new List<DecalProjector>();
      var desc = new List<string>();
      foreach (var o in all)
      {
        if (o.TryCast<DecalProjector>() is { } d && (_go == null || d.gameObject.Pointer != _go.Pointer))
        {
          found.Add(d);
          if (desc.Count < 8)
          {
            desc.Add($"{d.name} (layer {d.gameObject.layer}, scene '{d.gameObject.scene.name}', active {d.isActiveAndEnabled}, material {d.material?.name} / {d.material?.shader?.name}, decal layers {(uint)d.decalLayerMask}, size {d.size}, draw {d.drawDistance}, fade {d.fadeFactor})");
          }
        }
      }
      var pick = int.TryParse(rest.Trim(), out var pn) ? pn : 0;
      var line = $"{found.Count} game decal projector(s): " + string.Join("; ", desc);
      if (pick < 0 || pick >= found.Count)
      {
        return line;
      }
      Run("off", "");
      var src = found[pick];
      _go = Object.Instantiate(src.gameObject);
      _go.name = "DoW4Painter_BuildingDecalProbe";
      _go.SetActive(true);
      var pc = Studio.Scene?._armyPainterCameraController?._camera?.Camera ?? Camera.main;
      var b = new Bounds(root.position, Vector3.one);
      foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
      {
        b.Encapsulate(r.bounds);
      }
      var d2 = (b.center - (pc != null ? pc.transform.position : b.center - Vector3.forward)).normalized;
      _go.transform.SetParent(root, true);
      _go.transform.SetPositionAndRotation(b.center, Quaternion.LookRotation(d2, Vector3.up));
      _go.transform.localScale = Vector3.one;
      var gp = _go.GetComponent<DecalProjector>();
      gp.size = new Vector3(14f, 14f, b.size.magnitude);
      gp.pivot = Vector3.zero;
      gp.fadeFactor = 1f;
      gp.enabled = false;
      gp.enabled = true;
      return line + $"\nput #{pick} {src.name} on the building, active {gp.isActiveAndEnabled}";
    }
    var shader = DecalShader();
    var renderers = root.GetComponentsInChildren<MeshRenderer>(true);
    var bounds = new Bounds();
    uint layers = 0;
    var goLayer = -1;
    var lines = new List<string>();
    var first = true;
    foreach (var r in renderers)
    {
      if (r == null || !r.enabled)
      {
        continue;
      }
      if (first)
      {
        bounds = r.bounds;
        first = false;
      }
      else
      {
        bounds.Encapsulate(r.bounds);
      }
      layers |= r.renderingLayerMask;
      if (goLayer < 0)
      {
        goLayer = r.gameObject.layer;
      }
      if (lines.Count < 6)
      {
        var mats = r.sharedMaterials;
        var m0 = mats != null && mats.Length > 0 && mats[0] != null ? mats[0] : null;
        lines.Add($"{r.name}: layer mask {r.renderingLayerMask}, shader {m0?.shader?.name}, _SupportDecals {(m0 != null && m0.HasProperty("_SupportDecals") ? m0.GetFloat("_SupportDecals") : -1)}, receive decals kw {m0?.IsKeywordEnabled("_DISABLE_DECALS") == false}");
      }
    }
    var head = $"decal shader {(shader != null ? "found" : "MISSING")}; {renderers.Length} mesh renderer(s) under {root.name}, bounds {bounds.size}";
    try
    {
      var asset = HDRenderPipeline.currentAsset;
      lines.Add($"pipeline decals {(asset != null ? asset.currentPlatformRenderPipelineSettings.supportDecals.ToString() : "no HDRP asset")}, decal layers {asset?.currentPlatformRenderPipelineSettings.supportDecalLayers}");
    }
    catch (Exception e)
    {
      lines.Add("pipeline: " + e.Message);
    }
    foreach (var c in Camera.allCameras)
    {
      try
      {
        var hd = c.GetComponent<HDAdditionalCameraData>();
        var custom = hd != null && hd.customRenderingSettings;
        var fs = hd != null ? hd.renderingPathCustomFrameSettings : default;
        lines.Add($"camera {c.name} enabled {c.enabled} target {(c.targetTexture != null ? c.targetTexture.name : "screen")} at {c.transform.position}: custom frame settings {custom}"
          + (custom ? $", decals {fs.IsEnabled(FrameSettingsField.Decals)}, override bit {hd!.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)FrameSettingsField.Decals]}" : "") + "; " + Seen(c));
      }
      catch (Exception e)
      {
        lines.Add($"camera {c.name}: {e.Message}");
      }
    }
    var others = Object.FindObjectsOfType<DecalProjector>();
    lines.Add($"decal projectors in the scene: {others.Length}" + (others.Length > 0 ? " (" + string.Join(", ", others.Take(4).Select(o => $"{o.name} {o.material?.shader?.name}")) + ")" : ""));
    if (verb == "info" || shader == null || first)
    {
      return head + "\n" + string.Join("\n", lines);
    }
    var cam = Studio.Scene?._armyPainterCameraController?._camera?.Camera ?? Camera.main;
    if (cam == null)
    {
      return head + "; no camera";
    }
    if (_go == null || _go.WasCollected)
    {
      _go = new GameObject("DoW4Painter_BuildingDecalProbe");
      var mode0 = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(3).FirstOrDefault() ?? "";
      Material? gameMat = null;
      Material? hdrpMat = null;
      Material? graphMat = null;
      var decalShaders = new List<string>();
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<Material>()))
      {
        if (o.TryCast<Material>() is { } hm && hm.shader != null && hm.shader.name == "HDRP/Decal" && hm.name != "DoW4Painter building decal probe")
        {
          hdrpMat ??= hm;
        }
        if (o.TryCast<Material>() is { } sg && sg.shader != null && sg.shader.name.StartsWith("Shader Graphs/", StringComparison.Ordinal)
          && sg.shader.name.Contains("Decal", StringComparison.OrdinalIgnoreCase) && (graphMat == null || sg.shader.name.Contains("POM")))
        {
          graphMat = sg;
        }
        if (o.TryCast<Material>() is { } gm && gm.shader != null && gm.shader.name.Contains("Decal", StringComparison.OrdinalIgnoreCase))
        {
          if (gm.shader.name.Contains("Projector", StringComparison.OrdinalIgnoreCase))
          {
            gameMat ??= gm;
          }
          if (decalShaders.Count < 6)
          {
            decalShaders.Add($"{gm.name} ({gm.shader.name})");
          }
        }
      }
      lines.Add($"decal materials loaded: {(decalShaders.Count == 0 ? "none" : string.Join(", ", decalShaders))}");
      var useGame = mode0 is "game" or "gamering" && gameMat != null;
      // "hdrp": a copy of a shipped HDRP/Decal material (Dec 22: one built at runtime draws nothing in the Painter, the
      // game's own lighting decal does), its colour map swapped for the ring
      var useHdrp = mode0 is "hdrp" or "albedo" && hdrpMat != null;
      var useGraph = mode0 == "graph" && graphMat != null;
      var mat = useGraph ? new Material(graphMat!) { name = "DoW4Painter building decal probe" }
        : useHdrp ? new Material(hdrpMat!) { name = "DoW4Painter building decal probe" }
        : useGame ? new Material(gameMat!) : new Material(shader) { name = "DoW4Painter building decal probe" };
      if (useHdrp)
      {
        lines.Add($"template {hdrpMat!.name}: keywords [{string.Join(" ", hdrpMat.shaderKeywords)}], passes {hdrpMat.passCount}");
        mat.SetTexture("_BaseColorMap", Ring());
        mat.SetColor("_BaseColor", Color.white);
        mat.EnableKeyword("_COLORMAP");
        if (mode0 == "albedo")
        {
          // the paint path: albedo through the decal buffer, no glow
          mat.EnableKeyword("_MATERIAL_AFFECTS_ALBEDO");
          mat.SetFloat("_AffectAlbedo", 1f);
          mat.SetFloat("_AffectEmission", 0f);
          mat.SetColor("_EmissiveColor", Color.black);
          mat.DisableKeyword("_EMISSIVEMAP");
          mat.SetShaderPassEnabled("DBufferProjector", true);
          mat.SetShaderPassEnabled("DecalProjectorForwardEmissive", false);
        }
        useGame = true;
      }
      if (useGraph)
      {
        lines.Add($"graph template {graphMat!.name} ({graphMat.shader.name}): keywords [{string.Join(" ", graphMat.shaderKeywords)}]");
        foreach (var n in mat.GetTexturePropertyNames())
        {
          if (n.Contains("Base", StringComparison.OrdinalIgnoreCase) || n.Contains("Albedo", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Color", StringComparison.OrdinalIgnoreCase) || n.Contains("Diffuse", StringComparison.OrdinalIgnoreCase))
          {
            mat.SetTexture(n, Ring());
            lines.Add("ring on " + n);
          }
        }
        useGame = true;
      }
      if (useGame)
      {
        var names = mat.GetTexturePropertyNames();
        lines.Add($"game material {gameMat!.name} ({gameMat.shader.name}), textures [{string.Join(", ", names.Select(n => n + "=" + (mat.GetTexture(n)?.name ?? "-")))}]");
        if (mode0 == "gamering")
        {
          foreach (var n in names)
          {
            if (mat.GetTexture(n) != null && (n.Contains("Base", StringComparison.OrdinalIgnoreCase) || n.Contains("Albedo", StringComparison.OrdinalIgnoreCase) || n.Contains("Color", StringComparison.OrdinalIgnoreCase) || n.Contains("Main", StringComparison.OrdinalIgnoreCase)))
            {
              mat.SetTexture(n, Ring());
              lines.Add("ring on " + n);
            }
          }
        }
      }
      else if (mode0 != "solid" && mode0 != "game")
      {
        mat.SetTexture("_BaseColorMap", Ring());
      }
      else if (mode0 == "solid")
      {
        mat.SetColor("_BaseColor", new Color(0.9f, 0.1f, 0.1f, 1f));
      }
      if (!useGame && mode0 != "solid")
      {
        mat.SetColor("_BaseColor", Color.white);
      }
      if (!useGame)
      {
        mat.SetFloat("_AffectAlbedo", 1f);
        mat.SetFloat("_DecalBlend", 1f);
      }
      if (!useGame && mode0 != "solid")
      {
        mat.EnableKeyword("_COLORMAP");
      }
      var valid = useGame;
      try
      {
        if (!useGame)
        {
          valid = HDMaterial.ValidateMaterial(mat);
        }
      }
      catch (Exception e)
      {
        lines.Add("ValidateMaterial: " + e.Message);
      }
      var dp = _go.AddComponent<DecalProjector>();
      dp.material = mat;
      lines.Add($"projector made (material valid {valid})");
    }
    var proj = _go.GetComponent<DecalProjector>();
    // Rendering layers (Unity 6): a decal draws only on renderers sharing one of its layers. The projector's default is
    // layer 0; the building's renderers have 8 and 16 (mask 65792). Second word: a mask of our own.
    var words = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var want = words.Length > 1 && uint.TryParse(words[1], out var wl) ? wl : layers;
    var was = (uint)proj.decalLayerMask;
    proj.decalLayerMask = (UnityEngine.Rendering.HighDefinition.RenderingLayerMask)want;
    // HDRP culls decals by the camera's culling mask against the projector's GameObject layer: the building's layer.
    var gl = words.Length > 2 && int.TryParse(words[2], out var wgl) ? wgl : goLayer;
    if (gl >= 0)
    {
      _go.layer = gl;
    }
    // In the building's own scene, under it (a camera that renders one scene only, or a scene culling mask, skips a
    // decal from another scene).
    if (words.Length <= 4 || words[4] != "loose")
    {
      _go.transform.SetParent(root, true);
    }
    lines.Add($"scenes: building {root.gameObject.scene.name}, probe {_go.scene.name}, active {UnityEngine.SceneManagement.SceneManager.GetActiveScene().name}, camera scene {(cam.scene.IsValid() ? cam.scene.name : "any")}, scene culling building {root.gameObject.sceneCullingMask:X} probe {_go.sceneCullingMask:X} camera override {cam.overrideSceneCullingMask:X}; draw distance {proj.drawDistance}, pipeline {HDRenderPipeline.currentAsset?.currentPlatformRenderPipelineSettings.decalSettings.drawDistance}");
    if (words.Length > 5 && words[5] == "cube")
    {
      // A plain HDRP/Lit board between the camera and the building, inside the decal's box: does the decal draw on a
      // stock receiver (then the building's shader is the gate) or on nothing (then the camera is)?
      var lit = Shader.Find("HDRP/Lit");
      _cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
      _cube.name = "DoW4Painter_BuildingDecalProbe_Board";
      var col = _cube.GetComponent<Collider>();
      if (col != null)
      {
        Object.Destroy(col);
      }
      _cube.transform.SetParent(root, true);
      var bdir = (bounds.center - cam.transform.position).normalized;
      _cube.transform.SetPositionAndRotation(bounds.center - bdir * 25f, Quaternion.LookRotation(bdir, Vector3.up));
      _cube.transform.localScale = new Vector3(10f, 10f, 0.3f);
      var cr = _cube.GetComponent<MeshRenderer>();
      if (lit != null)
      {
        var lm = new Material(lit);
        lm.SetColor("_BaseColor", new Color(0.7f, 0.7f, 0.7f, 1f));
        try
        {
          HDMaterial.ValidateMaterial(lm);
        }
        catch (Exception)
        {
        }
        cr.sharedMaterial = lm;
      }
      cr.renderingLayerMask = 0xFFFF;
      lines.Add($"board: shader {(lit != null ? "HDRP/Lit" : "default (no HDRP/Lit)")}, at {_cube.transform.position}");
    }
    proj.enabled = false;
    proj.enabled = true;
    lines.Add($"object layer {_go.layer} ({LayerMask.LayerToName(_go.layer)}); camera culling mask {cam.cullingMask:X8}: has it {(cam.cullingMask & (1 << _go.layer)) != 0}, has Default {(cam.cullingMask & 1) != 0}");
    lines.Add($"projector layers {was} -> {(uint)proj.decalLayerMask}, active {proj.isActiveAndEnabled}, DBufferProjector pass {proj.material?.FindPass("DBufferProjector")} enabled {proj.material?.GetShaderPassEnabled("DBufferProjector")}");
    var size = float.TryParse(rest.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s)
      ? s : Mathf.Max(0.5f, bounds.size.magnitude * 0.25f);
    // From the camera's side through the building's middle; the box is deep enough to reach the near walls.
    var dir = (bounds.center - cam.transform.position).normalized;
    if (words.Length > 3 && words[3] == "ground")
    {
      // On the ground in front of the building (between it and the camera), looking down.
      var front = new Vector3(bounds.center.x, bounds.min.y, bounds.min.z - size * 0.6f);
      _go.transform.SetPositionAndRotation(front, Quaternion.LookRotation(Vector3.down, Vector3.forward));
      proj.size = new Vector3(size, size, 20f);
    }
    else
    {
      _go.transform.SetPositionAndRotation(bounds.center, Quaternion.LookRotation(dir, Vector3.up));
      proj.size = new Vector3(size, size, bounds.size.magnitude);
    }
    proj.pivot = Vector3.zero;
    proj.fadeFactor = 1f;
    return $"{head}; test decal {size:0.0} m at {bounds.center} toward {dir}\n" + string.Join("\n", lines);
  }
}
