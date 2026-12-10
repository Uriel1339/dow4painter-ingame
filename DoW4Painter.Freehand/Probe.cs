using Assets.Code.ArmyPainter.Serialization;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>Dev bridge probes for the next features: the Painter's colour list, its schemes, and the model's region and
/// effect mask textures (read back to PNGs in BepInEx/config/DoW4Painter.Freehand/probe).</summary>
internal static class Probe
{
  /// <summary>One baked texture of the model under a screen point, read back at the hit's UV (index 0 colour, 1
  /// normal, 2 mask map: R metallic, G occlusion, B detail, A smoothness). Linear values 0..255.</summary>
  internal static string TexAt(Vector2 at, int index)
  {
    if (Mesh3D.Build() == 0 || Brush.HitAt(at, out _) is not { } h || h.Part.Baker?.RenderTexture?._textures is not { } tex || index >= tex.Length || tex[index] == null)
    {
      return "nothing there";
    }
    const int w = 1024, hh = 512;
    var rt = RenderTexture.GetTemporary(w, hh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
    Graphics.Blit(tex[index], rt);
    var prev = RenderTexture.active;
    RenderTexture.active = rt;
    var t = new Texture2D(w, hh, TextureFormat.RGBA32, false, true);
    t.ReadPixels(new Rect(0, 0, w, hh), 0, 0);
    t.Apply(false, false);
    RenderTexture.active = prev;
    RenderTexture.ReleaseTemporary(rt);
    var u = h.Uv0.X - MathF.Floor(h.Uv0.X);
    var v = h.Uv0.Y - MathF.Floor(h.Uv0.Y);
    var c = (Color32)t.GetPixel((int)(u * w), (int)(v * hh));
    Object.Destroy(t);
    return $"{tex[index].name} at uv {u:0.000},{v:0.000}: R {c.r} G {c.g} B {c.b} A {c.a}";
  }

  internal static string Colors()
  {
    var list = Game.Painter?.ArmyPainterSchemeService?._colorLibrary?.Colors;
    if (list == null)
    {
      return "no colour list";
    }
    var lines = new List<string> { $"{list.Count} colours" };
    for (var i = 0; i < list.Count; i++)
    {
      var c = list[i];
      if (i < 12 || i >= list.Count - 6)
      {
        lines.Add($"  {i} {c?.Identifier} #{ColorUtility.ToHtmlStringRGB(c?.Color ?? Color.black)}");
      }
    }
    return string.Join("\n", lines);
  }

  internal static string Schemes()
  {
    var vm = Game.Painter;
    var svc = vm?.ArmyPainterSchemeService;
    if (vm == null || svc == null)
    {
      return "no Painter";
    }
    var list = new Il2CppSystem.Collections.Generic.List<ArmyPainterSchemeData>();
    svc.GetAllSchemesSorted(vm.CurrentFaction, list);
    var lines = new List<string> { $"faction {vm.CurrentFaction}: {list.Count} schemes; selected {Game.SchemeId}" };
    for (var i = 0; i < list.Count; i++)
    {
      var s = list[i];
      lines.Add($"  {s?.Identifier} '{s?.Title}' built-in {svc.IsBuiltInScheme(s?.Identifier ?? "")} type {s?.SchemeType}");
    }
    return string.Join("\n", lines);
  }

  /// <summary>The first baker's region and effect masks: size, format, and each channel as a grayscale PNG.</summary>
  internal static string Masks() => MasksOf(Game.Bakers().FirstOrDefault()?._modelData, "");

  /// <summary>A model data's region, effect and mesh data textures as greyscale PNGs per channel (probe/PREFIX...),
  /// plus its mesh; for comparing the Painter's LOD0 with a battle's LOD3 layout.</summary>
  internal static string MasksOf(KingArt.Dow.ArmyPainter.ArmyPainterModelData? md, string prefix)
  {
    if (md == null)
    {
      return "no model data";
    }
    var dir = Path.Combine(Plugin.Folder, "probe");
    Directory.CreateDirectory(dir);
    var lines = new List<string>();
    var mesh = md.SourceMesh;
    lines.Add($"{md.name}: mesh {mesh?.name} {mesh?.vertexCount} verts, {mesh?.subMeshCount} submeshes, readable {mesh?.isReadable}, bounds {mesh?.bounds}");
    foreach (var (name, tex) in new[] { (prefix + "region", md.RegionMaskTexture), (prefix + "effect", md.EffectMaskTexture), (prefix + "meshdata", md.MeshDataTexture) })
    {
      if (tex == null)
      {
        lines.Add(name + ": none");
        continue;
      }
      lines.Add($"{name}: {tex.name} {tex.width}x{tex.height} {tex.graphicsFormat} readable {tex.isReadable} mips {tex.mipmapCount} filter {tex.filterMode}");
      const int n = 1024;
      var rt = RenderTexture.GetTemporary(n, n, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
      Graphics.Blit(tex, rt);
      var prev = RenderTexture.active;
      RenderTexture.active = rt;
      var t2 = new Texture2D(n, n, TextureFormat.RGBA32, false, true);
      t2.ReadPixels(new Rect(0, 0, n, n), 0, 0);
      t2.Apply(false, false);
      RenderTexture.active = prev;
      RenderTexture.ReleaseTemporary(rt);
      var px = t2.GetPixels32().AsSpan();
      for (var ch = 0; ch < 4; ch++)
      {
        var g = new byte[n * n];
        var distinct = new HashSet<byte>();
        for (var y = 0; y < n; y++)
        {
          for (var x = 0; x < n; x++)
          {
            var c = px[y * n + x];
            var v = ch == 0 ? c.r : ch == 1 ? c.g : ch == 2 ? c.b : c.a;
            g[(n - 1 - y) * n + x] = v;
            distinct.Add(v);
          }
        }
        Png.WriteGray(Path.Combine(dir, $"{name}-{"RGBA"[ch]}.png"), g, n, n);
        lines.Add($"  {"RGBA"[ch]}: {distinct.Count} values, e.g. {string.Join(" ", distinct.OrderBy(v => v).Take(12))}");
      }
      Object.Destroy(t2);
    }
    lines.Add("written to " + dir);
    return string.Join("\n", lines);
  }
  /// <summary>Spec test T1/T2/T4 (docs/spec-freehand-paint-packs.md): a copy of the scheme on show with a tag style (an
  /// advanced style no target uses) through the game's compressed scheme data, as lobbies send it. In memory only: the
  /// copy gets its own style list, nothing is saved, the scheme on show isn't changed.</summary>
  internal static string TagTest()
  {
    var vm = Game.Painter;
    var svc = vm?.ArmyPainterSchemeService;
    var shown = vm?._workingScheme ?? vm?.SelectedPreset?.SchemeData;
    if (vm == null || svc == null || shown == null)
    {
      return "no Painter or scheme";
    }
    const string id = "dow4fh-pack-TEST000001";
    var lines = new List<string>();
    var copy = new ArmyPainterSchemeData(shown);
    var deep = copy.BaseValues?.Pointer != shown.BaseValues?.Pointer && copy.ArchetypeDataDictionary?.Pointer != shown.ArchetypeDataDictionary?.Pointer;
    lines.Add($"scheme '{shown.Title}' {shown.Identifier} (based on {shown.BasedOnScheme}), advanced {shown.EditedInAdvancedMode}, styles {shown.AdvancedStyles?.Count}; copy is {(deep ? "deep" : "shallow")}");
    // Its own list, so the scheme on show never gets the style.
    var styles = new Il2CppSystem.Collections.Generic.List<ArmyPainterMaterial>();
    for (var i = 0; shown.AdvancedStyles != null && i < shown.AdvancedStyles.Count; i++)
    {
      styles.Add(shown.AdvancedStyles[i]);
    }
    var m = new ArmyPainterMaterial();
    try
    {
      m.InitDefaultValues(svc.MaterialDefaultsConfig);
    }
    catch (Exception e)
    {
      lines.Add("InitDefaultValues: " + e.Message);
    }
    m.Identifier = id;
    m.DisplayName = "Freehand paint TEST000001 (DoW4 Painter mod)";
    m.MaterialType = Assets.Code.UI.Ingame.Config.ArmyPainterMaterialType.Normal;
    m.Color = new Color(0.5f, 0.5f, 0.5f, 1f);
    styles.Add(m);
    copy.AdvancedStyles = styles;
    string Trip(ArmyPainterSchemeData s, string what)
    {
      try
      {
        var b64 = svc.GetCompressedSchemeAsBase64(s);
        var back = svc.GetDecompressedArmyPainterScheme(b64);
        var found = false;
        var name = "";
        for (var i = 0; back?.AdvancedStyles != null && i < back.AdvancedStyles.Count; i++)
        {
          if (back.AdvancedStyles[i]?.Identifier == id)
          {
            found = true;
            name = back.AdvancedStyles[i].DisplayName;
          }
        }
        return $"{what}: {b64?.Length ?? 0} base64 chars; back: {(back == null ? "null" : $"{back.AdvancedStyles?.Count} styles, tag {(found ? $"KEPT (name '{name}')" : "LOST")}")}";
      }
      catch (Exception e)
      {
        return $"{what}: error {e.GetType().Name}: {e.Message}";
      }
    }
    lines.Add(Trip(copy, "T2 compressed round trip"));
    var basic = new ArmyPainterSchemeData(copy) { AdvancedStyles = styles, EditedInAdvancedMode = false };
    lines.Add(Trip(basic, "T4 same with EditedInAdvancedMode false"));
    if (deep)
    {
      try
      {
        var pre = new ArmyPainterSchemeData(copy) { AdvancedStyles = styles };
        var root = svc.GetRootSchemeConfig(string.IsNullOrEmpty(shown.BasedOnScheme) ? shown.Identifier : shown.BasedOnScheme);
        pre.ApplyPreSerializationCalculations(root);
        lines.Add(Trip(pre, "T1 after ApplyPreSerializationCalculations (root " + root?.RootSchemeIdentifier + ")"));
      }
      catch (Exception e)
      {
        lines.Add("T1: error " + e.Message);
      }
    }
    else
    {
      lines.Add("T1 skipped: the copy shares objects with the scheme on show");
    }
    return string.Join("\n", lines);
  }
}
