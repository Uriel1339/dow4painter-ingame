using Il2CppInterop.Runtime;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// T-pose (FentaRino on dow4painter.com/mod, Dec 9: "Add a T-Pose so we can paint the rides separate from the rider"):
  /// the unit in its bind pose, the pose its mesh was modelled in, with its animation stopped. Riders sit apart from their
  /// bikes and mounts and arms leave the body, so every part can be clicked and painted. Every bone goes where the mesh's
  /// bind pose puts it (bone = renderer * inverse(bindpose)), each frame after the game's update, parents first.
  /// </summary>
  internal static class TPose
  {
    internal static bool On { get; private set; }

    static Transform? _model;
    static Animator? _animator;
    static readonly List<(Transform Bone, Matrix4x4 World, int Depth)> Bones = new();

    internal static void Toggle()
    {
      if (On)
      {
        Off();
        StudioPanel.Say("T-pose off: the unit moves again");
      }
      else
      {
        Start();
      }
    }

    static void Start()
    {
      var model = Model;
      if (model == null)
      {
        StudioPanel.Say("No model on show");
        return;
      }
      _model = model;
      _animator = Scene?._animation?._wrappedAnimator?._animator;
      Collect();
      if (Bones.Count == 0 && _animator != null && !_animator.hasTransformHierarchy)
      {
        // The game strips the skeleton from its models ("optimize game objects"): bring the bones back for this one.
        AnimatorUtility.DeoptimizeTransformHierarchy(_animator.gameObject);
        Collect();
      }
      Plugin.Logger.LogInfo($"T-pose: {Bones.Count} bones on {model.name}");
      if (Bones.Count == 0)
      {
        _model = null;
        StudioPanel.Say("This unit has no bones to pose");
        return;
      }
      if (_animator != null)
      {
        _animator.enabled = false;
      }
      On = true;
      Hold();
      StudioPanel.Say("T-pose: the unit as it was modelled. T-pose again to animate it.");
    }

    internal static void Off()
    {
      if (!On)
      {
        return;
      }
      On = false;
      if (_animator != null && !_animator.WasCollected)
      {
        _animator.enabled = true;
      }
      _animator = null;
      _model = null;
      Bones.Clear();
    }

    /// <summary>The bind pose of every skinned mesh under the model, in world space for the model as it stands now.</summary>
    static void Collect()
    {
      Bones.Clear();
      var seen = new HashSet<IntPtr>();
      foreach (var c in _model!.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), true))
      {
        var smr = c.Cast<SkinnedMeshRenderer>();
        var mesh = smr.sharedMesh;
        var bones = smr.bones;
        if (mesh == null || bones == null)
        {
          continue;
        }
        var binds = mesh.bindposes;
        var toLocal = _model.worldToLocalMatrix * smr.transform.localToWorldMatrix;
        for (var i = 0; i < bones.Length && i < binds.Length; i++)
        {
          var b = bones[i];
          if (b == null || !seen.Add(b.Pointer))
          {
            continue;
          }
          var depth = 0;
          for (var p = b.parent; p != null; p = p.parent)
          {
            depth++;
          }
          // Kept relative to the model, so the Painter can still turn it.
          Bones.Add((b, toLocal * binds[i].inverse, depth));
        }
      }
      Bones.Sort((a, b) => a.Depth.CompareTo(b.Depth));
    }

    /// <summary>For the dev bridge: the unit's skeleton (brought back if the game stripped it), as an indented list.</summary>
    internal static string DescribeBones(int maxDepth)
    {
      var model = Model;
      var animator = Scene?._animation?._wrappedAnimator?._animator;
      if (model == null)
      {
        return "no model";
      }
      if (animator != null && !animator.hasTransformHierarchy)
      {
        AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject);
      }
      var lines = new List<string>();
      void Walk(Transform t, int depth)
      {
        if (depth > maxDepth || lines.Count > 400)
        {
          return;
        }
        lines.Add(new string(' ', depth * 2) + t.name + $" ({t.childCount})");
        for (var i = 0; i < t.childCount; i++)
        {
          Walk(t.GetChild(i), depth + 1);
        }
      }
      Walk(model, 0);
      return string.Join("\n", lines);
    }

    /// <summary>Every frame while on, after the game's update.</summary>
    internal static void Hold()
    {
      if (!On)
      {
        return;
      }
      if (_model == null || _model.WasCollected || Model != _model)
      {
        // Another unit: it animates as usual.
        Off();
        return;
      }
      var root = _model.localToWorldMatrix;
      foreach (var (bone, local, _) in Bones)
      {
        if (bone == null || bone.WasCollected)
        {
          continue;
        }
        var w = root * local;
        var at = w.GetColumn(3);
        bone.SetPositionAndRotation(new Vector3(at.x, at.y, at.z), w.rotation);
      }
    }
  }
}
