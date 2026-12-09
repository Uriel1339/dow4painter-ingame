using BepInEx;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DoW4Painter.InGame;

/// <summary>
/// Developer test bridge (off unless [Dev] Bridge = true): runs commands from BepInEx/config/DoW4Painter/dev-cmd.txt and
/// writes results to dev-out.txt, so the mod's features can be tested while the game isn't the window in front.
/// Commands: shot &lt;file&gt; | click &lt;x&gt; &lt;y&gt; (pixels from the top left) | ui [filter] | scenes | studio &lt;action&gt; [arg] |
/// community &lt;id&gt; | unit next|prev|sub | wait. Unity thread.
/// </summary>
internal static class DevBridge
{
  static readonly string Dir = Path.Combine(Paths.ConfigPath, "DoW4Painter");
  static readonly string CmdPath = Path.Combine(Dir, "dev-cmd.txt");
  static readonly string OutPath = Path.Combine(Dir, "dev-out.txt");
  static float _next;
  static float _waitUntil;
  static readonly Queue<string> Pending = new();

  internal static void Tick()
  {
    if (!Plugin.Cfg.DevBridge.Value)
    {
      return;
    }
    DevProbe.Tick();
    if (Time.unscaledTime < _next)
    {
      return;
    }
    _next = Time.unscaledTime + 0.25f;
    if (File.Exists(CmdPath))
    {
      foreach (var line in File.ReadAllLines(CmdPath))
      {
        if (!string.IsNullOrWhiteSpace(line))
        {
          Pending.Enqueue(line.Trim());
        }
      }
      File.Delete(CmdPath);
    }
    while (Pending.Count > 0 && Time.unscaledTime >= _waitUntil)
    {
      var cmd = Pending.Dequeue();
      string result;
      try
      {
        result = Run(cmd);
      }
      catch (Exception e)
      {
        result = "ERROR " + e.GetType().Name + ": " + e.Message;
      }
      File.AppendAllText(OutPath, $"[{DateTime.Now:HH:mm:ss}] {cmd}\n{result}\n");
    }
  }

  static string Run(string cmd)
  {
    var p = cmd.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
    var arg = p.Length > 1 ? p[1] : "";
    var arg2 = p.Length > 2 ? p[2] : "";
    switch (p[0])
    {
      case "wait":
        _waitUntil = Time.unscaledTime + (float.TryParse(arg, out var s) ? s : 1f);
        return "ok";
      case "shot":
        ScreenCapture.CaptureScreenshot(Path.Combine(Dir, arg == "" ? "dev-shot.png" : arg));
        return $"ok {Screen.width}x{Screen.height}";
      case "click":
        return Click(new Vector2(float.Parse(arg), Screen.height - float.Parse(arg2)));
      case "ui":
        return ListUi(arg);
      case "clickname":
      {
        // A click on the first active selectable whose path has the text, even off screen (a long dropdown list).
        var text = (arg + " " + arg2).Trim();
        foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Selectable>(), FindObjectsSortMode.None))
        {
          var sel = o.Cast<Selectable>();
          if (sel.isActiveAndEnabled && PathOf(sel.transform).Contains(text, StringComparison.OrdinalIgnoreCase))
          {
            var es = EventSystem.current;
            var data = new PointerEventData(es) { button = PointerEventData.InputButton.Left };
            ExecuteEvents.ExecuteHierarchy(sel.gameObject, data, ExecuteEvents.pointerClickHandler);
            return "clicked " + PathOf(sel.transform);
          }
        }
        return "not found";
      }
      case "scenes":
      {
        var names = new List<string>();
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
          names.Add(SceneManager.GetSceneAt(i).name);
        }
        return string.Join(", ", names);
      }
      case "unit":
      {
        var painter = Studio.Painter ?? throw new InvalidOperationException("no Painter");
        if (arg == "next")
        {
          painter.NextUnit();
        }
        else if (arg == "prev")
        {
          painter.PreviousUnit();
        }
        else
        {
          painter.NextSubUnit();
        }
        return $"{painter.ModelIndexText} {painter.SelectedSubModel}";
      }
      case "community":
        Palette.AddCommunity(arg);
        return "ok";
      case "studio":
        return StudioCmd(arg, arg2);
      case "probe":
        return DevProbe.Run(arg, arg2);
    }
    return "unknown command";
  }

  static string StudioCmd(string action, string arg)
  {
    switch (action)
    {
      case "free": Studio.FreeCam.Toggle(); return "free " + Studio.FreeCam.On;
      case "battlefield": Studio.FreeCam.BattlefieldView(); return "ok";
      case "pose": Studio.Pose.Next(int.TryParse(arg, out var by) ? by : 1); return Studio.Pose.Name;
      case "poses": Studio.Pose.Refresh(); return Studio.Pose.Count + " animations";
      case "default": Studio.Pose.Default(); return "ok";
      case "arrange": Studio.Parade.SetArranging(!Studio.Parade.Arranging); return "arranging " + Studio.Parade.Arranging;
      case "replace": Studio.Parade.Replace(); return "ok";
      case "repaint": Studio.Parade.Repaint(); return "started";
      case "hidemodel": Studio.Parade.ShowModel(Studio.Parade.ModelHidden); return "hidden " + Studio.Parade.ModelHidden;
      case "uioff": Studio.HideUi.Toggle(); return "off " + Studio.HideUi.On;
      case "drag":
      {
        // drag x1 y1 x2 y2 (screen pixels from the bottom left): an arrange-mode drag.
        var v = arg.Split(',').Select(float.Parse).ToArray();
        var log = new List<string>();
        Studio.Parade.Pointer(true, false, new Vector2(v[0], v[1]), log);
        Studio.Parade.Pointer(true, false, new Vector2(v[2], v[3]), log);
        Studio.Parade.Pointer(false, false, new Vector2(v[2], v[3]), log);
        return "picked " + Studio.Parade.Selected + "\n" + string.Join("\n", log);
      }
      case "patterns":
      {
        var lines = new List<string>();
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppType.Of<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>()))
        {
          var lib = o.Cast<KingArt.Dow.ArmyPainter.ArmyPainterResourceLibrary>();
          var tex = lib.Textures;
          var names = new List<string>();
          for (var i = 0; tex != null && i < tex.Length; i++)
          {
            names.Add(tex[i].name);
          }
          lines.Add($"{lib.name}: channels [{string.Join(", ", lib.TextureNames?.ToArray() ?? Array.Empty<string>())}] patterns {names.Count} [{string.Join(", ", names.Take(30))}]");
        }
        return string.Join("\n", lines);
      }
      case "step": Studio.Pose.Step(int.TryParse(arg, out var n) ? n : 1); return "ok";
      case "pause": Studio.Pose.SetPaused(!Studio.Pose.Paused); return "paused " + Studio.Pose.Paused;
      case "light": Studio.Lighting.Apply(arg); return "light " + Studio.Lighting.Current;
      case "add": Studio.Parade.AddCopy(); return "parade " + Studio.Parade.Count;
      case "list": return Studio.Parade.Describe();
      case "every": Studio.Parade.EveryUnit(arg == "variants"); return "started";
      case "formation": Studio.Parade.NextFormation(); return Studio.Parade.Formation;
      case "clear": Studio.Parade.Clear(); return "cleared";
      case "photo": Studio.Photo.Save(); return "ok";
      case "own":
      {
        SharingHooks.RememberOwnSchemes();
        Memory.Tidy("dev");
        return $"own schemes read: {SharingHooks.OwnSchemesMissing == false}; game {Memory.UsedMb()} MB, PC {Memory.SystemLoad()}%";
      }
      case "canvases":
      {
        var lines = new List<string>();
        foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Canvas>(), FindObjectsSortMode.None))
        {
          var c = o.Cast<Canvas>();
          lines.Add($"{PathOf(c.transform)} root={c.isRootCanvas} enabled={c.enabled} mode={c.renderMode} display={c.targetDisplay} order={c.sortingOrder}");
        }
        foreach (var o in Object.FindObjectsByType(Il2CppType.Of<UnityEngine.UIElements.UIDocument>(), FindObjectsSortMode.None))
        {
          lines.Add("UIDocument " + o.name);
        }
        return string.Join("\n", lines.Take(60));
      }
      case "cameras":
      {
        var lines = new List<string>();
        foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Camera>(), FindObjectsSortMode.None))
        {
          var c = o.Cast<Camera>();
          lines.Add($"{c.name} enabled={c.enabled} depth={c.depth} mask={c.cullingMask} target={(c.targetTexture != null ? c.targetTexture.name : "-")}");
        }
        return string.Join("\n", lines);
      }
      case "statues": return $"model at {Studio.Model?.position}\n" + Studio.Parade.Describe();
      case "model": return DescribeModel();
      case "scene": Studio.Scenes.Next(int.TryParse(arg, out var sc) ? sc : 1); return "switching from " + Studio.Scenes.Current;
      case "effectgroup": Studio.Effects.NextGroup(1); return Studio.Effects.GroupName + ": " + Studio.Effects.Current;
      case "effect": Studio.Effects.Next(int.TryParse(arg, out var ef) ? ef : 1); return Studio.Effects.Current;
      case "place": Studio.Effects.Place(); return "placing " + Studio.Effects.Current;
      case "effectfind": return Studio.Effects.Find(arg);
      case "fx": return Studio.Parade.DescribeEffects();
      case "scrubpick": Studio.Parade.ScrubPicked(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture)); return $"{Studio.Parade.PickedProgress.Time:0.00} of {Studio.Parade.PickedProgress.Length:0.00}";
      case "dsave": Studio.Diorama.Save(); return Studio.Diorama.Current;
      case "dnext": Studio.Diorama.Next(int.TryParse(arg, out var dn) ? dn : 1); return Studio.Diorama.Current;
      case "dload": Studio.Diorama.Load(arg == "layout"); return "loading " + Studio.Diorama.Current;
      case "effectlist": return Studio.Effects.List(int.TryParse(arg, out var el) ? el : 60);
      case "freezefx": Studio.Parade.FreezeEffects(); return "frozen " + Studio.Parade.EffectsFrozen;
      case "play": Studio.Parade.TogglePlay(); return "playing " + Studio.Parade.PickedPlaying;
      case "height": Studio.Parade.ToggleHeight(); return "height free " + Studio.Parade.HeightUnlocked;
      case "scrub": Studio.Pose.Scrub(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture)); return $"{Studio.Pose.Progress.Time:0.00} of {Studio.Pose.Progress.Length:0.00}";
      case "preview":
      {
        var sm = Studio.Scene;
        if (sm == null)
        {
          return "no scene manager";
        }
        var before = sm._previewSceneName;
        if (arg != "")
        {
          sm._previewSceneName = arg;
        }
        return $"preview scene {before} -> {sm._previewSceneName}; subscene {sm._subsceneName}; loaded {sm.IsSceneLoaded}";
      }
      case "scenes":
      {
        var p = Studio.Painter;
        p?.RefreshAvailableScenes();
        var names = new List<string>();
        for (var i = 0; p?.AvailableScenes != null && i < p.AvailableScenes.Count; i++)
        {
          names.Add(p.AvailableScenes[i]);
        }
        return $"selected {p?.SelectedScene}: " + string.Join(", ", names);
      }
      case "volumes": return Studio.DescribeVolumes();
      case "vignette":
      {
        if (Studio.Vignettes.Hidden)
        {
          Studio.Vignettes.Show();
          return "vignettes back";
        }
        return "vignettes off: " + Studio.Vignettes.Hide();
      }
      case "repose":
      {
        var v = arg.Split(',').Select(int.Parse).ToArray();
        Studio.Parade.Repose(v[0], v.Length > 1 ? v[1] : 0);
        return "started for " + Studio.Parade.Selected;
      }
      case "lod":
      {
        var m = Studio.Scene?._animation?._model ?? throw new InvalidOperationException("no model");
        var changed = m.UpdateLOD((KingArt.Dow.Pool.VisibilityLOD)int.Parse(arg), KingArt.Dow.Pool.LODQuality.High);
        return $"changed {changed}: LOD {m.LODLevel} cap {m.LODCap}";
      }
      case "frame":
        Studio.FreeCam.Reframe("dev");
        return "ok " + Studio.Cam?.transform.position;
      case "obj":
      {
        var go = GameObject.Find(arg);
        if (go == null)
        {
          return "not found";
        }
        var lines = new List<string> { $"{PathOf(go.transform)} active={go.activeInHierarchy}" };
        foreach (var c in go.GetComponentsInParent(Il2CppType.Of<CanvasGroup>(), true))
        {
          var g = c.Cast<CanvasGroup>();
          lines.Add($"  group {g.name}: alpha {g.alpha} raycasts {g.blocksRaycasts} interactable {g.interactable}");
        }
        return string.Join("\n", lines);
      }
      case "clips":
      {
        var all = Resources.FindObjectsOfTypeAll(Il2CppType.Of<AnimationClip>()).Select(o => o.Cast<AnimationClip>().name).Where(n => arg == "" || n.Contains(arg, StringComparison.OrdinalIgnoreCase)).Distinct().OrderBy(n => n).Take(80);
        return string.Join(", ", all);
      }
      case "cam":
      {
        var c = Studio.Cam;
        return c == null ? "no camera" : $"{c.name} at {c.transform.position} looking {c.transform.eulerAngles} fov {c.fieldOfView}";
      }
    }
    return "unknown studio action";
  }

  /// <summary>The model on show: what it is, its LOD, where it is against the camera, and its renderers.</summary>
  static string DescribeModel()
  {
    var scene = Studio.Scene;
    var m = scene?._animation?._model;
    var t = Studio.Model;
    var cam = Studio.Cam;
    if (m == null || t == null)
    {
      return "no model";
    }
    var lines = new List<string>
    {
      $"{t.name} id {m.Descriptor.Identifier} archetype {scene!._archetype?.Identifier} sub {Studio.Painter?.SelectedSubModel}",
      $"LOD {m.LODLevel} cap {m.LODCap} lodController {m.HasModelLodController} at {t.position} active {t.gameObject.activeInHierarchy}",
    };
    try
    {
      var b = KingArt.Dow.Pool.ModelInstance.GetBounds(m);
      lines.Add($"bounds {b.center} size {b.size}");
    }
    catch (Exception e)
    {
      lines.Add("bounds: " + e.Message);
    }
    if (cam != null)
    {
      lines.Add($"camera {cam.transform.position} looking {cam.transform.eulerAngles} distance {Vector3.Distance(cam.transform.position, t.position):0.0} near {cam.nearClipPlane} far {cam.farClipPlane} mask {cam.cullingMask} free {Studio.FreeCam.On}");
      lines.Add($"painter camera distance {scene._currentCameraDistance:0.0} min {scene._puppetMinDistance:0.0}");
    }
    var all = t.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
    int enabled = 0, visible = 0, forcedOff = 0;
    foreach (var c in all)
    {
      var r = c.Cast<Renderer>();
      enabled += r.enabled && r.gameObject.activeInHierarchy ? 1 : 0;
      visible += r.isVisible ? 1 : 0;
      forcedOff += r.forceRenderingOff ? 1 : 0;
    }
    lines.Add($"renderers {all.Length}: enabled {enabled}, visible {visible}, forced off {forcedOff}");
    foreach (var c in all.Take(20))
    {
      var r = c.Cast<Renderer>();
      var layerSeen = cam == null || (cam.cullingMask & (1 << r.gameObject.layer)) != 0;
      lines.Add($"  {PathOf(r.transform)} {r.GetIl2CppType().Name} on={r.enabled && r.gameObject.activeInHierarchy} visible={r.isVisible} layer={r.gameObject.layer}{(layerSeen ? "" : " (camera skips this layer)")} bounds {r.bounds.center} {r.bounds.size}");
    }
    return string.Join("\n", lines);
  }

  /// <summary>A click at a screen point through Unity's event system: down, up and click on what the pointer hits.</summary>
  static string Click(Vector2 at)
  {
    var es = EventSystem.current;
    if (es == null)
    {
      return "no EventSystem";
    }
    var data = new PointerEventData(es) { position = at, button = PointerEventData.InputButton.Left };
    var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
    es.RaycastAll(data, hits);
    if (hits.Count == 0)
    {
      return "nothing there";
    }
    var go = hits[0].gameObject;
    data.pointerCurrentRaycast = hits[0];
    data.pointerPressRaycast = hits[0];
    ExecuteEvents.ExecuteHierarchy(go, data, ExecuteEvents.pointerEnterHandler);
    ExecuteEvents.ExecuteHierarchy(go, data, ExecuteEvents.pointerDownHandler);
    ExecuteEvents.ExecuteHierarchy(go, data, ExecuteEvents.pointerUpHandler);
    var clicked = ExecuteEvents.ExecuteHierarchy(go, data, ExecuteEvents.pointerClickHandler);
    return $"hit {PathOf(go.transform)} (of {hits.Count}); clicked {(clicked != null ? PathOf(clicked.transform) : "nothing")}";
  }

  static string ListUi(string filter)
  {
    var lines = new List<string>();
    foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Selectable>(), FindObjectsSortMode.None))
    {
      var sel = o.Cast<Selectable>();
      if (!sel.isActiveAndEnabled)
      {
        continue;
      }
      var path = PathOf(sel.transform);
      if (filter != "" && path.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
      {
        continue;
      }
      var rt = sel.transform.TryCast<RectTransform>();
      var corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
      var where = "";
      if (rt != null)
      {
        rt.GetWorldCorners(corners);
        var canvas = sel.GetComponentInParent(Il2CppType.Of<Canvas>())?.Cast<Canvas>();
        var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        var a = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
        var b = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
        where = $" @ {(a.x + b.x) / 2:0},{Screen.height - (a.y + b.y) / 2:0}";
      }
      lines.Add(path + where);
      if (lines.Count >= 120)
      {
        break;
      }
    }
    return string.Join("\n", lines);
  }

  static string PathOf(Transform t)
  {
    var parts = new List<string>();
    for (var x = t; x != null && parts.Count < 6; x = x.parent)
    {
      parts.Add(x.name);
    }
    parts.Reverse();
    return string.Join("/", parts);
  }
}
