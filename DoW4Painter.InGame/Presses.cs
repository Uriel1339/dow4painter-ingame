using UnityEngine.InputSystem;

namespace DoW4Painter.InGame;

/// <summary>
/// The left and right press of this frame, for clicks on the model: Windows' key state (Native.KeyHeld) or the game's own
/// input. The key state is read once a frame and misses a press shorter than that, and it names the physical buttons when
/// Windows has them swapped.
/// </summary>
internal static class Presses
{
  const int SwapButtons = 23;
  [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetSystemMetrics(int index);

  static bool _told;

  /// <summary>Dev bridge: one press of the left button on the next frame.</summary>
  internal static bool DevTap;
  internal static UnityEngine.Vector2? DevAt;

  internal static (bool Left, bool Right) Now(bool keyLeft, bool keyRight)
  {
    if (DevTap)
    {
      DevTap = false;
      return (true, false);
    }
    if (GetSystemMetrics(SwapButtons) != 0)
    {
      (keyLeft, keyRight) = (keyRight, keyLeft);
    }
    try
    {
      var left = Mouse.current?.leftButton;
      return (keyLeft || left != null && left.wasPressedThisFrame, keyRight);
    }
    catch (Exception e)
    {
      if (!_told)
      {
        _told = true;
        Plugin.Logger.LogInfo($"Presses: the game's input can't be read ({e.GetType().Name}), Windows' key state is used");
      }
      return (keyLeft, keyRight);
    }
  }
}
