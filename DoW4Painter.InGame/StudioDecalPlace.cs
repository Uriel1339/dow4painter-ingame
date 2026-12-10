using Assets.Code.ArmyPainter.Serialization;
using Il2CppInterop.Runtime;
using KingArt.Dow.ArmyPainter;
using UnityEngine;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Decals anywhere (Andreas, Dec 9: "add a chapter icon on the knee pad or on the backpack or WHEREVER they like. kinda
  /// free placement"). A decal place is a projector in the model's own space (position, rotation, scale; the game's places
  /// face into the surface along their local z). Place arms the next click on the model: the click's ray finds the
  /// triangle on the posed model (SkinnedMeshRenderer.BakeMesh), and the same triangle baked in the pose the mesh was
  /// modelled in (bones at renderer * inverse(bindpose), for one frame) gives the point and normal in the decal's space.
  /// The new place copies a place of the unit (colours, stencil) and covers every part (masks all), so the decal lands on
  /// whatever it's projected on. Move to click puts the picked place there instead.
  /// </summary>
  internal static class DecalPlace
  {
    internal const string FreePrefix = "FreeSlot";

    /// <summary>What the next click on the model does: "" nothing, "add" a new place, "move" the picked place.</summary>
    internal static string Armed { get; private set; } = "";

    /// <summary>The style a new place gets, from the styles the scheme defines (ChapterIcon, BattleRole...).</summary>
    internal static int StylePick;

    static bool _down;
    static Vector2? _hitUv;

    internal static List<string> Styles()
    {
      var list = new List<string>();
      var defined = Painter?._workingScheme?.DecalValues?._definedDecals;
      if (defined != null)
      {
        foreach (var kv in defined)
        {
          list.Add(kv.Key);
        }
      }
      return list;
    }

    internal static string Style => Styles() is { Count: > 0 } s ? s[(StylePick % s.Count + s.Count) % s.Count] : "";

    internal static string StyleName => Decals.AddBlockedText != "" ? "" : Style == "" ? "No decal styles" : "Place: " + Decals.Words(Style);

    internal static void Arm(string what)
    {
      if (Decals.AddBlockedText is { Length: > 0 } why)
      {
        StudioPanel.Say(why);
        return;
      }
      if (what == "move" && !Decals.HasPicked)
      {
        StudioPanel.Say("Pick a decal first");
        return;
      }
      Armed = Armed == what ? "" : what;
      StudioPanel.ShowBlocker(Armed != "");
      StudioPanel.Say(Armed == "" ? "Placing cancelled" : "Click the model where the decal goes (right-click cancels)");
    }

    /// <summary>Every frame: the left click on the scene while armed places the decal; the right button cancels.</summary>
    internal static void Pointer(bool left, bool right, Vector2 at)
    {
      if (Armed == "")
      {
        _down = left;
        return;
      }
      if (right)
      {
        Armed = "";
        StudioPanel.ShowBlocker(false);
        StudioPanel.Say("Placing cancelled");
        return;
      }
      if (left && !_down && !StudioPanel.Over(at))
      {
        var what = Armed;
        Armed = "";
        StudioPanel.ShowBlocker(false);
        StudioPanel.Say(At(at, what == "move"));
      }
      _down = left;
    }

    /// <summary>Places (or moves the picked place) where the screen point meets the model.</summary>
    /// <summary>Dev: the projector faces out of the surface instead of into it (a test of the game's convention).</summary>
    internal static bool Flip;

    /// <summary>Dev tests: the id a new place gets (null: FreeSlotN) and its masks ("part": the clicked part only;
    /// "template": the copied place's; "all": every part).</summary>
    internal static string? DevId;
    internal static string DevMask = "part";

    /// <summary>A body part mask that skips every part but the clicked one (every part when the click's part is unknown
    /// or DevMask is "all").</summary>
    internal static MaskFlag32 OnlyClickedPart() =>
      DevMask != "all" && LastPart is { } p ? (MaskFlag32)~(1 << p.x) : 0;

    /// <summary>The clicked part (body part, material type), when the hit's UV was found.</summary>
    internal static Vector2Int? LastPart;

    internal static string At(Vector2 screen, bool move)
    {
      var cam = Cam;
      if (cam == null || Model == null)
      {
        return "Open the Painter first.";
      }
      if (Hit(cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0))) is not { } hit)
      {
        return "That's not on the model";
      }
      var (pos, normal) = hit;
      // The projector looks into the surface; its up follows the model's up (or its forward on flat tops).
      var forward = Flip ? normal : -normal;
      var up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
      var rot = Quaternion.LookRotation(forward, up);
      return move ? Decals.MovePicked(pos, rot) : Decals.AddFree(Style, pos, rot);
    }

    /// <summary>The point and normal, in the decal space (the mesh as modelled), of the model under the ray.</summary>
    static (Vector3 Pos, Vector3 Normal)? Hit(Ray ray)
    {
      var o = new V3(ray.origin.x, ray.origin.y, ray.origin.z);
      var d = V3.Normalize(new V3(ray.direction.x, ray.direction.y, ray.direction.z));
      SkinnedMeshRenderer? best = null;
      var bestT = float.MaxValue;
      int bestTri = -1;
      float bestU = 0, bestV = 0;
      var meshes = new List<Mesh>();
      try
      {
        foreach (var c in Model!.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
        {
          var smr = c.Cast<SkinnedMeshRenderer>();
          if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null)
          {
            continue;
          }
          var posed = new Mesh();
          meshes.Add(posed);
          smr.BakeMesh(posed, true);
          var p = smr.transform.position;
          var q = smr.transform.rotation;
          var rot = new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
          var origin = new V3(p.x, p.y, p.z);
          var verts = Copy(posed.vertices, v => V3.Transform(v, rot) + origin);
          var tris = posed.triangles;
          var uvs = posed.uv;
          for (var i = 0; i + 2 < tris.Length; i += 3)
          {
            if (Ray3(o, d, verts[tris[i]], verts[tris[i + 1]], verts[tris[i + 2]], out var t, out var u, out var v) && t < bestT)
            {
              bestT = t;
              best = smr;
              bestTri = i;
              bestU = u;
              bestV = v;
              if (uvs != null && uvs.Length == verts.Length)
              {
                var ua = uvs[tris[i]];
                var ub = uvs[tris[i + 1]];
                var uc = uvs[tris[i + 2]];
                _hitUv = ua * (1 - u - v) + ub * u + uc * v;
              }
            }
          }
        }
        if (best == null)
        {
          return null;
        }
        LastPart = _hitUv is { } huv ? Parts.PartAt(huv) : null;
        // The same triangle as modelled: the bones in the bind pose for one bake, then back where they were.
        var bind = BakeBindPose(best);
        meshes.Add(bind);
        var bv = Copy(bind.vertices, v => v);
        var bt = bind.triangles;
        var a = bv[bt[bestTri]];
        var b = bv[bt[bestTri + 1]];
        var c3 = bv[bt[bestTri + 2]];
        var pos = a * (1 - bestU - bestV) + b * bestU + c3 * bestV;
        // The mesh's own normals (a cross product depends on the winding, which didn't hold up on these meshes).
        var bn = Copy(bind.normals, v => v);
        var n = V3.Normalize(bn[bt[bestTri]] * (1 - bestU - bestV) + bn[bt[bestTri + 1]] * bestU + bn[bt[bestTri + 2]] * bestV);
        // The decal space is the mesh's own (the bake projects in it); decalcheck compares it with the game's places.
        var rp = new Vector3(pos.X, pos.Y, pos.Z);
        var rn = new Vector3(n.X, n.Y, n.Z);
        Plugin.Logger.LogInfo($"Decal place: {best.name} triangle {bestTri / 3} at {rp} normal {rn} uv {_hitUv} part {LastPart}");
        return (rp, rn);
      }
      finally
      {
        foreach (var m in meshes)
        {
          UnityEngine.Object.Destroy(m);
        }
      }
    }

    /// <summary>For the dev bridge: how far each of the game's decal places sits from the mesh as modelled (a check that
    /// both use one space: a few centimetres means yes).</summary>
    internal static string Check(Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget>? places)
    {
      var lines = new List<string>();
      var meshes = new List<Mesh>();
      try
      {
        foreach (var c in Model!.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
        {
          var smr = c.Cast<SkinnedMeshRenderer>();
          if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null)
          {
            continue;
          }
          var bind = BakeBindPose(smr);
          meshes.Add(bind);
          var bv = Copy(bind.vertices, v => v);
          var bnn = Copy(bind.normals, v => v);
          lines.Add($"{smr.name}: {bv.Length} vertices, renderer local pos {smr.transform.localPosition} scale {smr.transform.lossyScale}");
          for (var i = 0; places != null && i < places.Count; i++)
          {
            var q = places[i].Position;
            var pq = new V3(q.x, q.y, q.z);
            var k = 0;
            for (var j = 1; j < bv.Length; j++)
            {
              if (V3.DistanceSquared(bv[j], pq) < V3.DistanceSquared(bv[k], pq))
              {
                k = j;
              }
            }
            var fw = places[i].Rotation * Vector3.forward;
            var dot = V3.Dot(V3.Normalize(bnn[k]), new V3(fw.x, fw.y, fw.z));
            lines.Add($"  {places[i].TargetIdentifier} at {q}: nearest vertex {V3.Distance(bv[k], pq) * 100:0.0} cm, its normal {bnn[k]}, place forward {fw}, dot {dot:0.00}");
          }
        }
      }
      finally
      {
        foreach (var m in meshes)
        {
          UnityEngine.Object.Destroy(m);
        }
      }
      return string.Join("\n", lines);
    }

    static V3[] Copy(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> src, Func<V3, V3> f)
    {
      var dst = new V3[src.Length];
      for (var i = 0; i < dst.Length; i++)
      {
        var v = src[i];
        dst[i] = f(new V3(v.x, v.y, v.z));
      }
      return dst;
    }

    /// <summary>The renderer's mesh in the pose it was modelled in (renderer-local, as its decal places are given).</summary>
    static Mesh BakeBindPose(SkinnedMeshRenderer smr)
    {
      var animator = Scene?._animation?._wrappedAnimator?._animator;
      if (animator != null && !animator.hasTransformHierarchy)
      {
        AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject);
      }
      var bones = smr.bones;
      var binds = smr.sharedMesh.bindposes;
      var saved = new List<(Transform T, Vector3 P, Quaternion R)>();
      var order = new List<(Transform T, Matrix4x4 W, int Depth)>();
      var root = smr.transform.localToWorldMatrix;
      for (var i = 0; bones != null && i < bones.Length && i < binds.Length; i++)
      {
        var b = bones[i];
        if (b == null)
        {
          continue;
        }
        var depth = 0;
        for (var p = b.parent; p != null; p = p.parent)
        {
          depth++;
        }
        saved.Add((b, b.localPosition, b.localRotation));
        order.Add((b, root * binds[i].inverse, depth));
      }
      order.Sort((x, y) => x.Depth.CompareTo(y.Depth));
      foreach (var (t, w, _) in order)
      {
        var at = w.GetColumn(3);
        t.SetPositionAndRotation(new Vector3(at.x, at.y, at.z), w.rotation);
      }
      var mesh = new Mesh();
      smr.BakeMesh(mesh, true);
      foreach (var (t, p, r) in saved)
      {
        t.localPosition = p;
        t.localRotation = r;
      }
      return mesh;
    }

    /// <summary>Möller-Trumbore: the ray's distance to the triangle and the hit's barycentric u, v (weights of b and c).</summary>
    static bool Ray3(V3 o, V3 d, V3 a, V3 b, V3 c, out float t, out float u, out float v)
    {
      t = u = v = 0;
      var e1 = b - a;
      var e2 = c - a;
      var p = V3.Cross(d, e2);
      var det = V3.Dot(e1, p);
      if (MathF.Abs(det) < 1e-9f)
      {
        return false;
      }
      var inv = 1f / det;
      var s = o - a;
      u = V3.Dot(s, p) * inv;
      if (u < 0 || u > 1)
      {
        return false;
      }
      var q = V3.Cross(s, e1);
      v = V3.Dot(d, q) * inv;
      if (v < 0 || u + v > 1)
      {
        return false;
      }
      t = V3.Dot(e2, q) * inv;
      return t > 1e-4f;
    }
  }
}
