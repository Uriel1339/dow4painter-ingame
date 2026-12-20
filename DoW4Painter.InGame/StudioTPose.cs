using Il2CppInterop.Runtime;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// T-pose (FentaRino on dow4painter.com/mod, Dec 9: "Add a T-Pose so we can paint the rides separate from the rider";
  /// Andreas, Dec 19: "take another shot at trying to get T-pose to work"). The animation stops where it is and each
  /// figure in the unit is straightened from that pose: hips and chest squared to the front, spine and neck upright,
  /// arms straight out to the sides, legs straight down with the feet kept flat, and the figure raised until its feet are
  /// where they were. Every joint is put back as it was when the T-pose goes off.
  /// The game's skeletons (read from its files, Dec 19) all name their joints the same way, with a prefix for riders and
  /// pilots ("rider_", "pilot_"): Hip_JNT; L_leg_JNT, L_knee_JNT, L_ankle_JNT, L_toe_JNT; spline01_JNT..spline03_JNT,
  /// neck_JNT, head_JNT; L_shoulder_JNT, L_arm_JNT, L_elbow_JNT, L_hand_JNT (R_ likewise); all under root_JNT. A figure
  /// is posed when it has at least one arm (a hip without arms is a mount or a walker's legs, left as they are).
  /// Dec 19 test (Andreas: "t-pose does not work at all"): the first version started from the mesh's bind pose, which
  /// put the Intercessor's skeleton about a metre into the ground (the Dec 9 "sunk" Nob too) and left the joints the
  /// animation doesn't move (pauldrons, helmet) lying on the ground after. It starts from the animated pose now and holds
  /// the joints' local places, so Riders (lift) and Weapons (zero size) still work on top of it.
  /// </summary>
  internal static class TPose
  {
    internal static bool On { get; private set; }

    internal static string Label => On ? "T-pose: on" : "T-pose: off";

    /// <summary>How much of an arm's lift its shoulder helpers (twist joints, pauldrons) follow.</summary>
    const float ShoulderShare = 0.5f;

    static Transform? _model;
    static Animator? _animator;
    /// <summary>Every joint as the animation left it (put back on Off).</summary>
    static readonly List<(Transform T, Vector3 Pos, Quaternion Rot)> Before = new();
    /// <summary>Every joint in the T-pose, held each frame.</summary>
    static readonly List<(Transform T, Vector3 Pos, Quaternion Rot)> Posed = new();
    static string _last = "";

    /// <summary>For the dev bridge: what the last T-pose found and did.</summary>
    internal static string Last => _last;

    sealed class Arm
    {
      public Transform Upper = null!, Lower = null!, Hand = null!;
      /// <summary>A finger's first joint: the hand straightened towards it.</summary>
      public Transform? Finger;
      /// <summary>The hand's weapon point when the animation has put it away from the hand (the Chief Librarian's bolt
      /// pistol in its holster hangs off att_L_hand): it stays with the hips.</summary>
      public Transform? Holster;
      /// <summary>The hand's weapon point (att_L_hand / att_R_hand) when it hangs under the hand.</summary>
      public Transform? Weapon;
      public string Note = "no weapon point";
      public float Side;
      public readonly List<Transform> Helpers = new();
    }

    sealed class Leg
    {
      public Transform Thigh = null!, Knee = null!, Ankle = null!;
      public Transform? Toe;
    }

    sealed class Figure
    {
      public string Prefix = "";
      public Transform Hip = null!;
      public Transform Lift = null!;
      /// <summary>spline01..spline03, straightened; the neck is left bent (an Ork's sticks forward).</summary>
      public readonly List<Transform> Spine = new();
      /// <summary>Looks where it looked (an Ork's head would look at the sky once the back is straight).</summary>
      public Transform? Head;
      public readonly List<Arm> Arms = new();
      public readonly List<Leg> Legs = new();
    }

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
      _animator = Scene?._animation?._wrappedAnimator?._animator;
      if (_animator != null && !_animator.hasTransformHierarchy)
      {
        // The game strips the skeleton from its models ("optimize game objects"): bring the bones back for this one.
        AnimatorUtility.DeoptimizeTransformHierarchy(_animator.gameObject);
      }
      var figures = Figures(model);
      if (figures.Count == 0)
      {
        _animator = null;
        _last = $"no figure with arms on {model.name}";
        Plugin.Logger.LogInfo("T-pose: " + _last);
        StudioPanel.Say("T-pose: this unit has no arms to spread");
        return;
      }
      _model = model;
      if (_animator != null)
      {
        _animator.enabled = false;
      }
      Riders.Undo();
      // Only the skeleton: the bones the meshes follow and the joints. Anything else under the model (the Painter's own
      // pieces) stays free to move.
      var bones = new HashSet<IntPtr>();
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<SkinnedMeshRenderer>(), true))
      {
        foreach (var b in c.Cast<SkinnedMeshRenderer>().bones)
        {
          if (b != null)
          {
            bones.Add(b.Pointer);
          }
        }
      }
      Before.Clear();
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
      {
        var t = c.Cast<Transform>();
        var n = t.name;
        if (t != model && (bones.Contains(t.Pointer) || n.EndsWith("_JNT", StringComparison.OrdinalIgnoreCase)
          || n.StartsWith("att_", StringComparison.OrdinalIgnoreCase) || n.Contains("_att_", StringComparison.OrdinalIgnoreCase)))
        {
          Before.Add((t, t.localPosition, t.localRotation));
        }
      }
      var notes = figures.Select(f => Straighten(model, f)).ToList();
      Posed.Clear();
      foreach (var (t, _, _) in Before)
      {
        Posed.Add((t, t.localPosition, t.localRotation));
      }
      On = true;
      _last = $"{model.name}, up {model.up}: " + string.Join("; ", notes);
      Plugin.Logger.LogInfo("T-pose: " + _last);
      StudioPanel.Say(figures.Count == 1 ? "T-pose: arms out, legs straight. T-pose again to animate it."
        : $"T-pose: {figures.Count} figures posed. T-pose again to animate them.");
    }

    internal static void Off()
    {
      if (!On)
      {
        return;
      }
      On = false;
      // Every joint back where the animation had it, also those the animation never moves (pauldrons, helmet).
      if (_model != null && !_model.WasCollected)
      {
        foreach (var (t, pos, rot) in Before)
        {
          if (t != null && !t.WasCollected)
          {
            t.localPosition = pos;
            t.localRotation = rot;
          }
        }
      }
      if (_animator != null && !_animator.WasCollected)
      {
        _animator.enabled = true;
      }
      _animator = null;
      _model = null;
      Before.Clear();
      Posed.Clear();
    }

    static int Depth(Transform b)
    {
      var depth = 0;
      for (var p = b.parent; p != null; p = p.parent)
      {
        depth++;
      }
      return depth;
    }

    /// <summary>The figures in the model: each hip ("Hip_JNT", "rider_Hip_JNT"...) with the joints named alike.</summary>
    static List<Figure> Figures(Transform model)
    {
      var named = new Dictionary<string, Transform>();
      foreach (var c in model.GetComponentsInChildren(Il2CppType.Of<Transform>(), true))
      {
        var t = c.Cast<Transform>();
        var key = t.name.ToLowerInvariant();
        // The game keeps copies of some joints straight under the model for attachments ("root_JNT", "spline03_JNT",
        // "L_shoulderpauldron_JNT"): the real joint is the deeper one, else the one with more children.
        if (!named.TryGetValue(key, out var had) || Depth(t) > Depth(had) || (Depth(t) == Depth(had) && t.childCount > had.childCount))
        {
          named[key] = t;
        }
      }
      Transform? Get(string name) => named.TryGetValue(name, out var t) ? t : null;
      var list = new List<Figure>();
      foreach (var (name, hip) in named)
      {
        if (!name.EndsWith("hip_jnt"))
        {
          continue;
        }
        var prefix = name[..^"hip_jnt".Length];
        // A mech's own "L_hip_JNT" is no figure's hip.
        if (prefix.EndsWith("l_") || prefix.EndsWith("r_"))
        {
          continue;
        }
        var f = new Figure { Prefix = prefix, Hip = hip };
        foreach (var s in new[] { "l_", "r_" })
        {
          if (Get(prefix + s + "arm_jnt") is { } upper && Get(prefix + s + "elbow_jnt") is { } lower && Get(prefix + s + "hand_jnt") is { } hand
            && lower.IsChildOf(upper) && hand.IsChildOf(lower))
          {
            var arm = new Arm { Upper = upper, Lower = lower, Hand = hand, Side = s == "l_" ? -1f : 1f };
            if ((Get(prefix + s + "middle_01_jnt") ?? Get(prefix + s + "index_01_jnt")) is { } finger && finger.IsChildOf(hand))
            {
              arm.Finger = finger;
            }
            // Put away: far from the hand and nearer the hips than the hand (the Librarian's pistol, about half a metre
            // from his left hand at his right hip). Held weapons sit at or near their hand (a staff's or rifle's grip
            // point can be some way off it: Dec 19, 0.1 m made the Intercessor's rifle and the Librarian's staff stay
            // behind, "a downstep").
            if (Get(prefix + "att_" + s + "hand") is { } att && att.IsChildOf(hand))
            {
              arm.Weapon = att;
              var fromHand = Vector3.Distance(att.position, hand.position);
              var fromHips = Vector3.Distance(att.position, hip.position);
              arm.Note = FormattableString.Invariant($"{att.name} {fromHand:0.00} m from the hand, {fromHips:0.00} m from the hips");
              if (fromHand > 0.25f && fromHips < fromHand)
              {
                arm.Holster = att;
                arm.Note += ": put away";
              }
            }
            // Joints that soften the shoulder but hang off the spine or the collar bone, not the arm.
            foreach (var (n, t) in named)
            {
              if (n.StartsWith(prefix + s) && (n.Contains("shouldertwist") || n.Contains("pauldron")) && !t.IsChildOf(upper))
              {
                arm.Helpers.Add(t);
              }
            }
            f.Arms.Add(arm);
          }
          if (Get(prefix + s + "leg_jnt") is { } thigh && Get(prefix + s + "knee_jnt") is { } knee && Get(prefix + s + "ankle_jnt") is { } ankle
            && knee.IsChildOf(thigh) && ankle.IsChildOf(knee))
          {
            f.Legs.Add(new Leg { Thigh = thigh, Knee = knee, Ankle = ankle, Toe = Get(prefix + s + "toe_jnt") });
          }
        }
        if (f.Arms.Count == 0)
        {
          continue;
        }
        foreach (var n in new[] { "spline01_jnt", "spline02_jnt", "spline03_jnt" })
        {
          if (Get(prefix + n) is { } t && (f.Spine.Count == 0 || t.IsChildOf(f.Spine[^1])))
          {
            f.Spine.Add(t);
          }
        }
        if (Get(prefix + "head_jnt") is { } head && (f.Spine.Count == 0 || head.IsChildOf(f.Spine[^1])))
        {
          f.Head = head;
        }
        // Raised as a whole: the joint the hip and the spine share ("root_JNT", "rider_root_JNT"), else the hip.
        var lift = Get(prefix + "root_jnt");
        if (lift == null || !hip.IsChildOf(lift) || (f.Spine.Count > 0 && !f.Spine[0].IsChildOf(lift)))
        {
          lift = hip;
          while (f.Spine.Count > 0 && !f.Spine[0].IsChildOf(lift) && lift.parent != null && lift.parent != model)
          {
            lift = lift.parent;
          }
        }
        f.Lift = lift;
        list.Add(f);
      }
      // Outer figures first (a rider's joints sit under the mount's root).
      list.Sort((a, b) => Depth(a.Hip).CompareTo(Depth(b.Hip)));
      return list;
    }

    /// <summary>Turns a joint so the point that follows it lies along a direction.</summary>
    static Quaternion Aim(Transform joint, Vector3 next, Vector3 dir)
    {
      var now = next - joint.position;
      if (now.sqrMagnitude < 1e-8f || dir.sqrMagnitude < 1e-8f)
      {
        return Quaternion.identity;
      }
      var turn = Quaternion.FromToRotation(now, dir);
      joint.rotation = turn * joint.rotation;
      return turn;
    }

    /// <summary>Turns a joint about the up axis so the line between its left-hand and right-hand points runs across the
    /// model (hips and chest facing the front). Turns by less than a quarter, whichever way the model faces.</summary>
    static Quaternion Square(Transform joint, Vector3 left, Vector3 right, Vector3 up, Vector3 side)
    {
      var across = Vector3.ProjectOnPlane(left - right, up);
      var want = Vector3.ProjectOnPlane(side, up);
      if (across.sqrMagnitude < 1e-6f || want.sqrMagnitude < 1e-6f)
      {
        return Quaternion.identity;
      }
      if (Vector3.Dot(across, want) < 0f)
      {
        want = -want;
      }
      var turn = Quaternion.AngleAxis(Vector3.SignedAngle(across, want, up), up);
      joint.rotation = turn * joint.rotation;
      return turn;
    }

    /// <summary>One figure into the T-pose; returns what was done, for the log.</summary>
    static string Straighten(Transform model, Figure f)
    {
      // The stage is level: up is the world's up whatever the model's own axes are (a model exported lying down and
      // stood up by its parent would aim the spine forward). Across is the model's side, levelled.
      var up = Vector3.up;
      var right = Vector3.ProjectOnPlane(model.right, up);
      if (right.sqrMagnitude < 0.1f)
      {
        right = Vector3.ProjectOnPlane(model.forward, up);
      }
      right.Normalize();
      float Height(Vector3 p) => p.y;
      float Feet() => f.Legs.Count == 0 ? float.NaN
        : f.Legs.Min(l => Mathf.Min(Height(l.Ankle.position), l.Toe != null ? Height(l.Toe.position) : float.MaxValue));
      var before = Feet();
      var feet = f.Legs.Select(l => l.Ankle.rotation).ToList();
      // The front: across the model, the way the toes point.
      var fwd = Vector3.Cross(right, up);
      var toes = Vector3.zero;
      foreach (var leg in f.Legs)
      {
        if (leg.Toe != null)
        {
          toes += Vector3.ProjectOnPlane(leg.Toe.position - leg.Ankle.position, up);
        }
      }
      if (Vector3.Dot(toes.sqrMagnitude > 1e-6f ? toes : model.forward, fwd) < 0f)
      {
        fwd = -fwd;
      }
      // Put-away weapons where they hang on the hips.
      var holsters = f.Arms.Where(a => a.Holster != null).Select(a => (a.Holster!,
        Quaternion.Inverse(f.Hip.rotation) * (a.Holster!.position - f.Hip.position), Quaternion.Inverse(f.Hip.rotation) * a.Holster.rotation)).ToList();

      // Hips square to the front (the feet turn with them).
      var hipTurn = Quaternion.identity;
      var l0 = f.Legs.FirstOrDefault(l => l.Thigh.name.Contains("L_", StringComparison.OrdinalIgnoreCase));
      var r0 = f.Legs.FirstOrDefault(l => l != l0);
      if (l0 != null && r0 != null)
      {
        hipTurn = Square(f.Hip, l0.Thigh.position, r0.Thigh.position, up, right);
      }

      var la = f.Arms.FirstOrDefault(a => a.Side < 0);
      var ra = f.Arms.FirstOrDefault(a => a.Side > 0);
      // The upper body upright (Dec 19, fifth try). Third try: the chest (spline03) wasn't aimed (it has no spine joint
      // after it), so it kept the animation's lean and the shoulders slumped. Fourth try: the bind pose's turns bent
      // every figure forward in game. Now each spine joint aims at the next, the chest at the neck and the neck at the
      // head, all straight up; the chest is squared to the front; the head keeps the turn it had (an Ork's would look at
      // the sky if it were aimed too).
      var head = f.Head?.rotation;
      var chain = new List<Transform>(f.Spine);
      if (f.Head != null && f.Spine.Count > 0 && f.Head.IsChildOf(f.Spine[^1]))
      {
        if (f.Head.parent is { } neck && neck != f.Spine[^1] && neck.IsChildOf(f.Spine[^1]))
        {
          chain.Add(neck);
        }
        chain.Add(f.Head);
      }
      var chest = la != null && ra != null ? f.Spine.LastOrDefault(s => la.Upper.IsChildOf(s) && ra.Upper.IsChildOf(s)) : null;
      for (var i = 0; i + 1 < chain.Count; i++)
      {
        Aim(chain[i], chain[i + 1].position, up);
        if (chain[i] == chest)
        {
          Square(chest, la!.Upper.position, ra!.Upper.position, up, right);
        }
      }
      if (chest != null && !chain.Take(chain.Count - 1).Contains(chest))
      {
        Square(chest, la!.Upper.position, ra!.Upper.position, up, right);
      }
      if (f.Head != null && head is { } headTurn)
      {
        f.Head.rotation = headTurn;
      }
      // Weapons held in a hand keep the turn they had (Dec 19, Andreas: the Chief Librarian's staff "goes through his
      // arm" once the arm was straightened along it).
      var held = f.Arms.Select(a => (a, Point: a.Weapon is { } w && a.Holster == null ? w : null)).Where(x => x.Point != null)
        .Select(x => (x.Point!, x.Point!.rotation)).ToList();
      var how = $"upright through {chain.Count} joints";

      foreach (var arm in f.Arms)
      {
        // The side from where the arm is, the name's side if it sits centred.
        var side = Vector3.Dot(arm.Upper.position - f.Hip.position, right);
        var out_ = right * (Mathf.Abs(side) > 0.01f ? Mathf.Sign(side) : arm.Side);
        var pivot = arm.Upper.position;
        var upper = arm.Lower.position - arm.Upper.position;
        var lower = arm.Hand.position - arm.Lower.position;
        var hinge = Vector3.Cross(upper, lower);
        var turn = Aim(arm.Upper, arm.Lower.position, out_);
        // The arm rolled so the elbow bends the way it does in a T-pose (forearm forward, elbow back), else the aim
        // leaves it twisted. Only when the elbow was bent enough to tell its axis.
        if (hinge.sqrMagnitude > 0.04f * upper.sqrMagnitude * lower.sqrMagnitude)
        {
          var now = Vector3.ProjectOnPlane(turn * hinge, out_);
          if (now.sqrMagnitude > 1e-10f)
          {
            arm.Upper.rotation = Quaternion.AngleAxis(Vector3.SignedAngle(now, Vector3.Cross(out_, fwd), out_), out_) * arm.Upper.rotation;
          }
        }
        Aim(arm.Lower, arm.Hand.position, out_);
        if (arm.Finger != null)
        {
          Aim(arm.Hand, arm.Finger.position, out_);
        }
        var share = Quaternion.Slerp(Quaternion.identity, turn, ShoulderShare);
        foreach (var h in arm.Helpers)
        {
          h.SetPositionAndRotation(pivot + share * (h.position - pivot), share * h.rotation);
        }
      }

      foreach (var (t, rot) in held)
      {
        t.rotation = rot;
      }

      for (var i = 0; i < f.Legs.Count; i++)
      {
        var leg = f.Legs[i];
        Aim(leg.Thigh, leg.Knee.position, -up);
        Aim(leg.Knee, leg.Ankle.position, -up);
        // Feet as they stood (flat on the ground), turned with the hips.
        leg.Ankle.rotation = hipTurn * feet[i];
      }
      foreach (var (t, pos, rot) in holsters)
      {
        t.SetPositionAndRotation(f.Hip.position + f.Hip.rotation * pos, f.Hip.rotation * rot);
      }

      var lifted = 0f;
      var after = Feet();
      // Feet back on the ground they stood on (straight legs reach lower than bent ones).
      if (!float.IsNaN(after) && !float.IsNaN(before) && Mathf.Abs(before - after) > 0.001f)
      {
        lifted = before - after;
        f.Lift.position += up * lifted;
      }
      return $"{(f.Prefix == "" ? "figure" : f.Prefix.TrimEnd('_'))}: {f.Arms.Count} arm(s), {f.Legs.Count} leg(s), "
        + $"{f.Spine.Count} spine joint(s), upper body {how}, {holsters.Count} put-away weapon(s), {held.Count} held [{string.Join(", ", f.Arms.Select(a => a.Note))}], "
        + $"front {fwd}, feet {before:0.00} m -> {after:0.00} m, "
        + $"raised {lifted:0.00} m by {f.Lift.name}";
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
        var p = model.InverseTransformPoint(t.position);
        lines.Add(new string(' ', depth * 2) + t.name + $" ({t.childCount}) at ({p.x:0.00}, {p.y:0.00}, {p.z:0.00})");
        for (var i = 0; i < t.childCount; i++)
        {
          Walk(t.GetChild(i), depth + 1);
        }
      }
      Walk(model, 0);
      return string.Join("\n", lines);
    }

    /// <summary>Every frame while on, after the game's update: each joint's place under its parent (a parent Riders
    /// lifted carries its rider along; sizes are left to Riders and Weapons).</summary>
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
      foreach (var (t, pos, rot) in Posed)
      {
        if (t != null && !t.WasCollected)
        {
          t.localPosition = pos;
          t.localRotation = rot;
        }
      }
    }
  }
}
