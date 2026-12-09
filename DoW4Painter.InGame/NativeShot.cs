using System.Collections;
using BepInEx.Unity.IL2CPP.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// Screenshot for the native panel, taken by Unity at the end of a frame (works in exclusive fullscreen, where copying
/// the screen doesn't). Same area as the browser panel's: the game view between the panel and the Painter's right-hand
/// column. On the right, the panel steps aside for one frame.
/// </summary>
internal static class NativeShot
{
  static bool _busy;

  /// <summary>Unity thread. Calls back on the Unity thread with the PNG and a preview texture (null on failure).</summary>
  internal static void Take(Canvas? hide, Action<byte[]?, Texture2D?> done)
  {
    if (_busy || Driver.Instance == null)
    {
      return;
    }
    _busy = true;
    Driver.Instance.StartCoroutine(Run(hide, done));
  }

  static IEnumerator Run(Canvas? hide, Action<byte[]?, Texture2D?> done)
  {
    var aside = Plugin.Cfg.OnRight && hide != null;
    if (aside)
    {
      hide!.enabled = false;
      yield return null;
    }
    yield return new WaitForEndOfFrame();
    byte[]? png = null;
    Texture2D? crop = null;
    Texture2D? full = null;
    try
    {
      full = ScreenCapture.CaptureScreenshotAsTexture();
      int w = full.width, h = full.height;
      var c = Plugin.Cfg;
      var x0 = (int)(w * (c.PanelLeft.Value + c.PanelWidth.Value + 0.01f));
      var x1 = (int)(w * c.ShotRight.Value);
      // Texture rows start at the bottom.
      var y0 = (int)(h * (1f - c.ShotBottom.Value));
      var y1 = (int)(h * (1f - c.ShotTop.Value));
      if (x1 > x0 && y1 > y0)
      {
        crop = new Texture2D(x1 - x0, y1 - y0, TextureFormat.RGB24, false);
        crop.SetPixels(full.GetPixels(x0, y0, x1 - x0, y1 - y0));
        crop.Apply();
        png = ImageConversion.EncodeToPNG(crop).ToArray();
        Plugin.Logger.LogInfo($"Native screenshot {x1 - x0}x{y1 - y0} ({png.Length / 1024} KB)");
      }
    }
    catch (Exception e)
    {
      Plugin.Logger.LogError("Native screenshot: " + e);
    }
    finally
    {
      if (full != null)
      {
        Object.Destroy(full);
      }
      if (aside && hide != null && !hide.WasCollected)
      {
        hide.enabled = true;
      }
      _busy = false;
    }
    done(png, png == null ? null : crop);
    if (png == null && crop != null)
    {
      Object.Destroy(crop);
    }
  }
}
