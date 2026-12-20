using Il2CppInterop.Runtime;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Weapons out of the hands (Andreas, Dec 19: "making a chainsword or bolt rifle invisible similar to the rider/pilot
  /// in/out of their vehicle"). What a figure holds is skinned to a joint of its own on each hand, "att_R_hand" and
  /// "att_L_hand" ("rider_att_R_hand" on a rider), with no weight on the hand itself (the game's files, Dec 19: the
  /// Intercessor's bolt rifle, 2,349 points, and the Assault Intercessor's chainsword and pistol, 1,068 and 762, all on
  /// those joints only). Shrinking that joint to nothing takes the weapon away and leaves the hand. One button cycles
  /// both shown, the right hand's hidden, the left hand's hidden and both hidden (steps a unit has no weapon for are
  /// skipped). Weapons built into an arm (the Terminator's assault cannon, a power fist) have no such joint and stay.
  /// The game strips its models' skeletons; AnimatorUtility.DeoptimizeTransformHierarchy brings this unit's back.
  /// </summary>
  internal static class Weapons
  {
    internal enum Mode { Shown, RightHidden, LeftHidden, Hidden }

    internal static Mode Current { get; private set; }

    static Transform? _model;
    static readonly List<(Transform Joint, bool Left, Vector3 Scale)> Held = new();

    internal static string Label => Current switch
    {
      Mode.RightHidden => "Weapons: right hidden",
      Mode.LeftHidden => "Weapons: left hidden",
      Mode.Hidden => "Weapons: hidden",
      _ => "Weapons: shown",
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
        if (Held.Count == 0)
        {
          _model = null;
          StudioPanel.Say("This unit's weapons are part of its arms: nothing to take out of its hands");
          return;
        }
      }
      var left = Held.Any(h => h.Left);
      var right = Held.Any(h => !h.Left);
      do
      {
        Current = Current switch { Mode.Shown => Mode.RightHidden, Mode.RightHidden => Mode.LeftHidden, Mode.LeftHidden => Mode.Hidden, _ => Mode.Shown };
      }
      // With one hand holding something, the one-hand steps add nothing: shown, hidden.
      while ((Current == Mode.RightHidden && (!right || !left)) || (Current == Mode.LeftHidden && (!left || !right)));
      Hold();
      StudioPanel.Say(Current switch
      {
        Mode.RightHidden => "Right hand's weapon hidden",
        Mode.LeftHidden => "Left hand's weapon hidden",
        Mode.Hidden => Held.Count == 1 ? "Weapon hidden" : "Weapons hidden",
        _ => "Weapons back in hand",
      });
    }

    static void Find()
    {
      var animator = Scene?._animation?._wrappedAnimator?._animator;
      if (animator != null && !animator.hasTransformHierarchy)
      {
        AnimatorUtility.DeoptimizeTransformHierarchy(animator.gameObject);
      }
      Held.Clear();
      foreach (var c in _model!.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
      {
        var t = c.Cast<Transform>();
        var n = t.name.ToLowerInvariant();
        var left = n == "att_l_hand" || n.EndsWith("_att_l_hand");
        if (left || n == "att_r_hand" || n.EndsWith("_att_r_hand"))
        {
          Held.Add((t, left, t.localScale));
        }
      }
      Plugin.Logger.LogInfo($"Weapons: {string.Join(", ", Held.Select(h => h.Joint.name))} on {_model.name}");
    }

    /// <summary>For the dev bridge: the hand joints found on the unit on show.</summary>
    internal static string Describe() => _model == null ? "none found yet (cycle first)"
      : $"{Label} on {_model.name}: " + string.Join(", ", Held.Select(h => $"{h.Joint.name} scale {h.Joint.localScale}"));

    /// <summary>Every frame after the animation (and after Riders): the hidden hands' joints at zero size.</summary>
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
      foreach (var (joint, left, scale) in Held)
      {
        if (joint == null || joint.WasCollected)
        {
          continue;
        }
        var hide = Current == Mode.Hidden || (Current == Mode.RightHidden && !left) || (Current == Mode.LeftHidden && left);
        joint.localScale = hide ? Vector3.zero : scale;
      }
      if (Current == Mode.Shown)
      {
        Held.Clear();
        _model = null;
      }
    }

    internal static void Reset()
    {
      foreach (var (joint, _, scale) in Held)
      {
        if (joint != null && !joint.WasCollected)
        {
          joint.localScale = scale;
        }
      }
      Held.Clear();
      _model = null;
      Current = Mode.Shown;
    }
  }
}
