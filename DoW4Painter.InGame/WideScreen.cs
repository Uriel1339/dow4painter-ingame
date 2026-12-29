using System;
using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>
/// The Painter on screens wider than 16:9. The game's Painter camera has a film gate fitted to the screen's width, so a
/// wider screen shows less height: at 32:9 the unit is twice as big, with head and feet cut off. The gate is widened with
/// the screen, so the height stays what 16:9 shows and the extra width shows more scenery.
/// </summary>
static class WideScreen
{
  const float Usual = 16f / 9f;
  static Vector2 _given;
  static Vector2 _set;
  static IntPtr _camera;

  internal static void Tick()
  {
    var c = Studio.Cam;
    if (c == null || !c.usePhysicalProperties)
    {
      return;
    }
    var now = c.sensorSize;
    if (c.Pointer != _camera || now != _set)
    {
      // A new camera, or the game set the gate itself: that is the size to widen.
      _camera = c.Pointer;
      _given = now;
    }
    var aspect = c.aspect;
    // Only a gate that follows the width: the others already keep the height on a wide screen.
    var follows = c.gateFit == Camera.GateFitMode.Horizontal || (c.gateFit == Camera.GateFitMode.Fill && aspect > _given.x / _given.y);
    var wide = Plugin.Cfg.WideScreen.Value && follows && aspect > Usual + 0.01f;
    var want = wide ? new Vector2(_given.x * aspect / Usual, _given.y) : _given;
    if (want != now)
    {
      c.sensorSize = want;
      want = c.sensorSize;
      Plugin.Logger.LogInfo($"Wide screen: the Painter's camera gate {now} -> {want} at {aspect:0.00}:1");
    }
    _set = want;
  }

  internal static string State()
  {
    var c = Studio.Cam;
    return c == null ? "no camera" : $"physical {c.usePhysicalProperties} gate {c.gateFit} sensor {c.sensorSize} focal {c.focalLength} aspect {c.aspect:0.000} rect {c.rect} projection {c.projectionMatrix.m00:0.000} {c.projectionMatrix.m11:0.000}";
  }
}
