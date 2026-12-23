using System.Collections;
using BepInEx.Unity.IL2CPP.Utils;
using Il2CppInterop.Runtime;
using KingArt.Animations;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// Animated parade copies (Andreas, Dec 8: "keep running animation for non-selected models instead of freezing them in
  /// time"): a copy is a clone of the model on show with its rig, the game's scripts taken off before it ever wakes, its
  /// own textures, and its own animation player. A copy plays its clip in a loop or stands still (Freeze); the Pose
  /// buttons give a picked copy any of its unit's animations without the Painter loading that unit again.
  /// </summary>
  internal static partial class Parade
  {
    /// <summary>A live copy of the model on show; null when the model has no animator (then a frozen snapshot is taken).</summary>
    static Statue? TakeLive(Transform model)
    {
      var animator = model.GetComponentInChildren(Il2CppType.Of<Animator>(), true)?.Cast<Animator>();
      if (animator == null)
      {
        return null;
      }
      // The Armoury's pieces beside the model (Dec 22): skinned pieces ride the copy's bones; a stand-in drawing a
      // trimmed skin is posed by the Armoury each frame, so with one on show the copy is a frozen snapshot.
      var beside = ArmouryParade.Beside();
      if (beside.Any(r => r.TryCast<SkinnedMeshRenderer>() == null))
      {
        return null;
      }
      var s = new Statue { Root = new GameObject("DoW4Painter_Copy_" + model.name.Replace("(Clone)", "")) };
      s.Root.transform.SetParent(Holder(), false);
      s.Root.transform.SetPositionAndRotation(model.position, model.rotation);
      // Cloned under an inactive parent: the game's scripts on the model never wake up on the copy.
      var staging = new GameObject("DoW4Painter_Staging");
      staging.SetActive(false);
      staging.transform.SetParent(s.Root.transform, false);
      GameObject clone;
      try
      {
        clone = Object.Instantiate(model.gameObject, staging.transform).Cast<GameObject>();
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Studio: live copy failed, taking a frozen one: " + e.Message);
        Object.Destroy(s.Root);
        return null;
      }
      clone.transform.SetPositionAndRotation(model.position, model.rotation);
      clone.transform.localScale = model.lossyScale;
      // The model's bones to the copy's (same tree), for the skinned pieces beside the model.
      var bonesOf = new Dictionary<IntPtr, Transform>();
      if (beside.Length > 0)
      {
        var ms = model.GetComponentsInChildren(Il2CppType.Of<Transform>(), true);
        var cs = clone.GetComponentsInChildren(Il2CppType.Of<Transform>(), true);
        for (var i = 0; i < ms.Length && i < cs.Length; i++)
        {
          bonesOf[ms[i].Pointer] = cs[i].Cast<Transform>();
        }
      }
      Strip(clone);
      var src = model.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
      var dst = clone.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
      if (src.Length != dst.Length || dst.Length == 0)
      {
        Object.Destroy(s.Root);
        return null;
      }
      var bounds = new Bounds(model.position, Vector3.zero);
      for (var i = 0; i < dst.Length; i++)
      {
        var from = src[i].Cast<Renderer>();
        var to = dst[i].Cast<Renderer>();
        to.forceRenderingOff = false;
        var mats = from.sharedMaterials;
        var copies = new Material[mats.Length];
        for (var m = 0; m < mats.Length; m++)
        {
          copies[m] = mats[m] == null ? null! : CopyMaterial(mats[m], s);
        }
        to.sharedMaterials = copies;
        if (from.HasPropertyBlock())
        {
          var block = new MaterialPropertyBlock();
          from.GetPropertyBlock(block);
          if (mats.Length > 0 && mats[0] != null)
          {
            CopyTextures(mats[0].shader, name => block.GetTexture(name), (name, t) => block.SetTexture(name, t), s);
          }
          to.SetPropertyBlock(block);
        }
        if (from.enabled && from.gameObject.activeInHierarchy)
        {
          bounds.Encapsulate(from.bounds);
        }
        // An Armoury mesh (a piece under a bone, a body trimmed under a helmet): kept for the copy (Dec 22: the next
        // squad look took the pieces off and the Armoury destroyed them, the copy lost them).
        var mesh = to.TryCast<SkinnedMeshRenderer>()?.sharedMesh ?? to.GetComponent(Il2CppType.Of<MeshFilter>())?.Cast<MeshFilter>().sharedMesh;
        if (ArmouryParade.Keep(mesh))
        {
          s.Kept.Add(mesh!);
        }
      }
      foreach (var r in beside)
      {
        Beside(r.Cast<SkinnedMeshRenderer>(), clone.transform, bonesOf, s);
      }
      clone.transform.SetParent(s.Root.transform, true);
      Object.Destroy(staging);
      var ca = clone.GetComponentInChildren(Il2CppType.Of<Animator>(), true).Cast<Animator>();
      ca.cullingMode = AnimatorCullingMode.AlwaysAnimate;
      ca.applyRootMotion = false;
      s.Animator = new WrappedAnimator(ca);
      s.Size = Mathf.Max(bounds.size.x, bounds.size.z);
      var (label, time, paused) = Studio.Pose.Current();
      s.Clips = Studio.Pose.Snapshot();
      s.Clip = Studio.Pose.CurrentClip ?? Studio.Pose.DefaultClip;
      s.ClipIndex = label == null ? -1 : s.Clips.FindIndex(a => a.Label == label);
      s.Time = time;
      s.Playing = !paused;
      s.Speed = Studio.Pose.Speed;
      if (s.Clip != null)
      {
        s.Animator.PlayLooping(s.Clip, 0f, -1f, 0f, -1);
        ApplyTime(s);
      }
      return s;
    }

    /// <summary>An Armoury skinned piece beside the model (Cadian arms, a hood) on the copy: the same mesh (kept), the
    /// copy's own bones of the same names, materials copied as the copy's are.</summary>
    static void Beside(SkinnedMeshRenderer from, Transform clone, Dictionary<IntPtr, Transform> bonesOf, Statue s)
    {
      if (from.sharedMesh == null || !from.enabled || !from.gameObject.activeInHierarchy)
      {
        return;
      }
      Transform Map(Transform? t) => t != null && bonesOf.TryGetValue(t.Pointer, out var c) ? c : clone;
      var go = new GameObject(from.gameObject.name) { layer = from.gameObject.layer };
      go.transform.SetParent(clone, false);
      go.transform.SetPositionAndRotation(from.transform.position, from.transform.rotation);
      var to = go.AddComponent(Il2CppType.Of<SkinnedMeshRenderer>()).Cast<SkinnedMeshRenderer>();
      var bones = from.bones;
      var mapped = new Transform[bones.Length];
      for (var i = 0; i < bones.Length; i++)
      {
        mapped[i] = Map(bones[i]);
      }
      to.bones = mapped;
      to.rootBone = Map(from.rootBone);
      to.updateWhenOffscreen = true;
      var mesh = from.sharedMesh;
      to.sharedMesh = mesh;
      if (ArmouryParade.Keep(mesh))
      {
        s.Kept.Add(mesh);
      }
      var mats = from.sharedMaterials;
      var copies = new Material[mats.Length];
      for (var m = 0; m < mats.Length; m++)
      {
        copies[m] = mats[m] == null ? null! : CopyMaterial(mats[m], s);
      }
      to.sharedMaterials = copies;
      if (from.HasPropertyBlock())
      {
        var block = new MaterialPropertyBlock();
        from.GetPropertyBlock(block);
        if (mats.Length > 0 && mats[0] != null)
        {
          CopyTextures(mats[0].shader, name => block.GetTexture(name), (name, t) => block.SetTexture(name, t), s);
        }
        to.SetPropertyBlock(block);
      }
      to.shadowCastingMode = from.shadowCastingMode;
      to.receiveShadows = from.receiveShadows;
    }

    /// <summary>Everything but the transforms, the animator and what draws the model.</summary>
    static void Strip(GameObject go)
    {
      for (var pass = 0; pass < 3; pass++)
      {
        foreach (var c in go.GetComponentsInChildren(Il2CppType.Of<Component>(), true))
        {
          if (c == null || c.TryCast<Transform>() != null || c.TryCast<Animator>() != null || c.TryCast<Renderer>() != null
              || c.TryCast<MeshFilter>() != null || c.TryCast<LODGroup>() != null)
          {
            continue;
          }
          try
          {
            Object.DestroyImmediate(c);
          }
          catch (Exception)
          {
            // Another component needs it: the next pass takes it.
          }
        }
      }
    }

    static void ApplyTime(Statue s)
    {
      if (s.Animator == null || s.Clip == null || s.Clip.WasCollected)
      {
        return;
      }
      s.Animator.SetTime(s.Time);
      s.Animator.Evaluate();
    }

    /// <summary>Every frame: playing copies move on in their loop.</summary>
    internal static void Tick()
    {
      LoopEffects();
      var dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
      foreach (var s in Statues)
      {
        if (s.Animator == null || s.Clip == null || !s.Playing)
        {
          continue;
        }
        var length = Mathf.Max(s.Clip.length, 1f / 30f);
        s.Time = (s.Time + dt * s.Speed) % length;
        ApplyTime(s);
      }
    }

    /// <summary>The picked copy plays or stands still.</summary>
    internal static void TogglePlay()
    {
      if (_selected is { IsEffect: true } effect)
      {
        effect.Playing = !effect.Playing;
        Freeze(effect, !effect.Playing);
        StudioPanel.Say(effect.Playing ? "The effect plays" : "The effect stands still");
        return;
      }
      if (_selected?.Animator == null)
      {
        StudioPanel.Say("Pick a copy first (Arrange, then click it).");
        return;
      }
      _selected.Playing = !_selected.Playing;
      StudioPanel.Say(_selected.Playing ? "The copy plays its animation" : "The copy stands still");
    }

    internal static bool PickedPlaying => _selected?.Playing == true;

    internal static bool PickedIsEffect => Arranging && _selected is { IsEffect: true };

    /// <summary>The picked live copy's time and clip length (0 and 0 without one).</summary>
    internal static (double Time, float Length) PickedProgress =>
      _selected is { IsEffect: true } e ? (e.Time, EffectLength(e))
      : _selected is { Animator: not null, Clip: not null } s ? (s.Time, Mathf.Max(s.Clip.length, 1f / 30f)) : (0, 0);

    /// <summary>The timeline for the picked live copy: a point of its clip, held still. For a picked effect: the moment
    /// of its burst, held still (an explosion is over in a second).</summary>
    internal static void ScrubPicked(float fraction)
    {
      if (_selected is { IsEffect: true } e)
      {
        e.Playing = false;
        // Squared: an explosion's moments are in its first half second, the slider gives them most of its length.
        e.Time = Mathf.Clamp01(fraction) * Mathf.Clamp01(fraction) * EffectLength(e);
        SimulateEffect(e, (float)e.Time);
        return;
      }
      if (_selected is not { Animator: not null, Clip: not null } s)
      {
        return;
      }
      s.Playing = false;
      s.Time = Mathf.Clamp01(fraction) * Mathf.Max(s.Clip.length, 1f / 30f) * 0.9999;
      ApplyTime(s);
    }

    internal static bool PickedIsLive => Arranging && _selected is { Animator: not null } or { IsEffect: true };

    /// <summary>A live copy's own animations: the next or previous one, or a frame step (it then stands still).</summary>
    static void ReposeLive(Statue s, int by, int frames)
    {
      if (by == 0)
      {
        if (s.Clip == null)
        {
          return;
        }
        var length = Mathf.Max(s.Clip.length, 1f / 30f);
        s.Playing = false;
        s.Time = ((s.Time + frames / 30.0) % length + length) % length;
        ApplyTime(s);
        StudioPanel.Say($"Frame {Math.Round(s.Time * 30)} of {Math.Round(length * 30)}");
        return;
      }
      if (s.Clips.Count == 0)
      {
        StudioPanel.Say("This unit has no other animations.");
        return;
      }
      var i = ((s.ClipIndex < 0 ? (by > 0 ? -1 : 0) : s.ClipIndex) + by + s.Clips.Count) % s.Clips.Count;
      var anim = s.Clips[i];
      if (anim.Clip == null || anim.Clip.WasCollected)
      {
        Driver.Instance?.StartCoroutine(LoadThen(anim, () => SetClip(s, i)));
        return;
      }
      SetClip(s, i);
    }

    static void SetClip(Statue s, int i)
    {
      var anim = s.Clips[i];
      if (s.Animator == null || anim.Clip == null || !Statues.Contains(s))
      {
        StudioPanel.Say("That animation didn't load.");
        return;
      }
      s.ClipIndex = i;
      s.Clip = anim.Clip;
      s.Pose = anim.Label;
      s.Time = 0;
      s.Animator.PlayLooping(anim.Clip, 0f, -1f, 0f, -1);
      ApplyTime(s);
      StudioPanel.Say($"{anim.Label} ({i + 1} of {s.Clips.Count})");
    }

    static IEnumerator LoadThen(Studio.Pose.Anim anim, Action then)
    {
      if (anim.Ref != null)
      {
        AsyncOperationHandle<AnimationClip>? h = null;
        try
        {
          h = anim.Ref.LoadAssetAsync();
        }
        catch (Exception e)
        {
          Plugin.Logger.LogInfo($"Studio: {anim.Label} didn't load: {e.Message}");
        }
        var waited = 0f;
        while (h is { } handle && !handle.IsDone && waited < 5f)
        {
          waited += Time.unscaledDeltaTime;
          yield return null;
        }
        if (h is { IsDone: true, Status: AsyncOperationStatus.Succeeded } done)
        {
          anim.Clip = done.Result;
        }
      }
      then();
    }

    // --- Height (Andreas, Dec 8: "change the Z axis of units ... locked with a special unlock button") ---

    /// <summary>Unlocked: dragging a picked copy moves it up and down only (Ctrl+drag still turns it).</summary>
    internal static bool HeightUnlocked { get; private set; }

    internal static void ToggleHeight()
    {
      HeightUnlocked = !HeightUnlocked;
      StudioPanel.Say(HeightUnlocked ? "Height unlocked: drag a copy up or down" : "Height locked: dragging moves copies on the ground");
    }

    /// <summary>The picked copy back on the ground.</summary>
    internal static void Ground()
    {
      if (_selected == null)
      {
        return;
      }
      var p = _selected.Root.transform.position;
      _selected.Root.transform.position = new Vector3(p.x, _origin.y, p.z);
      _selected.Placed = true;
    }

    static void Raise(Camera cam, float pixels)
    {
      if (_selected == null)
      {
        return;
      }
      var t = _selected.Root.transform;
      var dist = Vector3.Distance(cam.transform.position, t.position);
      var perPixel = 2f * dist * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, Screen.height);
      t.position += Vector3.up * pixels * perPixel;
    }
  }
}
