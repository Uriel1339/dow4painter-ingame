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
        StudioPanel.SayDecal(why);
        return;
      }
      if ((what == "move" || what == "skip" || what == "only" || what == "copy" || what == "linked") && !Decals.HasPicked)
      {
        StudioPanel.SayDecal("Pick a decal first");
        return;
      }
      Armed = Armed == what ? "" : what;
      _rightFrom = null;
      StudioPanel.ShowBlocker(Armed != "");
      StudioPanel.SayDecal(Armed == "" ? "Cancelled" : Armed == "skip" ? "Click the part the decal should leave out, like the eyes"
        : Armed == "only" ? "Click the part the decal should stay on, like a knee pad"
        : Armed == "linked" ? "Click the model where the linked copy goes"
        : Armed == "copy" ? "Click the model where the copy goes"
        : "Click the model where the decal goes");
      if (Armed != "")
      {
        StudioPanel.HintCancel();
      }
    }

    /// <summary>Every frame: the left click on the scene while armed places the decal; the right button cancels.</summary>
    internal static void Pointer(bool left, bool right, Vector2 at)
    {
      if (Armed == "")
      {
        Drag(left, at);
        _down = left;
        return;
      }
      // A right click cancels, a right drag doesn't: it turns the view.
      if (right)
      {
        _rightFrom ??= at;
        _down = left;
        return;
      }
      if (_rightFrom is { } from)
      {
        _rightFrom = null;
        if (Vector2.Distance(from, at) < 8f)
        {
          Armed = "";
          StudioPanel.ShowBlocker(false);
          StudioPanel.SayDecal("Placing cancelled");
          return;
        }
      }
      // The layer that takes the Painter's clicks lies over the model only, so dragging beside it still turns the view.
      var near = OnScreen() is not { } box || box.Contains(at);
      StudioPanel.ShowBlocker(near);
      if (left && !_down && !StudioPanel.Over(at))
      {
        var what = Armed;
        _missed = false;
        var said = what == "skip" ? Skip(at) : what == "only" ? Only(at) : At(at, what == "move", what);
        if (_missed)
        {
          // A miss keeps waiting for the click (DblArchangel, Dec 27: about 20 tries in a row ended here, each one had to
          // be started again from the button).
          LogMiss(at);
          said += near ? ": try again, right-click cancels" : ": still waiting for your click on it, right-click cancels";
        }
        else
        {
          Armed = "";
          StudioPanel.ShowBlocker(false);
        }
        StudioPanel.SayDecal(said);
      }
      _down = left;
    }

    static Vector2? _rightFrom;
    static bool _missed;

    /// <summary>The unit's box on the screen, a little wider; null when it can't be told.</summary>
    static Rect? OnScreen()
    {
      var cam = Cam;
      if (cam == null || Model == null)
      {
        return null;
      }
      Vector2 lo = new(float.MaxValue, float.MaxValue), hi = new(float.MinValue, float.MinValue);
      foreach (var c in Model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        if (!smr.enabled || !smr.gameObject.activeInHierarchy)
        {
          continue;
        }
        var b = smr.bounds;
        for (var i = 0; i < 8; i++)
        {
          var p = cam.WorldToScreenPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1)));
          if (p.z <= 0)
          {
            return null;
          }
          lo = Vector2.Min(lo, new Vector2(p.x, p.y));
          hi = Vector2.Max(hi, new Vector2(p.x, p.y));
        }
      }
      return hi.x < lo.x ? null : Rect.MinMaxRect(lo.x - 20, lo.y - 20, hi.x + 20, hi.y + 20);
    }

    /// <summary>Where a click that found nothing was, against the window, the camera and the unit (for a player's log).</summary>
    static void LogMiss(Vector2 at)
    {
      var cam = Cam;
      var mouse = "none";
      try
      {
        if (UnityEngine.InputSystem.Mouse.current is { } m)
        {
          mouse = m.position.ReadValue().ToString();
        }
      }
      catch (Exception e)
      {
        mouse = e.GetType().Name;
      }
      Plugin.Logger.LogInfo($"Decal place: missed at {at}, the game's mouse {mouse}, window {Native.ClientSize(Native.GameWindow())}, screen {Screen.width}x{Screen.height}, "
        + $"camera {(cam != null ? cam.pixelRect.ToString() : "none")}, unit on screen {(OnScreen() is { } r ? r.ToString() : "unknown")}");
    }

    // Dragging the picked decal over the model and resizing it with the wheel (Andreas, Dec 10: "dragging decals with
    // the mouse on the model ... plus a scroll wheel for size"): over its gold ring, a clear layer takes the Painter's
    // clicks; a left drag moves the decal to the point under the cursor about ten times a second (one undo step), the
    // wheel makes it bigger or smaller.
    static bool _dragging;
    static float _nextDrag;
    internal static bool Hovering { get; private set; }

    static void Drag(bool left, Vector2 at)
    {
      // The arrows' handles come before the ring (DecalGizmo).
      if (!_dragging && DecalGizmo.Pointer(left, left && !_down, at))
      {
        Hovering = false;
        StudioPanel.ShowDecalBlocker(true);
        return;
      }
      var can = Decals.Blocked == "" && StudioPanel.OverPickedDecal(at);
      if (_dragging)
      {
        if (!left)
        {
          _dragging = false;
          Decals.EndHold();
        }
        else if (Time.unscaledTime >= _nextDrag)
        {
          _nextDrag = Time.unscaledTime + 0.1f;
          At(at, true);
        }
        Hovering = true;
        StudioPanel.ShowDecalBlocker(true);
        return;
      }
      Hovering = can;
      StudioPanel.ShowDecalBlocker(can);
      if (!can)
      {
        return;
      }
      if (left && !_down)
      {
        _dragging = true;
        _nextDrag = 0;
        Decals.BeginHold();
        return;
      }
      var wheel = UnityEngine.InputSystem.Mouse.current?.scroll.ReadValue().y ?? 0f;
      if (wheel != 0f)
      {
        Decals.Act(i => Decals.Resize(i, wheel > 0 ? Decals.SizeStep : 1f / Decals.SizeStep));
      }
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

    /// <summary>The picked decal leaves out the part clicked (Dan [RC], Dec 10: "any way to make decal not apply on
    /// eyes").</summary>
    internal static string Skip(Vector2 screen)
    {
      var cam = Cam;
      if (cam == null || Model == null)
      {
        return "Open the Painter first.";
      }
      LastPart = null;
      if (Hit(cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0))) == null || LastPart is not { } part)
      {
        return OnHelmet ? HelmetText : "That's not on the model";
      }
      return Decals.SkipPart(part);
    }

    internal static string Only(Vector2 screen)
    {
      var cam = Cam;
      if (cam == null || Model == null)
      {
        return "Open the Painter first.";
      }
      LastPart = null;
      if (Hit(cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0))) == null || LastPart is not { } part)
      {
        return OnHelmet ? HelmetText : "That's not on the model";
      }
      return Decals.OnlyPart(part);
    }

    internal static string At(Vector2 screen, bool move, string what = "add")
    {
      var cam = Cam;
      if (cam == null || Model == null)
      {
        return "Open the Painter first.";
      }
      var picked = move ? Decals.PickedPlace : null;
      // A copy of the picked decal ("copy": colours of its own; "linked": its type, shared).
      var like = what == "copy" || what == "linked" ? Decals.PickedPlace : null;
      // The surface's facing is averaged over the decal's own size (a new one: about the game's 40 cm).
      var reach = picked != null ? Mathf.Clamp(0.5f * Mathf.Max(Mathf.Abs(picked.Scale.x), Mathf.Abs(picked.Scale.y)), 0.05f, 0.6f) : 0.15f;
      var before = LastPart;
      if (Hit(cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0)), reach) is not { } hit)
      {
        return OnHelmet ? HelmetText : "That's not on the model";
      }
      var (pos, normal) = hit;
      // Near the model's middle (its own x = 0: the game's places mirror there, the Intercessor's pads at x = -0.5 and
      // +0.5) a decal centres on it and faces straight along it, so both halves match (Andreas, Dec 10: a helmet decal
      // placed close to the middle hung way over one side; the slope a few centimetres off the middle tilted it).
      var width = picked != null ? Mathf.Abs(picked.Scale.x) : 0.4f;
      var flat = new Vector3(0, normal.y, normal.z);
      if (Mathf.Abs(pos.x) < Mathf.Max(0.03f, 0.2f * width) && flat.magnitude > 0.3f)
      {
        pos.x = 0;
        normal = flat.normalized;
      }
      // The projector looks into the surface; its up follows the model's up (or its forward on flat tops).
      var forward = Flip ? normal : -normal;
      var up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
      var rot = Decals.AlignToGamePlace(Quaternion.LookRotation(forward, up));
      // A drag over the same part keeps the decal's direction while the surface faces within 45 degrees of it, so the
      // decal slides without turning and changing shape at every step (Andreas, Dec 10: it went "sloping around wherever
      // you put it instead of maintaining its shape and length").
      if (picked != null && _dragging && before is { } was && LastPart is { } now && was.x == now.x
        && Vector3.Dot(picked.Rotation * Vector3.forward, forward) > 0.7f)
      {
        rot = picked.Rotation;
      }
      return move ? Decals.MovePicked(pos, rot)
        : like != null ? Decals.AddFree(like.DecalStyleIdentifier, pos, rot, like, what == "linked")
        : Decals.AddFree(Style, pos, rot);
    }

    /// <summary>The point and normal, in the decal space (the mesh as modelled), of the model under the ray.</summary>
    static (Vector3 Pos, Vector3 Normal)? Hit(Ray ray, float reach = 0.15f)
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
          smr.BakeMesh(posed, false);
          var verts = Placed(smr, posed);
          var tris = posed.triangles;
          var uvs = posed.uv;
          // Shadow casters only (Rem-Forge's fallback hides the original body this way) are not on screen.
          if (smr.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)
          {
            continue;
          }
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
        OnHelmet = ForeignHit(o, d) < bestT;
        if (best == null || OnHelmet)
        {
          _missed = true;
          return null;
        }
        // The part from the hit mesh's own mask (a Titan has nine masks, other parts at the same UV in the others).
        var hitMesh = best.sharedMesh?.name?.Replace(" Instance", "");
        LastPart = _hitUv is { } huv ? Parts.PartAt(huv, hitMesh) : null;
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
        // The surface's facing around the click, not just under it (Dan [RC], Dec 10: an added decal "deforms ... but
        // doesn't if it came with it default"): near a pauldron's edge the slope under the cursor projected the decal at a
        // slant; the triangles under the decal (within reach: half its size) on the clicked body part that face the same
        // way, weighted by their size, aim it at the pad as a whole.
        var avg = V3.Zero;
        var buv = bind.uv;
        var partOf = Parts.PartLookup(hitMesh);
        for (var i = 0; i + 2 < bt.Length; i += 3)
        {
          V3 va = bv[bt[i]], vb = bv[bt[i + 1]], vc = bv[bt[i + 2]];
          if (V3.DistanceSquared((va + vb + vc) / 3f, pos) > reach * reach)
          {
            continue;
          }
          var tn = bn[bt[i]] + bn[bt[i + 1]] + bn[bt[i + 2]];
          if (tn.LengthSquared() < 1e-12f || V3.Dot(V3.Normalize(tn), n) < 0.3f)
          {
            continue;
          }
          if (LastPart is { } clicked && buv != null && buv.Length == bv.Length
            && partOf((buv[bt[i]] + buv[bt[i + 1]] + buv[bt[i + 2]]) / 3f) is { } tp && tp.x != clicked.x)
          {
            continue;
          }
          avg += V3.Normalize(tn) * V3.Cross(vb - va, vc - va).Length();
        }
        if (avg.LengthSquared() > 1e-12f)
        {
          n = V3.Normalize(avg);
        }
        // The decal space is the mesh's own (the bake projects in it); decalcheck compares it with the game's places.
        var rp = new Vector3(pos.X, pos.Y, pos.Z);
        var rn = new Vector3(n.X, n.Y, n.Z);
        // Checked against the mesh's own vertices where it can be read (mod meshes): how far the bake's point is off.
        var check = "";
        if (best.sharedMesh.isReadable)
        {
          var raw = best.sharedMesh.vertices;
          var rt = best.sharedMesh.triangles;
          if (bestTri + 2 < rt.Length)
          {
            var exact = raw[rt[bestTri]] * (1 - bestU - bestV) + raw[rt[bestTri + 1]] * bestU + raw[rt[bestTri + 2]] * bestV;
            var unscaled = Vector3.Scale(rp, best.transform.lossyScale);
            check = $", {(exact - rp).magnitude * 100f:0.#} cm off the mesh as modelled (scale {best.transform.lossyScale.x:0.##}; "
              + $"{(exact - unscaled).magnitude * 100f:0.#} cm with the scale left in)";
          }
        }
        Plugin.Logger.LogInfo($"Decal place: {best.name} triangle {bestTri / 3} at {rp} normal {rn} uv {_hitUv} part {LastPart}{check}");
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

    /// <summary>Dev bridge "decaltwins x y": which meshes the ray through a screen point meets, and which triangles of the
    /// nearest one share the hit's place in the texture. The game bakes decals through a texture of positions (one point
    /// of the model per texel, the last triangle drawn there): on the others a decal can't show.</summary>
    internal static string Twins(Vector2 screen)
    {
      if (Cam is not { } cam || Model is not { } model)
      {
        return "no model";
      }
      var ray = cam.ScreenPointToRay(new Vector3(screen.x, screen.y, 0));
      var o = new V3(ray.origin.x, ray.origin.y, ray.origin.z);
      var d = V3.Normalize(new V3(ray.direction.x, ray.direction.y, ray.direction.z));
      var lines = new List<string> { $"ray from {ray.origin} along {ray.direction}" };
      (SkinnedMeshRenderer R, int Tri, float U, float V, float T)? best = null;
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null)
        {
          continue;
        }
        var posed = new Mesh();
        smr.BakeMesh(posed, false);
        var verts = Placed(smr, posed);
        var tris = posed.triangles;
        V3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var v in verts)
        {
          lo = V3.Min(lo, v);
          hi = V3.Max(hi, v);
        }
        var hits = 0;
        var near = float.MaxValue;
        for (var i = 0; i + 2 < tris.Length; i += 3)
        {
          if (!Ray3(o, d, verts[tris[i]], verts[tris[i + 1]], verts[tris[i + 2]], out var t, out var u, out var v))
          {
            continue;
          }
          hits++;
          near = Math.Min(near, t);
          if (best is not { } b || t < b.T)
          {
            best = (smr, i, u, v, t);
          }
        }
        lines.Add($"{smr.name} {smr.sharedMesh.name}: {verts.Length} verts, {tris.Length / 3} triangles, submeshes {smr.sharedMesh.subMeshCount}, posed {lo} .. {hi}, renderer {smr.bounds.min} .. {smr.bounds.max}, {hits} hits{(hits > 0 ? $", nearest {near:0.00}" : "")}, shadows {smr.shadowCastingMode}");
        UnityEngine.Object.Destroy(posed);
      }
      if (best is not { } on)
      {
        return string.Join("\n", lines);
      }
      var bind = BakeBindPose(on.R);
      var bv = Copy(bind.vertices, v => v);
      var bt = bind.triangles;
      var uvs = bind.uv;
      Vector2 Uv(int i, float u, float v) => uvs[bt[i]] * (1 - u - v) + uvs[bt[i + 1]] * u + uvs[bt[i + 2]] * v;
      V3 At(int i, float u, float v) => bv[bt[i]] * (1 - u - v) + bv[bt[i + 1]] * u + bv[bt[i + 2]] * v;
      var hit = Uv(on.Tri, on.U, on.V);
      var texel = new Vector2(hit.x - Mathf.Floor(hit.x), hit.y - Mathf.Floor(hit.y));
      lines.Add($"hit {on.R.name} triangle {on.Tri / 3} uv {hit.x:0.0000},{hit.y:0.0000} at {At(on.Tri, on.U, on.V)}");
      var twins = 0;
      for (var i = 0; i + 2 < bt.Length; i += 3)
      {
        Vector2 a = uvs[bt[i]], e1 = uvs[bt[i + 1]] - a, e2 = uvs[bt[i + 2]] - a, w = texel - a;
        var det = e1.x * e2.y - e1.y * e2.x;
        if (Mathf.Abs(det) < 1e-14f)
        {
          continue;
        }
        float u = (w.x * e2.y - w.y * e2.x) / det, v = (e1.x * w.y - e1.y * w.x) / det;
        if (u < 0 || v < 0 || u + v > 1)
        {
          continue;
        }
        twins++;
        if (twins <= 12)
        {
          lines.Add($"  triangle {i / 3} covers it: {At(i, u, v)}, {(det > 0 ? "same way" : "mirrored")}{(i == on.Tri ? " (the hit)" : "")}");
        }
      }
      lines.Add($"{twins} triangle(s) on that texel (the last one gets the decal)");
      UnityEngine.Object.Destroy(bind);
      return string.Join("\n", lines);
    }

    /// <summary>The nearest distance along the ray to the posed unit's skinned meshes (shadow-only ones left out);
    /// infinity when the ray misses.</summary>
    internal static float BodyDistance(V3 o, V3 d)
    {
      var best = float.MaxValue;
      var model = Model;
      if (model == null)
      {
        return best;
      }
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null
          || smr.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)
        {
          continue;
        }
        var posed = new Mesh();
        try
        {
          smr.BakeMesh(posed, false);
          var verts = Placed(smr, posed);
          var tris = posed.triangles;
          for (var i = 0; i + 2 < tris.Length; i += 3)
          {
            if (Ray3(o, d, verts[tris[i]], verts[tris[i + 1]], verts[tris[i + 2]], out var t, out _, out _) && t < best)
            {
              best = t;
            }
          }
        }
        finally
        {
          UnityEngine.Object.Destroy(posed);
        }
      }
      return best;
    }

    internal static bool RayTriangle(V3 o, V3 d, V3 a, V3 b, V3 c, out float t, out float u, out float v) => Ray3(o, d, a, b, c, out t, out u, out v);

    /// <summary>The last click met Rem-Forge Mark VII's helmet first: a mesh of that mod's own, painted by its own bake,
    /// over the body's head (folded away). A click there went through to the neck or the back.</summary>
    internal static bool OnHelmet;

    internal const string HelmetText = "That's the Mark VII helmet from Rem-Forge: decals can't go on it yet";

    /// <summary>The nearest distance along the ray to another mod's mesh on the model (Rem-Forge's "RemForge_MkVII"
    /// helmets, rigid meshes in model space); infinity when none is hit or none can be read.</summary>
    static float ForeignHit(V3 o, V3 d)
    {
      var best = float.MaxValue;
      foreach (var c in Model!.GetComponentsInChildren(Il2CppType.Of<MeshRenderer>(), false))
      {
        var r = c.Cast<MeshRenderer>();
        if (!r.enabled || !r.gameObject.activeInHierarchy || !r.name.StartsWith("RemForge_"))
        {
          continue;
        }
        try
        {
          var mesh = r.GetComponent(Il2CppType.Of<MeshFilter>())?.Cast<MeshFilter>()?.sharedMesh;
          if (mesh == null || !mesh.isReadable)
          {
            continue;
          }
          var m = r.localToWorldMatrix;
          var verts = Copy(mesh.vertices, v =>
          {
            var w = m.MultiplyPoint3x4(new Vector3(v.X, v.Y, v.Z));
            return new V3(w.x, w.y, w.z);
          });
          var tris = mesh.triangles;
          for (var i = 0; i + 2 < tris.Length; i += 3)
          {
            if (Ray3(o, d, verts[tris[i]], verts[tris[i + 1]], verts[tris[i + 2]], out var t, out _, out _) && t < best)
            {
              best = t;
            }
          }
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo($"Decal place: {r.name}: {e.Message}");
        }
      }
      return best;
    }

    // The picked place's spot for the gold ring (Andreas, Dec 10: "a highlight if the decal menu is open and one
    // selected"): the triangle under it as modelled and the point in it, followed on the posed model as it animates.
    static SkinnedMeshRenderer? _spotOn;
    static IntPtr _spotFor;
    static Vector3 _spotPos;
    static Quaternion _spotRot;
    static int _spotTri = -1;
    static float _spotU, _spotV;
    /// <summary>How far the picked place's centre sits in front of (+) or behind (-) the surface it projects onto.</summary>
    internal static float SpotDepth;

    /// <summary>The mesh and triangle the gold ring follows (dev: decalmark).</summary>
    internal static string SpotInfo => _spotOn == null || _spotOn.WasCollected ? "no mesh"
      : $"{_spotOn.name} (mesh {_spotOn.sharedMesh?.name}) triangle {_spotTri / 3}, depth {SpotDepth * 100f:0.0} cm, scale {_spotOn.transform.lossyScale.x:0.###}";
    static Transform? _bindFor;
    static readonly Dictionary<IntPtr, (V3[] Verts, int[] Tris)> Binds = new();
    static Mesh? _posed;

    /// <summary>The picked decal on the posed model, for the arrows: the point of the surface under it, its rotation in the world
    /// and the model's scale. Set with the marker.</summary>
    internal static (Vector3 At, Quaternion Facing, float Scale)? Frame { get; private set; }

    internal static Camera? Eye => Cam;

    /// <summary>The camera sees the decal from behind.</summary>
    internal static bool Behind => Frame is { } f && Cam is { } cam && Vector3.Dot(f.Facing * Vector3.forward, f.At - cam.transform.position) < 0;

    /// <summary>Which way on screen the side facing the camera goes when the decal turns round one of its own axes.</summary>
    internal static Vector2 Roll(Vector3 axis)
    {
      if (Frame is not { } f || Cam is not { } cam)
      {
        return Vector2.zero;
      }
      var q = (cam.transform.position - f.At).normalized;
      var by = Quaternion.AngleAxis(1f, f.Facing * axis) * q - q;
      return new Vector2(Vector3.Dot(by, cam.transform.right), Vector3.Dot(by, cam.transform.up)) * 57.3f;
    }

    /// <summary>How the triangle under the decal lies in the pose against the mesh as modelled.</summary>
    static Quaternion Posed(Vector3 a, Vector3 b, Vector3 c, V3 a0, V3 b0, V3 c0)
    {
      static Quaternion Of(Vector3 along, Vector3 other) => Vector3.Cross(along, other) is { sqrMagnitude: > 1e-16f } n ? Quaternion.LookRotation(n.normalized, along.normalized) : Quaternion.identity;
      static Vector3 U(V3 v) => new(v.X, v.Y, v.Z);
      return Of((b - a) * 100f, (c - a) * 100f) * Quaternion.Inverse(Of(U(b0 - a0) * 100f, U(c0 - a0) * 100f));
    }

    /// <summary>The body part under the picked decal, from the mesh's own mask; null when unknown. The outermost surface that faces
    /// the decal counts, not the nearest: over a knee the nearest is the inside of the greave behind it.</summary>
    internal static Vector2Int? PartUnder(ArmyPainterSerializedDecalTarget t)
    {
      if (Model is not { } model)
      {
        return null;
      }
      var fw = t.Rotation * Vector3.forward;
      var dir = V3.Normalize(new V3(fw.x, fw.y, fw.z));
      var back = 0.1f + 0.25f * Mathf.Max(Mathf.Abs(t.Scale.x), Mathf.Abs(t.Scale.y));
      var origin = new V3(t.Position.x, t.Position.y, t.Position.z) - dir * back;
      var best = back * 2f;
      Vector2Int? part = null;
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        if (!smr.enabled || !smr.gameObject.activeInHierarchy || !Shapes.TryGetValue(smr.Pointer, out var s) || s.Uv.Length != s.V.Length || s.N.Length != s.V.Length)
        {
          continue;
        }
        for (var i = 0; i + 2 < s.T.Length; i += 3)
        {
          int a = s.T[i], b = s.T[i + 1], e = s.T[i + 2];
          if (Ray3(origin, dir, s.V[a], s.V[b], s.V[e], out var d, out var u, out var v) && d >= 0 && d < best && V3.Dot(s.N[a] + s.N[b] + s.N[e], dir) < 0
            && Parts.PartAt(s.Uv[a] * (1 - u - v) + s.Uv[b] * u + s.Uv[e] * v, smr.sharedMesh?.name?.Replace(" Instance", "")) is { } hit)
          {
            best = d;
            part = hit;
          }
        }
      }
      return part;
    }

    /// <summary>The picked decal on screen: centre (screen pixels from the bottom left) and radius in pixels; null when it
    /// can't be found or is behind the camera.</summary>
    internal static (Vector2 At, float Radius)? Marker(ArmyPainterSerializedDecalTarget t)
    {
      var cam = Cam;
      var model = Model;
      Frame = null;
      if (cam == null || model == null)
      {
        return null;
      }
      if (_bindFor != model)
      {
        Binds.Clear();
        _spotOn = null;
        _spotFor = IntPtr.Zero;
        _bindFor = model;
      }
      if (_spotFor != t.Pointer || _spotPos != t.Position || _spotRot != t.Rotation)
      {
        _spotFor = t.Pointer;
        _spotPos = t.Position;
        _spotRot = t.Rotation;
        Locate(model, t);
      }
      if (_spotOn == null || _spotOn.WasCollected || _spotTri < 0)
      {
        return null;
      }
      if (_posed == null || _posed.WasCollected)
      {
        // The game drops it with everything else it doesn't know when a battle ends.
        _posed = new Mesh { hideFlags = HideFlags.HideAndDontSave };
      }
      _spotOn.BakeMesh(_posed, false);
      var verts = _posed.vertices;
      var tris = _posed.triangles;
      if (_spotTri + 2 >= tris.Length)
      {
        return null;
      }
      var local = verts[tris[_spotTri]] * (1 - _spotU - _spotV) + verts[tris[_spotTri + 1]] * _spotU + verts[tris[_spotTri + 2]] * _spotV;
      var tr = _spotOn.transform;
      var world = tr.rotation * local + tr.position;
      var drawn = tr.lossyScale.x;
      if (Binds.TryGetValue(_spotOn.Pointer, out var bind) && _spotTri + 2 < bind.Tris.Length)
      {
        // How large the model's metre is drawn: the unit's scale, and on God Machines' Mega Stompa and Gargant their
        // bones' too (modelled larger than they stand). From the triangle under the decal.
        V3 ba = bind.Verts[bind.Tris[_spotTri]], bb = bind.Verts[bind.Tris[_spotTri + 1]], bc = bind.Verts[bind.Tris[_spotTri + 2]];
        var made = V3.Distance(ba, bb) + V3.Distance(bb, bc) + V3.Distance(bc, ba);
        Vector3 pa = verts[tris[_spotTri]], pb = verts[tris[_spotTri + 1]], pc = verts[tris[_spotTri + 2]];
        var now = Vector3.Distance(pa, pb) + Vector3.Distance(pb, pc) + Vector3.Distance(pc, pa);
        if (made > 1e-5f && now > 1e-5f && Mathf.Abs(now / made / Mathf.Max(1e-4f, drawn) - 1f) > 0.1f)
        {
          drawn = now / made;
        }
        var pose = Posed(verts[tris[_spotTri]], verts[tris[_spotTri + 1]], verts[tris[_spotTri + 2]],
          bind.Verts[bind.Tris[_spotTri]], bind.Verts[bind.Tris[_spotTri + 1]], bind.Verts[bind.Tris[_spotTri + 2]]);
        Frame = (world, tr.rotation * pose * t.Rotation, Mathf.Max(1e-4f, drawn));
      }
      var radius = 0.5f * Mathf.Max(Mathf.Abs(t.Scale.x), Mathf.Abs(t.Scale.y), 0.02f) * drawn;
      var a = cam.WorldToScreenPoint(world);
      if (a.z <= 0)
      {
        return null;
      }
      var b = cam.WorldToScreenPoint(world + cam.transform.right * radius);
      return (new Vector2(a.x, a.y), Vector2.Distance(new Vector2(a.x, a.y), new Vector2(b.x, b.y)));
    }

    /// <summary>The triangle the picked place projects onto: a ray along its facing through its centre, against each
    /// renderer's mesh as modelled; the hit nearest the centre wins.</summary>
    static void Locate(Transform model, ArmyPainterSerializedDecalTarget t)
    {
      _spotOn = null;
      _spotTri = -1;
      var fw = t.Rotation * Vector3.forward;
      var dir = V3.Normalize(new V3(fw.x, fw.y, fw.z));
      var centre = new V3(t.Position.x, t.Position.y, t.Position.z);
      const float back = 0.5f;
      var origin = centre - dir * back;
      var best = float.MaxValue;
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null)
        {
          continue;
        }
        if (!Binds.TryGetValue(smr.Pointer, out var bind))
        {
          var m = BakeBindPose(smr);
          bind = (Copy(m.vertices, v => v), m.triangles.ToArray());
          UnityEngine.Object.Destroy(m);
          Binds[smr.Pointer] = bind;
        }
        var (bv, bt) = bind;
        for (var i = 0; i + 2 < bt.Length; i += 3)
        {
          if (Ray3(origin, dir, bv[bt[i]], bv[bt[i + 1]], bv[bt[i + 2]], out var d, out var u, out var v) && MathF.Abs(d - back) < best)
          {
            best = MathF.Abs(d - back);
            SpotDepth = d - back;
            _spotOn = smr;
            _spotTri = i;
            _spotU = u;
            _spotV = v;
          }
        }
      }
    }

    // Each renderer's mesh as modelled, with normals and UVs, for fitting decal depths.
    static readonly Dictionary<IntPtr, (V3[] V, int[] T, V3[] N, Vector2[] Uv)> Shapes = new();

    /// <summary>
    /// The game's decal places of a unit that has them from another unit (God Machines' Titans get the Knight
    /// Castellan's 13, at the Knight's spots: 0.3 to 10 m off a Titan's body, Dec 16) put on the unit on show's own body:
    /// a place whose centre is off the surface its masks keep moves to the nearest point of that surface (facing into it,
    /// its depth fitted), one with no such surface on the unit is dropped. Places on the body, free places and own types
    /// are left as they are. Returns what it did ("" when nothing changed).
    /// </summary>
    internal static string FitToBody(Il2CppSystem.Collections.Generic.List<ArmyPainterSerializedDecalTarget> list, HashSet<IntPtr>? shared = null)
    {
      var model = Model;
      if (model == null || list.Count == 0)
      {
        return "";
      }
      if (_bindFor != model)
      {
        Binds.Clear();
        Shapes.Clear();
        _spotOn = null;
        _spotFor = IntPtr.Zero;
        _bindFor = model;
      }
      // Every vertex of the unit as modelled, with its normal and its part (body part, material type) from its mesh's own
      // mask.
      var verts = new List<(V3 P, V3 N, int Body, int Material)>();
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null)
        {
          continue;
        }
        if (!Shapes.TryGetValue(smr.Pointer, out var shape))
        {
          var m = BakeBindPose(smr);
          var uv = m.uv;
          var uvs = new Vector2[uv?.Length ?? 0];
          for (var i = 0; i < uvs.Length; i++)
          {
            uvs[i] = uv![i];
          }
          shape = (Copy(m.vertices, v => v), m.triangles.ToArray(), Copy(m.normals, v => v), uvs);
          UnityEngine.Object.Destroy(m);
          Shapes[smr.Pointer] = shape;
        }
        if (shape.N.Length != shape.V.Length || shape.Uv.Length != shape.V.Length)
        {
          continue;
        }
        var partOf = Parts.PartLookupFor(smr);
        for (var i = 0; i < shape.V.Length; i++)
        {
          if (partOf(shape.Uv[i]) is { } p)
          {
            verts.Add((shape.V[i], shape.N[i], p.x, p.y));
          }
        }
      }
      if (verts.Count == 0)
      {
        return "";
      }
      int moved = 0, dropped = 0, kept = 0;
      var names = new List<string>();
      // Where places sit so far: two of the donor's places can have the same nearest vertex (Dec 16: the Warhound's
      // FactionIconBottom and SkullconBottom on one spot); the second is dropped rather than drawn over the first.
      var landed = new List<(V3 P, float R)>();
      for (var k = list.Count - 1; k >= 0; k--)
      {
        var t = list[k];
        if (t == null || t.TargetIdentifier.StartsWith(FreePrefix) || t.DecalStyleIdentifier.StartsWith(Decals.SymbolPrefix)
          || Mathf.Abs(t.Scale.x) < 1e-4f || Mathf.Abs(t.Scale.y) < 1e-4f)
        {
          continue;
        }
        int skipBody = (int)t.BodyPartMask, skipMaterial = (int)t.MaterialTypeMask;
        var centre = new V3(t.Position.x, t.Position.y, t.Position.z);
        // The nearest vertex on a part both masks keep; else on the body part alone (the place then keeps out only lights
        // and lenses, as a new decal does).
        int best = -1, bestBody = -1;
        float d2 = float.MaxValue, d2Body = float.MaxValue;
        for (var i = 0; i < verts.Count; i++)
        {
          var v = verts[i];
          if (((skipBody >> v.Body) & 1) != 0)
          {
            continue;
          }
          var d = V3.DistanceSquared(v.P, centre);
          if (d < d2Body)
          {
            d2Body = d;
            bestBody = i;
          }
          if (((skipMaterial >> v.Material) & 1) == 0 && d < d2)
          {
            d2 = d;
            best = i;
          }
        }
        var reach = Mathf.Clamp(0.5f * Mathf.Min(Mathf.Abs(t.Scale.x), Mathf.Abs(t.Scale.y)), 0.15f, 0.6f);
        var size = 0.5f * Mathf.Max(Mathf.Abs(t.Scale.x), Mathf.Abs(t.Scale.y));
        if (best >= 0 && d2 <= reach * reach)
        {
          kept++;
          landed.Add((centre, size));
          continue;
        }
        var at = best >= 0 ? best : bestBody;
        if (at >= 0 && landed.Any(l => V3.Distance(l.P, verts[at].P) < Mathf.Max(l.R, size)))
        {
          names.Add($"{t.TargetIdentifier} dropped (would sit on another place)");
          list.RemoveAt(k);
          dropped++;
          continue;
        }
        if (at < 0)
        {
          names.Add($"{t.TargetIdentifier} dropped");
          list.RemoveAt(k);
          dropped++;
          continue;
        }
        var hit = verts[at];
        if (shared != null && shared.Contains(t.Pointer))
        {
          t = CopyOf(t);
          list[k] = t;
        }
        if (best < 0)
        {
          t.MaterialTypeMask = (MaskFlag32)Decals.LightsMask();
        }
        var n = V3.Normalize(hit.N);
        var forward = new Vector3(-n.X, -n.Y, -n.Z);
        var upWas = t.Rotation * Vector3.up;
        var up = Vector3.ProjectOnPlane(upWas, forward);
        if (up.sqrMagnitude < 1e-4f)
        {
          up = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
        }
        var from = t.Position;
        t.Position = new Vector3(hit.P.X, hit.P.Y, hit.P.Z);
        t.Rotation = Quaternion.LookRotation(forward, up.normalized);
        FitDepth(t, true);
        landed.Add((hit.P, size));
        names.Add($"{t.TargetIdentifier} moved {(t.Position - from).magnitude:0.0} m to part {hit.Body}/{hit.Material}");
        moved++;
      }
      return moved + dropped == 0 ? "" : $"{moved} moved onto the body, {dropped} dropped, {kept} on it already ({string.Join("; ", names)})";
    }

    /// <summary>A place as a new object with the same values.</summary>
    static ArmyPainterSerializedDecalTarget CopyOf(ArmyPainterSerializedDecalTarget t) => new()
    {
      TargetIdentifier = t.TargetIdentifier,
      DecalStyleIdentifier = t.DecalStyleIdentifier,
      Position = t.Position,
      Rotation = t.Rotation,
      Scale = t.Scale,
      BendX = t.BendX,
      BendY = t.BendY,
      Tiling = t.Tiling,
      ColorR = t.ColorR,
      ColorG = t.ColorG,
      ColorB = t.ColorB,
      ColorA = t.ColorA,
      UseInvertedColors = t.UseInvertedColors,
      CustomStencilPattern = t.CustomStencilPattern,
      BattleRoleScaleMultiplier = t.BattleRoleScaleMultiplier,
      HasBattleRoleOffset = t.HasBattleRoleOffset,
      BattleRoleOffsetPosition = t.BattleRoleOffsetPosition,
      MaterialTypeMask = t.MaterialTypeMask,
      BodyPartMask = t.BodyPartMask,
    };

    /// <summary>The decal's projection as deep as the surface it covers, and no deeper: a box projection paints every
    /// surface inside it, so a deep box put the decal on the back of the neck and smeared it over a helmet's sides
    /// (Andreas, Dec 10: the aquila "still applies at the back of the neck"). The surface counted: triangles within the
    /// decal's width and height, on the parts its masks keep, facing it within 60 degrees (the side the surface under its
    /// centre faces). Depth from the nearest to the farthest of them, plus a centimetre each way.</summary>
    /// <summary>Where each place's surface sat from its box's centre at its last fit (metres along its facing, In and Out
    /// left out): the next fit (a resize, a nudge, a turn) keeps to that surface. Cleared with the model.</summary>
    static readonly Dictionary<IntPtr, float> Anchors = new();

    /// <summary>The depth of surface under a decal (metres) from which FitDepth keeps only the surface near its centre.</summary>
    internal const float DeepCut = 1f;

    /// <summary>The least depth FitDepth gives a box (metres); the game's own places are 60 cm deep.</summary>
    internal const float MinDepth = 0.15f;

    /// <summary>Dev bridge "decalprobe": what FitDepth saw, when set.</summary>
    static List<string>? _trace;

    /// <summary>Dev bridge "decalprobe": FitDepth's view of a place (the line through its centre, the surface it counts),
    /// with the place left as it was.</summary>
    internal static string Probe(ArmyPainterSerializedDecalTarget t)
    {
      var (p, s) = (t.Position, t.Scale);
      var had = Anchors.TryGetValue(t.Pointer, out var a);
      _trace = new();
      try
      {
        FitDepth(t);
        _trace.Add($"fit: centre moves {(Quaternion.Inverse(t.Rotation) * (t.Position - p)).z * 100f:0.0} cm, depth {t.Scale.z * 100f:0.0} cm");
        return string.Join("\n", _trace);
      }
      finally
      {
        _trace = null;
        t.Position = p;
        t.Scale = s;
        if (had)
        {
          Anchors[t.Pointer] = a;
        }
      }
    }

    /// <summary>The place's box fitted in depth to the surface under it. atCentre: the centre was just put on a clicked
    /// point of the model, so that is the surface.</summary>
    internal static void FitDepth(ArmyPainterSerializedDecalTarget t, bool atCentre = false)
    {
      var model = Model;
      if (model == null || Mathf.Abs(t.Scale.x) < 1e-4f || Mathf.Abs(t.Scale.y) < 1e-4f)
      {
        return;
      }
      if (_bindFor != model)
      {
        Binds.Clear();
        Shapes.Clear();
        Anchors.Clear();
        _spotOn = null;
        _spotFor = IntPtr.Zero;
        _bindFor = model;
      }
      var inv = Quaternion.Inverse(t.Rotation);
      var qi = new System.Numerics.Quaternion(inv.x, inv.y, inv.z, inv.w);
      var centre = new V3(t.Position.x, t.Position.y, t.Position.z);
      float hx = 0.5f * Mathf.Abs(t.Scale.x), hy = 0.5f * Mathf.Abs(t.Scale.y);
      var fw = t.Rotation * Vector3.forward;
      var f = V3.Normalize(new V3(fw.x, fw.y, fw.z));
      int skipBody = (int)t.BodyPartMask, skipMaterial = (int)t.MaterialTypeMask;
      var shapes = new List<(V3[] V, int[] T, V3[] N, Vector2[] Uv)>();
      // Each mesh's parts from its own mask.
      var partsOf = new List<Func<Vector2, Vector2Int?>>();
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        if (!smr.enabled || !smr.gameObject.activeInHierarchy || smr.sharedMesh == null)
        {
          continue;
        }
        if (!Shapes.TryGetValue(smr.Pointer, out var shape))
        {
          var m = BakeBindPose(smr);
          var uv = m.uv;
          var uvs = new Vector2[uv?.Length ?? 0];
          for (var i = 0; i < uvs.Length; i++)
          {
            uvs[i] = uv![i];
          }
          shape = (Copy(m.vertices, v => v), m.triangles.ToArray(), Copy(m.normals, v => v), uvs);
          UnityEngine.Object.Destroy(m);
          Shapes[smr.Pointer] = shape;
        }
        // The Titan's 3 million triangles: left as they are.
        if (shape.T.Length < 3_000_000 && shape.N.Length == shape.V.Length)
        {
          shapes.Add(shape);
          partsOf.Add(Parts.PartLookup(smr.sharedMesh.name.Replace(" Instance", "")));
          _trace?.Add($"mesh {shapes.Count - 1}: {smr.name} ({smr.sharedMesh.name}), {shape.T.Length / 3} triangles");
        }
      }
      // The surface under the centre: where the decal's facing line through its centre meets its own parts, and which way
      // that surface faces the projector (the game's places face into the surface or out of it). The surface nearest the
      // centre used to be it, but a box centred in a deep column (an Intercessor's backpack: the plate, then its insides)
      // has an inside face nearest its centre, so the next resize fitted the box there: small decals vanished, the box
      // walked 30 cm into the backpack over a few resizes, and Out took a click per centimetre (Dan [RC], Dec 17, with a
      // clip). Now: the surface the last fit used (or the clicked point's), else the nearer outer end of the line.
      var size = Mathf.Max(Mathf.Abs(t.Scale.x), Mathf.Abs(t.Scale.y));
      const float far = 100f;
      float? expect = atCentre ? 0f : Anchors.TryGetValue(t.Pointer, out var was) ? was - Decals.SinkFor(t) : null;
      var tolerance = Mathf.Max(0.05f, 0.25f * size);
      (float Surface, float Side)? Under(V3 at, float? expect, bool trace)
      {
        float near = float.MaxValue, nearSide = 0f, nearZ = 0f;
        float first = float.MaxValue, last = float.MinValue;
        for (var si = 0; si < shapes.Count; si++)
        {
          var (v, tr, n, uv) = shapes[si];
          var partOf = partsOf[si];
          for (var i = 0; i + 2 < tr.Length; i += 3)
          {
            if (!Ray3(at - f * far, f, v[tr[i]], v[tr[i + 1]], v[tr[i + 2]], out var d, out var bu, out var bv))
            {
              continue;
            }
            var hp = uv.Length == v.Length ? partOf(uv[tr[i]] * (1 - bu - bv) + uv[tr[i + 1]] * bu + uv[tr[i + 2]] * bv) : null;
            var masked = hp is { } hitPart && (((skipBody >> hitPart.x) & 1) != 0 || ((skipMaterial >> hitPart.y) & 1) != 0);
            var z = d - far;
            var facing = V3.Dot(n[tr[i]] + n[tr[i + 1]] + n[tr[i + 2]], -f) >= 0 ? 1f : -1f;
            if (trace && _trace != null && MathF.Abs(z) < 1.5f)
            {
              _trace.Add($"line hit {z * 100f:0.0} cm, {(facing > 0 ? "facing" : "away")}, mesh {si} tri {i / 3}, part {hp?.ToString() ?? "-"}{(masked ? " (masked)" : "")}");
            }
            if (masked)
            {
              continue;
            }
            if (expect is { } e && MathF.Abs(z - e) < near)
            {
              near = MathF.Abs(z - e);
              nearZ = z;
              nearSide = facing;
            }
            if (facing > 0 && z < first)
            {
              first = z;
            }
            if (facing < 0 && z > last)
            {
              last = z;
            }
          }
        }
        if (expect != null && near <= tolerance)
        {
          return (nearZ, nearSide);
        }
        if (first < float.MaxValue && (last == float.MinValue || MathF.Abs(first) <= MathF.Abs(last)))
        {
          return (first, 1f);
        }
        return last > float.MinValue ? (last, -1f) : null;
      }
      if (Under(centre, expect, true) is not { } under)
      {
        return;
      }
      var (surface, side) = under;
      _trace?.Add($"size {size * 100f:0} cm, expect {(expect is { } ex ? $"{ex * 100f:0.0} cm" : "none")}, surface {surface * 100f:0.0} cm, side {side}");
      // The game's own places keep the game's box: its depth, and its centre as far behind the surface as the game put
      // it. Fitted like a free decal, the Intercessor's shoulder icon drew nothing at 10 cm and lost its top at 40 cm,
      // while the game's box drew it at both (Dec 17 tests); free decals draw with the fit below.
      if (!t.TargetIdentifier.StartsWith(FreePrefix) && Decals.Default(t) is { } home && Mathf.Abs(home.Scale.z) > 1e-4f
        && Under(new V3(home.Position.x, home.Position.y, home.Position.z), null, false) is { } homeUnder)
      {
        var keep = homeUnder.Surface;
        var to = surface - keep;
        t.Position += t.Rotation * new Vector3(0, 0, to + Decals.SinkFor(t));
        Anchors[t.Pointer] = keep;
        t.Scale = new Vector3(t.Scale.x, t.Scale.y, Mathf.Abs(home.Scale.z));
        _trace?.Add($"game place: the game's box keeps the surface {keep * 100f:0.0} cm from its centre, {Mathf.Abs(home.Scale.z) * 100f:0} cm deep");
        return;
      }
      var groups = _trace != null ? new Dictionary<string, (int N, float Lo, float Hi)>() : null;
      float zmin = float.MaxValue, zmax = float.MinValue, looseMin = float.MaxValue, looseMax = float.MinValue;
      // The same, counting only surface within a quarter of the decal's size of the one under its centre: plates behind
      // plates on God Machines' Titans gave boxes metres deep (a 1.5 m decal 4.5 m deep), and those didn't draw at all
      // (Dec 16: the Warhound's head and leg plates; a 0.3 m deep one on its carapace drew).
      var reach = Mathf.Max(0.05f, 0.25f * size);
      float nearMin = float.MaxValue, nearMax = float.MinValue;
      var counted = 0;
      for (var si = 0; si < shapes.Count; si++)
      {
        var (v, tr, n, uv) = shapes[si];
        var partOf = partsOf[si];
        for (var i = 0; i + 2 < tr.Length; i += 3)
        {
          var a = V3.Transform(v[tr[i]] - centre, qi);
          var b = V3.Transform(v[tr[i + 1]] - centre, qi);
          var c3 = V3.Transform(v[tr[i + 2]] - centre, qi);
          // Its extent across the decal overlaps the decal's.
          float lx = Math.Min(a.X, Math.Min(b.X, c3.X)), ux = Math.Max(a.X, Math.Max(b.X, c3.X));
          float ly = Math.Min(a.Y, Math.Min(b.Y, c3.Y)), uy = Math.Max(a.Y, Math.Max(b.Y, c3.Y));
          if (ux < -hx || lx > hx || uy < -hy || ly > hy)
          {
            continue;
          }
          var nn = n[tr[i]] + n[tr[i + 1]] + n[tr[i + 2]];
          var toward = nn.LengthSquared() < 1e-12f ? -1f : V3.Dot(V3.Normalize(nn), -f * side);
          if (toward <= 0f)
          {
            continue;
          }
          if (uv.Length == v.Length && partOf((uv[tr[i]] + uv[tr[i + 1]] + uv[tr[i + 2]]) / 3f) is { } part
            && (((skipBody >> part.x) & 1) != 0 || ((skipMaterial >> part.y) & 1) != 0))
          {
            continue;
          }
          // Depth of its plane over the part of it inside the decal (corners of the overlap, and its corners inside).
          var normal = V3.Cross(b - a, c3 - a);
          if (MathF.Abs(normal.Z) < 1e-9f)
          {
            continue;
          }
          float Z(float x, float y) => a.Z - (normal.X * (x - a.X) + normal.Y * (y - a.Y)) / normal.Z;
          float x0 = Math.Max(lx, -hx), x1 = Math.Min(ux, hx), y0 = Math.Max(ly, -hy), y1 = Math.Min(uy, hy);
          float lo = float.MaxValue, hi = float.MinValue;
          foreach (var z in new[] { Z(x0, y0), Z(x0, y1), Z(x1, y0), Z(x1, y1) })
          {
            var zc = Math.Clamp(z, Math.Min(a.Z, Math.Min(b.Z, c3.Z)), Math.Max(a.Z, Math.Max(b.Z, c3.Z)));
            lo = Math.Min(lo, zc);
            hi = Math.Max(hi, zc);
          }
          // Steeper surface (facing the decal's side, more than 60 degrees off): only where the front face goes.
          looseMin = Math.Min(looseMin, lo);
          looseMax = Math.Max(looseMax, hi);
          if (toward < 0.5f)
          {
            continue;
          }
          zmin = Math.Min(zmin, lo);
          zmax = Math.Max(zmax, hi);
          if (groups != null)
          {
            var key = $"mesh {si} part {(uv.Length == v.Length ? partOf((uv[tr[i]] + uv[tr[i + 1]] + uv[tr[i + 2]]) / 3f)?.ToString() ?? "-" : "-")}";
            var g = groups.TryGetValue(key, out var was2) ? was2 : (N: 0, Lo: float.MaxValue, Hi: float.MinValue);
            groups[key] = (g.N + 1, Math.Min(g.Lo, lo), Math.Max(g.Hi, hi));
          }
          if (hi >= surface - reach && lo <= surface + reach)
          {
            nearMin = Math.Min(nearMin, Math.Max(lo, surface - reach));
            nearMax = Math.Max(nearMax, Math.Min(hi, surface + reach));
          }
          counted++;
        }
      }
      foreach (var (key, g) in groups ?? new())
      {
        _trace!.Add($"counted {key}: {g.N} triangles, {g.Lo * 100f:0.0} to {g.Hi * 100f:0.0} cm");
      }
      if (counted == 0)
      {
        return;
      }
      const float margin = 0.01f;
      // Deeper than a metre and than the decal is wide (God Machines' Titans, Dec 16): only the surface near the one under
      // the centre. Not on anything smaller: a box the size of a unit's depth draws fine, as before 0.11.0.
      if (zmax - zmin > Mathf.Max(DeepCut, size) && nearMax >= nearMin)
      {
        Plugin.Logger.LogInfo($"Decal depth: {(zmax - zmin) * 100f:0} cm of surface under the decal, kept to {(nearMax - nearMin) * 100f:0} cm around the spot");
        zmin = nearMin;
        zmax = nearMax;
      }
      // The game draws a decal only on surface between its box's front face and its centre, whichever way the place
      // faces (Dec 17 tests on an Intercessor's backpack plate, 5 cm decal, 15 cm box: centre 5 cm behind the plate draws,
      // on it or 5 cm in front of it draws nothing). A box centred on a thin surface (a small decal on a flat plate) cut
      // it in half and drew nothing or a sliver: Dan [RC]'s small backpack decals (Dec 17). So: centred as before when
      // that puts the centre behind the surface under the decal, else just behind it; the front face 1 cm in front of
      // the outermost surface, steeper surface included up to half the decal's size further out (the game draws on it
      // too: a resized shoulder icon lost the top of its picture where the pad curves over, Dec 17); at least 15 cm deep.
      var outer = side > 0
        ? Math.Min(zmin, Math.Max(looseMin, zmin - 0.5f * size))
        : Math.Max(zmax, Math.Min(looseMax, zmax + 0.5f * size));
      _trace?.Add($"counted {zmin * 100f:0.0} to {zmax * 100f:0.0} cm, steeper from {looseMin * 100f:0.0} to {looseMax * 100f:0.0} cm, outer {outer * 100f:0.0} cm");
      var mid = 0.5f * (zmin + zmax);
      if (nearMax >= nearMin)
      {
        var behind = (side > 0 ? nearMax : nearMin) + side * margin;
        if ((mid - behind) * side < 0)
        {
          mid = behind;
        }
      }
      var front = outer - side * margin;
      var half = Mathf.Max(MathF.Abs(mid - front), 0.5f * MinDepth);
      mid = front + side * half;
      // Then pushed in or out as far as In and Out put it.
      t.Position += t.Rotation * new Vector3(0, 0, mid + Decals.SinkFor(t));
      Anchors[t.Pointer] = surface - mid;
      t.Scale = new Vector3(t.Scale.x, t.Scale.y, 2 * half);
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
      var saved = new List<(Transform T, Vector3 P, Quaternion R, Vector3 S)>();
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
        saved.Add((b, b.localPosition, b.localRotation, b.localScale));
        order.Add((b, root * binds[i].inverse, depth));
      }
      order.Sort((x, y) => x.Depth.CompareTo(y.Depth));
      foreach (var (t, w, _) in order)
      {
        var at = w.GetColumn(3);
        t.SetPositionAndRotation(new Vector3(at.x, at.y, at.z), w.rotation);
        // Bones with a scale of their own (Mega Stompa, Gargant): the bind pose's.
        var want = w.lossyScale;
        var has = t.lossyScale;
        if (Mathf.Abs(want.x - has.x) > 1e-3f * Mathf.Abs(has.x) || Mathf.Abs(want.y - has.y) > 1e-3f * Mathf.Abs(has.y) || Mathf.Abs(want.z - has.z) > 1e-3f * Mathf.Abs(has.z))
        {
          var l = t.localScale;
          static float To(float l, float want, float has) => Mathf.Abs(has) > 1e-6f ? l * want / has : l;
          t.localScale = new Vector3(To(l.x, want.x, has.x), To(l.y, want.y, has.y), To(l.z, want.z, has.z));
        }
      }
      var mesh = new Mesh();
      smr.BakeMesh(mesh, true);
      foreach (var (t, p, r, k) in saved)
      {
        t.localPosition = p;
        t.localRotation = r;
        if (t.localScale != k)
        {
          t.localScale = k;
        }
      }
      // The mesh as modelled has no scale. God Machines shrinks its Titans in the Painter (Warlord a quarter, Reaver 38 %,
      // Warhound 70 %): the bake carried that on Dec 16 and doesn't on Dec 30 (their 0.2.2), so it is measured.
      var s = smr.transform.lossyScale;
      if (!Unit(s) && Nearest(Size(mesh.vertices, Quaternion.identity), smr.sharedMesh.bounds.size.magnitude, new[] { Vector3.one, s }) != Vector3.one)
      {
        var inv = new Vector3(Mathf.Abs(s.x) > 1e-6f ? 1f / s.x : 1f, Mathf.Abs(s.y) > 1e-6f ? 1f / s.y : 1f, Mathf.Abs(s.z) > 1e-6f ? 1f / s.z : 1f);
        var verts = mesh.vertices;
        for (var i = 0; i < verts.Length; i++)
        {
          verts[i] = Vector3.Scale(verts[i], inv);
        }
        mesh.vertices = verts;
      }
      return mesh;
    }

    static bool Unit(Vector3 s) => Mathf.Abs(s.x - 1f) < 1e-4f && Mathf.Abs(s.y - 1f) < 1e-4f && Mathf.Abs(s.z - 1f) < 1e-4f;

    static Vector3 Size(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> verts, Quaternion turn)
    {
      var rot = new System.Numerics.Quaternion(turn.x, turn.y, turn.z, turn.w);
      V3 lo = new(float.MaxValue), hi = new(float.MinValue);
      foreach (var v in Copy(verts, v => V3.Transform(v, rot)))
      {
        lo = V3.Min(lo, v);
        hi = V3.Max(hi, v);
      }
      return verts.Length == 0 ? Vector3.zero : new Vector3(hi.X - lo.X, hi.Y - lo.Y, hi.Z - lo.Z);
    }

    /// <summary>Which of the scales a bake of this size holds already, next to the model's own length.</summary>
    static Vector3 Nearest(Vector3 size, float wanted, Vector3[] ways)
    {
      var best = ways[0];
      var off = float.MaxValue;
      foreach (var w in ways)
      {
        var len = Vector3.Scale(size, new Vector3(1f / Mathf.Max(1e-6f, Mathf.Abs(w.x)), 1f / Mathf.Max(1e-6f, Mathf.Abs(w.y)), 1f / Mathf.Max(1e-6f, Mathf.Abs(w.z)))).magnitude;
        var d = Mathf.Abs(Mathf.Log(Mathf.Max(1e-6f, len) / Mathf.Max(1e-6f, wanted)));
        if (d < off - 1e-3f)
        {
          off = d;
          best = w;
        }
      }
      return best;
    }

    /// <summary>The longest side of the unit on show as modelled, the space decals are sized in; 0 when there is none.</summary>
    internal static float ModelLength()
    {
      Vector3 lo = Vector3.one * float.MaxValue, hi = Vector3.one * float.MinValue;
      if (Model is { } model)
      {
        foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
        {
          var smr = c.Cast<SkinnedMeshRenderer>();
          if (smr.enabled && smr.sharedMesh is { } mesh)
          {
            lo = Vector3.Min(lo, mesh.bounds.min);
            hi = Vector3.Max(hi, mesh.bounds.max);
          }
        }
      }
      return hi.x > lo.x ? Mathf.Max(hi.x - lo.x, hi.y - lo.y, hi.z - lo.z) : 0f;
    }

    /// <summary>A posed copy's vertices where they are drawn. The copy is made without taking the scale out (BakeMesh with
    /// false): with true it comes as large as modelled, and a shrunk unit (God Machines' Titans) was hit somewhere else
    /// than it's drawn (Dec 30).</summary>
    static V3[] Placed(SkinnedMeshRenderer smr, Mesh posed)
    {
      var p = smr.transform.position;
      var q = smr.transform.rotation;
      var rot = new System.Numerics.Quaternion(q.x, q.y, q.z, q.w);
      var origin = new V3(p.x, p.y, p.z);
      return Copy(posed.vertices, v => V3.Transform(v, rot) + origin);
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
