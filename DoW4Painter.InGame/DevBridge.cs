using BepInEx.Unity.IL2CPP.Utils;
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
      case "units": return DescribeUnits();
      case "decals": return Studio.Decals.Describe();
      case "bake": return Bake.Describe();
      case "camdist":
        Studio.Scene?.SetCameraDistanceImmediate(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture));
        return "camera " + Studio.Cam?.transform.position;
      case "bakemats": return Bake.DescribeMaterials();
      case "bakedump": return Bake.Dump(Dir);
      case "bakefix":
        // bakefix 0|1: no tile culling for larger bakes (close-up detail)
        Bake.Fix = arg != "0";
        return "bake fix " + Bake.Fix;
      case "bakecull":
        // bakecull -1|0|16..512: tile culling for larger bakes (the game's, none, or a tile size)
        Bake.Cull = int.Parse(arg);
        return "bake cull " + Bake.Cull;
      case "bakeraw":
        // bakeraw 0|1: larger bakes kept uncompressed (close-up detail)
        Bake.Raw = arg != "0";
        return "bake raw " + Bake.Raw;
      case "bakeup":
        // bakeup 0|1: the model's own maps upsampled for larger bakes (close-up detail)
        Bake.Up = arg != "0";
        return "bake up " + Bake.Up;
      case "bakescale":
        // bakescale <factor>: close-up detail for units loaded from now on (1-2; the config's until the game closes)
        Bake.Override = float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
        return "close-up detail " + Bake.Override + " for the next units loaded";
      case "patcolor":
      {
        // patcolor r,g,b[,strength] (0-1): the edited pattern style's second colour, then a re-bake.
        var data = PatternTiles.Picker?._setMaterial?.PatternData;
        if (data == null)
        {
          return "no pattern style open";
        }
        var c = arg.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        data.Color = new Color(c[0], c[1], c[2], 1);
        if (c.Length > 3)
        {
          data.Strength = c[3];
        }
        Studio.Painter?.SetPreviewDirty();
        return $"pattern {data.Pattern} colour {data.Color} strength {data.Strength}";
      }
      case "patsize":
        PatternSize.SetScale(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture));
        PatternSize.Tick();
        return "pattern now " + PatternTiles.Picker?._setMaterial?.PatternData?.Pattern;
      case "tpose":
        Studio.TPose.Toggle();
        return "t-pose " + Studio.TPose.On;
      case "selectall": return Studio.Parts.SelectAll();
      case "partmasks": return Studio.Parts.DescribeMasks();
      case "maskclean": return string.Join(" | ", MaskClean.Report);
      case "decaltileby":
      {
        // decaltileby dx,dy: one more or fewer tile across / down (as the panel's - + buttons)
        var v = arg.Split(',');
        return Studio.Decals.TileBy(int.Parse(v[0]), int.Parse(v[1]));
      }
      case "decaltile":
      {
        // decaltile x,y: the picked decal's tiling
        var v = arg.Split(',');
        return Studio.Decals.SetTiling(new Vector2(float.Parse(v[0], System.Globalization.CultureInfo.InvariantCulture), float.Parse(v[1], System.Globalization.CultureInfo.InvariantCulture)));
      }
      case "podlean":
        Studio.Pod.Lean = float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
        return "lean " + Studio.Pod.Lean;
      case "decalundo":
        return Studio.Decals.Undo();
      case "armytypes":
        // armytypes [n]: the other armies' decal types this scheme can add, or add type n (as the panel's button)
        if (arg != "")
        {
          Studio.Decals.ArmyPick = int.Parse(arg);
          return Studio.Decals.AddArmyType();
        }
        return string.Join("; ", Studio.Decals.ArmyTypes().Select((t, i) => $"{i}: {t.Style} ({t.Army}) on {string.Join(",", Studio.Decals.ArmyTypeUnits(t))}"));
      case "pod":
        Studio.Pod.Toggle();
        return Studio.Pod.Label;
      case "riders":
        Studio.Riders.Cycle();
        return Studio.Riders.Label;
      case "ridersinfo":
      {
        // ridersinfo: each skinned renderer of the model on show: readable, vertices, bones, and the rider roots
        var lines = new List<string>();
        foreach (var c in Studio.Model!.GetComponentsInChildren(Il2CppInterop.Runtime.Il2CppType.Of<SkinnedMeshRenderer>(), true))
        {
          var smr = c.Cast<SkinnedMeshRenderer>();
          var m = smr.sharedMesh;
          lines.Add($"{smr.name}: mesh {m?.name} readable {m?.isReadable} vertices {m?.vertexCount} bones {smr.bones?.Length} root {smr.rootBone?.name} enabled {smr.enabled}");
        }
        foreach (var c in Studio.Model!.GetComponentsInChildren(Il2CppInterop.Runtime.Il2CppType.Of<Transform>(), true))
        {
          var t = c.Cast<Transform>();
          if (t.name.EndsWith("_root_JNT"))
          {
            lines.Add($"rider-like {t.name} under {t.parent?.name} ({t.childCount} children)");
          }
        }
        return string.Join("\n", lines);
      }
      case "bones": return Studio.TPose.DescribeBones(arg == "" ? 6 : int.Parse(arg));
      case "decalconfig": return Studio.Decals.DescribeConfig();
      case "decalcheck": return Studio.DecalPlace.Check(Studio.Decals.Places());
      case "decalfree":
      {
        // decalfree <x> <y> [move]: place a decal (or move the picked one) where the screen point (from the top left, as
        // click takes it) meets the model
        var xy = arg.Split(' ');
        var at = new Vector2(float.Parse(xy[0]), Screen.height - float.Parse(xy[1]));
        return Studio.DecalPlace.At(at, xy.Length > 2 && xy[2] == "move") + "\n" + Studio.Decals.Describe();
      }
      case "redeem":
        // redeem <code>: the code in the game's Redeem box and Redeem pressed (as the panel's Copy with AutoRedeem)
        if (SharingHooks.Live is not { } sharing)
        {
          return "no sharing module (open the Painter)";
        }
        sharing.SwitchToRedeemCode();
        sharing.CodeToRedeem = arg;
        sharing.TryRedeemCode();
        return "redeeming " + arg;
      case "paintput":
      {
        // paintput <code>: the shown scheme's freehand paint to the site under a code (as creating a code does)
        var sid = Studio.Painter?.SelectedPreset?.SchemeData?.Identifier ?? "";
        var zip = Studio.DecalShare.Freehand.Export(sid);
        if (zip == null)
        {
          return "no freehand paint for " + sid;
        }
        var answer = SiteApi.PutPaint(arg, "dev-" + new string('x', 36), zip).GetAwaiter().GetResult();
        return $"{zip.Length} bytes for {sid}: {answer}";
      }
      case "paintget":
      {
        // paintget <code>: the code's paint onto the shown scheme
        var sid = Studio.Painter?.SelectedPreset?.SchemeData?.Identifier ?? "";
        var zip = SiteApi.GetPaint(arg).GetAwaiter().GetResult();
        return zip == null ? "none on the site" : Studio.DecalShare.Freehand.Import(sid, zip);
      }
      case "extrasput":
      case "extrasget":
      {
        // extrasput|extrasget <code>: the shown scheme's decals to the site under a code, or the code's decals onto it
        var id = Studio.Painter?.SelectedPreset?.SchemeData?.Identifier ?? "";
        if (action == "extrasput")
        {
          Studio.DecalShare.Created(arg, id);
          return $"uploading {id} as {arg} (record {(Studio.DecalStore.Export(id) != null ? "yes" : "none")})";
        }
        Studio.DecalShare.Fetch(arg, id);
        return $"asking the site for {arg} onto {id}";
      }
      case "decalsymbol":
      {
        // decalsymbol <steps>: the picked decal's symbol moved along the list (as the panel's Symbol arrows)
        Studio.Decals.Act(i => Studio.Decals.SymbolBy(i, int.Parse(arg)));
        var p = Studio.Decals.Places();
        var t = p != null && Studio.Decals.Picked < p.Count ? p[Studio.Decals.Picked] : null;
        return $"{Studio.Decals.SymbolName} (stencil '{t?.CustomStencilPattern}', {Studio.Decals.Symbols().Count} symbols, sprite {Studio.Decals.SymbolSprite != null})";
      }
      case "decalpick":
        Studio.Decals.Picked = int.Parse(arg);
        return Studio.Decals.PickedName;
      case "decalset":
        // decalset <index>: the picked decal shows symbol <index> (-1: the army's own), as a click in the symbol grid
        Studio.Decals.SetSymbol(Studio.Decals.Picked, int.Parse(arg));
        return Studio.Decals.SymbolName;
      case "decalsyms":
      {
        // decalsyms: every symbol's index, name, stencil and whether it has a picture
        var list = Studio.Decals.Symbols();
        return string.Join("\n", list.Select((d, i) => $"{i}: {Studio.Decals.SymbolLabel(i)} | {d.TexturePattern} | {d.IconType} | sprite {Studio.Decals.SpriteFor(d.TexturePattern ?? "") != null}"));
      }
      case "uimats":
      {
        // uimats: materials with decal colour slots (the Painter's decal pictures), and the images using them
        var lines = new List<string>();
        foreach (var o in Resources.FindObjectsOfTypeAll(Il2CppInterop.Runtime.Il2CppType.Of<Material>()))
        {
          var m = o.Cast<Material>();
          if (m.HasProperty("_ColorR") || m.shader?.name?.Contains("Decal", StringComparison.OrdinalIgnoreCase) == true)
          {
            var names = m.shader != null ? string.Join(",", Enumerable.Range(0, m.shader.GetPropertyCount()).Select(i => m.shader.GetPropertyName(i))) : "";
            lines.Add($"{m.name} | shader {m.shader?.name} | {names}");
          }
        }
        foreach (var o in UnityEngine.Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.UI.Image>(), FindObjectsSortMode.None))
        {
          var img = o.Cast<UnityEngine.UI.Image>();
          if (img.material != null && img.material.HasProperty("_ColorR") && lines.Count < 60)
          {
            lines.Add($"image {img.name} in {img.transform.parent?.name}: material {img.material.name}, sprite {img.sprite?.name}");
          }
        }
        return lines.Count == 0 ? "none" : string.Join("\n", lines.Distinct());
      }
      case "decalsprite":
        // decalsprite <stencil>: where the picture of a stencil comes from
        return Studio.Decals.DescribeSprite(arg);
      case "decaldepth":
      {
        // decaldepth: where the picked decal sits against the surface it projects onto, and its marker on screen
        if (Studio.Decals.PickedPlace is not { } t)
        {
          return "no decal picked";
        }
        var m = Studio.DecalPlace.Marker(t);
        return $"{Studio.Decals.PickedName}: scale {t.Scale}, centre {Studio.DecalPlace.SpotDepth * 100:0.0} cm in front of the surface, marker {m}";
      }
      case "decalin":
        Studio.Decals.Sink(int.Parse(arg));
        return $"depth now {(Studio.Decals.PickedPlace is { } p2 && Studio.DecalPlace.Marker(p2) != null ? Studio.DecalPlace.SpotDepth * 100 : float.NaN):0.0} cm";
      case "decalopt":
      {
        // decalopt <id|-> <all|template|part>: dev tests of a new place's id and masks
        var o = arg.Split(' ');
        Studio.DecalPlace.DevId = o[0] == "-" ? null : o[0];
        Studio.DecalPlace.DevMask = o.Length > 1 ? o[1] : "all";
        return $"id {Studio.DecalPlace.DevId ?? "FreeSlotN"} mask {Studio.DecalPlace.DevMask}";
      }
      case "decalflip":
        Studio.DecalPlace.Flip = !Studio.DecalPlace.Flip;
        return "flip " + Studio.DecalPlace.Flip;
      case "decalstyle":
        Studio.DecalPlace.StylePick += arg == "" ? 1 : int.Parse(arg);
        return Studio.DecalPlace.StyleName;
      case "schemeid":
      {
        var d = Studio.Painter?.SelectedPreset?.SchemeData;
        return $"selected '{d?.Title}' id {d?.Identifier} root {d?.IsRoot}";
      }
      case "schemelist":
      {
        // schemelist [filter]: every scheme in the Painter's list (index, title, id, custom or not)
        var vm = Studio.Painter;
        var all = new Il2CppSystem.Collections.Generic.List<Assets.Code.UI.com.kingart.dow.ui.ArmyPainter.ArmyPainterSchemeViewModel>();
        vm?.SchemesManager?.GetFullList(all);
        var lines = new List<string>();
        for (var i = 0; i < all.Count; i++)
        {
          var d = all[i]?._schemeData;
          if (d == null || (arg != "" && d.Title?.IndexOf(arg, StringComparison.OrdinalIgnoreCase) < 0))
          {
            continue;
          }
          lines.Add($"{i}: '{d.Title}' id {d.Identifier} custom {vm!.ArmyPainterSchemeService?.GetCustomScheme(d.Identifier) != null}");
        }
        return string.Join("\n", lines);
      }
      case "pickscheme":
      {
        // pickscheme <id>: show a scheme from the Painter's list, as a click on its tile does
        var vm = Studio.Painter;
        var all = new Il2CppSystem.Collections.Generic.List<Assets.Code.UI.com.kingart.dow.ui.ArmyPainter.ArmyPainterSchemeViewModel>();
        vm?.SchemesManager?.GetFullList(all);
        for (var i = 0; i < all.Count; i++)
        {
          if (all[i]?._schemeData?.Identifier == arg)
          {
            vm!.SelectScheme(all[i]);
            return $"showing '{all[i]._schemeData.Title}'";
          }
        }
        return $"no scheme {arg} among {all.Count}";
      }
      case "activescheme":
      {
        // The active scheme of each army, from the Painter's list (the service has no getter).
        var vm = Studio.Painter;
        var svc = vm?.ArmyPainterSchemeService;
        var all = new Il2CppSystem.Collections.Generic.List<Assets.Code.UI.com.kingart.dow.ui.ArmyPainter.ArmyPainterSchemeViewModel>();
        vm?.SchemesManager?.GetFullList(all);
        var found = new List<string>();
        for (var i = 0; svc != null && i < all.Count; i++)
        {
          var d = all[i]?._schemeData;
          if (d != null && svc.IsActiveScheme(d.Faction, d.Identifier))
          {
            found.Add($"{d.Faction}: '{d.Title}' {d.Identifier}");
          }
        }
        return found.Count == 0 ? $"no active scheme among {all.Count}" : string.Join("\n", found);
      }
      case "setactive":
      {
        // setactive <id>: that scheme becomes its army's active scheme (battles use it)
        var vm = Studio.Painter;
        var all = new Il2CppSystem.Collections.Generic.List<Assets.Code.UI.com.kingart.dow.ui.ArmyPainter.ArmyPainterSchemeViewModel>();
        vm?.SchemesManager?.GetFullList(all);
        for (var i = 0; i < all.Count; i++)
        {
          var d = all[i]?._schemeData;
          if (d?.Identifier == arg)
          {
            vm!.ArmyPainterSchemeService.SetActiveScheme(d.Faction, arg);
            return $"active for {d.Faction}: '{d.Title}'";
          }
        }
        return "no scheme " + arg;
      }
      case "deletescheme":
      {
        // deletescheme <id>: a test scheme out of the Painter's list (never the one on show or an active one)
        var vm = Studio.Painter;
        var svc = vm?.ArmyPainterSchemeService;
        var data = svc?.GetCustomScheme(arg);
        if (vm == null || data == null)
        {
          return "no custom scheme " + arg;
        }
        if (vm.SelectedPreset?.SchemeData?.Identifier == arg || svc!.IsActiveScheme(data.Faction, arg))
        {
          return $"kept '{data.Title}': on show or active";
        }
        vm.SchemesManager.DeleteScheme(arg);
        return $"deleted '{data.Title}' ({arg})";
      }
      case "decalplace":
        // decalplace [n]: the n-th missing place (default the picked one) added to the scheme being edited
        if (arg != "")
        {
          Studio.Decals.AddPick = int.Parse(arg);
        }
        return Studio.Decals.AddPlace() + "\n" + Studio.Decals.DescribeConfig();
      case "decalstyles": return Studio.Decals.DescribeStyles();
      case "decaladd": return Studio.Decals.AddStyle(arg);
      case "decal":
      {
        // decal <index> move x,y,z | size f | turn deg | toggle | reset
        var parts = arg.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        var i = int.Parse(parts[0]);
        var nums = parts.Length > 2 ? parts[2].Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray() : Array.Empty<float>();
        switch (parts.Length > 1 ? parts[1] : "")
        {
          case "move": Studio.Decals.Move(i, new Vector3(nums[0], nums[1], nums[2])); break;
          case "size": Studio.Decals.Resize(i, nums[0]); break;
          case "turn": Studio.Decals.Turn(i, nums[0]); break;
          case "toggle": Studio.Decals.Toggle(i); break;
          case "reset": Studio.Decals.Reset(i); break;
        }
        return Studio.Decals.Describe();
      }
      case "groupshot":
      {
        // The screenshot run's group shot without the page: the picture goes to the scratch folder.
        if (Studio.Diorama.Find(arg) is not { } gf)
        {
          return "no layout " + arg;
        }
        Driver.Instance?.StartCoroutine(GroupShotTest(gf));
        return "group shot of " + gf.Name;
      }
      case "visible":
      {
        // What the cameras draw now: renderers seen by a camera, by scene, the biggest first.
        var seen = Object.FindObjectsByType(Il2CppType.Of<Renderer>(), FindObjectsSortMode.None).Select(o => o.Cast<Renderer>())
          .Where(r => r.enabled && r.isVisible && r.gameObject.activeInHierarchy).ToList();
        var lines = seen.GroupBy(r => r.gameObject.scene.name).Select(g => $"scene {g.Key}: {g.Count()} visible").ToList();
        lines.AddRange(seen.OrderByDescending(r => r.bounds.size.magnitude).Take(int.TryParse(arg, out var vn) ? vn : 12)
          .Select(r => $"  {r.gameObject.scene.name} | {PathOf(r.transform)} | size {r.bounds.size.magnitude:0} at {r.bounds.center} layer {r.gameObject.layer}"));
        foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Camera>(), FindObjectsSortMode.None))
        {
          var c = o.Cast<Camera>();
          if (c.isActiveAndEnabled)
          {
            lines.Add($"camera {PathOf(c.transform)} scene {c.gameObject.scene.name} at {c.transform.position} mask {c.cullingMask} depth {c.depth}");
          }
        }
        return string.Join("\n", lines);
      }
      case "lightsave": return Studio.BattleLight.Save(arg == "" ? "Battle" : arg);
      case "lightdump": return Studio.BattleLight.Describe(arg);
      case "weaponsave": return Studio.Effects.SaveWeapons();
      case "reloadway": Studio.Scenes.ReloadWay = arg; return "reload way " + arg;
      case "reloadnow":
        if (Studio.Scene is { } reloadScene)
        {
          Driver.Instance?.StartCoroutine(Studio.Scenes.Reload(reloadScene, arg == "" ? "unload" : arg));
          return "reloading";
        }
        return "no scene manager";
      case "sceneinfo": return $"loaded {Studio.Scene?.IsSceneLoaded} preview {Studio.Scene?._previewSceneName} sub {Studio.Scene?._subsceneName} backdrop {Studio.Scenes.Loaded} chosen {Plugin.Cfg.Backdrop.Value} reloading {Studio.Scenes.Reloading}";
      case "sotypes":
        return string.Join("\n", Resources.FindObjectsOfTypeAll(Il2CppType.Of<ScriptableObject>()).GroupBy(o => o.GetIl2CppType().FullName)
          .Where(g => g.Key.Contains(arg, StringComparison.OrdinalIgnoreCase)).OrderByDescending(g => g.Count()).Take(40).Select(g => $"{g.Count()} {g.Key}"));
      case "layers": return string.Join(", ", Enumerable.Range(0, 32).Select(i => $"{i}={LayerMask.LayerToName(i)}").Where(x => !x.EndsWith("=")));
      case "pickmodel": if (Studio.Painter != null) { Studio.Painter.SelectedModel = arg; } return "model " + Studio.Painter?.SelectedModel;
      case "picksub": if (Studio.Painter != null) { Studio.Painter.SelectedSubModel = arg; } return "sub " + Studio.Painter?.SelectedSubModel;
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
  static System.Collections.IEnumerator GroupShotTest(Studio.Diorama.File f)
  {
    var home = Studio.Parade.Archetype;
    var t = Time.realtimeSinceStartup;
    yield return Studio.Parade.LoadRun(f, true);
    yield return new WaitForSecondsRealtime(1f);
    var png = Studio.Photo.Png();
    Studio.Parade.Clear();
    Studio.Parade.ShowModel(true);
    Studio.FreeCam.Off();
    yield return Studio.Parade.Back(home);
    if (png != null)
    {
      System.IO.File.WriteAllBytes(System.IO.Path.Combine(Paths.ConfigPath, "DoW4Painter", "groupshot.png"), png);
    }
    Plugin.Logger.LogInfo($"Group shot test: {(png == null ? "no picture" : png.Length / 1024 + " KB")} in {Time.realtimeSinceStartup - t:0.0} s, back on {Studio.Parade.Archetype}");
  }

  static string DescribeUnits()
  {
    var p = Studio.Painter;
    if (p == null)
    {
      return "no painter";
    }
    var lines = new List<string> { $"selected model '{p.SelectedModel}' sub '{p.SelectedSubModel}' index {p._subModelIndex} available {p.AvailableModels?.Count} subs {p.AvailableSubModels?.Count}" };
    for (var i = 0; p.AvailableSubModels != null && i < p.AvailableSubModels.Count; i++)
    {
      lines.Add("  sub option: " + p.AvailableSubModels[i]);
    }
    foreach (var e in Studio.Parade.Roster())
    {
      lines.Add($"{e.Name} | {e.Archetype} dist {e.Distance:0.0} structure {e.Structure} | {string.Join(", ", e.Variants.Select(v => v.Id + (v.Default ? "*" : "")))}");
    }
    var configs = p._currentConfigDataDictionary;
    if (configs != null)
    {
      foreach (var kv in configs)
      {
        lines.Add($"key '{kv.Key}' -> {kv.Value?.Identifier}");
      }
    }
    return string.Join("\n", lines);
  }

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
