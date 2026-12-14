using HarmonyLib;
using UnityEngine;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Ctrl + right-drag tilts the model on show forward and back, so its underside shows without the free camera (Andreas,
  /// Dec 13: players expect to turn the model that way). Uses the Painter's own puppet rotation (pitch and yaw); Level
  /// puts it upright again at the yaw it has.
  /// </summary>
  [HarmonyPatch]
  internal static class Tilt
  {
    internal static bool Enabled = true;
    internal static bool Active { get; private set; }
    static Vector2 _last;
    static float _pitch;
    static Transform? _model;
    static int _frames;
    static float _moved;

    /// <summary>Degrees per pixel of mouse movement.</summary>
    const float Speed = 0.35f;

    internal static string Label => !Enabled ? "Tilt: off" : Active ? "Tilting…" : _pitch != 0 ? $"Tilt {_pitch:0}°" : "Tilt: Ctrl + right-drag";

    internal static void Toggle() => Enabled = !Enabled;

    /// <summary>The model's tilt now (degrees; a studio setup keeps it).</summary>
    internal static float Pitch => _pitch;

    /// <summary>Each frame in the Painter: Ctrl and the right mouse button held over the scene tilt the model.</summary>
    internal static void Tick(Vector2 cursor, bool ctrl, bool right, bool overPanel)
    {
      var model = Model;
      if (model != _model)
      {
        _model = model;
        _pitch = 0;
      }
      var on = Enabled && ctrl && right && !FreeCam.On && (Active || !overPanel);
      if (!on)
      {
        if (Active)
        {
          Plugin.Logger.LogInfo($"Studio: tilt ended at {_pitch:0.0} degrees ({_frames} frames, mouse moved {_moved:0} px)");
        }
        Active = false;
        if (_pitch != 0 && Scene is { } sc)
        {
          Keep(sc);
        }
        return;
      }
      if (!Active)
      {
        Active = true;
        _last = cursor;
        _frames = 0;
        _moved = 0;
        Plugin.Logger.LogInfo("Studio: tilt started");
        return;
      }
      // The mouse's own movement: the Painter holds the cursor still while the right button is down.
      var raw = UnityEngine.InputSystem.Mouse.current?.delta.ReadValue().y;
      var dy = raw is { } r && Mathf.Abs(r) > 0.001f ? r : cursor.y - _last.y;
      _last = cursor;
      _frames++;
      _moved += Mathf.Abs(dy);
      if (Mathf.Abs(dy) < 0.01f || Scene is not { } scene)
      {
        return;
      }
      var by = Mathf.Clamp(dy * Speed, -20f, 20f);
      if (Mathf.Abs(_pitch + by) > 89f)
      {
        by = Mathf.Sign(by) * (89f - Mathf.Abs(_pitch));
      }
      _pitch += by;
      // The Painter's own rotation keeps pitch at 0 (RotateDisplayedPuppet ignores it, Dec 13 test): set the whole turn.
      var yaw = scene.GetPuppetRotation().eulerAngles.y;
      scene.SetDisplayedPuppetRotation(Quaternion.Euler(_pitch, yaw, 0f));
    }

    /// <summary>Dev: tilt to an angle, as a drag would.</summary>
    internal static void SetPitch(float degrees)
    {
      if (Scene is not { } scene)
      {
        return;
      }
      _pitch = Mathf.Clamp(degrees, -89f, 89f);
      scene.SetDisplayedPuppetRotation(Quaternion.Euler(_pitch, scene.GetPuppetRotation().eulerAngles.y, 0f));
    }

    /// <summary>Upright again, keeping the way it faces.</summary>
    internal static string Level()
    {
      if (Scene is not { } scene)
      {
        return "Open the Painter first.";
      }
      var r = scene.GetPuppetRotation().eulerAngles;
      scene.SetDisplayedPuppetRotation(Quaternion.Euler(0f, r.y, 0f));
      _pitch = 0;
      return "The model stands upright again";
    }

    // The Painter turns the model with its own rotation: while tilting it doesn't turn.
    [HarmonyPrefix, HarmonyPatch(typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager), nameof(Assets.Code.ArmyPainter.ArmyPainterSceneManager.RotateDisplayedPuppet))]
    static bool Turning() => !Active;

    /// <summary>The tilt kept while the Painter turns the model (its turn eases in over frames and leans it sideways):
    /// the way the model faces stays, the lean goes.</summary>
    static void Keep(Assets.Code.ArmyPainter.ArmyPainterSceneManager scene)
    {
      try
      {
        var q = scene.GetPuppetRotation();
        var f = q * Vector3.forward;
        var want = Quaternion.Euler(_pitch, Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg, 0f);
        if (Quaternion.Angle(q, want) > 0.3f)
        {
          scene.SetDisplayedPuppetRotation(want);
        }
      }
      catch (Exception)
      {
      }
    }

    /// <summary>A new model starts upright.</summary>
    internal static void Reset() => _pitch = 0;

    // Lift (Andreas, Dec 13: "with the tilt we also need the ability to lift the unit up in the air"): the model raised
    // above where the Painter stands it, set again every frame after the animation.
    internal static float Lift { get; private set; }
    static Transform? _liftModel;
    static Vector3 _natural, _set;
    static bool _lifted;

    internal static string LiftText => Lift == 0 ? "Lift: on the ground" : $"Lift {Lift * 100:0} cm";

    /// <summary>Up or down a step (10 cm; Shift: 50 cm), from the ground to 20 m.</summary>
    internal static void LiftBy(int direction)
    {
      var step = Native.KeyHeld(0x10) ? 0.5f : 0.1f;
      Lift = Mathf.Clamp(Mathf.Round((Lift + direction * step) * 100f) / 100f, 0f, 20f);
    }

    internal static void Ground() => Lift = 0;

    /// <summary>Dev: lift to a height in metres.</summary>
    internal static void SetLift(float metres) => Lift = Mathf.Clamp(metres, 0f, 20f);

    /// <summary>Every frame after the animation: the model on show raised by Lift. Where the game didn't move it since the
    /// last frame, its own place is the one remembered; a new model starts on the ground.</summary>
    internal static void HoldLift()
    {
      var m = Model;
      if (m == null || m != _liftModel)
      {
        _liftModel = m;
        _lifted = false;
        Lift = 0;
        return;
      }
      var natural = _lifted && (m.localPosition - _set).sqrMagnitude < 1e-10f ? _natural : m.localPosition;
      _natural = natural;
      if (Lift == 0)
      {
        if (_lifted)
        {
          m.localPosition = natural;
          _lifted = false;
        }
        return;
      }
      var parent = m.parent;
      _set = natural + (parent != null ? parent.InverseTransformVector(Vector3.up * Lift) : Vector3.up * Lift);
      m.localPosition = _set;
      _lifted = true;
    }

    static Vector3 _camNatural, _camSet;
    static bool _camLifted;

    /// <summary>
    /// The Painter's camera rises with the model, so the model stays in frame and the ground drops away (the first test:
    /// at 1.5 m the Intercessor's head left the screen). The free camera has its own position and is left alone.
    /// </summary>
    internal static void HoldLiftCamera()
    {
      var c = Cam;
      if (c == null)
      {
        _camLifted = false;
        return;
      }
      var t = c.transform;
      var untouched = _camLifted && (t.position - _camSet).sqrMagnitude < 1e-10f;
      if (Lift == 0 || FreeCam.On || Model == null)
      {
        if (untouched && !FreeCam.On)
        {
          t.position = _camNatural;
        }
        _camLifted = false;
        return;
      }
      _camNatural = untouched ? _camNatural : t.position;
      _camSet = _camNatural + Vector3.up * Lift;
      t.position = _camSet;
      _camLifted = true;
    }
  }
}
