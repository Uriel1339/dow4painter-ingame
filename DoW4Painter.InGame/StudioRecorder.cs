using System.Collections;
using BepInEx.Unity.IL2CPP.Utils;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Video capture for trailers (Andreas, Dec 12: "Demo Videos ... mostly a feature trailer similar to games do"):
  /// frames at a fixed rate of game time (Time.captureFramerate), so however long a frame takes to save, the video plays
  /// smoothly; each frame as a JPG in Videos\DoW4 Painter\&lt;name&gt; (ffmpeg makes the video). Camera moves for shots:
  /// an orbit around a point and a dolly from one point to another, both over game time, through the free camera.
  /// Dev bridge only for now (record, orbit, dolly); the screen is captured as shown, so the UI goes off first (uioff).
  /// </summary>
  internal static class Recorder
  {
    internal static bool Recording { get; private set; }
    internal static string Status { get; private set; } = "idle";
    static int _moveId;

    static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "DoW4 Painter");

    internal static string Record(float seconds, int fps, string name)
    {
      if (Recording)
      {
        return "already recording: " + Status;
      }
      if (Driver.Instance == null)
      {
        return "no driver";
      }
      var dir = Path.Combine(Folder, name);
      Directory.CreateDirectory(dir);
      foreach (var f in Directory.GetFiles(dir, "f_*.jpg"))
      {
        File.Delete(f);
      }
      Driver.Instance.StartCoroutine(Run(seconds, Math.Clamp(fps, 10, 60), dir));
      return $"recording {seconds:0.#} s at {fps} fps to {dir}";
    }

    static IEnumerator Run(float seconds, int fps, string dir)
    {
      Recording = true;
      var frames = Mathf.Max(1, Mathf.RoundToInt(seconds * fps));
      var was = Time.captureFramerate;
      Time.captureFramerate = fps;
      var started = Time.realtimeSinceStartup;
      try
      {
        for (var i = 0; i < frames; i++)
        {
          yield return new WaitForEndOfFrame();
          var tex = ScreenCapture.CaptureScreenshotAsTexture();
          File.WriteAllBytes(Path.Combine(dir, $"f_{i:00000}.jpg"), ImageConversion.EncodeToJPG(tex, 92).ToArray());
          Object.Destroy(tex);
          Status = $"frame {i + 1} of {frames}";
        }
      }
      finally
      {
        Time.captureFramerate = was;
        Recording = false;
      }
      Status = $"done: {frames} frames in {Time.realtimeSinceStartup - started:0} s, {dir}";
      Plugin.Logger.LogInfo("Recorder: " + Status);
    }

    /// <summary>The free camera around a point: angle 0 is in front (towards -z), a0 to a1 degrees over the seconds
    /// (eased), at a radius and a height, looking at the point raised by lookUp.</summary>
    internal static string Orbit(Vector3 centre, float radius, float height, float a0, float a1, float seconds, float lookUp)
    {
      Vector3 At(float a) => centre + new Vector3(Mathf.Sin(a * Mathf.Deg2Rad) * radius, height, -Mathf.Cos(a * Mathf.Deg2Rad) * radius);
      var target = centre + Vector3.up * lookUp;
      return Move(k => (At(Mathf.Lerp(a0, a1, k)), target), seconds, "orbit");
    }

    /// <summary>The free camera from one point to another, looking from one target to another (eased).</summary>
    internal static string Dolly(Vector3 from, Vector3 to, Vector3 lookFrom, Vector3 lookTo, float seconds) =>
      Move(k => (Vector3.Lerp(from, to, k), Vector3.Lerp(lookFrom, lookTo, k)), seconds, "dolly");

    static string Move(Func<float, (Vector3 At, Vector3 Look)> path, float seconds, string what)
    {
      if (Driver.Instance == null || Cam == null)
      {
        return "no camera";
      }
      var (at, look) = path(0f);
      FreeCam.Start(at, Quaternion.LookRotation(look - at));
      var id = ++_moveId;
      Driver.Instance.StartCoroutine(MoveRun(path, seconds, id));
      return $"{what} over {seconds:0.#} s";
    }

    static IEnumerator MoveRun(Func<float, (Vector3 At, Vector3 Look)> path, float seconds, int id)
    {
      var t = 0f;
      while (t <= seconds && id == _moveId && FreeCam.On)
      {
        var k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / Mathf.Max(seconds, 0.01f)));
        var (at, look) = path(k);
        FreeCam.Place(at, look);
        yield return null;
        t += Time.deltaTime;
      }
    }
  }
}
