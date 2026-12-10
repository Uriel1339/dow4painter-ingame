using Il2CppInterop.Runtime;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Riders apart from their rides (FentaRino on dow4painter.com/mod, Dec 9: "Add a T-Pose so we can paint the rides
  /// separate from the rider"). The models' bind poses keep riders seated (Dec 9 test), but each rider is its own branch of
  /// the skeleton: a "*_root_JNT" bone with a hip under the unit's root_JNT (beastboy_root_JNT and gretchin_root_JNT on the
  /// Squighog Boy, bboss_root_JNT on the Squigosaur, pilot_root_JNT on the Deffkopta). One button cycles seated, lifted
  /// (the riders raised above the mount, still animating) and hidden (riders scaled to nothing, the whole mount free).
  /// The game strips its models' skeletons; AnimatorUtility.DeoptimizeTransformHierarchy brings this unit's back.
  /// </summary>
  internal static class Riders
  {
    internal enum Mode { Seated, Lifted, Hidden }

    internal static Mode Current { get; private set; }

    static Transform? _model;
    static float _lift;
    static int? _torn;
    static readonly List<Transform> Roots = new();
    static readonly Dictionary<IntPtr, (Vector3 Set, Vector3 Offset, Vector3 Scale)> Applied = new();

    internal static string Label => Current switch
    {
      Mode.Lifted => "Riders: lifted",
      Mode.Hidden => "Riders: hidden",
      _ => "Riders: seated",
    };

    internal static void Cycle()
    {
      var model = Model;
      if (model == null)
      {
        StudioPanel.Say("No model on show");
        return;
      }
      if (model != _model)
      {
        Reset();
        _model = model;
        Find();
        if (Roots.Count == 0)
        {
          _model = null;
          StudioPanel.Say("This unit has no riders");
          return;
        }
      }
      Current = Current switch { Mode.Seated => Mode.Lifted, Mode.Lifted => Mode.Hidden, _ => Mode.Seated };
      // A rider built into its mount tears it when lifted (Andreas, Dec 10: the Invictor's pilot pulled the cockpit up
      // into long strands); such riders go straight to hidden.
      if (Current == Mode.Lifted && (_torn ??= Torn()) > 30)
      {
        Current = Mode.Hidden;
        StudioPanel.Say("This rider is built into its mount, so it can't be lifted: hidden instead");
        return;
      }
      StudioPanel.Say(Current switch
      {
        Mode.Lifted => $"{Roots.Count} rider(s) lifted off the mount",
        Mode.Hidden => "Riders hidden: the mount on its own",
        _ => "Riders back in the saddle",
      });
    }

    static void Find()
    {
      var animator = Scene?._animation?._wrappedAnimator?._animator;
      if (animator != null && !animator.hasTransformHierarchy)
      {
        AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject);
      }
      Roots.Clear();
      foreach (var c in _model!.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
      {
        var t = c.Cast<Transform>();
        if (t.name.EndsWith("_root_JNT") && t.name != "root_JNT" && HasHip(t))
        {
          Roots.Add(t);
        }
      }
      // A rider's height above the mount: most of the unit's own height.
      var height = 2f;
      foreach (var c in _model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true))
      {
        var r = c.Cast<Renderer>();
        if (r.enabled)
        {
          height = Mathf.Max(height, r.bounds.size.y);
        }
      }
      _lift = 0.55f * height;
      Plugin.Logger.LogInfo($"Riders: {string.Join(", ", Roots.Select(r => r.name))} on {_model.name}, lift {_lift:0.0} m");
    }

    /// <summary>Points of the model that would follow a lifted rider only partly (skinned to the rider and the mount),
    /// counted by baking the model seated and lifted.</summary>
    static int Torn()
    {
      var torn = 0;
      var lift = _model!.up * _lift;
      var a = new Mesh();
      var b = new Mesh();
      try
      {
        foreach (var c in _model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), false))
        {
          var smr = c.Cast<SkinnedMeshRenderer>();
          if (!smr.enabled || smr.sharedMesh == null)
          {
            continue;
          }
          smr.BakeMesh(a, true);
          foreach (var t in Roots)
          {
            t.position += lift;
          }
          smr.BakeMesh(b, true);
          foreach (var t in Roots)
          {
            t.position -= lift;
          }
          var va = a.vertices;
          var vb = b.vertices;
          var full = _lift / Mathf.Max(1e-4f, smr.transform.lossyScale.y);
          for (var i = 0; i < va.Length && i < vb.Length; i++)
          {
            var r = Vector3.Distance(va[i], vb[i]) / full;
            if (r > 0.1f && r < 0.9f)
            {
              torn++;
            }
          }
        }
      }
      finally
      {
        UnityEngine.Object.Destroy(a);
        UnityEngine.Object.Destroy(b);
      }
      Plugin.Logger.LogInfo($"Riders: {torn} points of {_model.name} would tear when lifted");
      return torn;
    }

    static bool HasHip(Transform t)
    {
      for (var i = 0; i < t.childCount; i++)
      {
        if (t.GetChild(i).name.Contains("Hip", StringComparison.OrdinalIgnoreCase))
        {
          return true;
        }
      }
      return false;
    }

    /// <summary>Back to seated, for a new unit or when the Painter closes.</summary>
    internal static void Reset()
    {
      foreach (var t in Roots)
      {
        if (t != null && !t.WasCollected && Applied.TryGetValue(t.Pointer, out var a))
        {
          t.position -= a.Offset;
          t.localScale = a.Scale;
        }
      }
      Roots.Clear();
      Applied.Clear();
      _torn = null;
      Current = Mode.Seated;
      _model = null;
    }

    /// <summary>Every frame after the game's update: the riders where the mode puts them.</summary>
    internal static void Hold()
    {
      if (_model == null)
      {
        return;
      }
      if (_model.WasCollected || Model != _model)
      {
        Reset();
        return;
      }
      var offset = Current == Mode.Lifted ? _model.up * _lift : Vector3.zero;
      foreach (var t in Roots)
      {
        if (t == null || t.WasCollected)
        {
          continue;
        }
        var had = Applied.TryGetValue(t.Pointer, out var a);
        // Where the animation put the bone this frame (a bone it doesn't move still carries last frame's offset).
        var basePos = had && (t.position - a.Set).sqrMagnitude < 1e-8f ? t.position - a.Offset : t.position;
        var scale = had ? a.Scale : t.localScale;
        t.position = basePos + offset;
        t.localScale = Current == Mode.Hidden ? Vector3.zero : scale;
        Applied[t.Pointer] = (t.position, offset, scale);
      }
      if (Current == Mode.Seated)
      {
        Roots.Clear();
        Applied.Clear();
        _model = null;
      }
    }
  }
}
