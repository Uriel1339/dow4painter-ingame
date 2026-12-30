using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using UnityEngine;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.InGame;

/// <summary>
/// Paint parts for models the game never split into parts (Andreas, Dec 10: the Imperial Guard's "skin and shirt and
/// stuff is like one part, the pants refuse to get painted"; The Lion is one part). A region mask holds a part's body
/// part index in R and its material type in G (steps of 255/31); the Guard's masks give whole atlas tiles one part with
/// material 0, and 0/0 (29 % of the Guardsman) is no part at all, so it never takes paint. The Lion's is 0/0 everywhere.
/// When the Painter allocates such a model, its own colour map is clustered (k-means in Lab, lightness counting half, on
/// the colours lightly blurred inside each UV island; groups a just-visible step apart merged); every texel keeps its
/// body part index and gets the material type of its colour group (skin, cloth, leather, metal, armour, glass, rubber),
/// so skin, shirt, trousers and armour become parts of their own with the game's matching surface. The result is
/// smoothed: a 5 x 5 majority inside each island, groups under 12 % of an island folded into the island's own (Andreas,
/// Dec 10: the first version was "super blotchy when you select parts", stains and folds on a coat were parts of their
/// own), and small runs merged into their border. Setting: Painter ExtraUnits.
/// </summary>
[HarmonyPatch]
internal static class AutoParts
{
  // Model data that get parts this way (the Guard's units, The Lion).
  // The campaign character (Nulpherus-1; Dec 19) only in the Painter: his game masks are empty, and his dialogue
  // portraits and campaign battles keep the game's look.
  // The Alpha Squig (Dec 26) the same way: his masks name no part either.
  internal static bool Wanted(string name) => name.StartsWith("adm_tchpriestuniq") || name.StartsWith("ork_alphasquiguniq") ? Driver.PainterOpen
    : name.StartsWith("imp_") || name.StartsWith("spm_primarch");

  static readonly Dictionary<string, Texture2D> Made = new();
  // Each made mask's lookup: per material type, the body parts that have it (bit b of entry m: part b/m exists). The
  // Painter reads parts through it; a mask with parts it doesn't list showed the wrong parts highlighted (Dec 11: The
  // Lion's left shoulder lit up his chest).
  static readonly Dictionary<string, int[]> Lookups = new();

  /// <summary>The model data gets the made mask and its lookup.</summary>
  static void Give(KingArt.Dow.ArmyPainter.ArmyPainterModelData md, Texture2D mask)
  {
    md._regionMaskTexture = mask;
    if (Lookups.TryGetValue(md.name, out var lk))
    {
      var have = md._regionMaskLookup;
      var same = have != null && have.Length == lk.Length;
      for (var i = 0; same && i < lk.Length; i++)
      {
        same = have![i] == lk[i];
      }
      if (!same)
      {
        md._regionMaskLookup = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>(lk);
      }
    }
  }
  internal static readonly List<string> Report = new();

  // Models whose parts were made without UV islands (no readable mesh when the Painter allocated them): their game mask
  // and colour map, for one remake when a renderer of theirs is in the scene.
  static readonly Dictionary<string, (Texture2D Mask, Texture Colour)> NoIslands = new();

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.Bake), new[] { typeof(KingArt.Rendering.DecalBaker.ModelRenderTexture), typeof(KingArt.Rendering.DecalBaker.RenderTextureContext) })]
  static void Baking(ArmyPainterModelBaker __instance)
  {
    using var perf = Perf.Measure(Perf.AutoPartsBake);
    // Other armies' symbols: their pictures in this model's library before it bakes (red squares otherwise).
    SymbolLibrary.BeforeBake();
    var md = __instance._modelData;
    if (md?.name == null)
    {
      return;
    }
    if (NoIslands.ContainsKey(md.name))
    {
      Remake(md);
    }
    if (Made.TryGetValue(md.name, out var made) && made != null && !made.WasCollected)
    {
      Give(md, made);
    }
  }

  /// <summary>A model made without UV islands, made again with them once its unit is on show; the new mask goes to
  /// every copy of the model's data the Painter holds (it keeps two of The Lion's, and picking used the one that hadn't
  /// baked yet, Dec 10). False while the unit isn't on show.</summary>
  static bool Remake(KingArt.Dow.ArmyPainter.ArmyPainterModelData md)
  {
    if (!NoIslands.TryGetValue(md.name, out var source))
    {
      return false;
    }
    try
    {
      if (WantBones.Contains(md.name) && (!OnShow(md.name) || !BonesReady()))
      {
        return false;
      }
      var uvs = UvSources(md._mesh, md.name);
      if (uvs.Count == 0)
      {
        return false;
      }
      NoIslands.Remove(md.name);
      Plugin.Logger.LogInfo($"Auto parts: remaking {md.name} ({md.GetInstanceID()}) with {uvs.Count} UV source(s), unit on show {OnShow(md.name)}");
      var colour = md._material?.GetTexture("_BaseColorMap") ?? source.Colour;
      if (source.Mask == null || source.Mask.WasCollected || colour == null || colour.WasCollected)
      {
        Plugin.Logger.LogInfo($"Auto parts: {md.name}: its game mask or colour map is gone, no remake");
      }
      else if (Build(md, md.name, source.Mask, colour, uvs) is { } again)
      {
        Made.TryGetValue(md.name, out var old);
        Made[md.name] = again;
        for (var i = 0; Studio.Scene?._bakers is { } bakers && i < bakers.Count; i++)
        {
          if (bakers[i]?._modelData is { } other && other.name == md.name)
          {
            Give(other, again);
          }
        }
        Give(md, again);
        Studio.Parts.ResetList();
        if (old != null && !old.WasCollected)
        {
          UnityEngine.Object.Destroy(old);
        }
      }
      if (source.Mask != null && !source.Mask.WasCollected)
      {
        UnityEngine.Object.Destroy(source.Mask);
      }
      return true;
    }
    catch (Exception e)
    {
      NoIslands.Remove(md.name);
      Plugin.Logger.LogInfo("Auto parts: remake failed: " + e);
      return false;
    }
  }

  /// <summary>Every frame while a model waits for its remake: as soon as its unit is on show, before the player clicks
  /// a part, and the Painter bakes again.</summary>
  /// <summary>For the dev bridge: what waits for a remake and why.</summary>
  internal static string Waiting()
  {
    var bakers = Studio.Scene?._bakers;
    var names = new List<string>();
    for (var i = 0; bakers != null && i < bakers.Count; i++)
    {
      var md = bakers[i]?._modelData;
      var mine = md?.name != null && Made.TryGetValue(md.name, out var mm) ? mm.Pointer : IntPtr.Zero;
      names.Add($"{md?.name} ({md?.GetInstanceID()}, mask {md?._regionMaskTexture?.GetInstanceID()} {(md?._regionMaskTexture?.Pointer == mine ? "= made" : "not made")}, made {(mine != IntPtr.Zero ? new Texture2D(mine).GetInstanceID() : 0)})");
    }
    foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<KingArt.Dow.ArmyPainter.ArmyPainterModelData>()))
    {
      var md = o.Cast<KingArt.Dow.ArmyPainter.ArmyPainterModelData>();
      if (md.name != null && Made.ContainsKey(md.name))
      {
        names.Add($"loaded {md.name} ({md.GetInstanceID()}, mask {md._regionMaskTexture?.GetInstanceID()})");
      }
    }
    return $"waiting {string.Join(",", NoIslands.Keys)} | bones wanted {string.Join(",", WantBones)} | model {Studio.Model?.name} unit {Studio.Scene?._archetype?.Identifier} | bakers {string.Join(",", names)} | on show {string.Join(",", NoIslands.Keys.Select(k => k + "=" + OnShow(k)))}";
  }

  internal static void Tick()
  {
    if (NoIslands.Count == 0 || Studio.Model == null || Studio.Scene?._bakers is not { } bakers)
    {
      return;
    }
    var done = false;
    for (var i = 0; i < bakers.Count; i++)
    {
      if (bakers[i]?._modelData is { } md && md.name != null && NoIslands.ContainsKey(md.name))
      {
        done |= Remake(md);
      }
    }
    if (done)
    {
      // The unit loaded again: its bakers are set up afresh with the new mask's lookup (a baker keeps the lookup it was
      // set up with; after a remake The Lion's parts were read as other parts, his head as his left shoulder; Dec 11).
      Plugin.Logger.LogInfo("Auto parts: the unit loads again with its new parts");
      Studio.Painter?.RefreshModel();
    }
  }

  // Models whose game mask has one body part, waiting for their unit to be on show for body parts from its bones.
  static readonly HashSet<string> WantBones = new();

  /// <summary>The unit on show has its bones (a freshly loaded unit's renderers have none for a moment, Dec 11).</summary>
  static bool BonesReady()
  {
    if (Studio.Model is not { } model)
    {
      return false;
    }
    foreach (var c in model.GetComponentsInChildren(Il2CppInterop.Runtime.Il2CppType.Of<SkinnedMeshRenderer>(), true))
    {
      if (c.Cast<SkinnedMeshRenderer>().bones is { Length: > 0 })
      {
        return true;
      }
    }
    return false;
  }

  /// <summary>The model's unit is on show (its archetype starts the model's name).</summary>
  static bool OnShow(string modelName) =>
    Studio.Model != null && Studio.Scene?._archetype?.Identifier is { Length: > 0 } unit && modelName.StartsWith(unit + "_");

  /// <summary>A body part for a bone, by its name, as one of the unit's body part names (The Lion's archetype names
  /// head, shoulder_left, arm_right, cape, inner_cloak, torso, leg_left, foot_right... but his mask uses none; Dec 11:
  /// "lion pieces are too interconnected").</summary>
  static string BodyNameFor(string bone)
  {
    var b = bone.ToLowerInvariant();
    var side = b.StartsWith("r_") ? "right" : b.StartsWith("l_") ? "left" : "";
    string Sided(string what) => side == "" ? "torso" : what + "_" + side;
    if (b.Contains("pauldron"))
    {
      return Sided("shoulder");
    }
    if (b.Contains("cape") || b.Contains("cloak"))
    {
      return "cape";
    }
    if (b.Contains("helmet") || b.Contains("head") || b.Contains("neck"))
    {
      return "head";
    }
    if (b.Contains("skirt"))
    {
      return "inner_cloak";
    }
    if (b.Contains("toe") || b.Contains("ankle") || b.Contains("foot"))
    {
      return Sided("foot");
    }
    if (b.Contains("leg") || b.Contains("knee") || b.Contains("thigh") || b.Contains("calf"))
    {
      return Sided("leg");
    }
    if (b.Contains("backpack"))
    {
      return b.Contains("wing") ? "backpack_wings" : "backpack";
    }
    foreach (var arm in new[] { "shoulder", "arm", "elbow", "hand", "palm", "finger", "thumb", "index", "middle", "ring", "pinky", "wrist", "forearm" })
    {
      if (b.Contains(arm))
      {
        return Sided("arm");
      }
    }
    if (b.Contains("spline") || b.Contains("spine") || b.Contains("chest") || b.Contains("hip") || b.Contains("pelvis"))
    {
      return "torso";
    }
    return "body";
  }

  /// <summary>One vertex attribute of a mesh read back from the graphics card, as floats (dimension values a vertex).</summary>
  internal static float[]? ReadAttribute(Mesh m, UnityEngine.Rendering.VertexAttribute attr, out int dim)
  {
    dim = 0;
    if (!m.HasVertexAttribute(attr))
    {
      return null;
    }
    var stream = m.GetVertexAttributeStream(attr);
    var offset = m.GetVertexAttributeOffset(attr);
    var format = m.GetVertexAttributeFormat(attr);
    dim = m.GetVertexAttributeDimension(attr);
    var stride = m.GetVertexBufferStride(stream);
    var raw = ReadBuffer(m.GetVertexBuffer(stream));
    var n = m.vertexCount;
    var result = new float[n * dim];
    for (var i = 0; i < n; i++)
    {
      for (var k = 0; k < dim; k++)
      {
        var o = i * stride + offset;
        result[i * dim + k] = format switch
        {
          UnityEngine.Rendering.VertexAttributeFormat.Float32 => BitConverter.ToSingle(raw, o + 4 * k),
          UnityEngine.Rendering.VertexAttributeFormat.Float16 => (float)BitConverter.ToHalf(raw, o + 2 * k),
          UnityEngine.Rendering.VertexAttributeFormat.UNorm16 => BitConverter.ToUInt16(raw, o + 2 * k) / 65535f,
          UnityEngine.Rendering.VertexAttributeFormat.UNorm8 => raw[o + k] / 255f,
          UnityEngine.Rendering.VertexAttributeFormat.UInt8 => raw[o + k],
          UnityEngine.Rendering.VertexAttributeFormat.UInt16 => BitConverter.ToUInt16(raw, o + 2 * k),
          UnityEngine.Rendering.VertexAttributeFormat.UInt32 => BitConverter.ToUInt32(raw, o + 4 * k),
          UnityEngine.Rendering.VertexAttributeFormat.SInt32 => BitConverter.ToInt32(raw, o + 4 * k),
          _ => throw new NotSupportedException(attr + " format " + format),
        };
      }
    }
    return result;
  }

  static byte[] ReadBuffer(GraphicsBuffer b)
  {
    try
    {
      var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(b.count * b.stride);
      b.GetData(new Il2CppSystem.Array(arr.Pointer));
      return MaskClean.Bytes(arr);
    }
    finally
    {
      b.Dispose();
    }
  }

  static int[] ReadTriangles(Mesh m)
  {
    var sixteen = m.indexFormat == UnityEngine.Rendering.IndexFormat.UInt16;
    var ib = ReadBuffer(m.GetIndexBuffer());
    var tri = new List<int>();
    for (var s = 0; s < m.subMeshCount; s++)
    {
      var d = m.GetSubMesh(s);
      if (d.topology != MeshTopology.Triangles)
      {
        continue;
      }
      for (var i = d.indexStart; i < d.indexStart + d.indexCount; i++)
      {
        tri.Add((sixteen ? BitConverter.ToUInt16(ib, i * 2) : BitConverter.ToInt32(ib, i * 4)) + d.baseVertex);
      }
    }
    return tri.ToArray();
  }

  /// <summary>Each texel's body part from the bones moving the surface there: the skinned renderers of the unit on show,
  /// each vertex's strongest bone named as a body part of the unit (BodyNameFor), drawn into a W x H map (-1: none).
  /// Null when the unit isn't on show or its meshes can't be read.</summary>
  static int[]? BoneRegions(string modelName, int w, int h, List<string> report, int[]? island)
  {
    if (!OnShow(modelName) || Studio.Scene?._archetype?.BodyPartMapping is not { } names)
    {
      report.Add(OnShow(modelName) ? "the unit has no body part names" : "not on show");
      return null;
    }
    var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < names.Length; i++)
    {
      if (!string.IsNullOrEmpty(names[i]) && names[i] != "_none" && !index.ContainsKey(names[i]))
      {
        index[names[i]] = i;
      }
    }
    var map = new int[w * h];
    Array.Fill(map, -1);
    var drawn = 0;
    foreach (var c in Studio.Model!.GetComponentsInChildren(Il2CppInterop.Runtime.Il2CppType.Of<SkinnedMeshRenderer>(), true))
    {
      var smr = c.Cast<SkinnedMeshRenderer>();
      var m = smr.sharedMesh;
      var bones = smr.bones;
      if (m == null || bones == null || bones.Length == 0)
      {
        report.Add($"{smr.name}: {(m == null ? "no mesh" : "no bones")}");
        continue;
      }
      try
      {
        var uv = ReadAttribute(m, UnityEngine.Rendering.VertexAttribute.TexCoord0, out var uvDim);
        var bi = ReadAttribute(m, UnityEngine.Rendering.VertexAttribute.BlendIndices, out var biDim);
        var bw = ReadAttribute(m, UnityEngine.Rendering.VertexAttribute.BlendWeight, out var bwDim);
        if (uv == null || bi == null || uvDim < 2)
        {
          report.Add($"{smr.name}: no {(uv == null ? "UVs" : "bone indices")}");
          continue;
        }
        var boneBody = new int[bones.Length];
        for (var k = 0; k < bones.Length; k++)
        {
          var name = BodyNameFor(bones[k]?.name ?? "");
          boneBody[k] = index.TryGetValue(name, out var at) ? at : index.TryGetValue("torso", out var t2) && name != "body" ? t2 : 0;
        }
        var n = m.vertexCount;
        var vb = new int[n];
        for (var v = 0; v < n; v++)
        {
          var best = 0;
          for (var k = 1; k < biDim; k++)
          {
            if (bw != null && k < bwDim && bw[v * bwDim + k] > bw[v * bwDim + best])
            {
              best = k;
            }
          }
          var bone = (int)bi[v * biDim + best];
          vb[v] = bone >= 0 && bone < boneBody.Length ? boneBody[bone] : 0;
        }
        // The renderer's UVs against the texture's islands, as they are and upside down: the one that lands on islands
        // more often is the texture's way up.
        var flip = false;
        if (island != null)
        {
          int straight = 0, flipped = 0;
          for (var v = 0; v < n; v += 7)
          {
            float u0 = uv[v * uvDim] - Mathf.Floor(uv[v * uvDim]), v0 = uv[v * uvDim + 1] - Mathf.Floor(uv[v * uvDim + 1]);
            int x = Math.Clamp((int)(u0 * w), 0, w - 1), y1 = Math.Clamp((int)(v0 * h), 0, h - 1), y2 = Math.Clamp((int)((1 - v0) * h), 0, h - 1);
            straight += island[y1 * w + x] >= 0 ? 1 : 0;
            flipped += island[y2 * w + x] >= 0 ? 1 : 0;
          }
          flip = flipped > straight * 1.1;
          report.Add($"{smr.name}: UVs on islands {straight} as they are, {flipped} upside down{(flip ? ": flipped" : "")}");
        }
        if (flip)
        {
          for (var v = 0; v < n; v++)
          {
            uv[v * uvDim + 1] = 1 - uv[v * uvDim + 1];
          }
        }
        var tri = ReadTriangles(m);
        if (island != null)
        {
          // How well this mesh's triangles sit inside one island of the islands given (the Painter's own mesh's).
          int inOne = 0, tested = 0;
          int At(int v)
          {
            float u0 = uv[v * uvDim] - Mathf.Floor(uv[v * uvDim]), v0 = uv[v * uvDim + 1] - Mathf.Floor(uv[v * uvDim + 1]);
            return island[Math.Clamp((int)(v0 * h), 0, h - 1) * w + Math.Clamp((int)(u0 * w), 0, w - 1)];
          }
          for (var i = 0; i + 2 < tri.Length; i += 21)
          {
            int i0 = At(tri[i]), i1 = At(tri[i + 1]), i2 = At(tri[i + 2]);
            tested++;
            inOne += i0 >= 0 && i0 == i1 && i1 == i2 ? 1 : 0;
          }
          report.Add($"{smr.name}: {inOne} of {tested} triangles inside one island");
        }
        for (var i = 0; i + 2 < tri.Length; i += 3)
        {
          int ia = tri[i], ib2 = tri[i + 1], ic = tri[i + 2];
          var value = vb[ib2] == vb[ic] ? vb[ib2] : vb[ia];
          Vector2 a = new(uv[ia * uvDim], uv[ia * uvDim + 1]), b = new(uv[ib2 * uvDim], uv[ib2 * uvDim + 1]), d = new(uv[ic * uvDim], uv[ic * uvDim + 1]);
          var shift = new Vector2(Mathf.Floor((a.x + b.x + d.x) / 3f), Mathf.Floor((a.y + b.y + d.y) / 3f));
          a = (a - shift) * new Vector2(w, h);
          b = (b - shift) * new Vector2(w, h);
          d = (d - shift) * new Vector2(w, h);
          var area = (b.x - a.x) * (d.y - a.y) - (b.y - a.y) * (d.x - a.x);
          if (MathF.Abs(area) < 1e-6f)
          {
            continue;
          }
          var sign = area > 0 ? 1f : -1f;
          int x0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.x, Math.Min(b.x, d.x)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(Math.Max(a.x, Math.Max(b.x, d.x))));
          int y0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.y, Math.Min(b.y, d.y)))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(Math.Max(a.y, Math.Max(b.y, d.y))));
          if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > w * h / 4)
          {
            continue;
          }
          for (var y = y0; y <= y1; y++)
          {
            for (var x = x0; x <= x1; x++)
            {
              float px = x + 0.5f, py = y + 0.5f;
              if (((b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x)) * sign >= -0.5f
                && ((d.x - b.x) * (py - b.y) - (d.y - b.y) * (px - b.x)) * sign >= -0.5f
                && ((a.x - d.x) * (py - d.y) - (a.y - d.y) * (px - d.x)) * sign >= -0.5f)
              {
                map[y * w + x] = value;
              }
            }
          }
        }
        drawn++;
        var pos = ReadAttribute(m, UnityEngine.Rendering.VertexAttribute.Position, out var posDim);
        var where = new List<string>();
        foreach (var g in Enumerable.Range(0, n).GroupBy(v => vb[v]).OrderBy(g => g.Key))
        {
          var cnt = g.Count();
          var mean = pos == null ? V3.Zero : g.Aggregate(V3.Zero, (acc, v) => acc + new V3(pos[v * posDim], pos[v * posDim + 1], pos[v * posDim + 2])) / cnt;
          where.Add($"{names[g.Key]} {cnt}v at ({mean.X:0.00},{mean.Y:0.00},{mean.Z:0.00})");
        }
        var maxIndex = 0;
        for (var v = 0; v < n * biDim; v++)
        {
          maxIndex = Math.Max(maxIndex, (int)bi[v]);
        }
        report.Add($"{smr.name}: {bones.Length} bones (largest index used {maxIndex}), {string.Join("; ", where)}");
      }
      catch (Exception e)
      {
        report.Add($"{smr.name}: bones unreadable ({e.Message})");
      }
    }
    if (drawn == 0)
    {
      report.Add($"no skinned renderer drawn under {Studio.Model!.name}");
    }
    return drawn > 0 ? map : null;
  }

  /// <summary>A mesh's UVs and triangles read back from the graphics card (meshes that aren't readable keep them only
  /// there); null when its UVs are in a format this doesn't read.</summary>
  static (Vector2[], int[])? FromGraphicsCard(Mesh m)
  {
    var attr = UnityEngine.Rendering.VertexAttribute.TexCoord0;
    if (!m.HasVertexAttribute(attr))
    {
      return null;
    }
    var stream = m.GetVertexAttributeStream(attr);
    var offset = m.GetVertexAttributeOffset(attr);
    var format = m.GetVertexAttributeFormat(attr);
    var stride = m.GetVertexBufferStride(stream);
    var n = m.vertexCount;
    byte[] Read(GraphicsBuffer b)
    {
      try
      {
        var arr = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>(b.count * b.stride);
        b.GetData(new Il2CppSystem.Array(arr.Pointer));
        return MaskClean.Bytes(arr);
      }
      finally
      {
        b.Dispose();
      }
    }
    var raw = Read(m.GetVertexBuffer(stream));
    var uv = new Vector2[n];
    for (var i = 0; i < n; i++)
    {
      var o = i * stride + offset;
      uv[i] = format switch
      {
        UnityEngine.Rendering.VertexAttributeFormat.Float32 => new Vector2(BitConverter.ToSingle(raw, o), BitConverter.ToSingle(raw, o + 4)),
        UnityEngine.Rendering.VertexAttributeFormat.Float16 => new Vector2((float)BitConverter.ToHalf(raw, o), (float)BitConverter.ToHalf(raw, o + 2)),
        UnityEngine.Rendering.VertexAttributeFormat.UNorm16 => new Vector2(BitConverter.ToUInt16(raw, o) / 65535f, BitConverter.ToUInt16(raw, o + 2) / 65535f),
        _ => throw new NotSupportedException("UV format " + format),
      };
    }
    var sixteen = m.indexFormat == UnityEngine.Rendering.IndexFormat.UInt16;
    var ib = Read(m.GetIndexBuffer());
    var tri = new List<int>();
    for (var s = 0; s < m.subMeshCount; s++)
    {
      var d = m.GetSubMesh(s);
      if (d.topology != MeshTopology.Triangles)
      {
        continue;
      }
      for (var i = d.indexStart; i < d.indexStart + d.indexCount; i++)
      {
        tri.Add((sixteen ? BitConverter.ToUInt16(ib, i * 2) : BitConverter.ToInt32(ib, i * 4)) + d.baseVertex);
      }
    }
    return (uv, tri.ToArray());
  }

  /// <summary>UVs and triangles to find the texture's UV islands with: the mesh itself when readable, else every
  /// skinned renderer of the unit on show when it is this model's unit (its archetype starts the model's name; baked
  /// copies). The Painter's meshes aren't readable, and the scene's renderer of The Lion has a mesh of its own
  /// (main_LOD0, 45,951 vertices, against 51,674) on the same texture, with the painted result as its colour map
  /// (Dec 10).</summary>
  static List<(Vector2[] Uv, int[] Tri, string Name)> UvSources(Mesh? mesh, string modelName)
  {
    var list = new List<(Vector2[], int[], string)>();
    static (Vector2[], int[])? Arrays(Mesh m)
    {
      var u = m.uv;
      var t = m.triangles;
      if (u == null || t == null || u.Length == 0 || t.Length < 3)
      {
        return null;
      }
      var uv = new Vector2[u.Length];
      for (var i = 0; i < uv.Length; i++)
      {
        uv[i] = u[i];
      }
      var tri = new int[t.Length];
      for (var i = 0; i < tri.Length; i++)
      {
        tri[i] = t[i];
      }
      return (uv, tri);
    }
    try
    {
      if (mesh != null && mesh.isReadable && Arrays(mesh) is { } own)
      {
        list.Add((own.Item1, own.Item2, mesh.name));
        return list;
      }
      if (mesh != null && FromGraphicsCard(mesh) is { } gpu)
      {
        list.Add((gpu.Item1, gpu.Item2, mesh.name + " (graphics card)"));
        return list;
      }
      var unit = Studio.Scene?._archetype?.Identifier;
      if (Studio.Model is not { } model || string.IsNullOrEmpty(unit) || !modelName.StartsWith(unit + "_"))
      {
        return list;
      }
      foreach (var c in model.GetComponentsInChildren(Il2CppInterop.Runtime.Il2CppType.Of<SkinnedMeshRenderer>(), true))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        var shared = smr.sharedMesh;
        if (shared == null)
        {
          continue;
        }
        var baked = new Mesh();
        try
        {
          smr.BakeMesh(baked);
          if (Arrays(baked) is { } a)
          {
            list.Add((a.Item1, a.Item2, shared.name));
          }
        }
        finally
        {
          UnityEngine.Object.Destroy(baked);
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Auto parts: UVs unreadable: " + e.Message);
    }
    return list;
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterModelBaker), nameof(ArmyPainterModelBaker.Allocate))]
  static void Allocating(ArmyPainterModelBaker __instance)
  {
    using var perf = Perf.Measure(Perf.AutoPartsBake);
    try
    {
      var md = __instance._modelData;
      // In the Painter its LOD0; in battles (OtherFactionUnits, experimental) the battle's LODs get parts too, only where
      // your army can have units of another faction (ArmyColours.AllyUnitsPossible).
      var battleLod = md?.name != null && md.name.Contains("_LOD") && SchemeExtras.BattleHook.InBattle
        && SchemeExtras.BattleHook.CurrentSetup is { } setup && ArmyColours.AllyUnitsPossible(setup);
      if (!Plugin.Cfg.ExtraUnits.Value || md?.name == null || !(md.name.EndsWith("_LOD0") || battleLod) || !Wanted(md.name))
      {
        return;
      }
      if (Made.TryGetValue(md.name, out var done) && done != null && !done.WasCollected)
      {
        Give(md, done);
        Plugin.Logger.LogInfo($"Auto parts: {md.name} ({md.GetInstanceID()}) given its parts again");
        return;
      }
      var colour = md._material?.GetTexture("_BaseColorMap");
      if (md._regionMaskTexture is not { } mask || colour == null)
      {
        return;
      }
      // Dec 20 (a 4-player skirmish spent 46 s of its loading screen in this hook, Build logged under 2 s): the steps
      // timed, logged when slow.
      var watch = System.Diagnostics.Stopwatch.StartNew();
      var key = $"1|{md.name}|{mask.width}x{mask.height}|{colour.name} {colour.width}x{colour.height}|{Application.version}";
      if (battleLod && FromDisk(md.name, key, mask) is { } saved)
      {
        Made[md.name] = saved;
        Give(md, saved);
        Plugin.Logger.LogInfo($"Auto parts: {md.name} read from the cache in {watch.ElapsedMilliseconds} ms");
        return;
      }
      var uvs = UvSources(MeshOf(__instance), md.name);
      var uvMs = watch.ElapsedMilliseconds;
      var made = Build(md, md.name, mask, colour, uvs);
      if (watch.ElapsedMilliseconds > 500)
      {
        Plugin.Logger.LogInfo($"Auto parts: {md.name} took {watch.ElapsedMilliseconds} ms, {uvMs} ms of it reading UVs ({(uvs.Count > 0 ? uvs[0].Name : "none")}){(SchemeExtras.BattleHook.InBattle ? ", in a battle" : "")}");
      }
      if (uvs.Count == 0 || WantBones.Contains(md.name))
      {
        // A copy of the game's mask for the remake once the unit is on show: the game releases its own once ours replaces
        // it (Dec 10). On the graphics card only until then.
        var keep = new Texture2D(mask.width, mask.height, TextureFormat.RGBA32, false, true)
        {
          name = mask.name + "_kept",
          filterMode = FilterMode.Point,
          wrapMode = mask.wrapMode,
          hideFlags = HideFlags.DontUnloadUnusedAsset,
        };
        keep.LoadRawTextureData((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)Read(mask, mask.width, mask.height, false));
        keep.Apply(false, true);
        NoIslands[md.name] = (keep, colour);
      }
      if (made != null)
      {
        Made[md.name] = made;
        Give(md, made);
        if (battleLod && uvs.Count > 0)
        {
          ToDisk(md.name, key, made);
        }
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Auto parts: " + e.Message);
    }
  }

  // A battle model's parts, kept between sessions: working them out reads the mesh and two textures back from the graphics
  // card inside the loading screen (Dec 30: 12.7 s for The Lion, 8 s of it waiting for the card).
  static string DiskFile(string name) => System.IO.Path.Combine(BepInEx.Paths.CachePath, "DoW4Painter", "parts", name + ".bin");

  static Texture2D? FromDisk(string name, string key, Texture2D mask)
  {
    try
    {
      var file = DiskFile(name);
      if (!System.IO.File.Exists(file))
      {
        return null;
      }
      using var r = new System.IO.BinaryReader(new System.IO.Compression.GZipStream(System.IO.File.OpenRead(file), System.IO.Compression.CompressionMode.Decompress));
      if (r.ReadString() != key)
      {
        return null;
      }
      var lookup = new int[32];
      for (var i = 0; i < lookup.Length; i++)
      {
        lookup[i] = r.ReadInt32();
      }
      var size = mask.width * mask.height * 4;
      using var all = new System.IO.MemoryStream(size);
      r.BaseStream.CopyTo(all);
      if (all.Length != size)
      {
        return null;
      }
      var made = new Texture2D(mask.width, mask.height, TextureFormat.RGBA32, false, true)
      {
        name = mask.name + "_parts",
        filterMode = FilterMode.Point,
        wrapMode = mask.wrapMode,
        hideFlags = HideFlags.DontUnloadUnusedAsset,
      };
      made.LoadRawTextureData((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)all.ToArray());
      made.Apply(false, false);
      Lookups[name] = lookup;
      return made;
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo($"Auto parts: the cache of {name} can't be read ({e.Message}), worked out again");
      return null;
    }
  }

  static void ToDisk(string name, string key, Texture2D made)
  {
    if (!Lookups.TryGetValue(name, out var lookup))
    {
      return;
    }
    var bytes = MaskClean.Bytes(made.GetRawTextureData());
    System.Threading.Tasks.Task.Run(() =>
    {
      try
      {
        var file = DiskFile(name);
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        // Written next to it first: a game closed halfway leaves no broken file.
        using (var w = new System.IO.BinaryWriter(new System.IO.Compression.GZipStream(System.IO.File.Create(file + ".tmp"), System.IO.Compression.CompressionLevel.Fastest)))
        {
          w.Write(key);
          foreach (var v in lookup)
          {
            w.Write(v);
          }
          w.Write(bytes);
        }
        System.IO.File.Move(file + ".tmp", file, true);
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo($"Auto parts: {name} not kept: {e.Message}");
      }
    });
  }

  static byte[] Read(Texture tex, int w, int h, bool srgb)
  {
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    var filter = tex.filterMode;
    try
    {
      tex.filterMode = FilterMode.Point;
      Graphics.Blit(tex, rt);
      RenderTexture.active = rt;
      var read = new Texture2D(w, h, TextureFormat.RGBA32, false, !srgb);
      read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
      read.Apply(false);
      var raw = MaskClean.Bytes(read.GetRawTextureData());
      UnityEngine.Object.Destroy(read);
      return raw;
    }
    finally
    {
      tex.filterMode = filter;
      RenderTexture.active = before;
      RenderTexture.ReleaseTemporary(rt);
    }
  }

  // Material types (the resource library's names) to give a colour group, in order of preference.
  static readonly Dictionary<string, int[]> Materials = new()
  {
    ["skin"] = new[] { 31, 20 },
    ["cloth"] = new[] { 8, 17, 16 },
    ["leather"] = new[] { 4, 14 },
    ["metal"] = new[] { 11, 23, 2, 30, 26, 18, 24 },
    ["armour"] = new[] { 1, 12, 22, 29 },
    ["glass"] = new[] { 5, 15, 25, 19 },
    ["dark"] = new[] { 21, 3 },
    ["misc"] = new[] { 28, 9, 7, 6, 10 },
  };

  /// <summary>What a colour most likely is on a model: skin, cloth, leather, metal, armour, glass, dark or misc.</summary>
  static string Kind(V3 rgb)
  {
    Color.RGBToHSV(new Color(rgb.X, rgb.Y, rgb.Z), out var h, out var s, out var v);
    h *= 360f;
    if (v < 0.16f)
    {
      return "dark";
    }
    if (s > 0.55f && v > 0.5f && (h > 160 && h < 260))
    {
      return "glass";
    }
    if ((h < 25f || h > 345f) && s >= 0.25f && s < 0.7f && v > 0.35f)
    {
      return "skin";
    }
    if (s < 0.12f)
    {
      return v > 0.45f ? "metal" : "armour";
    }
    if (h >= 28f && h < 60f && s > 0.4f && v > 0.45f)
    {
      // Gold and brass.
      return "metal";
    }
    if (h >= 15f && h < 45f && v < 0.45f)
    {
      return "leather";
    }
    if (h >= 25f && h < 65f)
    {
      return "cloth";
    }
    if (h >= 65f && h < 170f)
    {
      return "armour";
    }
    return "misc";
  }

  // Lightness counts half in colour distances: a fold's shadow or a stain on a coat is mostly a darker shade of it.
  const float LightWeight = 0.5f;

  static readonly float[] Linear = Enumerable.Range(0, 256).Select(b =>
  {
    var c = b / 255f;
    return c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
  }).ToArray();

  /// <summary>Linear RGB to CIE Lab (D65), lightness weighted by LightWeight.</summary>
  static V3 Lab(V3 rgb)
  {
    var x = (0.4124f * rgb.X + 0.3576f * rgb.Y + 0.1805f * rgb.Z) / 0.95047f;
    var y = 0.2126f * rgb.X + 0.7152f * rgb.Y + 0.0722f * rgb.Z;
    var z = (0.0193f * rgb.X + 0.1192f * rgb.Y + 0.9505f * rgb.Z) / 1.08883f;
    static float F(float t) => t > 0.008856f ? MathF.Cbrt(t) : 7.787f * t + 16f / 116f;
    float fx = F(x), fy = F(y), fz = F(z);
    return new V3((116f * fy - 16f) * LightWeight, 500f * (fx - fy), 200f * (fy - fz));
  }

  /// <summary>Weighted Lab back to sRGB 0-1 (for naming a colour group's kind).</summary>
  static V3 Srgb(V3 lab)
  {
    var fy = (lab.X / LightWeight + 16f) / 116f;
    var fx = fy + lab.Y / 500f;
    var fz = fy - lab.Z / 200f;
    static float G(float t) => t * t * t > 0.008856f ? t * t * t : (t - 16f / 116f) / 7.787f;
    float x = G(fx) * 0.95047f, y = G(fy), z = G(fz) * 1.08883f;
    var r = 3.2406f * x - 1.5372f * y - 0.4986f * z;
    var g = -0.9689f * x + 1.8758f * y + 0.0415f * z;
    var b = 0.0557f * x - 0.2040f * y + 1.0570f * z;
    static float Gamma(float c) => Math.Clamp(c <= 0.0031308f ? 12.92f * c : 1.055f * MathF.Pow(Math.Max(c, 0f), 1f / 2.4f) - 0.055f, 0f, 1f);
    return new V3(Gamma(r), Gamma(g), Gamma(b));
  }

  /// <summary>The meshes' UV islands drawn into a W x H map (-1: no island). Triangles that share a corner, or corners
  /// at the same UV (a seam split only for normals), are one island; the map grows two texels into the gaps so seams
  /// get an island too. Null without UVs.</summary>
  static int[]? Islands(List<(Vector2[] Uv, int[] Tri, string Name)> sources, int w, int h)
  {
    if (sources.Count == 0)
    {
      return null;
    }
    var offset = 0;
    var map = new int[w * h];
    Array.Fill(map, -1);
    foreach (var (uv, tri, name) in sources)
    {
      if (!Draw(uv, tri, w, h, map, offset))
      {
        Plugin.Logger.LogInfo($"Auto parts: {name}'s UVs repeat across the texture (tracks, tiled plates), no islands");
        return null;
      }
      offset += uv.Length;
    }
    for (var pass = 0; pass < 2; pass++)
    {
      var grown = (int[])map.Clone();
      for (var y = 1; y < h - 1; y++)
      {
        for (var x = 1; x < w - 1; x++)
        {
          var i = y * w + x;
          if (map[i] < 0)
          {
            grown[i] = map[i - 1] >= 0 ? map[i - 1] : map[i + 1] >= 0 ? map[i + 1] : map[i - w] >= 0 ? map[i - w] : map[i + w];
          }
        }
      }
      map = grown;
    }
    return map;
  }

  /// <summary>One mesh's islands into the map, as ids from <paramref name="offset"/> on. False when the UVs aren't a
  /// layout of pieces: over a tenth of the triangles span more than half the texture (repeating UVs, as a tank's tracks;
  /// the Rogal Dorn froze the game drawing them, Dec 10), or drawing would visit over 64 million texels.</summary>
  static bool Draw(Vector2[] uv, int[] tri, int w, int h, int[] map, int offset)
  {
    var parent = Enumerable.Range(0, uv.Length).ToArray();
    int Find(int a)
    {
      while (parent[a] != a)
      {
        parent[a] = parent[parent[a]];
        a = parent[a];
      }
      return a;
    }
    void Union(int a, int b)
    {
      a = Find(a);
      b = Find(b);
      if (a != b)
      {
        parent[a] = b;
      }
    }
    for (var i = 0; i + 2 < tri.Length; i += 3)
    {
      Union(tri[i], tri[i + 1]);
      Union(tri[i], tri[i + 2]);
    }
    var byUv = new Dictionary<long, int>();
    for (var i = 0; i < uv.Length; i++)
    {
      var key = ((long)MathF.Round(uv[i].x * 16384f) << 32) ^ (uint)MathF.Round(uv[i].y * 16384f);
      if (byUv.TryGetValue(key, out var other))
      {
        Union(i, other);
      }
      else
      {
        byUv[key] = i;
      }
    }
    long work = 0;
    var big = 0;
    for (var i = 0; i + 2 < tri.Length; i += 3)
    {
      Vector2 a = uv[tri[i]], b = uv[tri[i + 1]], c = uv[tri[i + 2]];
      var span = Vector2.Max(a, Vector2.Max(b, c)) - Vector2.Min(a, Vector2.Min(b, c));
      if (span.x > 0.5f || span.y > 0.5f)
      {
        if (++big > tri.Length / 30)
        {
          return false;
        }
        continue;
      }
      var shift = new Vector2(Mathf.Floor((a.x + b.x + c.x) / 3f), Mathf.Floor((a.y + b.y + c.y) / 3f));
      a = (a - shift) * new Vector2(w, h);
      b = (b - shift) * new Vector2(w, h);
      c = (c - shift) * new Vector2(w, h);
      var area = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
      if (MathF.Abs(area) < 1e-6f)
      {
        continue;
      }
      var id = offset + Find(tri[i]);
      int x0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.x, Math.Min(b.x, c.x)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(Math.Max(a.x, Math.Max(b.x, c.x))));
      int y0 = Math.Max(0, (int)MathF.Floor(Math.Min(a.y, Math.Min(b.y, c.y)))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(Math.Max(a.y, Math.Max(b.y, c.y))));
      var sign = area > 0 ? 1f : -1f;
      work += (long)(x1 - x0 + 1) * (y1 - y0 + 1);
      if (work > 64_000_000)
      {
        return false;
      }
      for (var y = y0; y <= y1; y++)
      {
        for (var x = x0; x <= x1; x++)
        {
          float px = x + 0.5f, py = y + 0.5f;
          var e0 = ((b.x - a.x) * (py - a.y) - (b.y - a.y) * (px - a.x)) * sign;
          var e1 = ((c.x - b.x) * (py - b.y) - (c.y - b.y) * (px - b.x)) * sign;
          var e2 = ((a.x - c.x) * (py - c.y) - (a.y - c.y) * (px - c.x)) * sign;
          if (e0 >= -0.5f && e1 >= -0.5f && e2 >= -0.5f)
          {
            map[y * w + x] = id;
          }
        }
      }
    }
    return true;
  }

  /// <summary>Each texel takes the group most of the 5 x 5 texels around it in its own zone (UV island or body part)
  /// carry: specks of dirt and wear go, edges between parts stay put.</summary>
  static void Majority(int[] label, int[] zone, int w, int h, int k, int passes)
  {
    var cnt = new int[k];
    for (var pass = 0; pass < passes; pass++)
    {
      var next = (int[])label.Clone();
      for (var y = 2; y < h - 2; y++)
      {
        for (var x = 2; x < w - 2; x++)
        {
          var i = y * w + x;
          var me = label[i];
          if (me < 0 || (label[i - 1] == me && label[i + 1] == me && label[i - w] == me && label[i + w] == me
            && label[i - w - 1] == me && label[i - w + 1] == me && label[i + w - 1] == me && label[i + w + 1] == me))
          {
            continue;
          }
          Array.Clear(cnt);
          var z = zone[i];
          for (var dy = -2; dy <= 2; dy++)
          {
            for (var dx = -2; dx <= 2; dx++)
            {
              var j = i + dy * w + dx;
              var l = label[j];
              if (l >= 0 && zone[j] == z)
              {
                cnt[l]++;
              }
            }
          }
          var best = me;
          for (var l = 0; l < k; l++)
          {
            if (cnt[l] > cnt[best])
            {
              best = l;
            }
          }
          next[i] = best;
        }
      }
      Array.Copy(next, label, label.Length);
    }
  }

  /// <summary>The mesh the baker bakes (the model data's own field was empty when the Painter allocated, Dec 10).</summary>
  static Mesh? MeshOf(ArmyPainterModelBaker baker)
  {
    foreach (var get in new Func<Mesh?>[] { () => baker.Mesh, () => baker._modelData?._mesh, () => baker._modelData?.SourceMesh })
    {
      try
      {
        if (get() is { } mesh && mesh.vertexCount > 0)
        {
          return mesh;
        }
      }
      catch (Exception)
      {
      }
    }
    return null;
  }

  /// <summary>Faces: in a UV island whose main group is skin, small spots whose own colour (full size, unblurred)
  /// stands well apart from the skin are face details (eyes, brows, lips), a part of their own on the game's eyes material
  /// (Andreas, Dec 10: the Guardsmen's eyes were lacking; at the working size an eye is a few texels and the smoothing took
  /// it into the skin). Spots of 6 to about 1,500 texels (at 4096 x 2048) count: hair and hoods are bigger.</summary>
  static bool[]? FaceDetails(byte[] c, int w, int h, int f, int sw, int[]? island, Dictionary<int, int> skinMain, List<V3> gc)
  {
    if (island == null || skinMain.Count == 0)
    {
      return null;
    }
    var candidate = new bool[w * h];
    for (var y = 0; y < h; y++)
    {
      for (var x = 0; x < w; x++)
      {
        var wi = (y / f) * sw + x / f;
        if (wi >= island.Length || island[wi] < 0 || !skinMain.TryGetValue(island[wi], out var main))
        {
          continue;
        }
        var o = (y * w + x) * 4;
        var lab = Lab(new V3(Linear[c[o]], Linear[c[o + 1]], Linear[c[o + 2]]));
        candidate[y * w + x] = V3.Distance(lab, gc[main]) >= 20f;
      }
    }
    var maxSize = Math.Max(200, (int)(1500L * w * h / (4096L * 2048L)));
    var result = new bool[w * h];
    var seen = new bool[w * h];
    var queue = new List<int>();
    for (var start = 0; start < candidate.Length; start++)
    {
      if (!candidate[start] || seen[start])
      {
        continue;
      }
      queue.Clear();
      queue.Add(start);
      seen[start] = true;
      for (var q = 0; q < queue.Count; q++)
      {
        var i = queue[q];
        int x = i % w, y = i / w;
        foreach (var j in new[] { x > 0 ? i - 1 : -1, x < w - 1 ? i + 1 : -1, y > 0 ? i - w : -1, y < h - 1 ? i + w : -1 })
        {
          if (j >= 0 && candidate[j] && !seen[j])
          {
            seen[j] = true;
            queue.Add(j);
          }
        }
      }
      if (queue.Count >= 6 && queue.Count <= maxSize)
      {
        foreach (var i in queue)
        {
          result[i] = true;
        }
      }
    }
    return result;
  }

  static Texture2D? Build(KingArt.Dow.ArmyPainter.ArmyPainterModelData md, string name, Texture2D mask, Texture colour, List<(Vector2[] Uv, int[] Tri, string Name)> uvs)
  {
    var watch = System.Diagnostics.Stopwatch.StartNew();
    int w = mask.width, h = mask.height;
    var m = Read(mask, w, h, false);
    var c = Read(colour, w, h, true);
    // The work runs at 2048 texels or less on the long side; the result goes back texel for texel.
    var f = Math.Max(1, Math.Max(w, h) / 2048);
    int sw = w / f, sh = h / f, n = sw * sh;
    var island = Islands(uvs, sw, sh);
    var valid = new bool[n];
    var body = new int[n];
    var mat = new int[n];
    var rgb = new V3[n];
    for (var y = 0; y < sh; y++)
    {
      for (var x = 0; x < sw; x++)
      {
        var i = y * sw + x;
        var o = (y * f * w + x * f) * 4;
        valid[i] = m[o + 3] >= 128;
        body[i] = (m[o] * 31 + 127) / 255;
        mat[i] = (m[o + 1] * 31 + 127) / 255;
        var sum = V3.Zero;
        for (var dy = 0; dy < f; dy++)
        {
          for (var dx = 0; dx < f; dx++)
          {
            var p = ((y * f + dy) * w + x * f + dx) * 4;
            sum += new V3(Linear[c[p]], Linear[c[p + 1]], Linear[c[p + 2]]);
          }
        }
        rgb[i] = sum / (f * f);
      }
    }
    // A mask that covers nothing (the Guard's Rogal Dorn, Dec 11: "only 0 covered texels sampled"): the texels the
    // mesh's UV islands cover count instead, and become covered in the mask this makes.
    if (island != null && valid.Count(v => v) < n / 200)
    {
      var covered = 0;
      for (var i = 0; i < n; i++)
      {
        if (island[i] >= 0)
        {
          valid[i] = true;
          covered++;
        }
      }
      Plugin.Logger.LogInfo($"Auto parts: {name}: the mask covers nothing, {covered} texels covered by the mesh's UV islands used instead");
    }
    // A mask with one body part (The Lion's: all 0): body parts from the unit's bones, one per UV island (its texels'
    // majority), so pauldrons, arms, cape and legs become parts of their own.
    var bodyNote = "";
    var counts0 = new int[32];
    var validCount = 0;
    for (var i = 0; i < n; i++)
    {
      if (valid[i])
      {
        counts0[body[i]]++;
        validCount++;
      }
    }
    if (validCount > 0 && counts0.Max() >= 0.98 * validCount)
    {
      var report = new List<string>();
      var regions = BoneRegions(name, sw, sh, report, island);
      if (regions == null)
      {
        WantBones.Add(name);
        bodyNote = ", body parts from bones once the unit is on show" + (report.Count > 0 ? $" ({string.Join("; ", report)})" : "");
      }
      else
      {
        WantBones.Remove(name);
        // Each texel its own bone label (an island vote mixed pieces: islands that touch in the layout share border
        // vertices and became one, so The Lion's chest was labelled head, Dec 11), spread four texels into the gaps.
        for (var pass = 0; pass < 4; pass++)
        {
          var grown = (int[])regions.Clone();
          for (var y = 1; y < sh - 1; y++)
          {
            for (var x = 1; x < sw - 1; x++)
            {
              var i = y * sw + x;
              if (regions[i] < 0)
              {
                grown[i] = regions[i - 1] >= 0 ? regions[i - 1] : regions[i + 1] >= 0 ? regions[i + 1] : regions[i - sw] >= 0 ? regions[i - sw] : regions[i + sw];
              }
            }
          }
          regions = grown;
        }
        var usedBodies = new HashSet<int>();
        for (var i = 0; i < n; i++)
        {
          if (!valid[i])
          {
            continue;
          }
          if (regions[i] >= 0)
          {
            body[i] = regions[i];
          }
          usedBodies.Add(body[i]);
        }
        bodyNote = $", body parts from bones: {usedBodies.Count} ({string.Join("; ", report)})";
      }
    }

    // Zones a texel's neighbours must share to count: its UV island, else (no UVs, or a part of the texture no mesh on
    // show uses, like a sword's) its body part.
    var zone = new int[n];
    for (var i = 0; i < n; i++)
    {
      zone[i] = island != null && island[i] >= 0 ? island[i] : -1 - body[i];
    }

    // Colour in Lab, lightly blurred inside each zone (3 x 3, twice) so texel noise doesn't split a surface.
    var lab = new V3[n];
    for (var i = 0; i < n; i++)
    {
      lab[i] = Lab(rgb[i]);
    }
    for (var pass = 0; pass < 2; pass++)
    {
      var next = (V3[])lab.Clone();
      for (var y = 1; y < sh - 1; y++)
      {
        for (var x = 1; x < sw - 1; x++)
        {
          var i = y * sw + x;
          if (!valid[i])
          {
            continue;
          }
          var sum = V3.Zero;
          var cnt = 0;
          for (var dy = -1; dy <= 1; dy++)
          {
            for (var dx = -1; dx <= 1; dx++)
            {
              var j = i + dy * sw + dx;
              if (valid[j] && zone[j] == zone[i])
              {
                sum += lab[j];
                cnt++;
              }
            }
          }
          next[i] = sum / cnt;
        }
      }
      lab = next;
    }

    // k-means (k-means++ start) on a sample of the texels.
    const int k = 14;
    var rnd = new System.Random(7);
    var sample = new List<V3>();
    for (var tries = 0; tries < 600_000 && sample.Count < 120_000; tries++)
    {
      var i = rnd.Next(n);
      if (valid[i])
      {
        sample.Add(lab[i]);
      }
    }
    if (sample.Count < k * 10)
    {
      Plugin.Logger.LogInfo($"Auto parts: {name}: only {sample.Count} covered texels sampled, left as it is");
      return null;
    }
    var centres = new List<V3> { sample[rnd.Next(sample.Count)] };
    var near = sample.Select(s => V3.DistanceSquared(s, centres[0])).ToArray();
    while (centres.Count < k)
    {
      var total = near.Sum(d => (double)d);
      var pick = rnd.NextDouble() * total;
      var at = 0;
      for (; at < near.Length - 1 && (pick -= near[at]) > 0; at++)
      {
      }
      centres.Add(sample[at]);
      for (var s = 0; s < near.Length; s++)
      {
        near[s] = Math.Min(near[s], V3.DistanceSquared(sample[s], sample[at]));
      }
    }
    int Nearest(V3 col, IReadOnlyList<V3> cs)
    {
      var best = 0;
      var bd = float.MaxValue;
      for (var j = 0; j < cs.Count; j++)
      {
        var d = V3.DistanceSquared(col, cs[j]);
        if (d < bd)
        {
          bd = d;
          best = j;
        }
      }
      return best;
    }
    var counts = new int[k];
    for (var iter = 0; iter < 12; iter++)
    {
      var sum = new V3[k];
      Array.Clear(counts);
      foreach (var s in sample)
      {
        var j = Nearest(s, centres);
        sum[j] += s;
        counts[j]++;
      }
      for (var j = 0; j < k; j++)
      {
        centres[j] = counts[j] > 0 ? sum[j] / counts[j] : sample[rnd.Next(sample.Count)];
      }
    }
    // Groups closer than 4 are one colour: merged. (8 merged the Guard's khaki coat, trousers and flak armour into one
    // group; shades of one surface fold per UV island below.)
    var into = Enumerable.Range(0, k).ToArray();
    int Root(int a) => into[a] == a ? a : into[a] = Root(into[a]);
    for (var a = 0; a < k; a++)
    {
      for (var b = a + 1; b < k; b++)
      {
        if (V3.Distance(centres[a], centres[b]) < 4f)
        {
          into[Root(a)] = Root(b);
        }
      }
    }
    var roots = Enumerable.Range(0, k).Where(j => Root(j) == j && counts.Where((_, i) => Root(i) == j).Sum() > 0).ToList();
    var groups = roots.Select(r =>
    {
      var members = Enumerable.Range(0, k).Where(j => Root(j) == r).ToList();
      var weight = members.Sum(j => counts[j]);
      return (Centre: members.Aggregate(V3.Zero, (acc, j) => acc + centres[j] * counts[j]) / Math.Max(1, weight), Count: weight);
    }).OrderByDescending(g => g.Count).ToList();
    var gc = groups.Select(g => g.Centre).ToList();
    var kk = gc.Count;

    // Every valid texel: its colour group.
    var label = new int[n];
    for (var i = 0; i < n; i++)
    {
      label[i] = valid[i] ? Nearest(lab[i], gc) : -1;
    }
    Majority(label, zone, sw, sh, kk, 3);

    // In each UV island a group covering less than 12 % of it (or of a big island, less than 0.25 % of the texture),
    // or a shade of a bigger one there, is dirt, wear or shading on the island's surface: it takes the island's nearest
    // kept group.
    var dropped = 0;
    if (island != null)
    {
      var hist = new Dictionary<int, int[]>();
      var sums = new Dictionary<int, V3[]>();
      for (var i = 0; i < n; i++)
      {
        if (label[i] >= 0 && island[i] >= 0)
        {
          if (!hist.TryGetValue(island[i], out var hh))
          {
            hist[island[i]] = hh = new int[kk];
            sums[island[i]] = new V3[kk];
          }
          hh[label[i]]++;
          sums[island[i]][label[i]] += lab[i];
        }
      }
      var remap = new Dictionary<int, int[]>();
      foreach (var (id, hh) in hist)
      {
        var total = hh.Sum();
        var need = Math.Min(0.12 * total, n / 400.0);
        // Groups close in colour (under 12) in one island are shades of one surface (a robe in light and shadow): of
        // them the island keeps the one nearest their mean colour there, so a robe piece stays robe green and an
        // armour piece armour green even where shadows reach the other's shade (the Lion, Dec 10).
        var ss = sums[id];
        var families = new List<List<int>>();
        foreach (var l in Enumerable.Range(0, kk).Where(l => hh[l] > 0 && hh[l] >= need).OrderByDescending(l => hh[l]))
        {
          var family = families.FirstOrDefault(f => V3.Distance(gc[f[0]], gc[l]) < 12f);
          if (family != null)
          {
            family.Add(l);
          }
          else
          {
            families.Add(new List<int> { l });
          }
        }
        var kept = families.Select(f =>
        {
          var mean = f.Aggregate(V3.Zero, (acc, q) => acc + ss[q]) / f.Sum(q => hh[q]);
          return f.OrderBy(q => V3.DistanceSquared(gc[q], mean)).First();
        }).ToList();
        if (kept.Count == 0)
        {
          kept.Add(Enumerable.Range(0, kk).OrderByDescending(l => hh[l]).First());
        }
        var map = new int[kk];
        for (var l = 0; l < kk; l++)
        {
          map[l] = kept.Contains(l) ? l : kept.OrderBy(q => V3.DistanceSquared(gc[q], gc[l])).First();
        }
        remap[id] = map;
      }
      // Only small patches fold: a patch (one group, connected, in one island) of a fortieth of a percent of the texture
      // or more stays its own, so a hair streak on a head piece doesn't become face (Andreas, Dec 11: Commander Cassius's
      // grey front hair "is connected" to the face).
      var keepSize = Math.Max(64, n / 4000);
      var seen = new bool[n];
      var patch = new List<int>();
      for (var start = 0; start < n; start++)
      {
        if (seen[start] || label[start] < 0 || island[start] < 0)
        {
          continue;
        }
        var l0 = label[start];
        var isl = island[start];
        var to = remap[isl][l0];
        patch.Clear();
        patch.Add(start);
        seen[start] = true;
        for (var q = 0; q < patch.Count; q++)
        {
          var i = patch[q];
          int x = i % sw, y = i / sw;
          foreach (var j in new[] { x > 0 ? i - 1 : -1, x < sw - 1 ? i + 1 : -1, y > 0 ? i - sw : -1, y < sh - 1 ? i + sw : -1 })
          {
            if (j >= 0 && !seen[j] && label[j] == l0 && island[j] == isl)
            {
              seen[j] = true;
              patch.Add(j);
            }
          }
        }
        // Shades of one colour (under 12 apart) fold whatever their size: lit and shaded skin are one face.
        if (to != l0 && (patch.Count < keepSize || V3.Distance(gc[l0], gc[to]) < 12f))
        {
          foreach (var i in patch)
          {
            label[i] = to;
          }
          dropped += patch.Count;
        }
      }
    }

    // Islands whose main group is skin, for face details at full size below.
    var skinMain = new Dictionary<int, int>();
    if (island != null)
    {
      var perIsland = new Dictionary<int, int[]>();
      for (var i = 0; i < n; i++)
      {
        if (label[i] >= 0 && island[i] >= 0)
        {
          if (!perIsland.TryGetValue(island[i], out var hh))
          {
            perIsland[island[i]] = hh = new int[kk];
          }
          hh[label[i]]++;
        }
      }
      foreach (var (id, hh) in perIsland)
      {
        var main = Array.IndexOf(hh, hh.Max());
        if (Kind(Srgb(gc[main])) == "skin")
        {
          skinMain[id] = main;
        }
      }
    }

    // Each group a material type: its kind's first type not taken yet, else a free misc type, else any free one, so
    // groups never share a part.
    // 27 (eyes) is the face details' own.
    var used = new HashSet<int> { 27 };
    var groupMat = new int[kk];
    var kinds = new string[kk];
    for (var j = 0; j < kk; j++)
    {
      kinds[j] = Kind(Srgb(gc[j]));
      var pick = Materials[kinds[j]].Concat(Materials["misc"]).Concat(Enumerable.Range(1, 31)).FirstOrDefault(t => !used.Contains(t));
      if (pick == 0)
      {
        pick = Materials[kinds[j]][0];
      }
      used.Add(pick);
      groupMat[j] = pick;
    }
    var ids = new int[n];
    for (var i = 0; i < n; i++)
    {
      ids[i] = label[i] < 0 ? -1 : body[i] * 32 + (mat[i] != 0 ? mat[i] : groupMat[label[i]]);
    }
    var merged = MaskClean.MergeSmallRuns(ids, sw, sh, Math.Max(48, n / 8000), false);
    var details = FaceDetails(c, w, h, f, sw, island, skinMain, gc);

    var outBytes = new byte[w * h * 4];
    for (var y = 0; y < h; y++)
    {
      for (var x = 0; x < w; x++)
      {
        var o = (y * w + x) * 4;
        var sx = Math.Min(sw - 1, x / f);
        var sy = Math.Min(sh - 1, y / f);
        var id = ids[sy * sw + sx];
        if (id < 0)
        {
          outBytes[o] = m[o];
          outBytes[o + 1] = m[o + 1];
          outBytes[o + 2] = m[o + 2];
          outBytes[o + 3] = m[o + 3];
          continue;
        }
        if (details != null && details[y * w + x])
        {
          id = id / 32 * 32 + 27;
        }
        outBytes[o] = (byte)((id / 32 * 255 + 15) / 31);
        outBytes[o + 1] = (byte)((id % 32 * 255 + 15) / 31);
        outBytes[o + 2] = m[o + 2];
        outBytes[o + 3] = 255;
      }
    }
    var lookup = new int[32];
    for (var o = 0; o + 3 < outBytes.Length; o += 4)
    {
      if (outBytes[o + 3] >= 128)
      {
        lookup[(outBytes[o + 1] * 31 + 127) / 255] |= 1 << ((outBytes[o] * 31 + 127) / 255);
      }
    }
    Lookups[name] = lookup;
    var made = new Texture2D(w, h, TextureFormat.RGBA32, false, true)
    {
      name = mask.name + "_parts",
      filterMode = FilterMode.Point,
      wrapMode = mask.wrapMode,
      hideFlags = HideFlags.DontUnloadUnusedAsset,
    };
    made.LoadRawTextureData((Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<byte>)outBytes);
    made.Apply(false, false);
    var islands = island == null ? "no UV islands" : $"{island.Where(v => v >= 0).Distinct().Count()} UV islands of {string.Join(", ", uvs.Select(u => u.Name))}";
    var line = $"{name} {w}x{h} (worked at {sw}x{sh}, {islands}): {kk} colour groups of {k} ({string.Join(", ", Enumerable.Range(0, kk).Select(j => { var s = Srgb(gc[j]); return $"#{(int)(s.X * 255):X2}{(int)(s.Y * 255):X2}{(int)(s.Z * 255):X2} {kinds[j]}={groupMat[j]}"; }))}), {dropped} texels of minor groups in islands, {details?.Count(d => d) ?? 0} face detail texels{bodyNote}, {merged} small runs merged, {watch.ElapsedMilliseconds} ms, model data {md.GetInstanceID()}";
    Report.Add(line);
    Plugin.Logger.LogInfo("Auto parts: " + line);
    return made;
  }
}
