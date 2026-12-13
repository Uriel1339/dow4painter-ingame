using UnityEngine;

namespace DoW4Painter.InGame;

/// <summary>Dev: frame times over a few seconds, to find hitches that come in a rhythm (Dec 13 report: "a rythmic
/// stutter ... every half-second" with the mod installed). Started from the dev bridge (frames &lt;seconds&gt;).</summary>
internal static class FrameProbe
{
  static readonly List<(float At, float Ms)> Samples = new();
  static float _until;
  internal static bool Running => Time.unscaledTime < _until;

  internal static void Start(float seconds)
  {
    Samples.Clear();
    _until = Time.unscaledTime + seconds;
  }

  internal static void Tick()
  {
    if (Running)
    {
      Samples.Add((Time.unscaledTime, Time.unscaledDeltaTime * 1000f));
    }
  }

  internal static string Report()
  {
    if (Samples.Count < 10)
    {
      return Running ? "still measuring" : "no samples (frames <seconds> first)";
    }
    var ms = Samples.Select(s => s.Ms).OrderBy(x => x).ToList();
    var median = ms[ms.Count / 2];
    var p95 = ms[(int)(ms.Count * 0.95)];
    var spikes = Samples.Where(s => s.Ms > Math.Max(median * 2f, median + 8f)).ToList();
    var gaps = new List<float>();
    for (var i = 1; i < spikes.Count; i++)
    {
      gaps.Add(spikes[i].At - spikes[i - 1].At);
    }
    gaps.Sort();
    var gap = gaps.Count > 0 ? gaps[gaps.Count / 2] : 0;
    return $"{Samples.Count} frames: median {median:0.0} ms, p95 {p95:0.0} ms, max {ms[^1]:0.0} ms; {spikes.Count} spikes over {Math.Max(median * 2f, median + 8f):0.0} ms"
      + (spikes.Count > 1 ? $", typical gap {gap:0.00} s; spikes {string.Join(" ", spikes.Take(8).Select(s => $"{s.Ms:0}"))} ms" : "");
  }
}
