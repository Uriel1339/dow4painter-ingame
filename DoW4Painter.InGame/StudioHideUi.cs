using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

internal static partial class Studio
{
  /// <summary>
  /// UI off for taking pictures (F6): every root canvas, the mod's own included, moves to display 8 (held each frame;
  /// turning canvases off left the frames on screen), plus any UI Toolkit documents (none in the game so far). F6 again
  /// brings everything back; so does leaving the Painter.
  /// </summary>
  internal static class HideUi
  {
    static readonly Dictionary<IntPtr, (Canvas Canvas, int Display)> Moved = new();
    static readonly List<UIDocument> Documents = new();
    internal static bool On { get; private set; }

    internal static void Toggle()
    {
      if (On)
      {
        Show();
      }
      else
      {
        On = true;
        foreach (var o in Object.FindObjectsByType(Il2CppType.Of<UIDocument>(), FindObjectsSortMode.None))
        {
          var d = o.Cast<UIDocument>();
          var root = d.rootVisualElement;
          if (d.isActiveAndEnabled && root != null && root.visible)
          {
            root.visible = false;
            Documents.Add(d);
          }
        }
        Hold();
        var dark = Vignettes.Hide();
        Plugin.Logger.LogInfo($"Studio: UI off ({Moved.Count} canvases, {Documents.Count} UI documents, {dark} vignettes); F6 brings it back");
      }
    }

    /// <summary>Unity thread, every frame while the UI is off: any canvas drawn on screen goes to display 8.</summary>
    internal static void Hold()
    {
      foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Canvas>(), FindObjectsSortMode.None))
      {
        var c = o.Cast<Canvas>();
        if (!c.isRootCanvas || c.targetDisplay == 7)
        {
          continue;
        }
        if (!Moved.ContainsKey(c.Pointer))
        {
          Moved[c.Pointer] = (c, c.targetDisplay);
        }
        c.targetDisplay = 7;
      }
    }

    internal static void Show()
    {
      if (!On)
      {
        return;
      }
      On = false;
      foreach (var (c, display) in Moved.Values)
      {
        if (c != null && !c.WasCollected)
        {
          c.targetDisplay = display;
        }
      }
      foreach (var d in Documents)
      {
        if (d != null && !d.WasCollected && d.rootVisualElement != null)
        {
          d.rootVisualElement.visible = true;
        }
      }
      Moved.Clear();
      Documents.Clear();
      Vignettes.Show();
    }
  }

  /// <summary>
  /// The dark band the Painter draws behind its left-hand menus (Andreas, Dec 8: it stayed with the UI off and in the
  /// pictures): a vignette in the scene's post-processing volumes, not a canvas. Off for UI off and F7 pictures, back after.
  /// </summary>
  internal static readonly Overrides Vignettes = new(c => c.TryCast<UnityEngine.Rendering.HighDefinition.Vignette>() != null);

  /// <summary>The Painter's depth of field, focused for its close-up: units further from the camera (vehicles, walkers,
  /// the Warboss) are blurred by it. Off in the whole Painter (Andreas, Dec 27: "how can we prevent any of the blurring
  /// ever in paint mode"), motion blur too; with [Studio] NoBlur off only while the free camera is on.</summary>
  internal static readonly Overrides Blur = new(c => c.TryCast<UnityEngine.Rendering.HighDefinition.DepthOfField>() != null
    || c.TryCast<UnityEngine.Rendering.HighDefinition.MotionBlur>() != null);

  /// <summary>While the Painter is open (Driver's half-second round): new scenes and backdrops bring volumes of their own.</summary>
  internal static void KeepSharp()
  {
    if (Plugin.Cfg.NoBlur.Value)
    {
      Blur.HideNew();
    }
    else if (Blur.Hidden && !FreeCam.On)
    {
      Blur.Show();
    }
  }

  /// <summary>Post-processing overrides of one kind in the scene's active volumes, switched off and back on.</summary>
  internal sealed class Overrides
  {
    readonly Func<VolumeComponent, bool> _match;
    readonly List<VolumeComponent> _off = new();

    internal Overrides(Func<VolumeComponent, bool> match) => _match = match;

    internal bool Hidden => _off.Count > 0;

    internal int Hide()
    {
      return _off.Count > 0 ? _off.Count : HideNew();
    }

    /// <summary>The ones switched on since, too.</summary>
    internal int HideNew()
    {
      foreach (var c in Components())
      {
        if (c.active && _match(c))
        {
          c.active = false;
          _off.Add(c);
        }
      }
      return _off.Count;
    }

    internal void Show()
    {
      foreach (var c in _off)
      {
        if (c != null && !c.WasCollected)
        {
          c.active = true;
        }
      }
      _off.Clear();
    }
  }

  /// <summary>Every override in the profiles of the active volumes.</summary>
  static List<VolumeComponent> Components()
  {
    var found = new List<VolumeComponent>();
    foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Volume>(), FindObjectsSortMode.None))
    {
      var v = o.Cast<Volume>();
      var profile = v.HasInstantiatedProfile() ? v.profile : v.sharedProfile;
      var list = v.isActiveAndEnabled ? profile?.components : null;
      for (var i = 0; list != null && i < list.Count; i++)
      {
        if (list[i] != null)
        {
          found.Add(list[i]);
        }
      }
    }
    return found;
  }

  /// <summary>For the dev bridge: every volume and its overrides.</summary>
  internal static string DescribeVolumes()
  {
    var lines = new List<string>();
    foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Volume>(), FindObjectsSortMode.None))
    {
      var v = o.Cast<Volume>();
      var profile = v.HasInstantiatedProfile() ? v.profile : v.sharedProfile;
      lines.Add($"{v.name} active={v.isActiveAndEnabled} global={v.isGlobal} priority={v.priority} weight={v.weight} profile={profile?.name}");
      var list = profile?.components;
      for (var i = 0; list != null && i < list.Count; i++)
      {
        var c = list[i];
        var extra = "";
        if (c.TryCast<UnityEngine.Rendering.HighDefinition.Vignette>() is { } vg)
        {
          extra = $" mode={vg.mode.value} intensity={vg.intensity.value} center={vg.center.value} smooth={vg.smoothness.value} rounded={vg.rounded.value}";
        }
        lines.Add($"  {c.GetIl2CppType().Name} active={c.active}{extra}");
      }
    }
    return string.Join("\n", lines);
  }
}

