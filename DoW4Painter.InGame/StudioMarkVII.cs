using Assets.Code.ArmyPainter;
using HarmonyLib;
using Il2CppInterop.Runtime;
using KingArt.Dow.ArmyPainter;
using UnityEngine;
using Object = UnityEngine.Object;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Rem-Forge Mark VII's helmets in the Painter's part picking (Andreas, Dec 13: "you also can't select the mk7 helmet
  /// directly, only the normal one"). The game picks parts from its own render of the body, where Rem-Forge has folded the
  /// head away; the helmet is a mesh of that mod's own ("RemForge_MkVII"), baked by its own baker with a part mask of its
  /// own (model data "RemForge_MarkVII_&lt;body&gt;": red = the helmet's body part, green = the material type, the game's
  /// encoding). A click whose nearest surface is that helmet selects the part under it in the Painter, the way a click
  /// on the game's helmet does; Rem-Forge paints its helmet from the scheme by part, so a style on that part colours it.
  /// Only Rem-Forge's objects are read, never changed.
  /// </summary>
  [HarmonyPatch]
  internal static class MarkVII
  {
    internal static string Last = "";

    [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.SelectBodyPart))]
    static bool Click(Vector2 mousePosition, bool addToSelection, ref Il2CppSystem.Threading.Tasks.Task __result, bool __runOriginal)
    {
      // An Armoury piece in front took the click already (ArmouryPieces.Click runs first).
      if (!__runOriginal)
      {
        return false;
      }
      Vector2Int? part;
      try
      {
        part = PartAt(mousePosition);
      }
      catch (Exception e)
      {
        Last = "helmet pick failed: " + e.Message;
        return true;
      }
      if (part is not { } p)
      {
        return true;
      }
      Parts.SelectOne(p, addToSelection || Parts.ClickAdds);
      StudioPanel.Say("Mark VII helmet: " + Parts.PartName(p));
      var done = new Il2CppSystem.Threading.Tasks.TaskCompletionSource<bool>();
      done.SetResult(true);
      __result = done.Task;
      return false;
    }

    /// <summary>The helmet part under a screen point when Rem-Forge's Mark VII helmet is the nearest surface there.</summary>
    internal static Vector2Int? PartAt(Vector2 screen)
    {
      var cam = Cam;
      var model = Model;
      if (cam == null || model == null)
      {
        return null;
      }
      var ray = cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0));
      var o = new V3(ray.origin.x, ray.origin.y, ray.origin.z);
      var d = V3.Normalize(new V3(ray.direction.x, ray.direction.y, ray.direction.z));
      if (HelmetHit(model, o, d) is not { } hit)
      {
        return null;
      }
      var body = DecalPlace.BodyDistance(o, d);
      if (body < hit.T)
      {
        Last = $"helmet behind the body ({hit.T:0.000} m > {body:0.000} m)";
        return null;
      }
      return PartOnMask(hit.Uv);
    }

    /// <summary>The nearest point on a Mark VII helmet mesh along the ray: distance and UV.</summary>
    static (float T, Vector2 Uv)? HelmetHit(Transform model, V3 o, V3 d)
    {
      (float T, Vector2 Uv)? best = null;
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<MeshRenderer>(), false))
      {
        var r = c.Cast<MeshRenderer>();
        // The helmet only: in Rem-Forge's snapshot fallback the body is a MeshRenderer too ("RemForge_MkVII_<mesh>").
        if (!r.enabled || !r.gameObject.activeInHierarchy || r.name != "RemForge_MkVII")
        {
          continue;
        }
        var mesh = r.GetComponent(Il2CppType.Of<MeshFilter>())?.Cast<MeshFilter>()?.sharedMesh;
        if (mesh == null || !mesh.isReadable)
        {
          continue;
        }
        var m = r.localToWorldMatrix;
        var src = mesh.vertices;
        var verts = new V3[src.Length];
        for (var i = 0; i < src.Length; i++)
        {
          var w = m.MultiplyPoint3x4(src[i]);
          verts[i] = new V3(w.x, w.y, w.z);
        }
        var tris = mesh.triangles;
        var uvs = mesh.uv;
        for (var i = 0; i + 2 < tris.Length; i += 3)
        {
          if (DecalPlace.RayTriangle(o, d, verts[tris[i]], verts[tris[i + 1]], verts[tris[i + 2]], out var t, out var u, out var v)
            && (best == null || t < best.Value.T) && uvs != null && uvs.Length == verts.Length)
          {
            best = (t, uvs[tris[i]] * (1 - u - v) + uvs[tris[i + 1]] * u + uvs[tris[i + 2]] * v);
          }
        }
      }
      return best;
    }

    // Rem-Forge's helmet masks as read once (by texture): RGBA bytes and size.
    static readonly Dictionary<IntPtr, (byte[] Raw, int W, int H)> Masks = new();

    /// <summary>The part at a helmet UV: from the helmet model data whose body part the unit on show has (one per body
    /// layout; they share the helmet's material layout).</summary>
    static Vector2Int? PartOnMask(Vector2 uv)
    {
      var onModel = Parts.OnModelParts();
      Vector2Int? first = null;
      foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<ArmyPainterModelData>()))
      {
        var md = o.Cast<ArmyPainterModelData>();
        var tex = md.name != null && md.name.StartsWith("RemForge_MarkVII_") ? md.RegionMaskTexture : null;
        if (tex == null)
        {
          continue;
        }
        var (raw, w, h) = Read(tex);
        var x = Mathf.Clamp((int)((uv.x - Mathf.Floor(uv.x)) * w), 0, w - 1);
        var y = Mathf.Clamp((int)((uv.y - Mathf.Floor(uv.y)) * h), 0, h - 1);
        var i = (y * w + x) * 4;
        if (i + 3 >= raw.Length || raw[i + 3] < 128)
        {
          continue;
        }
        var part = new Vector2Int((raw[i] * 31 + 127) / 255, (raw[i + 1] * 31 + 127) / 255);
        if (onModel.Contains(part))
        {
          Last = $"{md.name}: part {part}";
          return part;
        }
        first ??= part;
      }
      Last = first is { } f ? $"part {f} (not among the unit's parts)" : "no Mark VII part mask under the click";
      return first;
    }

    static (byte[] Raw, int W, int H) Read(Texture tex)
    {
      if (Masks.TryGetValue(tex.Pointer, out var m))
      {
        return m;
      }
      var rt = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
      var before = RenderTexture.active;
      try
      {
        Graphics.Blit(tex, rt);
        RenderTexture.active = rt;
        var read = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false, true);
        read.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0, false);
        read.Apply(false);
        m = (MaskClean.Bytes(read.GetRawTextureData()), tex.width, tex.height);
        Object.Destroy(read);
      }
      finally
      {
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(rt);
      }
      Masks[tex.Pointer] = m;
      return m;
    }
  }
}
