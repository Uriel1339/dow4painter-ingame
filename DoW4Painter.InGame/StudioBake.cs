using Assets.Code.ArmyPainter;
using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using KingArt.Rendering.DecalBaker;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace DoW4Painter.InGame;

/// <summary>
/// Close-up sharpness in the Painter (Andreas, Dec 9: patterns and freehand paint "get real ugly" when zoomed in;
/// "we somehow need to maintain the same quality as from distance"). The Painter paints a scheme into each model's own
/// textures (ArmyPainterModelBaker: 4096 x 2048 DXT5, no mipmaps, from its _descriptors), so up close one texel covers
/// several screen pixels and pattern edges step. This bakes the unit on show at Studio.CloseUpDetail times that size
/// (2: 8192 x 4096). Only LOD0, only between the Painter scene's Show and Hide, and not while the parade loads units:
/// battles bake through the same class (LOD3, while loading) and keep the game's size. A baker allocates once, so the
/// setting reaches units loaded after it changes.
/// </summary>
[HarmonyPatch]
internal static class Bake
{
  /// <summary>The dev bridge's bakescale, in place of the config until the game closes.</summary>
  internal static float? Override;

  static float Factor => Override ?? Plugin.Cfg.CloseUpDetail.Value;

  static bool _inPainter;

  // Bakers allocated larger than the game's (pointer -> factor), and the one baking now.
  static readonly Dictionary<IntPtr, float> Scaled = new();
  // Their texture size at the game's scale.
  static readonly Dictionary<IntPtr, (int W, int H)> Sizes = new();
  static float _baking = 1f;
  static int _logged;

  /// <summary>The dev bridge's "bakefix": no tile culling while a larger baker bakes (its mask stays at the game's size).</summary>
  internal static bool Fix = true;

  /// <summary>The dev bridge's "bakeup": the model's own maps the bake reads, upsampled to the larger size.</summary>
  internal static bool Up = true;

  /// <summary>The dev bridge's "bakeraw": larger bakes kept uncompressed.</summary>
  internal static bool Raw = true;
  static readonly HashSet<IntPtr> Uncompressed = new();
  static readonly Dictionary<IntPtr, (Texture2D, Texture2D, Texture2D)> DataMaps = new();
  static readonly Dictionary<IntPtr, MaskTileCulling.TileResolution> Culling = new();

  /// <summary>The dev bridge's "bakecull": tile culling for larger bakes (-1 the game's, 0 none, else the tile size).</summary>
  internal static int Cull = 0;

  static void Log(string line)
  {
    if (_logged++ < 60)
    {
      Plugin.Logger.LogInfo("Close-up bake: " + line);
    }
  }

  static void Begin(ArmyPainterModelBaker baker)
  {
    _baking = Scaled.TryGetValue(baker.Pointer, out var f) ? f : 1f;
    if (_baking > 1.01f && Up)
    {
      Upsize(baker.SourceMaterial, baker);
      Upsize(baker._modelData?._material, baker);
    }
  }

  // The maps swapped out (material, property -> the model's own), back in for a bake at the game's size.
  static readonly Dictionary<(IntPtr, string), Texture> Swapped = new();

  static void Restore(Material? m)
  {
    if (m == null)
    {
      return;
    }
    foreach (var ((mat, n), t) in Swapped.Where(kv => kv.Key.Item1 == m.Pointer).ToList())
    {
      m.SetTexture(n, t);
      Swapped.Remove((mat, n));
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.Bake), new[] { typeof(ModelRenderTexture), typeof(RenderTextureContext) })]
  static void Baking(ArmyPainterModelBaker __instance)
  {
    using var perf = Perf.Measure(Perf.Bakes);
    Begin(__instance);
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.Bake), new[] { typeof(ModelRenderTexture), typeof(RenderTextureContext) })]
  static void Baked()
  {
    using var perf = Perf.Measure(Perf.Bakes);
    _baking = 1f;
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.RenderCallback))]
  static void Rendering(ArmyPainterModelBaker __instance)
  {
    using var perf = Perf.Measure(Perf.Bakes);
    Begin(__instance);
  }

  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.RenderCallback))]
  static void Rendered()
  {
    using var perf = Perf.Measure(Perf.Bakes);
    _baking = 1f;
  }

  // Upsampled copies of the model's maps (source texture -> copy), made once per texture.
  static readonly Dictionary<IntPtr, RenderTexture> Copies = new();

  /// <summary>Each texture of the material at the game's bake size swapped for a copy at the larger size, so a bake
  /// pass that reads it texel by texel finds the texel it expects.</summary>
  static void Upsize(Material? m, ArmyPainterModelBaker baker)
  {
    if (m == null || !Sizes.TryGetValue(baker.Pointer, out var size))
    {
      return;
    }
    var (w, h) = (Mathf.RoundToInt(size.W * _baking), Mathf.RoundToInt(size.H * _baking));
    foreach (var n in m.GetTexturePropertyNames())
    {
      var t = m.GetTexture(n);
      if (t == null || t.width != size.W || t.height != size.H || t.TryCast<RenderTexture>() != null)
      {
        continue;
      }
      if (!Copies.TryGetValue(t.Pointer, out var copy) || copy == null || copy.WasCollected)
      {
        var linear = !GraphicsFormatUtility.IsSRGBFormat(t.graphicsFormat);
        var format = GraphicsFormatUtility.IsCompressedFormat(t.graphicsFormat) ? (linear ? GraphicsFormat.R8G8B8A8_UNorm : GraphicsFormat.R8G8B8A8_SRGB) : t.graphicsFormat;
        copy = new RenderTexture(new RenderTextureDescriptor(w, h, format, 0)) { name = t.name + "_x2", filterMode = t.filterMode, wrapMode = t.wrapMode };
        copy.Create();
        Graphics.Blit(t, copy);
        Copies[t.Pointer] = copy;
      }
      Log($"{m.name}.{n}: {t.name} {t.width}x{t.height} {t.graphicsFormat} {t.filterMode} -> {copy.width}x{copy.height} {copy.graphicsFormat}");
      Swapped.TryAdd((m.Pointer, n), t);
      m.SetTexture(n, copy);
    }
  }

  [HarmonyPrefix, HarmonyPatch(typeof(MaskTileCulling), nameof(MaskTileCulling.Bind))]
  static void TileGrid(int width, int height, ref MaskTileCulling.TileResolution tileSize, ref Texture2D texture)
  {
    using var perf = Perf.Measure(Perf.BakeTiles);
    if (_baking <= 1.01f || texture == null)
    {
      return;
    }
    // The culling's tile buffer holds the game's grid (64 x 32 tiles): larger tiles keep that count.
    var bigger = (int)tileSize * Mathf.RoundToInt(_baking);
    if (Fix && tileSize != MaskTileCulling.TileResolution.None && bigger <= 512)
    {
      tileSize = (MaskTileCulling.TileResolution)bigger;
    }
    Log($"tiles {width}x{height} tile {tileSize} mask {texture.name} {texture.width}x{texture.height} {texture.graphicsFormat} {texture.filterMode} (x{_baking}, fix {Fix})");
    if (Fix && texture.width < width && texture.height < height)
    {
      texture = Grown(texture, width, height);
    }
  }

  static readonly Dictionary<IntPtr, Texture2D> Masks = new();

  /// <summary>A mask at the larger size, texel for texel (point sampled), as a Texture2D (the culling takes no other).</summary>
  static Texture2D Grown(Texture2D mask, int w, int h)
  {
    if (Masks.TryGetValue(mask.Pointer, out var grown) && grown != null && !grown.WasCollected)
    {
      return grown;
    }
    var f0 = mask.graphicsFormat;
    var format = !GraphicsFormatUtility.IsCompressedFormat(f0) ? f0 : f0.ToString().Contains("BC6") ? GraphicsFormat.R16G16B16A16_SFloat : GraphicsFormatUtility.IsSRGBFormat(f0) ? GraphicsFormat.R8G8B8A8_SRGB : GraphicsFormat.R8G8B8A8_UNorm;
    Log($"growing {mask.name} {mask.width}x{mask.height} {f0} {mask.filterMode} to {w}x{h} {format}");
    var rt = new RenderTexture(new RenderTextureDescriptor(w, h, format, 0));
    rt.Create();
    var filter = mask.filterMode;
    mask.filterMode = FilterMode.Point;
    Graphics.Blit(mask, rt);
    mask.filterMode = filter;
    grown = new Texture2D(w, h, format, TextureCreationFlags.None) { name = mask.name + "_x2", filterMode = filter, wrapMode = mask.wrapMode };
    Graphics.CopyTexture(rt, grown);
    rt.Release();
    Masks[mask.Pointer] = grown;
    Log($"mask {mask.name} grown to {w}x{h} {format}");
    return grown;
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.ShowArmyPainterScene))]
  static void Shown() => _inPainter = true;

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.HideArmyPainterScene))]
  static void Hidden()
  {
    _inPainter = false;
    Studio.Parade.PainterClosed();
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.Allocate))]
  static void Allocate(ArmyPainterModelBaker __instance, Material materialTemplate)
  {
    using var perf = Perf.Measure(Perf.Bakes);
    var factor = Mathf.Min(Factor, 2f);
    if (factor <= 1.01f || !_inPainter || Studio.Parade.Busy || __instance._modelData?.name?.EndsWith("_LOD0") != true)
    {
      // The model's own maps back for a bake at the game's size.
      Restore(__instance.SourceMaterial);
      Restore(__instance._modelData?._material);
      Restore(materialTemplate);
      if (__instance._modelData is { } md && Uncompressed.Remove(md.Pointer))
      {
        md._compression = true;
      }
      if (__instance._modelData is { } md2 && DataMaps.Remove(md2.Pointer, out var maps))
      {
        (md2._meshDataTexture, md2._regionMaskTexture, md2._effectMaskTexture) = maps;
      }
      if (__instance._modelData is { } md3 && Culling.Remove(md3.Pointer, out var culling))
      {
        md3._culling = culling;
      }
      return;
    }
    if (Up && __instance._modelData is { } model && !DataMaps.ContainsKey(model.Pointer) && model._meshDataTexture is { } mesh)
    {
      // The model's mesh data, region and effect masks, texel for texel at the larger size.
      DataMaps[model.Pointer] = (mesh, model._regionMaskTexture, model._effectMaskTexture);
      var (w, h) = (Mathf.RoundToInt(mesh.width * factor), Mathf.RoundToInt(mesh.height * factor));
      model._meshDataTexture = Grown(mesh, w, h);
      if (model._regionMaskTexture is { } region)
      {
        model._regionMaskTexture = Grown(region, Mathf.RoundToInt(region.width * factor), Mathf.RoundToInt(region.height * factor));
      }
      if (model._effectMaskTexture is { } effect)
      {
        model._effectMaskTexture = Grown(effect, Mathf.RoundToInt(effect.width * factor), Mathf.RoundToInt(effect.height * factor));
      }
    }
    if (Raw && __instance._modelData is { _compression: true } data)
    {
      // Kept uncompressed: the game's block compression of the baked maps assumes its own size.
      data._compression = false;
      Uncompressed.Add(data.Pointer);
    }
    var d = __instance._descriptors;
    for (var i = 0; d != null && i < d.Length; i++)
    {
      // TextureDesc is a value type, so d[i] is a copy that goes back into the array once changed.
      var desc = d[i];
      var o = (object)desc;
      if (i == 0 && o.GetType().GetProperty("width")?.GetValue(o) is int w0 && o.GetType().GetProperty("height")?.GetValue(o) is int h0)
      {
        Sizes[__instance.Pointer] = (w0, h0);
      }
      if (Raw && o.GetType().GetProperty("format") is { CanWrite: true } fp && fp.GetValue(o) is GraphicsFormat gf && GraphicsFormatUtility.IsCompressedFormat(gf))
      {
        fp.SetValue(o, GraphicsFormatUtility.IsSRGBFormat(gf) ? GraphicsFormat.R8G8B8A8_SRGB : GraphicsFormat.R8G8B8A8_UNorm);
      }
      foreach (var n in new[] { "width", "height" })
      {
        if (o.GetType().GetProperty(n) is { CanWrite: true } p && p.GetValue(o) is int v && v > 0 && v <= 4096)
        {
          p.SetValue(o, Mathf.RoundToInt(v * factor));
        }
      }
      d[i] = desc;
    }
    Scaled[__instance.Pointer] = factor;
    if (Cull >= 0 && __instance._modelData is { } culled)
    {
      Culling.TryAdd(culled.Pointer, culled._culling);
      culled._culling = (MaskTileCulling.TileResolution)Cull;
      Log($"culling {Culling[culled.Pointer]} -> {culled._culling}");
    }
    if (Up)
    {
      // The baked maps start as copies of the model's own (at allocation), so those are swapped first.
      _baking = factor;
      Upsize(materialTemplate, __instance);
      Upsize(__instance.SourceMaterial, __instance);
      Upsize(__instance._modelData?._material, __instance);
      _baking = 1f;
    }
  }

  static IEnumerable<ArmyPainterModelBakerScope> Bakers()
  {
    var list = Studio.Scene?._bakers;
    for (var i = 0; list != null && i < list.Count; i++)
    {
      if (list[i] != null)
      {
        yield return list[i];
      }
    }
  }

  static string Props(object o, params string[] names) =>
    string.Join(" ", names.Select(n => o.GetType().GetProperty(n)?.GetValue(o) is { } v ? $"{n}={v}" : null).Where(s => s != null));

  static string Textures(Material? m)
  {
    if (m == null)
    {
      return "none";
    }
    var parts = new List<string>();
    foreach (var n in m.GetTexturePropertyNames())
    {
      var t = m.GetTexture(n);
      if (t != null)
      {
        parts.Add($"{n}={t.name} {t.width}x{t.height} {t.filterMode}");
      }
    }
    return $"{m.name} [{m.shader?.name}] " + string.Join(", ", parts);
  }

  /// <summary>For the dev bridge: the textures each Painter baker's materials read.</summary>
  internal static string DescribeMaterials()
  {
    var lines = new List<string>();
    foreach (var b in Bakers())
    {
      var md = b._modelData;
      lines.Add($"baker {md?.name}: mesh data {md?._meshDataTexture?.width}x{md?._meshDataTexture?.height} {md?._meshDataTexture?.filterMode}, region mask {md?._regionMaskTexture?.width}x{md?._regionMaskTexture?.height}, effect mask {md?._effectMaskTexture?.width}x{md?._effectMaskTexture?.height}");
      lines.Add("  source " + Textures(b.SourceMaterial));
      lines.Add("  model data material " + Textures(md?._material));
      lines.Add("  render material " + Textures(b.RenderTexture?._material));
    }
    return string.Join("\n", lines);
  }

  static string Save(Texture t, string file)
  {
    var rt = RenderTexture.GetTemporary(2048, 1024, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
    Graphics.Blit(t, rt);
    var prev = RenderTexture.active;
    RenderTexture.active = rt;
    var read = new Texture2D(2048, 1024, TextureFormat.RGBA32, false);
    read.ReadPixels(new Rect(0, 0, 2048, 1024), 0, 0);
    read.Apply();
    RenderTexture.active = prev;
    RenderTexture.ReleaseTemporary(rt);
    File.WriteAllBytes(file, ImageConversion.EncodeToPNG(read).ToArray());
    UnityEngine.Object.Destroy(read);
    return $"{t.name} {t.width}x{t.height} -> {Path.GetFileName(file)}";
  }

  /// <summary>For the dev bridge: the shown unit's baked maps as 2048 x 1024 PNGs in the config folder.</summary>
  internal static string Dump(string folder)
  {
    var lines = new List<string>();
    var k = 0;
    foreach (var t in Swapped.Values.Concat(DataMaps.Values.SelectMany(m => new Texture?[] { m.Item1, m.Item2, m.Item3 })))
    {
      if (t != null)
      {
        lines.Add(Save(t, Path.Combine(folder, $"source{k++}.png")));
      }
    }
    foreach (var b in Bakers())
    {
      var tex = b.RenderTexture?._textures;
      for (var i = 0; tex != null && i < tex.Length; i++)
      {
        var t = tex[i];
        if (t == null)
        {
          continue;
        }
        lines.Add(Save(t, Path.Combine(folder, $"baked{i}.png")));
      }
      break;
    }
    return string.Join("\n", lines);
  }

  /// <summary>For the dev bridge: the Painter's bakers, their settings and texture sizes.</summary>
  internal static string Describe()
  {
    var lines = new List<string> { $"close-up detail {Factor} (in Painter {_inPainter}, parade busy {Studio.Parade.Busy})" };
    lines.Add($"quality: texture mipmap limit {QualitySettings.globalTextureMipmapLimit}, lod bias {QualitySettings.lodBias}, max LOD {QualitySettings.maximumLODLevel}, mipmap streaming {QualitySettings.streamingMipmapsActive} ({QualitySettings.streamingMipmapsMemoryBudget} MB), aniso {QualitySettings.anisotropicFiltering}");
    foreach (var b in Bakers())
    {
      var md = b._modelData;
      lines.Add($"baker {b.AssetGUID}: model data {md?.name} compression {md?.TextureCompression} mipmaps {md?.TextureMipMaps} culling {md?.TileCulling}");
      var d = b._descriptors;
      for (var i = 0; d != null && i < d.Length; i++)
      {
        lines.Add("  descriptor " + Props(d[i], "name", "width", "height", "format", "useMipMap"));
      }
      var tex = b.RenderTexture?._textures;
      for (var i = 0; tex != null && i < tex.Length; i++)
      {
        var t = tex[i];
        lines.Add(t == null ? "  texture null" : $"  texture {t.name} {t.width}x{t.height} {t.graphicsFormat} mips {t.mipmapCount} filter {t.filterMode}");
      }
    }
    return string.Join("\n", lines);
  }
}
