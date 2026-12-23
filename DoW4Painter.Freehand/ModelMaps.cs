using KingArt.Dow.ArmyPainter;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>
/// The model's own masks on the CPU, at paint-mask resolution, read once per model from the GPU (the textures aren't
/// readable): the body part of every texel (ArmyPainterModelData.RegionMaskTexture: R and G are part indices 0-31 in
/// steps of 255/31, A is coverage; the pairs match the bake layers' _regions and the Painter's selected parts) and two
/// channels of EffectMaskTexture: R = raised edges and scratches (what the game's edge wear uses), G = recesses (what
/// its grime uses). Phase 1 probe, 2026-12-09.
/// </summary>
internal sealed class ModelMaps
{
  public int Size;
  /// <summary>Part per texel as x * 32 + y; ushort.MaxValue where the mesh has no texel.</summary>
  public ushort[] Part = Array.Empty<ushort>();
  public byte[] Edge = Array.Empty<byte>();
  public byte[] Cavity = Array.Empty<byte>();
  /// <summary>Where dust and pigment settle (0..255): low on the posed model, more on surfaces facing up and in
  /// recesses; made on first use (PrimerMap.Low).</summary>
  public byte[] Low = Array.Empty<byte>();

  static readonly Dictionary<string, ModelMaps> Cache = new();

  internal static ushort Key(int x, int y) => (ushort)(x * 32 + y);

  /// <summary>A model's maps if read already, at any size.</summary>
  internal static ModelMaps? Cached(string guid) => Cache.TryGetValue(guid, out var m) ? m : null;

  /// <summary>A model's maps read again on next use (an Armoury piece's part map was made again).</summary>
  internal static void Forget(string guid) => Cache.Remove(guid);

  /// <summary>The maps of a baker's model at <paramref name="size"/> texels per side (cached per model).</summary>
  internal static ModelMaps? For(ArmyPainterModelBakerScope? baker, int size) => For(baker?.AssetGUID, baker?._modelData, size);

  /// <summary>The maps of a model by its paint key (a Painter baker's GUID, or Rem-Forge's helmet's key).</summary>
  internal static ModelMaps? For(string? guid, ArmyPainterModelData? md, int size)
  {
    if (string.IsNullOrEmpty(guid) || md == null)
    {
      return null;
    }
    if (Cache.TryGetValue(guid, out var m) && m.Size == size)
    {
      return m;
    }
    var watch = System.Diagnostics.Stopwatch.StartNew();
    try
    {
      m = new ModelMaps { Size = size };
      var region = Read(md.RegionMaskTexture, size);
      var effect = Read(md.EffectMaskTexture, size);
      var px = size * size;
      m.Part = new ushort[px];
      m.Edge = new byte[px];
      m.Cavity = new byte[px];
      for (var i = 0; i < px; i++)
      {
        if (region != null)
        {
          var o = i * 4;
          m.Part[i] = region[o + 3] < 128 ? ushort.MaxValue : Key((int)MathF.Round(region[o] * 31f / 255f), (int)MathF.Round(region[o + 1] * 31f / 255f));
        }
        if (effect != null)
        {
          m.Edge[i] = effect[i * 4];
          m.Cavity[i] = effect[i * 4 + 1];
        }
      }
      Cache[guid] = m;
      FrameLog.Add("masks read", watch.Elapsed.TotalMilliseconds);
      Plugin.Logger.LogInfo($"Freehand: masks of {md.name} read ({size} px; region {(region != null)}, effect {(effect != null)})");
      return m;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning($"Freehand: masks of {md.name} unreadable: {e.Message}");
      return null;
    }
  }

  /// <summary>A texture's RGBA bytes at size x size, nearest texel (row 0 = v 0). Read at full size first, so the
  /// part ids aren't blended by filtering or smaller mip levels.</summary>
  internal static byte[]? Read(Texture2D? tex, int size)
  {
    if (tex == null)
    {
      return null;
    }
    int w = tex.width, h = tex.height;
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
    var filter = tex.filterMode;
    tex.filterMode = FilterMode.Point;
    Graphics.Blit(tex, rt);
    tex.filterMode = filter;
    var prev = RenderTexture.active;
    RenderTexture.active = rt;
    var t2 = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
    t2.ReadPixels(new Rect(0, 0, w, h), 0, 0);
    t2.Apply(false, false);
    RenderTexture.active = prev;
    RenderTexture.ReleaseTemporary(rt);
    var src = t2.GetRawTextureData().AsSpan();
    var dst = new byte[size * size * 4];
    for (var y = 0; y < size; y++)
    {
      var sy = Math.Min(h - 1, (int)((y + 0.5f) * h / size));
      for (var x = 0; x < size; x++)
      {
        var sx = Math.Min(w - 1, (int)((x + 0.5f) * w / size));
        src.Slice((sy * w + sx) * 4, 4).CopyTo(dst.AsSpan((y * size + x) * 4, 4));
      }
    }
    Object.Destroy(t2);
    return dst;
  }
}
