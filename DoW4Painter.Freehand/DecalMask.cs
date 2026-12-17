using KingArt.Dow.ArmyPainter;
using KingArt.Rendering.DecalBaker;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>
/// Where the scheme's decals land on a model, per texel of the paint masks (Andreas, Dec 10: "in part / protect should
/// also apply to decals so you can manually paint decals by hand without messing with the underlying part"). Each
/// Painter bake hands over the decals it draws (ArmyPainterBrushDecal: the box the game projects through, its stencil
/// and the parts it skips). The model's surface position per texel (PosMap, the game's own position pass) goes through a
/// decal's box, and the stencil's colour zone there (its red, green or blue channel) is the coverage. A stroke that starts
/// on a decal with In part on keeps to that zone and is drawn over the decals.
/// </summary>
internal static class DecalMask
{
  internal sealed class Shot
  {
    public Matrix4x4 ToBox;
    public string Stencil = "";
    public int BodySkip, MaterialSkip;
  }

  sealed class Model
  {
    public ArmyPainterModelBakerScope Baker = null!;
    public List<Shot> Shots = new();
    public string Scheme = "";
  }

  static readonly Dictionary<string, Model> Models = new();
  static readonly Dictionary<string, PosMap?> Positions = new();
  static readonly Dictionary<string, (int W, int H, Color32[] Px)?> Stencils = new();

  /// <summary>Dev: the box's u and v the other way round (calibration).</summary>
  internal static bool FlipU, FlipV;
  internal static string Last = "";

  /// <summary>Bake prefix of a Painter bake: the decals its stack will draw.</summary>
  internal static void Record(ArmyPainterModelBakerScope baker, Il2CppSystem.Collections.Generic.List<IModelTextureModifier<ArmyPainterModelBaker>> stack)
  {
    var guid = baker.AssetGUID ?? "";
    if (guid == "")
    {
      return;
    }
    var shots = new List<Shot>();
    for (var i = 0; i < stack.Count; i++)
    {
      var e = stack[i];
      if (e == null || !BakeHook.IsDecal(e))
      {
        continue;
      }
      var d = new ArmyPainterBrushDecal(e.Pointer);
      var box = Matrix4x4.TRS(d.position, Quaternion.Euler(d.rotation), d.scale);
      shots.Add(new Shot { ToBox = box.inverse, Stencil = d.stencil ?? "", BodySkip = (int)d.bodyPartMask, MaterialSkip = (int)d.materialTypeMask });
    }
    if (!Models.TryGetValue(guid, out var model))
    {
      Models[guid] = model = new Model();
    }
    // One decal fewer on the same model and scheme while editing: a deleted decal (a scheme switch or a bake drawn
    // without its decals for a moment mustn't clear anything).
    var scheme = Game.SchemeId;
    var fewer = model.Shots.Count == shots.Count + 1 && model.Baker != null && model.Baker.Pointer == baker.Pointer
      && model.Scheme == scheme && scheme != "" && Game.Editing;
    model.Baker = baker;
    model.Shots = shots;
    model.Scheme = scheme;
    if (fewer)
    {
      Trim(model, guid);
    }
  }

  /// <summary>
  /// A decal went away: paint put on decals (drawn over them) stays only where a decal still lies (Andreas, Dec 13: "after
  /// removing the decal the over-painted decal on the powerfist still remained").
  /// </summary>
  static void Trim(Model model, string guid)
  {
    try
    {
      var mp = Store.Get(Game.SchemeId, guid, false);
      if (mp == null || !mp.Layers.Any(l => l.OnDecal))
      {
        return;
      }
      var pos = PositionsFor(model.Baker, guid, mp.Size);
      if (pos == null)
      {
        return;
      }
      // A change to the scheme's paint like a stroke: Discard Changes takes it back with the decal (EditGuard keeps the
      // paint as the edit found it first).
      if (!EditGuard.MayPaint(out var why))
      {
        Plugin.Logger.LogInfo("Freehand: paint on the removed decal left as it is: " + why);
        return;
      }
      var lib = model.Baker.Library;
      var maps = mp.Maps;
      var cleared = 0;
      var kept = new Dictionary<int, bool>();
      foreach (var layer in mp.Layers.Where(l => l.OnDecal))
      {
        var cov = layer.Cov;
        for (var i = 0; i < cov.Length; i++)
        {
          if (cov[i] == 0)
          {
            continue;
          }
          if (!kept.TryGetValue(i, out var under))
          {
            under = false;
            if (i < pos.W * pos.H && pos.Has(i))
            {
              var p = new Vector3(pos.P[i * 3], pos.P[i * 3 + 1], pos.P[i * 3 + 2]);
              foreach (var shot in model.Shots)
              {
                if (!Skipped(shot, maps, i) && Sample(shot, lib, p) is { } c && Math.Max(c.r, Math.Max(c.g, c.b)) > 25)
                {
                  under = true;
                  break;
                }
              }
            }
            kept[i] = under;
          }
          if (!under)
          {
            cov[i] = 0;
            cleared++;
          }
        }
      }
      if (cleared > 0)
      {
        mp.MarkDirty();
        if (Plugin.Cfg.AutoSave.Value)
        {
          Store.Save(mp);
        }
        Plugin.Logger.LogInfo($"Freehand: a decal went away; {cleared} texels of paint on decals cleared with it");
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Freehand: trimming paint on decals: " + e.Message);
    }
  }

  /// <summary>The colour zone of the decal under a texel, over the whole model (0..255 per texel); null when no decal
  /// covers the texel.</summary>
  internal static byte[]? ZoneAt(ModelPaint mp, int texel, out string what)
  {
    what = "";
    if (!Models.TryGetValue(mp.Model, out var model) || model.Shots.Count == 0 || model.Baker == null || model.Baker.WasCollected)
    {
      return null;
    }
    var pos = PositionsFor(model.Baker, mp.Model, mp.Size);
    if (pos == null || texel < 0 || texel >= pos.W * pos.H || !pos.Has(texel))
    {
      return null;
    }
    var lib = model.Baker.Library;
    var maps = mp.Maps;
    var p = new Vector3(pos.P[texel * 3], pos.P[texel * 3 + 1], pos.P[texel * 3 + 2]);
    var best = 0.3f;
    Shot? bestShot = null;
    var bestChannel = -1;
    foreach (var shot in model.Shots)
    {
      if (Skipped(shot, maps, texel) || Sample(shot, lib, p) is not { } c)
      {
        continue;
      }
      for (var ch = 0; ch < 3; ch++)
      {
        var v = ch == 0 ? c.r : ch == 1 ? c.g : c.b;
        if (v / 255f > best)
        {
          best = v / 255f;
          bestShot = shot;
          bestChannel = ch;
        }
      }
    }
    if (bestShot == null)
    {
      return null;
    }
    var zone = new byte[mp.Size * mp.Size];
    var n = 0;
    for (var i = 0; i < zone.Length && i < pos.W * pos.H; i++)
    {
      if (!pos.Has(i) || Skipped(bestShot, maps, i) || Sample(bestShot, lib, new Vector3(pos.P[i * 3], pos.P[i * 3 + 1], pos.P[i * 3 + 2])) is not { } c)
      {
        continue;
      }
      var v = bestChannel == 0 ? c.r : bestChannel == 1 ? c.g : c.b;
      zone[i] = v;
      n += v > 0 ? 1 : 0;
    }
    what = $"on the decal {bestShot.Stencil} ({"RGB"[bestChannel]} zone, {n} texels)";
    Last = what;
    return zone;
  }

  static bool Skipped(Shot shot, ModelMaps? maps, int i)
  {
    if (maps == null || i >= maps.Part.Length || maps.Part[i] == ushort.MaxValue)
    {
      return false;
    }
    int body = maps.Part[i] / 32, material = maps.Part[i] % 32;
    return ((shot.BodySkip >> body) & 1) != 0 || ((shot.MaterialSkip >> material) & 1) != 0;
  }

  /// <summary>The stencil's colour where a surface point falls in a decal's box; null outside it.</summary>
  static Color32? Sample(Shot shot, ArmyPainterResourceLibrary? lib, Vector3 p)
  {
    var l = shot.ToBox.MultiplyPoint3x4(p);
    if (l.x < -0.5f || l.x > 0.5f || l.y < -0.5f || l.y > 0.5f || l.z < -0.5f || l.z > 0.5f)
    {
      return null;
    }
    if (StencilOf(lib, shot.Stencil) is not { } s)
    {
      return null;
    }
    var u = FlipU ? 0.5f - l.x : l.x + 0.5f;
    var v = FlipV ? 0.5f - l.y : l.y + 0.5f;
    var x = Math.Clamp((int)(u * s.W), 0, s.W - 1);
    var y = Math.Clamp((int)(v * s.H), 0, s.H - 1);
    return s.Px[y * s.W + x];
  }

  static PosMap? PositionsFor(ArmyPainterModelBakerScope baker, string guid, int size)
  {
    var key = guid + "|" + size;
    if (Positions.TryGetValue(key, out var have))
    {
      return have;
    }
    PosMap? map = null;
    var md = baker._modelData;
    if (md != null)
    {
      map = PosMap.Render(md, baker.Library, size, size, out var why);
      Plugin.Logger.LogInfo($"Freehand: decal positions for {md.name}: {(map != null ? map.Info : why)}");
    }
    Positions[key] = map;
    return map;
  }

  /// <summary>A stencil's pixels (256 px, read back from the library's sprite of it).</summary>
  static (int W, int H, Color32[] Px)? StencilOf(ArmyPainterResourceLibrary? lib, string name)
  {
    if (name == "")
    {
      return null;
    }
    if (Stencils.TryGetValue(name, out var have))
    {
      return have;
    }
    (int, int, Color32[])? result = null;
    try
    {
      Sprite? sprite = null;
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<ArmyPainterResourceLibrary>()))
      {
        var l = o.Cast<ArmyPainterResourceLibrary>();
        if (l._spriteLookupTable is { } names && l._sprites is { } sprites && names.ContainsKey(name))
        {
          var i = names[name];
          sprite = i >= 0 && i < sprites.Length ? sprites[i] : null;
          if (sprite != null)
          {
            break;
          }
        }
      }
      if (sprite?.texture is { } tex)
      {
        const int n = 256;
        var r = sprite.textureRect;
        var rt = RenderTexture.GetTemporary(n, n, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var before = RenderTexture.active;
        Graphics.Blit(tex, rt, new Vector2(r.width / tex.width, r.height / tex.height), new Vector2(r.x / tex.width, r.y / tex.height));
        RenderTexture.active = rt;
        var read = new Texture2D(n, n, TextureFormat.RGBA32, false, true);
        read.ReadPixels(new Rect(0, 0, n, n), 0, 0);
        read.Apply(false, false);
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(rt);
        var px = read.GetPixels32();
        var copy = new Color32[px.Length];
        for (var i = 0; i < copy.Length; i++)
        {
          copy[i] = px[i];
        }
        Object.Destroy(read);
        result = (n, n, copy);
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo($"Freehand: stencil {name}: {e.Message}");
    }
    Stencils[name] = result;
    return result;
  }

  /// <summary>For the dev bridge: the decals recorded for each model.</summary>
  internal static string Describe() => Models.Count == 0 ? "no decals recorded"
    : string.Join("\n", Models.Select(kv => $"{kv.Key}: {kv.Value.Shots.Count} decals: {string.Join(", ", kv.Value.Shots.Select(s => s.Stencil))}")) + $"\nlast: {Last}";
}
