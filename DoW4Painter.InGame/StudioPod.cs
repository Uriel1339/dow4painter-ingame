using Il2CppInterop.Runtime;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// A closed drop pod in the Painter (Discord, Dec 10: "Can anyone check if with Uriel mod you can have closed drop pods
  /// on painter?"). The Painter shows the landed pod with its doors down, and its animations only aim and fire the storm
  /// bolter, so the doors (door_01_JNT ... door_05_JNT under root_JNT) are swung up here every frame after the
  /// animation: each door turns about its hinge until it stands upright, leaning a little to the centre (Lean). Open again puts the doors back as the animation has them.
  /// </summary>
  internal static class Pod
  {
    static Transform? _model;
    static readonly List<(Transform Door, Quaternion Open)> Doors = new();
    static Transform? _apex;
    internal static bool Closed { get; private set; }

    /// <summary>How far the closed doors lean in, in degrees (dev bridge "podlean").</summary>
    internal static float Lean = 12f;

    /// <summary>The unit on show has doors to close (a drop pod).</summary>
    internal static bool Has
    {
      get
      {
        var m = Model;
        if (m != _model)
        {
          Find(m);
        }
        return Doors.Count > 0;
      }
    }

    internal static string Label => Closed ? "Doors: closed" : "Doors: open";

    static void Find(Transform? model)
    {
      Closed = false;
      Doors.Clear();
      _apex = null;
      _model = model;
      if (model == null)
      {
        return;
      }
      var animator = Scene?._animation?._wrappedAnimator?._animator;
      if (animator != null && !animator.hasTransformHierarchy)
      {
        AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject);
      }
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
      {
        var t = c.Cast<Transform>();
        if (t.name.StartsWith("door_") && t.name.EndsWith("_JNT"))
        {
          Doors.Add((t, t.localRotation));
        }
        else if (t.name == "eff_topengine")
        {
          _apex = t;
        }
      }
    }

    internal static void Toggle()
    {
      if (!Has)
      {
        StudioPanel.Say("This unit has no doors to close");
        return;
      }
      Closed = !Closed;
      if (!Closed)
      {
        foreach (var (door, open) in Doors)
        {
          if (door != null && !door.WasCollected)
          {
            door.localRotation = open;
          }
        }
      }
      StudioPanel.Say(Closed ? "Doors closed" : "Doors open");
    }

    /// <summary>Every frame after the animation: the doors swung up to the top engine while closed.</summary>
    internal static void Hold()
    {
      if (!Closed)
      {
        return;
      }
      if (_model == null || _model.WasCollected || Model != _model)
      {
        Find(Model);
        return;
      }
      var root = Doors.Count > 0 ? Doors[0].Door.parent : null;
      var apex = _apex != null && !_apex.WasCollected ? _apex.position : root != null ? root.position + root.up * 6f : Vector3.zero;
      foreach (var (door, open) in Doors)
      {
        if (door == null || door.WasCollected)
        {
          continue;
        }
        // From the open pose each frame, so the turn never builds up.
        door.localRotation = open;
        var along = DoorDirection(door);
        // Upright with a slight lean to the centre, as the pod's walls between its fins (aimed at the top engine they
        // leaned in so far that they crossed, Dec 10).
        var centre = root != null ? root.position : apex;
        var inward = centre - door.position;
        inward.y = 0;
        var up = root != null ? root.up : Vector3.up;
        var want = inward.sqrMagnitude > 1e-6f ? up * Mathf.Cos(Lean * Mathf.Deg2Rad) + inward.normalized * Mathf.Sin(Lean * Mathf.Deg2Rad) : up;
        if (along.sqrMagnitude < 1e-6f || want.sqrMagnitude < 1e-6f)
        {
          continue;
        }
        door.rotation = Quaternion.FromToRotation(along, want) * door.rotation;
      }
    }

    /// <summary>Which way a door runs from its hinge: towards its child joint, else along its longest bone axis away
    /// from the pod's centre.</summary>
    static Vector3 DoorDirection(Transform door)
    {
      if (door.childCount > 0)
      {
        var d = door.GetChild(0).position - door.position;
        if (d.sqrMagnitude > 1e-4f)
        {
          return d;
        }
      }
      var centre = door.parent != null ? door.parent.position : Vector3.zero;
      var outward = door.position - centre;
      outward.y = 0;
      return outward;
    }
  }
}
