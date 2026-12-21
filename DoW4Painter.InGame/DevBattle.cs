using Il2CppInterop.Runtime;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>Dev bridge in battles: "battlecam name" points the battle camera at the first active object whose name
/// contains name (or at "x,z"); "battlefind name" lists those objects: components, or materials and textures.</summary>
internal static class DevBattle
{
  static List<Transform> Matching(string name, int max)
  {
    var found = new List<Transform>();
    foreach (var o in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<Transform>(), FindObjectsSortMode.None))
    {
      var r = o.TryCast<Transform>();
      if (r == null || !r.gameObject.activeInHierarchy || !(r.name ?? "").Contains(name, StringComparison.OrdinalIgnoreCase))
      {
        continue;
      }
      found.Add(r);
      if (found.Count >= max)
      {
        break;
      }
    }
    return found;
  }

  internal static string Cam(string arg)
  {
    var cam = UnityEngine.Object.FindObjectOfType<KingArt.Cameras.RTS.RTSCamera>();
    if (cam == null)
    {
      return "no battle camera";
    }
    Vector3 at;
    // "x,z zoom" or "name zoom": zoom is the camera's raw zoom (SetZoomRaw), logged before and after.
    var words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var zoom = "";
    if (words.Length > 1 && float.TryParse(words[^1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z0))
    {
      zoom = $", zoom {cam.ZoomValueRaw:0.###} -> {z0}";
      cam.SetZoomRaw(z0);
      arg = string.Join(" ", words.Take(words.Length - 1));
    }
    var xz = arg.Split(',');
    if (xz.Length == 2 && float.TryParse(xz[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x)
      && float.TryParse(xz[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z))
    {
      at = new Vector3(x, 0f, z);
    }
    else
    {
      var r = Matching(arg, 1).FirstOrDefault();
      if (r == null)
      {
        return "nothing shown named " + arg;
      }
      at = r.position;
      arg = PathOf(r);
    }
    // The view stayed at the map's corner (Dec 21): the real mouse sits at the screen's edge, and edge scrolling pulled
    // the camera back every frame. The bridge turns edge scrolling off for this battle's camera, then sets the position.
    var all = new List<string>();
    foreach (var o in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<KingArt.Cameras.RTS.RTSCamera>(), FindObjectsSortMode.None))
    {
      var c = o.TryCast<KingArt.Cameras.RTS.RTSCamera>();
      if (c == null)
      {
        continue;
      }
      var before = c.CameraPosition;
      c.EdgeScrollSpeedModifier = 0f;
      c.RemoveFocusTarget();
      c.SetPosition(at, true);
      c.FocusOnPosition(at, true);
      all.Add($"{PathOf(c.transform)} enabled={c.enabled && c.gameObject.activeInHierarchy} bounds={(c._hasCameraBounds ? c.CameraBounds.ToString() : "-")} {before} -> {c.CameraPosition}");
    }
    var main = Camera.main;
    return $"camera on {arg} at {at}{zoom} (zoom now {cam.ZoomValueRaw:0.###}, distance {cam.CurrentZoomDistance:0.#})\n"
      + string.Join("\n", all) + $"\nmain {(main != null ? PathOf(main.transform) + " at " + main.transform.position : "none")}";
  }

  internal static string Find(string name)
  {
    var lines = new List<string>();
    // "name/r": the renderers under the first match.
    var under = name.EndsWith("/r", StringComparison.Ordinal);
    var found = Matching(under ? name[..^2] : name, under ? 1 : 20);
    if (under && found.Count > 0)
    {
      found = found[0].GetComponentsInChildren<Renderer>(true).Select(x => x.transform).ToList();
    }
    foreach (var obj in found)
    {
      var r = obj.GetComponent<Renderer>();
      if (r == null)
      {
        var comps = obj.GetComponents<Component>();
        lines.Add($"{PathOf(obj)} at {obj.position}, {obj.childCount} children [{string.Join(", ", Enumerable.Range(0, comps.Length).Select(i => comps[i]?.GetIl2CppType().Name ?? "?"))}]");
        continue;
      }
      var mats = r.sharedMaterials;
      var parts = new List<string>();
      for (var i = 0; mats != null && i < mats.Length; i++)
      {
        var m = mats[i];
        if (m == null)
        {
          continue;
        }
        var tex = new List<string>();
        foreach (var p in m.GetTexturePropertyNames())
        {
          var t = m.GetTexture(p);
          if (t != null)
          {
            tex.Add($"{p}={t.name}");
          }
        }
        parts.Add($"{m.name} ({m.shader?.name}; {string.Join(", ", tex.Take(8))})");
      }
      lines.Add($"{PathOf(r.transform)} [{r.GetIl2CppType().Name}] at {r.bounds.center}: {string.Join(" | ", parts)}");
    }
    return lines.Count == 0 ? "nothing shown named " + name : string.Join("\n", lines);
  }

  /// <summary>"battlelod name": the LOD entries of the first match (renderer, material, the Painter data each LOD bakes from).</summary>
  internal static string Lod(string name)
  {
    var t = Matching(name, 1).FirstOrDefault();
    if (t == null)
    {
      return "nothing shown named " + name;
    }
    var ctl = t.GetComponentInChildren<KingArt.Dow.Pool.ModelLODController>(true);
    if (ctl == null)
    {
      return PathOf(t) + ": no ModelLODController";
    }
    var lines = new List<string> { $"{PathOf(t)}: {ctl.Count} entries" };
    var entries = ctl._entries;
    for (var i = 0; entries != null && i < entries.Length; i++)
    {
      var e = entries[i];
      if (e == null)
      {
        continue;
      }
      lines.Add($" entry {i}: renderer {e._renderer?.name}, material {e._material?.name} ({e._material?.shader?.name}), override {e._override?.name}, render texture {e._renderTexture != null}, {e.Count} descriptors");
      for (var j = 0; j < e.Count; j++)
      {
        var d = e[(byte)j];
        var m = d.Material;
        lines.Add($"  LOD {d.LOD}: prefab valid {d.IsValid}, painter data {(m == null ? "none" : $"{m.RuntimeKey?.ToString()} valid {m.RuntimeKeyIsValid()} index {m.Index} size {m.ByteSize}")}");
      }
    }
    return string.Join("\n", lines);
  }

  static string PathOf(Transform t)
  {
    var names = new List<string>();
    for (var x = t; x != null && names.Count < 8; x = x.parent)
    {
      names.Add(x.name);
    }
    names.Reverse();
    return string.Join("/", names);
  }
}
