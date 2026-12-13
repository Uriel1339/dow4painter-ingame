using System.Globalization;
using System.Text;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Dev export of the unit on show (Andreas, Dec 10: The Lion for DblArchangel, who offered to author its paint parts):
  /// each drawn mesh in its current pose as OBJ (positions, normals, UV channel 0, one group per renderer and submesh;
  /// x mirrored and winding reversed for right-handed tools), an MTL, and the model's own maps as PNG at full size:
  /// base colour, normal and mask maps from the Painter's source material, and the part mask (region ids, the APid map).
  /// For mod work only; the files are the game's assets.
  /// </summary>
  internal static class Export
  {
    internal static string Run(string folder)
    {
      var model = Model;
      if (model == null)
      {
        return "Open the Painter first";
      }
      Directory.CreateDirectory(folder);
      var name = (Scene?._archetype?.Identifier ?? model.name).Replace("(Clone)", "");
      var obj = new StringBuilder();
      var mtl = new StringBuilder();
      obj.AppendLine($"# {name} exported by DoW4 Painter (dev), {DateTime.Now:yyyy-MM-dd}");
      obj.AppendLine($"mtllib {name}.mtl");
      var ci = CultureInfo.InvariantCulture;
      int offset = 1, meshes = 0, tris = 0;
      var materials = new HashSet<string>();
      var lines = new List<string>();
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null)
        {
          continue;
        }
        var mesh = new Mesh();
        smr.BakeMesh(mesh, true);
        var v = mesh.vertices;
        var n = mesh.normals;
        var uv = mesh.uv;
        if (v == null || v.Length == 0)
        {
          UnityEngine.Object.Destroy(mesh);
          continue;
        }
        var t = smr.transform;
        obj.AppendLine($"o {smr.name}");
        for (var i = 0; i < v.Length; i++)
        {
          var w = t.TransformPoint(v[i]) - model.position;
          obj.Append("v ").Append((-w.x).ToString("0.######", ci)).Append(' ').Append(w.y.ToString("0.######", ci)).Append(' ').Append(w.z.ToString("0.######", ci)).Append('\n');
        }
        var hasN = n != null && n.Length == v.Length;
        var hasUv = uv != null && uv.Length == v.Length;
        if (hasUv)
        {
          for (var i = 0; i < uv!.Length; i++)
          {
            obj.Append("vt ").Append(uv[i].x.ToString("0.######", ci)).Append(' ').Append(uv[i].y.ToString("0.######", ci)).Append('\n');
          }
        }
        if (hasN)
        {
          for (var i = 0; i < n!.Length; i++)
          {
            var d = t.TransformDirection(n[i]);
            obj.Append("vn ").Append((-d.x).ToString("0.####", ci)).Append(' ').Append(d.y.ToString("0.####", ci)).Append(' ').Append(d.z.ToString("0.####", ci)).Append('\n');
          }
        }
        var mats = smr.sharedMaterials;
        for (var s = 0; s < mesh.subMeshCount; s++)
        {
          if (mesh.GetSubMesh(s).topology != MeshTopology.Triangles)
          {
            continue;
          }
          var mat = mats != null && s < mats.Length && mats[s] != null ? Safe(mats[s].name) : "default";
          if (materials.Add(mat))
          {
            mtl.AppendLine($"newmtl {mat}");
            mtl.AppendLine($"map_Kd {name}_BaseColor.png");
            mtl.AppendLine($"norm {name}_Normal.png");
            mtl.AppendLine($"map_Bump {name}_Normal.png");
            mtl.AppendLine();
          }
          obj.AppendLine($"g {smr.name}_{s}");
          obj.AppendLine($"usemtl {mat}");
          var tr = mesh.GetTriangles(s);
          for (var i = 0; i + 2 < tr.Length; i += 3)
          {
            // Reversed winding for the mirrored x.
            int a = tr[i] + offset, b = tr[i + 2] + offset, d = tr[i + 1] + offset;
            obj.Append("f ").Append(F(a, hasUv, hasN)).Append(' ').Append(F(b, hasUv, hasN)).Append(' ').Append(F(d, hasUv, hasN)).Append('\n');
            tris++;
          }
        }
        offset += v.Length;
        meshes++;
        UnityEngine.Object.Destroy(mesh);
      }
      File.WriteAllText(Path.Combine(folder, name + ".obj"), obj.ToString());
      File.WriteAllText(Path.Combine(folder, name + ".mtl"), mtl.ToString());
      lines.Add($"{name}.obj: {meshes} meshes, {tris} triangles, {offset - 1} vertices");

      // The model's own maps, from the Painter baker of the unit on show.
      var bakers = Scene?._bakers;
      for (var i = 0; bakers != null && i < bakers.Count; i++)
      {
        var md = bakers[i]?._modelData;
        if (md == null)
        {
          continue;
        }
        var suffix = bakers.Count > 1 ? "_" + i : "";
        var source = md._material;
        lines.Add(Png(source?.GetTexture("_BaseColorMap"), Path.Combine(folder, $"{name}{suffix}_BaseColor.png"), true));
        lines.Add(Png(source?.GetTexture("_NormalMap"), Path.Combine(folder, $"{name}{suffix}_Normal.png"), false));
        lines.Add(Png(source?.GetTexture("_MaskMap"), Path.Combine(folder, $"{name}{suffix}_Mask.png"), false));
        lines.Add(Png(md._regionMaskTexture, Path.Combine(folder, $"{name}{suffix}_PartMask.png"), false, true));
      }
      File.WriteAllText(Path.Combine(folder, "README.txt"),
        $"{name} from Warhammer 40,000: Dawn of War IV, exported from the game's Army Painter for DoW4 Painter mod work.\r\n"
        + "The model and textures are the game's (Games Workshop / King Art) assets: for private mod work only, don't share them on.\r\n\r\n"
        + $"{name}.obj / .mtl: the mesh in its Painter pose, with normals and UVs (units: metres, y up).\r\n"
        + "_BaseColor.png: colour (sRGB). _Normal.png: normal map as the game stores it (DXT5nm style, check the channels).\r\n"
        + "_Mask.png: the game's mask map (R metallic, G occlusion, B detail, A smoothness).\r\n"
        + "_PartMask.png: the Painter's parts: R and G are a part's two indices (body part, material) in steps of 255/31, A is coverage.\r\n");
      return string.Join("\n", lines) + "\n-> " + folder;
    }

    static string F(int i, bool uv, bool n) => uv && n ? $"{i}/{i}/{i}" : uv ? $"{i}/{i}" : n ? $"{i}//{i}" : i.ToString(CultureInfo.InvariantCulture);

    static string Safe(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray());

    /// <summary>A texture as a PNG at its own size (through a render target, as game textures aren't readable).</summary>
    static string Png(Texture? tex, string file, bool srgb, bool point = false)
    {
      if (tex == null)
      {
        return Path.GetFileName(file) + ": none";
      }
      int w = tex.width, h = tex.height;
      var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
      var before = RenderTexture.active;
      var filter = tex.filterMode;
      try
      {
        if (point)
        {
          tex.filterMode = FilterMode.Point;
        }
        Graphics.Blit(tex, rt);
        RenderTexture.active = rt;
        var read = new Texture2D(w, h, TextureFormat.RGBA32, false, !srgb);
        read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
        read.Apply(false);
        File.WriteAllBytes(file, ImageConversion.EncodeToPNG(read).ToArray());
        UnityEngine.Object.Destroy(read);
      }
      finally
      {
        tex.filterMode = filter;
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(rt);
      }
      return $"{Path.GetFileName(file)}: {w}x{h}";
    }
  }
}
