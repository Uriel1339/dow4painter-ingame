using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using BepInEx.Unity.IL2CPP.Utils;
using Il2CppInterop.Runtime.InteropTypes;
using KingArt.Animations;
using KingArt.Data;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// The unit's own animations (Andreas, Dec 8: other units' clips twisted the model): read from the unit's game data
  /// (ModelData's animation set: idles, combat idles, attacks, walk cycles, knockdowns...), loaded on first use. Pick one,
  /// set its speed, pause, step frame by frame, or go back to the Painter's default.
  /// </summary>
  internal static class Pose
  {
    internal sealed class Anim
    {
      public string Label = "";
      public AnimationClip? Clip;
      public AssetReferenceT<AnimationClip>? Ref;
    }

    static readonly List<Anim> Anims = new();
    static int _index = -1;
    static string _modelKey = "";
    static AnimationClip? _playing;
    static AnimationClip? _default;
    static bool _loading;
    static bool _loaded;
    internal static bool Paused { get; private set; }
    internal static float Speed { get; private set; } = 1f;

    static WrappedAnimator? Animator
    {
      get
      {
        var a = Scene?._animation?._wrappedAnimator;
        return a != null && !a.WasCollected ? a : null;
      }
    }

    internal static string Name => _playing != null && _index >= 0 && _index < Anims.Count ? Anims[_index].Label : "Default (the Painter's)";

    /// <summary>The Painter's own clip for this unit (a parade copy in the default pose plays it).</summary>
    internal static AnimationClip? DefaultClip => _default != null && !_default.WasCollected ? _default : null;

    /// <summary>The pose on show (for a parade copy): its label (null: the default) and time.</summary>
    internal static (string? Label, double Time, bool Paused) Current()
    {
      var a = Animator;
      return (_playing != null && _index >= 0 && _index < Anims.Count ? Anims[_index].Label : null, _playing != null ? _time : a?.GetTime() ?? 0, Paused);
    }

    internal static int Count => Anims.Count;

    /// <summary>A new model starts over: its animations are read again; the Painter's own clip is the default.</summary>
    internal static void Refresh()
    {
      var model = Model;
      var key = model == null ? "" : model.name + model.GetInstanceID();
      if (key == _modelKey)
      {
        return;
      }
      _modelKey = key;
      Anims.Clear();
      _index = -1;
      _playing = null;
      _loaded = false;
      Paused = false;
      Speed = 1f;
      _default = null;
      try
      {
        _default = Animator?._currentlyPlayedPlayable.GetAnimationClip();
      }
      catch (Exception)
      {
        // Nothing playing yet.
      }
      Read();
    }

    /// <summary>The unit's animations: infantry from their ModelData animation set (walked for every clip or reference
    /// to one), vehicles from their VehicleData animator, buildings and anything else from the animator on the model.</summary>
    static void Read()
    {
      var model = Scene?._animation?._model;
      var id = model?.Descriptor.Identifier;
      if (string.IsNullOrEmpty(id))
      {
        return;
      }
      var source = "animator";
      if (AbstractScriptableData<ModelData>.TryGetData(id, out var data) && data != null)
      {
        Walk(data.Animations, "", 0, new HashSet<IntPtr>());
        source = "unit data";
      }
      else if (AbstractScriptableData<VehicleData>.TryGetData(id, out var vehicle) && vehicle != null)
      {
        AddController(vehicle.AnimationConfig.AnimatorOverrideController);
        source = "vehicle data";
      }
      // Buildings, and vehicles without their own list: what the model's animator can play.
      if (Anims.Count == 0)
      {
        AddController(Animator?.Component?.runtimeAnimatorController);
      }
      // Idles first, then combat, movement and the rest.
      var order = new[] { "Standing", "Combat", "Movement", "Reactions" };
      var sorted = Anims.OrderBy(a => Array.FindIndex(order, o => a.Label.StartsWith(o)) is var i and >= 0 ? i : 9).ThenBy(a => a.Label.Contains("Idle", StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList();
      Anims.Clear();
      Anims.AddRange(sorted);
      Plugin.Logger.LogInfo($"Studio: {Anims.Count} animations for {id} ({source}): {string.Join(", ", Anims.Take(30).Select(a => a.Label))}");
    }

    /// <summary>Every clip an animator controller (or override controller) plays, named from its file name.</summary>
    static void AddController(RuntimeAnimatorController? controller)
    {
      var clips = controller?.animationClips;
      for (var i = 0; clips != null && i < clips.Length; i++)
      {
        var clip = clips[i];
        if (clip != null && clip.length > 0.05f)
        {
          Add(ClipLabel(clip.name), clip, null);
        }
      }
    }

    /// <summary>"spm_dreadnoughtrdm_walk_fwd_01" -> "Walk Fwd 01": the unit's prefix off, words capitalised.</summary>
    static string ClipLabel(string name)
    {
      var id = Scene?._animation?._model?.Descriptor.Identifier ?? "";
      var words = name.Split('_', ' ', '-').Where(w => w != "").ToList();
      var prefix = id.Split('_').ToHashSet(StringComparer.OrdinalIgnoreCase);
      while (words.Count > 1 && prefix.Contains(words[0]))
      {
        words.RemoveAt(0);
      }
      return string.Join(" ", words.Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    static readonly Regex Words = new("(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])");

    static void Walk(object? node, string path, int depth, HashSet<IntPtr> seen)
    {
      if (node == null || depth > 5)
      {
        return;
      }
      if (node is Il2CppObjectBase ob)
      {
        if (ob.Pointer == IntPtr.Zero || !seen.Add(ob.Pointer))
        {
          return;
        }
        if (ob.TryCast<AnimationClip>() is { } clip)
        {
          Add(path, clip, null);
          return;
        }
        if (ob.TryCast<AssetReference>() is { } ar)
        {
          if (ob.TryCast<AssetReferenceT<AnimationClip>>() is { } typed && ar.RuntimeKeyIsValid())
          {
            Add(path, ar.IsValid() ? ar.Asset?.TryCast<AnimationClip>() : null, typed);
          }
          return;
        }
        if (ob.TryCast<UnityEngine.Object>() != null)
        {
          return;
        }
      }
      var type = node.GetType();
      var count = type.GetProperty("Count");
      var item = type.GetProperty("Item");
      if (count?.PropertyType == typeof(int) && item != null)
      {
        var n = (int)count.GetValue(node)!;
        for (var i = 0; i < n && i < 12; i++)
        {
          Walk(item.GetValue(node, new object[] { i }), $"{path} {i + 1}", depth + 1, seen);
        }
        return;
      }
      foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
      {
        var t = p.PropertyType;
        if (p.GetIndexParameters().Length > 0 || p.Name.StartsWith("_") || t.IsPrimitive || t.IsEnum || t == typeof(string) || t.Namespace?.StartsWith("System") == true)
        {
          continue;
        }
        object? v;
        try
        {
          v = p.GetValue(node);
        }
        catch (Exception)
        {
          continue;
        }
        var name = Words.Replace(p.Name, " ");
        Walk(v, path == "" ? name : path + " · " + name, depth + 1, seen);
      }
    }

    static void Add(string label, AnimationClip? clip, AssetReferenceT<AnimationClip>? r)
    {
      if (Anims.Any(a => a.Label == label))
      {
        return;
      }
      Anims.Add(new Anim { Label = label, Clip = clip, Ref = r });
    }

    /// <summary>Loads the unit's clips that aren't loaded yet (once per model).</summary>
    static IEnumerator Load(Action then)
    {
      _loading = true;
      foreach (var a in Anims.ToList())
      {
        if (a.Clip != null || a.Ref == null)
        {
          continue;
        }
        var ar = a.Ref.Cast<AssetReference>();
        if (ar.IsValid())
        {
          a.Clip = ar.Asset?.TryCast<AnimationClip>();
          continue;
        }
        AsyncOperationHandle<AnimationClip> h;
        try
        {
          h = a.Ref.LoadAssetAsync();
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo($"Studio: {a.Label} didn't load: {e.Message}");
          continue;
        }
        var waited = 0f;
        while (!h.IsDone && waited < 5f)
        {
          waited += Time.unscaledDeltaTime;
          yield return null;
        }
        if (h.IsDone && h.Status == AsyncOperationStatus.Succeeded)
        {
          a.Clip = h.Result;
        }
      }
      Anims.RemoveAll(a => a.Clip == null);
      _loaded = true;
      _loading = false;
      then();
    }

    internal static void Next(int by)
    {
      Refresh();
      if (_loading)
      {
        StudioPanel.Say("Loading this unit's animations…");
        return;
      }
      if (!_loaded)
      {
        if (Anims.Count == 0)
        {
          StudioPanel.Say("This unit has no other animations.");
          return;
        }
        StudioPanel.Say("Loading this unit's animations…");
        Driver.Instance?.StartCoroutine(Load(() => Next(by)));
        return;
      }
      if (Anims.Count == 0)
      {
        StudioPanel.Say("This unit has no other animations.");
        return;
      }
      _index = ((_index < 0 ? (by > 0 ? -1 : 0) : _index) + by + Anims.Count) % Anims.Count;
      Play(Anims[_index].Clip!, 0f);
      StudioPanel.Say($"{Anims[_index].Label} ({_index + 1} of {Anims.Count})");
    }


    /// <summary>Back to the animation the Painter plays, as the Painter plays it.</summary>
    internal static void Default()
    {
      var a = Animator;
      Paused = false;
      Painter?.SetAnimationPaused(false);
      Speed = 1f;
      _index = -1;
      _playing = null;
      if (a != null && _default != null && !_default.WasCollected)
      {
        a.PlayLooping(_default, 0f, -1f, 1f, -1);
      }
      StudioPanel.Say("The Painter's default animation");
    }

    /// <summary>The model on show's animations, loaded (for a parade copy's pose).</summary>
    internal static IEnumerator EnsureLoaded()
    {
      Refresh();
      if (_loaded || Anims.Count == 0)
      {
        yield break;
      }
      if (!_loading)
      {
        Driver.Instance!.StartCoroutine(Load(() => { }));
      }
      var waited = 0f;
      while (!_loaded && waited < 15f)
      {
        waited += Time.unscaledDeltaTime;
        yield return null;
      }
    }

    /// <summary>The animation <paramref name="by"/> steps from <paramref name="label"/> (null: the default) in the loaded
    /// list; null when the unit has none.</summary>
    internal static string? LabelAfter(string? label, int by)
    {
      if (Anims.Count == 0)
      {
        return null;
      }
      var i = label == null ? -1 : Anims.FindIndex(a => a.Label == label);
      i = ((i < 0 ? (by > 0 ? -1 : 0) : i) + by + Anims.Count) % Anims.Count;
      return Anims[i].Label;
    }

    internal static string Position(string? label) => label == null ? "" : $" ({Anims.FindIndex(a => a.Label == label) + 1} of {Anims.Count})";

    /// <summary>For a parade copy of another unit: plays that unit's animation with the same label, at a time, held still.</summary>
    internal static IEnumerator Hold(string? label, double time)
    {
      Refresh();
      if (label == null || Animator == null)
      {
        yield break;
      }
      if (!_loaded)
      {
        yield return EnsureLoaded();
      }
      var i = Anims.FindIndex(x => x.Label == label);
      if (i < 0)
      {
        yield break;
      }
      _index = i;
      Play(Anims[i].Clip!, time);
      Paused = true;
      Apply();
      yield return null;
    }

    // --- The Studio's own clock (Andreas, Dec 8: one-shot clips like reactions ran out and snapped back; the Painter
    // plays every clip with an endless duration). The clip plays at rate 0 and the Studio sets its time every frame:
    // it loops at the clip's own length, at the chosen speed, and stands still when paused or scrubbed. ---

    static double _time;
    static float _length = 1f;

    /// <summary>The clip on show: the Studio's, else the Painter's own.</summary>
    internal static AnimationClip? CurrentClip
    {
      get
      {
        if (_playing != null && !_playing.WasCollected)
        {
          return _playing;
        }
        try
        {
          return Animator?._currentlyPlayedPlayable.GetAnimationClip();
        }
        catch (Exception)
        {
          return null;
        }
      }
    }

    /// <summary>The unit's loaded animations, for a parade copy to keep.</summary>
    internal static List<Anim> Snapshot() => Anims.Where(a => a.Clip != null || a.Ref != null).ToList();

    /// <summary>Where the clip on show is: its time and length in seconds (0 and 0 without a Studio clip).</summary>
    internal static (double Time, float Length) Progress => _playing != null ? (_time, _length) : (0, 0);

    static void Play(AnimationClip clip, double offset)
    {
      var a = Animator;
      if (a == null)
      {
        return;
      }
      _playing = clip;
      _length = Mathf.Max(clip.length, 1f / 30f);
      _time = (offset % _length + _length) % _length;
      Painter?.SetAnimationPaused(false);
      a.PlayLooping(clip, 0f, -1f, 0f, -1);
      Apply();
    }

    /// <summary>The Painter's own clip comes under the Studio's clock (for speed, pause, frames and scrubbing).</summary>
    static bool Adopt()
    {
      if (_playing != null)
      {
        return true;
      }
      var clip = CurrentClip;
      var a = Animator;
      if (clip == null || a == null)
      {
        return false;
      }
      var t = a.GetTime();
      _index = -1;
      Play(clip, t);
      return true;
    }

    static void Apply()
    {
      var a = Animator;
      if (a == null || _playing == null)
      {
        return;
      }
      a.SetTime(_time);
      a.Evaluate();
    }

    /// <summary>Every frame while the Painter is open: the Studio clip moves on (and loops) unless paused.</summary>
    internal static void Tick()
    {
      if (TPose.On || _playing == null || Animator == null)
      {
        return;
      }
      if (!Paused)
      {
        _time = (_time + Mathf.Min(Time.unscaledDeltaTime, 0.1f) * Speed) % _length;
      }
      Apply();
    }

    /// <summary>Slower or faster (0.1x to 2x), from where the animation is now.</summary>
    internal static void ChangeSpeed(float factor)
    {
      Speed = Mathf.Clamp(Speed * factor, 0.1f, 2f);
      Adopt();
      StudioPanel.Say($"Speed {Speed:0.##}x");
    }

    internal static void SetPaused(bool paused)
    {
      Paused = paused;
      if (_playing == null)
      {
        Painter?.SetAnimationPaused(paused);
      }
    }

    /// <summary>One frame (1/30 s) forward or back; pauses first.</summary>
    internal static void Step(int frames)
    {
      if (!Adopt())
      {
        return;
      }
      Paused = true;
      _time = ((_time + frames / 30.0) % _length + _length) % _length;
      Apply();
      StudioPanel.Say($"Frame {Math.Round(_time * 30)} of {Math.Round(_length * 30)}");
    }

    /// <summary>The timeline: a point of the clip (0 to 1), held still.</summary>
    internal static void Scrub(float fraction)
    {
      if (!Adopt())
      {
        return;
      }
      Paused = true;
      _time = Mathf.Clamp01(fraction) * _length * 0.9999;
      Apply();
    }
  }
}
