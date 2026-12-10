using Assets.Code.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter.Messages;
using HarmonyLib;
using Il2CppInterop.Runtime;
using KingArt.Dow.ArmyPainter;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Select all (FentaRino on dow4painter.com/mod, Dec 9: "Add a select all button combination (Shift + A) so we can
  /// select all to reach the spare pixels on many models"): every body part of the unit on show, as if clicked one by one
  /// with Shift. The parts come from the model's region mask (ArmyPainterModelData.RegionMaskTexture: R and G are the
  /// part's two indices 0-31 in steps of 255/31, A is coverage), so tiny parts nobody can click are included. The
  /// selection goes the way of a click: the scene manager's selection and outline, then the Advanced module's
  /// OnPartsSelected (the only listener of BodyPartsSelectedMessage).
  /// </summary>
  [HarmonyPatch]
  internal static class Parts
  {
    // Parts per model data, read once per game.
    static readonly Dictionary<string, List<Vector2Int>> Cache = new();

    // The colour of the game's own selection outline, seen on the last click (a gold fallback until then).
    static Color _selectColor = new(1f, 0.78f, 0.3f, 1f);

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.SelectBodyPart))]
    static void Clicked(Color color) => _selectColor = color;

    // The unit whose parts were all selected last (Shift+A again clears the selection).
    static Transform? _allOn;

    internal static string SelectAll()
    {
      var scene = Scene;
      var painter = Painter;
      if (scene == null || painter == null || Model == null)
      {
        return "Open the Painter first.";
      }
      if (_allOn != null && _allOn == Model)
      {
        _allOn = null;
        var none = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
        scene.SetSelectedBodyParts(none);
        scene.ClearHighlight();
        scene.ClearAllOutlines();
        painter.AdvancedModule?.OnPartsSelected(new BodyPartsSelectedMessage(painter, none, false));
        return "Selection cleared";
      }
      var keys = new HashSet<Vector2Int>();
      foreach (var md in ModelDatas())
      {
        foreach (var k in Of(md))
        {
          keys.Add(k);
        }
      }
      if (keys.Count == 0)
      {
        return "No parts found on this unit.";
      }
      var list = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
      foreach (var k in keys)
      {
        list.Add(k);
      }
      scene.SetSelectedBodyParts(list);
      scene.HighlightBodyParts(list, _selectColor, false);
      painter.AdvancedModule?.OnPartsSelected(new BodyPartsSelectedMessage(painter, list, false));
      _allOn = Model;
      return $"Selected all {keys.Count} parts (Shift+A again clears it)";
    }

    /// <summary>The LOD0 model data of the unit on show: the Painter's bakers whose mesh a renderer of the model uses.</summary>
    static IEnumerable<ArmyPainterModelData> ModelDatas()
    {
      var meshes = new HashSet<string>();
      foreach (var c in Model!.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true))
      {
        var r = c.Cast<Renderer>();
        var mesh = r.TryCast<SkinnedMeshRenderer>()?.sharedMesh ?? r.GetComponent<MeshFilter>()?.sharedMesh;
        if (mesh != null)
        {
          meshes.Add(mesh.name.Replace(" Instance", ""));
        }
      }
      var list = Scene?._bakers;
      var found = new List<ArmyPainterModelData>();
      var lod0 = new List<ArmyPainterModelData>();
      var all = new List<ArmyPainterModelData>();
      for (var i = 0; list != null && i < list.Count; i++)
      {
        var md = list[i]?._modelData;
        if (md == null || md.WasCollected)
        {
          continue;
        }
        all.Add(md);
        // Mod models name their data their own way (God Machines' Titan: forge_apdata, forge_apdata_1 ..., Dec 10).
        if (md.name?.EndsWith("_LOD0") == true)
        {
          lod0.Add(md);
        }
        if (md.SourceMesh is { } m && meshes.Contains(m.name))
        {
          found.Add(md);
        }
      }
      // Meshes named differently from their model data: the LOD0 bakers of the unit's archetype, else every baker of
      // the Painter's unit on show.
      if (found.Count == 0)
      {
        var archetype = Scene?._archetype?.Identifier ?? "";
        found.AddRange(lod0.Where(md => archetype != "" && md.name.StartsWith(archetype + "_")));
      }
      if (found.Count == 0)
      {
        found.AddRange(all);
      }
      return found.Distinct().ToList();
    }

    // Region masks as read (RGBA32 bytes and width, height), for PartAt.
    static readonly Dictionary<string, (byte[] Raw, int W, int H)> Masks = new();

    /// <summary>The body part bits and material type bits of every part the unit's LOD0 model has.</summary>
    internal static (int Bodies, int Materials) PresentBits()
    {
      int bodies = 0, materials = 0;
      foreach (var md in ModelDatas())
      {
        foreach (var k in Of(md))
        {
          bodies |= 1 << k.x;
          materials |= 1 << k.y;
        }
      }
      return (bodies, materials);
    }

    /// <summary>For the dev bridge: how clean each part mask of the unit on show is (ids, single-texel specks, texels of
    /// no part), to compare mod models with the game's.</summary>
    internal static string DescribeMasks()
    {
      var lines = new List<string>();
      foreach (var md in ModelDatas())
      {
        Of(md);
        if (!Masks.TryGetValue(md.name, out var m))
        {
          lines.Add($"{md.name}: no mask");
          continue;
        }
        int Id(int x, int y)
        {
          var o = (y * m.W + x) * 4;
          return m.Raw[o + 3] < 128 ? -1 : ((m.Raw[o] * 31 + 127) / 255) * 32 + (m.Raw[o + 1] * 31 + 127) / 255;
        }
        long covered = 0, specks = 0, changes = 0, none = 0;
        var ids = new HashSet<int>();
        for (var y = 1; y < m.H - 1; y++)
        {
          for (var x = 1; x < m.W - 1; x++)
          {
            var c = Id(x, y);
            if (c < 0)
            {
              continue;
            }
            covered++;
            ids.Add(c);
            if (c == 0)
            {
              none++;
            }
            var r = Id(x + 1, y);
            if (r >= 0 && r != c)
            {
              changes++;
            }
            if (c != Id(x - 1, y) && c != r && c != Id(x, y - 1) && c != Id(x, y + 1))
            {
              specks++;
            }
          }
        }
        var tex = md.RegionMaskTexture;
        lines.Add($"{md.name}: {m.W}x{m.H} {tex?.graphicsFormat} {tex?.filterMode}, covered {100.0 * covered / Math.Max(1, (long)m.W * m.H):0.0}%, {ids.Count} ids, "
          + $"id changes per 1000 texels {1000.0 * changes / Math.Max(1, covered):0.0}, single-texel specks {specks}, part 0/0 {100.0 * none / Math.Max(1, covered):0.0}%");
      }
      return lines.Count == 0 ? "no part masks" : string.Join("\n", lines);
    }

    /// <summary>The part (the region mask's two indices) at a UV of the unit's LOD0 model.</summary>
    internal static Vector2Int? PartAt(Vector2 uv)
    {
      foreach (var md in ModelDatas())
      {
        Of(md);
        if (Masks.TryGetValue(md.name, out var m))
        {
          var x = Mathf.Clamp((int)((uv.x - Mathf.Floor(uv.x)) * m.W), 0, m.W - 1);
          var y = Mathf.Clamp((int)((uv.y - Mathf.Floor(uv.y)) * m.H), 0, m.H - 1);
          var o = (y * m.W + x) * 4;
          if (o + 3 < m.Raw.Length && m.Raw[o + 3] >= 128)
          {
            return new Vector2Int((m.Raw[o] * 31 + 127) / 255, (m.Raw[o + 1] * 31 + 127) / 255);
          }
        }
      }
      return null;
    }

    static List<Vector2Int> Of(ArmyPainterModelData md)
    {
      var key = md.name;
      if (Cache.TryGetValue(key, out var parts))
      {
        return parts;
      }
      parts = new List<Vector2Int>();
      var tex = md.RegionMaskTexture;
      if (tex == null)
      {
        return parts;
      }
      // The mask may not be readable: through a render target of its own size (linear, the indices are data).
      var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
      var before = RenderTexture.active;
      try
      {
        Graphics.Blit(tex, rt);
        RenderTexture.active = rt;
        var read = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false, true);
        read.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0, false);
        read.Apply(false);
        var raw = read.GetRawTextureData();
        var copy = new byte[raw.Length];
        for (var i = 0; i < copy.Length; i++)
        {
          copy[i] = raw[i];
        }
        Masks[key] = (copy, tex.width, tex.height);
        var seen = new bool[32 * 32];
        for (var o = 0; o + 3 < raw.Length; o += 4)
        {
          if (raw[o + 3] < 128)
          {
            continue;
          }
          var x = (raw[o] * 31 + 127) / 255;
          var y = (raw[o + 1] * 31 + 127) / 255;
          seen[x * 32 + y] = true;
        }
        UnityEngine.Object.Destroy(read);
        for (var i = 0; i < seen.Length; i++)
        {
          if (seen[i])
          {
            parts.Add(new Vector2Int(i / 32, i % 32));
          }
        }
      }
      finally
      {
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(rt);
      }
      Cache[key] = parts;
      Plugin.Logger.LogInfo($"Select all: {parts.Count} parts in {key} ({tex.width}x{tex.height})");
      return parts;
    }
  }
}
