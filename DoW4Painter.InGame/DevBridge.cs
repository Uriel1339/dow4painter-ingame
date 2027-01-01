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
      case "state":
      {
        // state: where the game is, for scripts that wait on it (instead of fixed sleeps). "starting" until the main
        // menu has been reached once; then the UI state, loading progress, Painter and focus.
        var lm = SchemeExtras.BattleHook.Manager;
        if (lm == null)
        {
          return $"starting focus {Native.GameFocused()}";
        }
        var ui = lm.UiStateMachine;
        return $"ui {ui?.CurrentStateId ?? "-"} transition {(string.IsNullOrEmpty(ui?.InTransitionId) ? "-" : ui!.InTransitionId)} loading {lm.IsLoading} {lm.LoadingProgress:0.00} "
          + $"battle {(lm._currentBattleSetup != null ? lm._currentBattleSetup.ScenarioModes.ToString().Replace(" ", "") : "-")} painter {Studio.Painter != null} focus {Native.GameFocused()}";
      }
      case "click":
        return Click(new Vector2(float.Parse(arg), Screen.height - float.Parse(arg2)));
      case "uidrag":
        // uidrag x1,y1,x2,y2 (top-left pixels): uGUI's begin drag, drag in steps and end drag on what is under the first
        // point (a panel's title bar), without the real mouse.
        return UiDrag(arg.Split(',').Select(float.Parse).ToArray());
      case "uihover":
        // uihover <x> <y>: the game's pointer-enter on the UI at a screen point (from the top left), without the real
        // mouse; uihover off: pointer-exit on it again.
        return UiHover(arg == "off" ? null : new Vector2(float.Parse(arg), Screen.height - float.Parse(arg2)));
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
      case "mirrorstyle":
        return arg == "" ? Palette.MirrorEdited() : Palette.MirrorNamed((arg + " " + arg2).Trim());
      case "gradtest":
      {
        // gradtest <rotationX> <rotationY> [center] [width] [type] [reflect or radius] [offset x,y,z]: a black and white gradient style "Grad X/Y" painted on the selected parts
        var g = (arg + " " + arg2).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var rx = g.Length > 0 ? g[0] : "0";
        var ry = g.Length > 1 ? g[1] : "0";
        var center = g.Length > 2 ? g[2] : "0.5";
        var width = g.Length > 3 ? g[3] : "1";
        var kind = g.Length > 4 ? g[4] : "Normal";
        var size = g.Length > 5 ? g[5] : "0.5";
        var json = "{\"type\":\"Gradient\",\"color\":\"#101010\",\"smoothness\":0.3,\"gradient\":{\"type\":\"" + kind + "\",\"offset\":[" + (g.Length > 6 ? g[6] : "0,0,0") + "],\"reflect\":" + size + ",\"radius\":" + size + ",\"rotationX\":" + rx + ",\"rotationY\":" + ry + ",\"center\":" + center + ",\"width\":" + width + ",\"color\":\"#F0F0F0\",\"smoothness\":0.3}}";
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Palette.AddBuilt($"Grad {string.Join(' ', g)}", doc.RootElement.Clone());
        return $"gradient {rx}/{ry} built";
      }
      case "studio":
        return StudioCmd(arg, arg2);
      case "battlecam":
        return DevBattle.Cam((arg + " " + arg2).Trim());
      case "battlefind":
        return DevBattle.Find(arg);
      case "battlelod":
        return DevBattle.Lod(arg);
      case "bdecal":
        return BuildingDecalProbe.Run(arg, arg2);
      case "squadlooks":
        return SquadLooks.Dev(arg, arg2);
#if DESK
      case "desk":
        return DeskPanel.Dev(arg, arg2);
#endif
      case "probe":
        return DevProbe.Run(arg, arg2);
      case "pretend":
        // pretend on|off: every mod's multiplayer guards treat a single-player battle as multiplayer (the Mods in
        // multiplayer test; in memory, set it before the battle starts). Data for other players is untouched by it.
        if (arg is "on" or "off")
        {
          DoW4.Shared.MultiplayerMenu.Pretend = arg == "on";
        }
        return $"pretend multiplayer {DoW4.Shared.MultiplayerMenu.Pretend}; in battle {SchemeExtras.BattleHook.InBattle}, real multiplayer "
          + $"{SchemeExtras.BattleHook.Multiplayer}, Painter stock {SchemeExtras.BattleHook.Stock}, decals off {Studio.DecalStore.Off()}";
      case "mpmenu":
        return DoW4.Shared.MultiplayerMenu.Describe() + "\n" + DecalNotice.Describe();
      case "quit":
        Application.Quit();
        return "quitting";
      case "crashnote":
      {
        // What Windows recorded for DawnOfWar4.exe in the last hours (default 24), as the crash note reads it.
        var hours = double.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) ? h : 24;
        var found = Session.WindowsRecords(DateTime.UtcNow.AddHours(-hours));
        return found.Count == 0 ? "nothing recorded" : string.Join("\n", found);
      }
      case "stderr":
        return Session.ErrorOutput();
      case "crashtest":
        // Ends the game. av: an access violation in .NET code (the runtime's fail-fast); thread: an unhandled exception
        // on a worker thread.
        if (arg == "av")
        {
          Driver.RunLater(0.5f, Session.AccessViolation);
          return "access violation in 0.5 s";
        }
        if (arg == "thread")
        {
          new System.Threading.Thread(() => throw new InvalidOperationException("crash test on a worker thread")).Start();
          return "thrown";
        }
        return "crashtest av|thread";
    }
    return "unknown command";
  }

  static string StudioCmd(string action, string arg)
  {
    switch (action)
    {
      // The game's window at another shape, for panels on wide screens: "studio window 2560 720".
      case "window":
      {
        var wh = arg.Split(' ');
        Screen.SetResolution(int.Parse(wh[0]), int.Parse(wh[1]), wh.Length > 2 && wh[2] == "full" ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
        return "window " + arg;
      }
      case "free": Studio.FreeCam.Toggle(); return "free " + Studio.FreeCam.On;
      case "freeat":
      {
        // freeat x,y,z [tx,ty,tz]: the free camera at a point, looking at another (default: the model's middle)
        var v = arg.Split(new[] { " " }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToArray();
        var at = new Vector3(v[0][0], v[0][1], v[0][2]);
        var target = v.Length > 1 ? new Vector3(v[1][0], v[1][1], v[1][2]) : (Studio.Model != null ? Studio.Model.position + Vector3.up * 10f : Vector3.zero);
        Studio.FreeCam.Start(at, Quaternion.LookRotation(target - at));
        return "free cam at " + at + " looking at " + target;
      }
      case "battlefield": Studio.FreeCam.BattlefieldView(); return "ok";
      case "pose": Studio.Pose.Next(int.TryParse(arg, out var by) ? by : 1); return Studio.Pose.Name;
      case "poses": Studio.Pose.Refresh(); return Studio.Pose.Count + " animations";
      case "default": Studio.Pose.Default(); return "ok";
      case "arrange": Studio.Parade.SetArranging(!Studio.Parade.Arranging); return "arranging " + Studio.Parade.Arranging;
      case "replace": Studio.Parade.Replace(); return "ok";
      case "repaint": Studio.Parade.Repaint(); return "started";
      case "hidemodel": Studio.Parade.ShowModel(Studio.Parade.ModelHidden); return "hidden " + Studio.Parade.ModelHidden;
      case "uioff": Studio.HideUi.Toggle(); return "off " + Studio.HideUi.On;
      case "modui": ModUi.Toggle(); return "mod UI hidden " + ModUi.Hidden;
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
      case "patsharp":
        // patsharp [off|aa|copy|probe|mips|config]: how the Painter's bake draws the mod's patterns (PatternSharp), then a
        // re-bake
        if (arg != "")
        {
          PatternSharp.ModeOverride = arg == "config" ? null : arg;
          PatternSharp.Rebake();
        }
        return PatternSharp.Status();
      case "patforce":
        // patforce <pattern>|none: every layer with one of the mod's patterns bakes with this one (a size without
        // repainting), then a re-bake
        PatternSharp.Force = arg == "" || arg == "none" ? null : arg;
        PatternSharp.Rebake();
        return PatternSharp.Status();
      case "patdensity":
        // patdensity <pixels>: the aa copies' design pixels per bake texel at size L, then a re-bake
        PatternSharp.Density = float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
        PatternSharp.Rebake();
        return PatternSharp.Status();
      case "patenc":
        // patenc auto|full|hard|half|low: how a copy texel's coverage becomes the shader's value
        if (arg != "")
        {
          PatternSharp.Encoding = arg;
          PatternSharp.Rebake();
        }
        return PatternSharp.Status();
      case "pattest":
      {
        // pattest <pattern> [#main] [#second] [strength]: a Pattern style with one of the mod's patterns, painted on the
        // selected parts (selectat / selectall first; the Advanced painter open)
        var t = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var main = t.Length > 1 ? t[1] : "#1E3A8A";
        var second = t.Length > 2 ? t[2] : "#F2EFE6";
        var strength = t.Length > 3 ? t[3] : "1";
        PatternLibrary.Ensure(t[0]);
        var json = "{\"type\":\"Pattern\",\"color\":\"" + main + "\",\"smoothness\":0.3,\"pattern\":{\"name\":\"" + t[0] + "\",\"color\":\"" + second + "\",\"strength\":" + strength + "}}";
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Palette.AddBuilt($"Pat {t[0]}", doc.RootElement.Clone());
        return "pattern style built: " + json;
      }
      case "patsize":
        PatternSize.SetScale(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture));
        PatternSize.Tick();
        return "pattern now " + PatternTiles.Picker?._setMaterial?.PatternData?.Pattern;
      case "tpose":
        Studio.TPose.Toggle();
        return "t-pose " + Studio.TPose.On + ": " + Studio.TPose.Last;
      case "cage":
        // cage: state per scheme, copies and battle units; cage toggle|warsuit: the Warsuit's for the scheme on show;
        // cage sentinel: the Sentinel's.
        if (arg == "toggle" || arg == "warsuit")
        {
          RollCage.Toggle(RollCage.Kind.Warsuit);
        }
        else if (arg == "sentinel")
        {
          RollCage.Toggle(RollCage.Kind.Sentinel);
        }
        return RollCage.Describe();
      case "weapons":
        Studio.Weapons.Cycle();
        return Studio.Weapons.Describe();
      case "selectall": return Studio.Parts.SelectAll(arg == "model");
      case "rotate":
      {
        // rotate <yaw>,<times>: turn the model as the right mouse button does
        var rv = arg.Split(',');
        var times = rv.Length > 1 ? int.Parse(rv[1]) : 1;
        for (var i = 0; i < times; i++)
        {
          Studio.Scene?.RotateDisplayedPuppet(0f, float.Parse(rv[0], System.Globalization.CultureInfo.InvariantCulture));
        }
        return "rotated " + times;
      }
      case "partmasks": return Studio.Parts.DescribeMasks();
      case "unitsinfo": return Units.Describe();
      // unitcoverage: every unit of the game and mods vs the Painter's unit menu (report: unit-coverage.txt)
      case "unitcoverage": return UnitCoverage.Run();
      // postershots: the Photo Studio's Poster shots button (Dec 25)
      case "postershots": Studio.Parade.PosterShots(); return "poster shots started";
      // usedon <style id>: the style label's "Used on" line and counts for a style of the scheme being edited (Dec 25)
      case "usedon": return arg == "" ? Studio.StyleTools.AllUses() : Studio.StyleTools.UsedOn(arg) + " | " + string.Join(", ", Studio.StyleTools.UseCounts(arg).Select(kv => $"{kv.Key} {kv.Value}"));
      // campaignunits: Nulpherus-1 (archetype, army bases, Painter entries, preview clip)
      case "campaignunits": return Units.CampaignDescribe();
      case "guardsetup": return Units.GuardSetup();
      case "partnames": return Units.PartNames(arg);
      case "export": return Studio.Export.Run(arg);
      case "texts": return Units.FindTexts(arg);
      case "vehicleinfo": return Units.VehicleInfo(arg);
      case "modelinfo": return Units.ModelInfo(arg);
      // modelshow id 0|1: the unit data's own ShowInArmyPainter (dev: does the battle bake need it?)
      case "modelshow": return Units.ModelShow(arg);
      case "schemekeys": return Units.SchemeKeys(arg);
      case "unitsexp":
      {
        // unitsexp archetype:dataId,... : inject units into the list of the faction on show, then refresh it
        Units.DevInject.Clear();
        foreach (var pair in arg.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
          var kv = pair.Split(':');
          Units.DevInject.Add((kv[0], kv[1]));
        }
        Studio.Painter?.RefreshModelsForFaction();
        return string.Join("\n", Units.Added.Where(x => x.StartsWith("inject")));
      }
      case "maskclean": return string.Join(" | ", MaskClean.Report) + "\n" + MaskClean.OnShow();
      case "maskcensus":
      {
        // maskcensus [body material]: islands per part in the masks of the unit on show (all parts: the 8 most split)
        var part = -1;
        if (arg.Trim() != "")
        {
          var bm = arg.Split(' ');
          part = int.Parse(bm[0]) * 32 + int.Parse(bm[1]);
        }
        var lines = new List<string>();
        var bakers = Studio.Scene?._bakers;
        for (var i = 0; bakers != null && i < bakers.Count; i++)
        {
          if (bakers[i]?._modelData?.RegionMaskTexture is { } tex)
          {
            lines.Add(MaskClean.Census(tex, part));
          }
        }
        return lines.Count == 0 ? "no masks" : string.Join("\n", lines);
      }
      case "maskmin":
        // maskmin <texels>: mask clean merges runs smaller than this (for masks cleaned from now on; show the unit again)
        // maskmin titan <texels>: the same for God Machines' Titans only
        if (arg.StartsWith("titan "))
        {
          MaskClean.TitanMinIsland = int.Parse(arg[6..]);
        }
        else
        {
          MaskClean.MinIsland = int.Parse(arg);
        }
        MaskClean.Forget();
        return $"mask clean: islands under {MaskClean.MinIsland} texels merge, on Titans under {MaskClean.TitanMinIsland} (masks cleaned again when the unit is shown again)";
      case "decalnames":
        return DecalNames.State();
      case "decalids":
        return DecalNames.Find(arg);
      case "perfpanel":
        return StudioPanel.PerfPanel();
      case "hover":
      {
        // hover none: the scene's hovered part set to (-1, -1) and the outline redrawn; hover clear: every outline
        // cleared; hover <x> <y>: the game's own hover at a screen point (from the top left)
        var scn = Studio.Scene;
        if (scn == null)
        {
          return "no scene";
        }
        if (arg == "none")
        {
          scn._hoveredBodyPart = new Vector2Int(-1, -1);
          scn.UpdateOutline();
          return "hovered part (-1, -1), outline redrawn";
        }
        if (arg == "clear")
        {
          scn.ClearAllOutlines();
          return "all outlines cleared";
        }
        if (arg.StartsWith("set "))
        {
          // hover set <body part> <material>: that part hovered, as the cursor over it does
          var bm = arg[4..].Split(' ');
          scn._hoveredBodyPart = new Vector2Int(int.Parse(bm[0]), int.Parse(bm[1]));
          scn.UpdateOutline();
          return $"hovered part {scn._hoveredBodyPart}, outline redrawn";
        }
        var hxy = arg.Split(' ');
        scn.HoverBodyPart(new Vector2(float.Parse(hxy[0]), Screen.height - float.Parse(hxy[1])), Color.white);
        return "hovering";
      }
      case "selectat":
      {
        // selectat <x> <y> [add]: the Painter selects the part at the screen point (from the top left), as a click does
        var xy = arg.Split(' ');
        Studio.Scene?.SelectBodyPart(new Vector2(float.Parse(xy[0]), Screen.height - float.Parse(xy[1])), xy.Length > 2 && xy[2] == "add", Color.yellow);
        return "selecting";
      }
      case "selmods":
      {
        // selmods: the scene's selected parts and its selection / highlight / hover modifier counts
        var scn = Studio.Scene;
        var mods = new List<string>();
        for (var mi = 0; scn?._selectionModifiers != null && mi < scn._selectionModifiers.Count; mi++)
        {
          mods.Add(scn._selectionModifiers[mi]?.Cast<Il2CppSystem.Object>().GetIl2CppType().Name ?? "null");
        }
        return scn == null ? "no scene" : $"selected {scn._selectedBodyParts?.Count} selectionMods {scn._selectionModifiers?.Count} [{string.Join(",", mods)}] highlightMods {scn._highlightModifiers?.Count} hoverParts {scn._materialSlotHoverParts?.Count} hovered {scn._hoveredBodyPart} bakerDirty {scn._bakerDirty}";
      }
      case "skinbones":
      {
        // bones: each skinned renderer of the unit on show, its bones, and its mesh's vertex attributes
        var lines = new List<string>();
        foreach (var c in Studio.Model!.GetComponentsInChildren(Il2CppInterop.Runtime.Il2CppType.Of<SkinnedMeshRenderer>(), true))
        {
          var smr = c.Cast<SkinnedMeshRenderer>();
          var m = smr.sharedMesh;
          var attrs = new List<string>();
          for (var ai = 0; m != null && ai < m.vertexAttributeCount; ai++)
          {
            var d0 = m.GetVertexAttribute(ai);
            attrs.Add($"{d0.attribute} {d0.format}x{d0.dimension} s{d0.stream}");
          }
          var bones = smr.bones;
          var names = new List<string>();
          for (var bi = 0; bones != null && bi < bones.Length; bi++)
          {
            names.Add($"{bi}:{bones[bi]?.name}");
          }
          lines.Add($"{smr.name} mesh {m?.name} {m?.vertexCount} v, readable {m?.isReadable}, attrs [{string.Join(", ", attrs)}] bones {names.Count}: {string.Join(" ", names)}");
        }
        return string.Join(" || ", lines);
      }
      case "regionprops":
      {
        // regionprops: every region-mask property on the unit's renderer materials and the bakers' materials
        var lines = new List<string>();
        void Props(string who, Material? mat)
        {
          if (mat == null)
          {
            return;
          }
          var found = new List<string>();
          foreach (var pn in mat.GetPropertyNames(MaterialPropertyType.Matrix))
          {
            found.Add($"{pn}=matrix {mat.GetMatrix(pn).ToString().Replace("\n", " ")}");
          }
          foreach (var pn in mat.GetPropertyNames(MaterialPropertyType.Vector))
          {
            if (pn.Contains("Region") || pn.Contains("Mask"))
            {
              found.Add($"{pn}={mat.GetVector(pn)}");
            }
          }
          foreach (var pn in mat.GetTexturePropertyNames())
          {
            if (pn.Contains("Region") || pn.Contains("Mask"))
            {
              found.Add($"{pn}={mat.GetTexture(pn)?.name}");
            }
          }
          lines.Add($"{who} '{mat.name}' shader {mat.shader?.name}: {string.Join("; ", found)}");
        }
        foreach (var c in Studio.Model!.GetComponentsInChildren(Il2CppInterop.Runtime.Il2CppType.Of<Renderer>(), true))
        {
          var r = c.Cast<Renderer>();
          Props("renderer " + r.name, r.sharedMaterial);
        }
        var bk = Studio.Scene?._bakers;
        for (var bi = 0; bk != null && bi < bk.Count; bi++)
        {
          Props("baker source " + bk[bi]?._modelData?.name, bk[bi]?.SourceMaterial);
          Props("model data " + bk[bi]?._modelData?.name, bk[bi]?._modelData?._material);
        }
        return string.Join(" || ", lines);
      }
      case "uvcompare":
      {
        // uvcompare: the main renderer's UVs as BakeMesh gives them against the graphics card's, for a few vertices
        var lines = new List<string>();
        foreach (var c in Studio.Model!.GetComponentsInChildren(Il2CppInterop.Runtime.Il2CppType.Of<SkinnedMeshRenderer>(), true))
        {
          var smr = c.Cast<SkinnedMeshRenderer>();
          var baked = new Mesh();
          smr.BakeMesh(baked, true);
          var cpu = baked.uv;
          var gpu = AutoParts.ReadAttribute(smr.sharedMesh, UnityEngine.Rendering.VertexAttribute.TexCoord0, out var dim);
          var cpuPos = baked.vertices;
          var gpuPos = AutoParts.ReadAttribute(smr.sharedMesh, UnityEngine.Rendering.VertexAttribute.Position, out var pd);
          var sample = new List<string>();
          for (var vi = 0; vi < cpu.Length && sample.Count < 6; vi += Math.Max(1, cpu.Length / 6))
          {
            sample.Add($"v{vi}: cpu uv {cpu[vi]} gpu uv ({gpu![vi * dim]:0.00}, {gpu[vi * dim + 1]:0.00}) | cpu pos {cpuPos[vi]} gpu pos ({gpuPos![vi * pd]:0.00}, {gpuPos[vi * pd + 1]:0.00}, {gpuPos[vi * pd + 2]:0.00})");
          }
          lines.Add($"{smr.name}: {cpu.Length} cpu, {gpu?.Length / Math.Max(1, dim)} gpu: {string.Join(" ; ", sample)}");
          UnityEngine.Object.Destroy(baked);
        }
        return string.Join(" || ", lines);
      }
      case "autowait": return AutoParts.Waiting();
      case "masklookup":
      {
        // masklookup: each baker's model data region mask lookup table and the material's region mask settings
        var lines = new List<string>();
        var bk = Studio.Scene?._bakers;
        for (var bi = 0; bk != null && bi < bk.Count; bi++)
        {
          var md = bk[bi]?._modelData;
          var lk = md?._regionMaskLookup;
          var vals = new List<string>();
          for (var li = 0; lk != null && li < lk.Length; li++)
          {
            vals.Add(lk[li].ToString());
          }
          var mat = md?._material;
          var extra = mat == null ? "" : $" R {(mat.HasProperty("_RegionMaskR") ? mat.GetVector("_RegionMaskR").ToString() : "-")} G {(mat.HasProperty("_RegionMaskG") ? mat.GetVector("_RegionMaskG").ToString() : "-")} steps {(mat.HasProperty("_RegionMaskSteps") ? mat.GetVector("_RegionMaskSteps").ToString() : "-")}";
          lines.Add($"{md?.name}: lookup {lk?.Length} [{string.Join(",", vals)}]{extra}");
        }
        return string.Join(" || ", lines);
      }
      case "selinfo":
      {
        // selinfo: each selection layer's colour and regions
        var scn = Studio.Scene;
        var lines = new List<string>();
        for (var mi = 0; scn?._selectionModifiers != null && mi < scn._selectionModifiers.Count; mi++)
        {
          var layer = scn._selectionModifiers[mi]?.TryCast<KingArt.Dow.ArmyPainter.ArmyPainterBrushLayer>();
          var regs = new List<string>();
          for (var ri = 0; layer?._regions != null && ri < layer._regions.Count; ri++)
          {
            regs.Add($"{layer._regions[ri].x}/{layer._regions[ri].y}");
          }
          lines.Add(layer == null ? "not a brush layer" : $"colour {layer.color} body {(int)layer.bodyPartMask:X8} material {(int)layer.materialTypeMask:X8} regions [{string.Join(" ", regs)}] same list as selection {layer._regions?.Pointer == scn._selectedBodyParts?.Pointer}");
        }
        return lines.Count == 0 ? "no selection layers" : string.Join("\n", lines);
      }
      case "selwipe":
      {
        // selwipe: the selection layers removed and a bake asked for
        Studio.Scene?._selectionModifiers?.Clear();
        Studio.Scene?.SetBakerDirty();
        Studio.Painter?.SetPreviewDirty();
        return "wiped";
      }
      case "inputclick":
      {
        // inputclick <x> <y> [shift] [press|release]: the game's own click path (its part selection input's
        // LeftMouseButton: press, then release) at a screen point from the top left, as a real click reaches it
        var ixy = arg.Split(' ');
        var mode = Studio.Scene?.ArmyPainterInputSystem?._partPickingInputMode;
        if (mode == null)
        {
          return "no part selection input";
        }
        mode._mousePosition = new Vector2(float.Parse(ixy[0]), Screen.height - float.Parse(ixy[1]));
        mode._shiftHeld = ixy.Length > 2 && ixy[2] == "shift";
        var steps = ixy.Contains("press") ? new[] { true } : ixy.Contains("release") ? new[] { false } : new[] { true, false };
        var said = new List<string>();
        foreach (var down in steps)
        {
          said.Add($"{(down ? "press" : "release")} returned {mode.LeftMouseButton(down, false)}");
        }
        return $"{string.Join(", ", said)}; selected {Studio.Scene?._selectedBodyParts?.Count}";
      }
      case "inputprefix":
        // inputprefix on|off: the Armoury piece click prefix on the game's input (A/B test)
        Studio.ArmouryPieces.InputClick = arg != "off";
        return "piece click prefix on the game's input " + (Studio.ArmouryPieces.InputClick ? "on" : "off");
      case "siteupdate":
        // siteupdate: the Studio's "Update dow4painter.com scheme" button, for the scheme on show
        return Studio.SiteUpdate.Start();
      case "sitecode":
        // sitecode: the scheme on show's code, whether the site has extras for it, the paint hash now and at creation
        return Studio.SiteUpdate.Describe();
      case "editwatch":
        // editwatch: what the last scheme edit kept and put back (Discard Changes)
        return Studio.EditWatch.Last;
      case "filecheck":
        // filecheck: schemes whose .scheme file has other decal places than the mod's record (read so far)
        return Studio.DecalStore.FileReport();
      case "loadsteps":
      {
        // loadsteps seq|all|game [limit]: how the next battle load bakes the units' paint (LoadSteps)
        var how = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (how.Length > 0)
        {
          LoadSteps.Sequential = how[0] switch { "seq" => true, "all" => false, _ => null };
          LoadSteps.Limit = how.Length > 1 ? int.Parse(how[1]) : 0;
        }
        return $"one by one {LoadSteps.Sequential?.ToString() ?? "as the game has it"}, limit {LoadSteps.Limit}";
      }
      case "selparts":
      {
        // selparts: the selected parts as body/material pairs
        var sp = Studio.Scene?.GetSelectedBodyParts();
        var list = new List<string>();
        for (var i = 0; sp != null && i < sp.Count; i++)
        {
          list.Add($"{sp[i].x}/{sp[i].y}");
        }
        var target = typeof(Assets.Code.ArmyPainter.ArmyPainterSceneManager).GetMethod("SelectBodyPart");
        var info = target == null ? null : HarmonyLib.Harmony.GetPatchInfo(target);
        var input = typeof(Assets.Code.ArmyPainter.Input.ArmyPainterPartSelectionInputMode).GetMethod("LeftMouseButton");
        var info2 = input == null ? null : HarmonyLib.Harmony.GetPatchInfo(input);
        return $"{list.Count} selected: {string.Join(" ", list)} | clicks kept by panels {PanelClicks.Kept} | last click: {Studio.ArmouryPieces.LastClick}"
          + $" | SelectBodyPart prefixes: {(info == null ? "none" : string.Join(",", info.Prefixes.Select(p => p.PatchMethod.DeclaringType?.Name + "." + p.PatchMethod.Name)))}"
          + $" | LeftMouseButton prefixes: {(info2 == null ? "none" : string.Join(",", info2.Prefixes.Select(p => p.PatchMethod.DeclaringType?.Name + "." + p.PatchMethod.Name)))}";
      }
      case "clearclick":
      {
        // clearclick: a click of the game's own on an empty corner of the screen (does the game deselect on a miss?)
        Studio.Scene?.SelectBodyPart(new Vector2(5, 5), false, Color.yellow);
        return "clicked the corner";
      }
      case "boxselect":
      {
        // boxselect x0 y0 x1 y1 [add]: box select over that screen rectangle (from the top left)
        var v = arg.Split(' ');
        float x0 = float.Parse(v[0]), y0 = Screen.height - float.Parse(v[1]), x1 = float.Parse(v[2]), y1 = Screen.height - float.Parse(v[3]);
        return Studio.Parts.SelectIn(Rect.MinMaxRect(Mathf.Min(x0, x1), Mathf.Min(y0, y1), Mathf.Max(x0, x1), Mathf.Max(y0, y1)), v.Length > 4 && v[4] == "add");
      }
      case "boxshare": Studio.Parts.BoxShare = float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture); return "box share " + Studio.Parts.BoxShare;
      case "quick":
      {
        // quick body,kind,add|select : step the quick select's body and kind pickers, then select (or add)
        var q = arg.Split(',');
        Studio.Parts.PickBody(int.Parse(q[0]));
        Studio.Parts.PickKind(int.Parse(q[1]));
        return Studio.Parts.BodyText + " | " + Studio.Parts.KindText + " | " + (q.Length > 2 ? Studio.Parts.SelectMatching(q[2] == "add") : "");
      }
      case "clickadds": Studio.Parts.ToggleClickAdds(); return "click adds " + Studio.Parts.ClickAdds;
      case "partclear": return Studio.Parts.ClearKept();
      case "partlist": return Studio.Parts.DescribeList();
      case "partstep": return Studio.Parts.Step(int.Parse(arg == "" ? "1" : arg), false) + " | " + Studio.Parts.ListText;
      case "highlight":
      {
        // highlight <body>/<material>[,...]: the Painter selects and highlights exactly these parts
        var list = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
        foreach (var item in arg.Split(','))
        {
          var bm = item.Split('/');
          list.Add(new Vector2Int(int.Parse(bm[0]), int.Parse(bm[1])));
        }
        Studio.Scene?.SetSelectedBodyParts(list);
        Studio.Scene?.HighlightBodyParts(list, Color.yellow, false);
        return $"highlighted {list.Count}";
      }
      case "selection":
      {
        // selection: the Painter's selected parts (body part / material type) and the game's masks for each
        var sel = Studio.Scene?.GetSelectedBodyParts();
        var items = new List<string>();
        for (var i = 0; sel != null && i < sel.Count; i++)
        {
          items.Add($"{sel[i].x}/{sel[i].y} ({(int)Studio.Scene!.GetBodyPartMask(sel[i].x):X8}/{(int)Studio.Scene.GetMaterialTypeMask(sel[i].y):X8})");
        }
        return $"{items.Count} selected: {string.Join(", ", items)}";
      }
      case "gradfit": return Studio.GradientFit.Fit() + " | " + Studio.GradientFit.Last;
      case "gradprobe": return Studio.GradientFit.Probe();
      case "decalowncolours": return Studio.Decals.OwnColours();
      case "decalarmycolours": return Studio.Decals.ArmyColours();
      case "decalskip":
      {
        // decalskip <x> <y>: the picked decal leaves out the part at that screen point (from the top left)
        var xy = arg.Split(' ');
        return Studio.DecalPlace.Skip(new Vector2(float.Parse(xy[0]), Screen.height - float.Parse(xy[1])));
      }
      case "decalstretch":
      {
        // decalstretch dx,dy: wider/narrower (x) or taller/shorter (y) by a step, as the panel's - + buttons
        var v = arg.Split(',');
        return Studio.Decals.StretchBy(int.Parse(v[0]), int.Parse(v[1]));
      }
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
      case "decalpack": return Studio.DecalStore.PackTest(arg);
      case "decalmirror": return Studio.Decals.MirrorCopy();
      // Flip the picked decal in place: x (left-right) or y (upside down), as the panel's buttons.
      case "flipdecal": return Studio.Decals.Flip(arg != "y");
      // Copy / paste / unlink and the symbol filter by army (Dan [RC], Dec 15), as the panel's buttons.
      case "decalcopy": return Studio.Decals.Copy();
      case "decalpaste": return Studio.Decals.Paste();
      case "decallinkcopied": return Studio.Decals.Link();
      case "decallayer": return Studio.Decals.LayerBy(int.Parse(arg));
      case "decalpasteall": return Studio.Decals.PasteOnAllLikeIt();
      case "decalpastemode": return Studio.Decals.TogglePasteMode();
      case "decalunlink": return Studio.Decals.Unlink();
      case "decalunlinkall": return Studio.Decals.UnlinkAll();
      case "decallinked": return Studio.Decals.LinkedCount + " | " + Studio.Decals.CopyText + " | " + Studio.Decals.SymbolName;
      case "decalarmy": return Studio.Decals.SymbolArmyBy(arg == "" ? 1 : int.Parse(arg));
      case "decallink":
      {
        // decallink <type id>: dev test of a link as 0.10.1 made them, the picked decal put on another decal's own type
        if (Studio.Decals.PickedPlace is not { } t)
        {
          return "pick a decal first";
        }
        t.DecalStyleIdentifier = arg;
        t.CustomStencilPattern = "";
        Studio.Painter?.SetPreviewDirty();
        return $"{t.TargetIdentifier} now on {arg}; linked to {Studio.Decals.LinkedCount} (counted up to 0.5 s late)";
      }
      case "decalcopyall": return Studio.Decals.CopyToAllUnits();
      case "pieces":
      {
        // pieces [x y]: what the Armoury's PieceParts tells (the piece part under a screen point from the top left)
        var xy = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return Studio.ArmouryPieces.Describe(xy.Length >= 2 ? new Vector2(float.Parse(xy[0]), Screen.height - float.Parse(xy[1])) : null);
      }
      // Studio setups: the setup now as JSON (to a file when given), put back from a file, uploaded, or loaded by code.
      case "setupjson":
      {
        var json = Studio.Setup.ToJson(Studio.Setup.Capture());
        if (arg != "")
        {
          File.WriteAllText(arg, json);
          return $"{json.Length} bytes to {arg}";
        }
        return json;
      }
      case "setupapply":
      {
        var d = System.Text.Json.JsonSerializer.Deserialize<Studio.Setup.Data>(File.ReadAllText(arg), new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (d == null)
        {
          return "empty";
        }
        Studio.Setup.Apply(d, Path.GetFileNameWithoutExtension(arg));
        return "applying";
      }
      case "titan":
        if (arg == "full" || arg == "small")
        {
          if ((arg == "full") != Studio.TitanSize.Full)
          {
            Studio.TitanSize.Toggle();
          }
        }
        return $"available {Studio.TitanSize.Available} full {Studio.TitanSize.Full} on show {Studio.Titans.OnShow?.Id ?? "none"} ({Studio.TitanSize.Label}) root {(Studio.Scene?._root is { } tr ? tr.localScale.x : -1):0.###} model {(Studio.Model is { } tm ? tm.localScale.x : -1):0.###} lossy {(Studio.Model is { } tml ? tml.lossyScale.x : -1):0.###}";
      case "setupcopy": Studio.Setup.Copy(); return "uploading";
      // setupexample <title>: an example setup for the Studio Room, sent with hold (pending until approved in wp-admin);
      // setupanswer: the last upload's code and status ("publish" means it went live: stop).
      case "setupexample": Studio.Setup.Copy(arg.Trim(), true); return "uploading, held: " + arg.Trim();
      case "setupanswer": return Studio.Setup.LastAnswer == "" ? "no answer yet" : Studio.Setup.LastAnswer;
      case "setupload": Studio.Setup.Load(arg.Trim()); return "loading " + arg.Trim();
      case "scantime":
      {
        // scantime: what the twice-a-second menu scans cost right now.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var textCount = UnityEngine.Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<TMPro.TMP_Text>(), FindObjectsSortMode.None).Length;
        var find = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        var open = PainterTab.Ensure();
        var tab = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        CampaignSwitch.Tick(SchemeExtras.BattleHook.Manager?.UiStateMachine?.CurrentStateId ?? "");
        var camp = sw.Elapsed.TotalMilliseconds;
        return $"{textCount} texts found in {find:0.0} ms; painter tab {tab:0.0} ms (open {open}); campaign {camp:0.0} ms";
      }
      case "oldscans":
      {
        // oldscans on|off: the screen scans run on every screen (as before 0.9.1), to measure the stutter.
        Driver.OldScans = arg == "on";
        return $"old scans {(Driver.OldScans ? "on" : "off")}";
      }
      case "frames":
        // frames <seconds>: measure frame times; frames (no number): the result
        if (arg != "")
        {
          FrameProbe.Start(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture));
          return "measuring " + arg + " s";
        }
        return FrameProbe.Report();
      case "perf":
        // perf: the performance report now (also written to BepInEx/DoW4Painter-performance.txt)
        return Perf.Write();
      case "decalall": return Studio.Decals.AllParts();
      case "decalonly":
      {
        // decalonly x y: the picked decal only on the part at the screen point (from the top left)
        var xy = arg.Split(' ');
        return Studio.DecalPlace.Only(new Vector2(float.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture), Screen.height - float.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture)));
      }
      case "unitpack":
      {
        // unitpack: for every custom scheme with data for the mod's extra units (The Lion, Scarabs, Guard, God Machines),
        // whether the game's own packing (the scheme code / lobby) keeps that data
        var svc = Assets.Code.ArmyPainter.IArmyPainterSchemeService.Instance?.TryCast<Assets.Code.ArmyPainter.ArmyPainterSchemeService>();
        var customs = svc?._customSchemes;
        var extra = new[] { "spm_primarch", "nec_scarabs", "imp_", "gm_" }.Concat(Studio.Titans.All.Select(t => t.Id)).ToArray();
        var lines = new List<string>();
        for (var i = 0; svc != null && customs != null && i < customs.Count && lines.Count < 12; i++)
        {
          var d = customs[i];
          var dict = d?.ArchetypeDataDictionary;
          if (dict == null)
          {
            continue;
          }
          var mine = new List<string>();
          foreach (var kv in dict)
          {
            if (extra.Any(e => kv.Key.StartsWith(e) || kv.Key.Contains(e)))
            {
              mine.Add(kv.Key);
            }
          }
          if (mine.Count == 0)
          {
            continue;
          }
          var back = svc.GetDecompressedArmyPainterScheme(svc.GetCompressedSchemeAsBase64(d));
          var kept = mine.Where(k => back?.ArchetypeDataDictionary?.ContainsKey(k) == true).ToList();
          lines.Add($"'{d.Title}' ({d.Identifier}): {string.Join(",", mine)} -> after packing {(kept.Count == mine.Count ? "all kept" : "kept " + string.Join(",", kept))}");
        }
        return lines.Count == 0 ? "no custom scheme has data for the extra units" : string.Join("\n", lines);
      }
      case "banime":
        // banime [on|off] [comic|rim]: the battle anime look setting, then its state
        foreach (var w in arg.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
          if (w == "on" || w == "off" || w == "models" || w == "whole") Plugin.Cfg.BattleAnime.Value = w switch { "off" => "Off", "whole" => "WholePicture", _ => "Models" };
          if (w == "comic") Plugin.Cfg.BattleAnimeComic.Value = !Plugin.Cfg.BattleAnimeComic.Value;
          if (w == "rim") Plugin.Cfg.BattleAnimeRim.Value = !Plugin.Cfg.BattleAnimeRim.Value;
          if (w == "flip") Studio.Anime.FlipY = 1f - Studio.Anime.FlipY;
          if (w == "mode1" || w == "mode2") Studio.Anime.BoxMode = w == "mode1" ? 1 : 2;
          if (w == "proj") Studio.Anime.IntoTexture = !Studio.Anime.IntoTexture;
          if (w.StartsWith("x") && float.TryParse(w[1..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var boxScale)) BattleAnime.Scale = boxScale;
        }
        return BattleAnime.Describe() + $" | mode {Studio.Anime.BoxMode} flip {Studio.Anime.FlipY} intoTexture {Studio.Anime.IntoTexture}";
      case "fxui":
      {
        // fx preview | next [n] | place | pick [n] | nudge r f u turn | remove | state
        var a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        switch (a.Length > 0 ? a[0] : "state")
        {
          case "preview": StudioPanel.Say(Studio.Effects.TogglePreview()); break;
          case "next": Studio.Effects.Next(a.Length > 1 ? int.Parse(a[1]) : 1); break;
          case "group": Studio.Effects.NextGroup(a.Length > 1 ? int.Parse(a[1]) : 1); break;
          case "choose": Studio.Effects.Choose(int.Parse(a[1])); break;
          case "place": Studio.Effects.Place(); break;
          case "pick": Studio.Parade.PickEffect(a.Length > 1 ? int.Parse(a[1]) : 1); break;
          case "nudge": Studio.Parade.NudgeEffect(float.Parse(a[1], inv), float.Parse(a[2], inv), float.Parse(a[3], inv), float.Parse(a[4], inv)); break;
          case "remove": Studio.Parade.RemovePickedEffect(); break;
          case "grid": return StudioPanel.EffectGridTest();
        }
        return $"{Studio.Effects.GroupName} | {Studio.Effects.Current} | preview {Studio.Effects.PreviewMode} | {Studio.Parade.EffectPickedText} | parade {Studio.Parade.Count}";
      }
      case "rim":
        // rim [strength]: the rim light setting (saved), then the values
        if (arg != "")
        {
          Plugin.Cfg.RimLight.Value = float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
        }
        return RimLight.Describe();
      case "battleprobe":
      {
        // battleprobe: renderers per layer (skinned / static, a few names), the main camera's culling mask, the rim light
        var lines = new List<string>();
        var byLayer = new Dictionary<int, (int Skinned, int Static, List<string> Names)>();
        foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<Renderer>()))
        {
          var r = o.Cast<Renderer>();
          if (!r.enabled || !r.gameObject.activeInHierarchy)
          {
            continue;
          }
          var l = r.gameObject.layer;
          if (!byLayer.TryGetValue(l, out var e))
          {
            e = (0, 0, new List<string>());
          }
          var skinned = r.TryCast<SkinnedMeshRenderer>() != null;
          e = (e.Skinned + (skinned ? 1 : 0), e.Static + (skinned ? 0 : 1), e.Names);
          if (e.Names.Count < 4 && skinned)
          {
            e.Names.Add(r.transform.root.name + "/" + r.name + " rl " + r.renderingLayerMask);
          }
          byLayer[l] = e;
        }
        foreach (var (l, e) in byLayer.OrderBy(k => k.Key))
        {
          lines.Add($"layer {l} '{LayerMask.LayerToName(l)}': skinned {e.Skinned}, other {e.Static}; {string.Join(" | ", e.Names)}");
        }
        var cam = Camera.main;
        lines.Add($"main camera {cam?.name} mask {cam?.cullingMask:X8}");
        try
        {
          lines.Add($"camera pixels {cam?.pixelWidth}x{cam?.pixelHeight}, scaled {cam?.scaledPixelWidth}x{cam?.scaledPixelHeight}, screen {Screen.width}x{Screen.height}, buffer scale {ScalableBufferManager.widthScaleFactor:0.000}x{ScalableBufferManager.heightScaleFactor:0.000}, dynamic res {UnityEngine.Rendering.DynamicResolutionHandler.instance?.GetCurrentScale():0.000}, allowDynamicResolution {cam?.allowDynamicResolution}");
        }
        catch (Exception e)
        {
          lines.Add("resolution: " + e.Message);
        }
        lines.Add($"rim light _Model_FakeRimLight_Intensity = {Shader.GetGlobalFloat("_Model_FakeRimLight_Intensity")}");
        return string.Join("\n", lines);
      }
      case "tilt":
      {
        // tilt <pitch> [yaw]: the Painter's puppet rotation by these degrees; the rotation before and after
        var a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var before = Studio.Scene?.GetPuppetRotation().eulerAngles;
        Studio.Tilt.SetPitch(a[0]);
        if (a.Length > 1)
        {
          // a turn by the Painter's own rotation (as its drag does)
          Studio.Scene?.RotateDisplayedPuppet(0f, a[1]);
        }
        var after = Studio.Scene?.GetPuppetRotation().eulerAngles;
        return $"before {before} after {after}; tilt {Studio.Tilt.Label} active {Studio.Tilt.Active}";
      }
      case "lift":
      {
        // lift <metres>: the model this high off the ground (0 lands it); the model's position after the next frame
        if (arg != "")
        {
          Studio.Tilt.SetLift(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture));
        }
        return Studio.Tilt.LiftText;
      }
      case "remforgepanel": return RemForgePanel.Describe();
      case "markvii":
      {
        // markvii X Y: the Mark VII helmet part under a screen point (top-left pixels, as "click").
        var xy = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(float.Parse).ToArray();
        var p = Studio.MarkVII.PartAt(new Vector2(xy[0], Screen.height - xy[1]));
        return (p is { } part ? $"part {part} {Studio.Parts.PartName(part)}" : "no helmet part") + " | " + Studio.MarkVII.Last;
      }
      case "sections": return $"open [{Plugin.Cfg.StudioOpenSections.Value}] hidden [{Plugin.Cfg.StudioHiddenSections.Value}]";
      case "panelscroll": return StudioPanel.ScrollTo(float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture));
      case "quickbody": Studio.Parts.PickBody(int.Parse(arg)); return Studio.Parts.BodyText + " | " + Studio.Parts.KindText;
      case "quickkind": Studio.Parts.PickKind(int.Parse(arg)); return Studio.Parts.BodyText + " | " + Studio.Parts.KindText;
      case "decalcheck": return Studio.DecalPlace.Check(Studio.Decals.Places());
      case "decalmark":
      {
        // decalmark: where the picked decal's centre is on screen (from the top left), as its gold ring is drawn
        if (Studio.Decals.At(Studio.Decals.Picked) is not { } dt)
        {
          return "no decal picked";
        }
        return Studio.DecalPlace.Marker(dt) is { } mk ? $"picked decal at {mk.At.x:0}, {Screen.height - mk.At.y:0} (radius {mk.Radius:0} px) on {Studio.DecalPlace.SpotInfo}; place {dt.Position} style {dt.DecalStyleIdentifier} mask {dt.BodyPartMask}" : "picked decal not on screen";
      }
      case "see":
        return SeeThrough.Dev(arg);
      case "gizmo":
        // gizmo: where the picked decal's handles are (from the top left); gizmo <handle> <right> <up>: that one dragged by pixels
        return DecalGizmo.Dev(arg);
      case "decaltwins":
      {
        // decaltwins <x> <y>: the meshes under a screen point (from the top left), and who shares the hit's texel
        var txy = arg.Split(' ');
        return Studio.DecalPlace.Twins(new Vector2(float.Parse(txy[0]), Screen.height - float.Parse(txy[1])));
      }
      case "decalfree":
      {
        // decalfree <x> <y> [move]: place a decal (or move the picked one) where the screen point (from the top left, as
        // click takes it) meets the model
        var xy = arg.Split(' ');
        var at = new Vector2(float.Parse(xy[0]), Screen.height - float.Parse(xy[1]));
        // decalfree x y linked|copy: a copy of the picked decal (as the panel's Add a linked copy / Add a copy)
        return Studio.DecalPlace.At(at, xy.Length > 2 && xy[2] == "move", xy.Length > 2 ? xy[2] : "add") + "\n" + Studio.Decals.Describe();
      }
      case "armysymbol":
      {
        // armysymbol <pickable id|->: the open scheme's chapter icon ("-": none), as the Painter's decal slot sets it
        if (Studio.Painter?._workingScheme?.DecalValues?._definedDecals is not { } defs || !defs.TryGetValue("ChapterIcon", out var icon))
        {
          return "no chapter icon type";
        }
        icon.PickableDecalId = arg == "-" ? "" : arg;
        Studio.Painter?.SetPreviewDirty();
        return $"chapter icon '{icon.PickableDecalId}'";
      }
      case "decaltap":
      {
        // decaltap <x> <y>: a press at a screen point (from the top left) on the next frame, through the mod's own click
        // reading, as the click after "+ New decal"; the real mouse stays where it is
        var tap = arg.Split(' ');
        Presses.DevAt = new Vector2(float.Parse(tap[0]), Screen.height - float.Parse(tap[1]));
        Presses.DevTap = true;
        return $"armed '{Studio.DecalPlace.Armed}'";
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
      case "decalfinish":
      {
        // decalfinish <metal> <gloss>: metallic and smoothness (0-1) for the picked decal's bake (negative: the game's)
        var words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length > 0 && words[0] == "render")
        {
          // decalfinish render <metal> <gloss> [red] | render off: the finish on every decal as the baker draws it
          if (words.Length > 1 && words[1] == "off")
          {
            Studio.DecalFinish.RenderTest = null;
          }
          else
          {
            // decalfinish render <metal> <gloss> [red] [all]: "all" also clears the decal's skipped targets (ignore)
            var v = words.Skip(1).Where(x => x != "red" && x != "all").Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            Studio.DecalFinish.RenderTest = (v.Length > 0 ? v[0] : 1f, v.Length > 1 ? v[1] : 1f, words.Contains("red"), words.Contains("all"));
          }
          Studio.Painter?.SetPreviewDirty();
          return "render test " + (Studio.DecalFinish.RenderTest?.ToString() ?? "off");
        }
        var f = words.Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return Studio.DecalFinish.Set(f.Length > 0 ? f[0] : -1, f.Length > 1 ? f[1] : 0.5f) + " | " + Studio.DecalFinish.Text;
      }
      case "bgroups":
        // bgroups level <n>: pretend only that mip level is loaded (-1 off)
        if (arg.StartsWith("level "))
        {
          BuildingGroups.TestLevel = int.Parse(arg[6..]);
          return "test level " + BuildingGroups.TestLevel;
        }
        // bgroups: the building colour group copies made (set one: modextras set dow4.buildingcolours.gold #RRGGBB)
        return BuildingGroups.Report();
      case "terrainprobe":
        // terrainprobe [filter]: the floor materials (with the Necron realm colour) and their shader's properties, the
        // textures they leave to globals (priority 4, a realm colour per army)
        return TerrainProbe(arg);
      case "floortile":
        // floortile [terrain #RRGGBB|clear]: the terrain tiles, or one tile's realm colour through its property block
        return FloorTile(arg);
      case "realmmap":
        // realmmap: the realm volume's ID map read back (values per texel, a PNG in BepInEx/cache), priority 4
        return RealmMap();
      case "basebox":
        return Studio.BaseArmy.BoxDev(arg);
      case "basedon":
      {
        // basedon: the scheme's base and the faction's bases; basedon <root id> | next | prev: switch the edited scheme
        var w = Studio.Painter?._workingScheme ?? Studio.Painter?.SelectedPreset?.SchemeData;
        if (arg == "")
        {
          return w == null ? "no scheme" : Studio.BaseArmy.Text + " | " + string.Join(", ", Studio.BaseArmy.Options(w).Select(o => $"{o.Id} ({o.Title})"));
        }
        return arg == "next" ? Studio.BaseArmy.Step(1) : arg == "prev" ? Studio.BaseArmy.Step(-1) : Studio.BaseArmy.Switch(arg.Trim());
      }
      case "decalsee":
      {
        // decalsee <r> [g b a]: the picked decal's opacity per colour (0-1; one value: all four); "solid": solid again;
        // "hide N" / "show N": colour N (1-4); "render <t> [linear]" / "render off": every decal the baker draws at t;
        // "linear on|off": colours handed to the shader as they are (no sRGB to linear conversion assumed)
        var words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        float F(string x) => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture);
        if (words.Length > 0 && words[0] == "render")
        {
          Studio.DecalFinish.SeeTest = words.Length > 1 && words[1] != "off" ? F(words[1]) : null;
          Studio.DecalFinish.SeeLinear = words.Contains("linear");
          Studio.Painter?.SetPreviewDirty();
          return $"see test {Studio.DecalFinish.SeeTest?.ToString() ?? "off"}, linear {Studio.DecalFinish.SeeLinear}";
        }
        if (words.Length > 1 && words[0] == "linear")
        {
          Studio.DecalFinish.SeeLinear = words[1] == "on";
          Studio.Painter?.SetPreviewDirty();
          return "linear " + Studio.DecalFinish.SeeLinear;
        }
        if (words.Length > 1 && (words[0] == "hide" || words[0] == "show"))
        {
          var colour = int.Parse(words[1]) - 1;
          return (Studio.DecalFinish.Hidden(colour) == (words[0] == "show") ? Studio.DecalFinish.HideColour(colour) : "unchanged") + " | " + Studio.DecalFinish.SeeLine;
        }
        if (words.Length == 0 || words[0] == "solid")
        {
          return words.Length == 0 ? Studio.DecalFinish.SeeLine : Studio.DecalFinish.SetSee(null);
        }
        var v = words.Select(F).ToArray();
        return Studio.DecalFinish.SetSee(v.Length >= 4 ? v.Take(4).ToArray() : new[] { v[0], v[0], v[0], v[0] }) + " | " + Studio.DecalFinish.SeeLine;
      }
      case "paintdata":
      {
        // paintdata [unit]: the scheme being edited, per unit type, its style targets and parts (where a style painted
        // on the shown unit went); without a unit: the shown unit's type and the Knight Castellan's
        var w = Palette.Scheme;
        var dict = w?.ArchetypeDataDictionary;
        if (dict == null)
        {
          return "no scheme being edited";
        }
        var shown = Studio.Scene?._archetype?.Identifier ?? "";
        static string Has(Assets.Code.ArmyPainter.Serialization.ArmyPainterSchemeData? s, string u) => s == null ? "none" : $"'{s.Title}' {(s.ArchetypeDataDictionary?.ContainsKey(u) == true ? "has" : "lacks")} {u}";
        var lines = new List<string>
        {
          $"'{w!.Title}' shown unit {shown}, slot module unit {Palette.Module?._selectedArchetype?.Identifier}, view model unit {Studio.Painter?.CurrentArchetypeConfig?.Identifier}, model {Studio.Scene?._animation?._model?.Descriptor?.Identifier}",
          $"view model working {Has(Studio.Painter?._workingScheme, shown)}; slot module working {Has(Palette.Module?._workingScheme, shown)}; palette {Has(Palette.Scheme, shown)}",
        };
        foreach (var kv in dict)
        {
          if (arg != "" ? !kv.Key.Contains(arg) : kv.Key != shown && kv.Key != "adm_knightcastellan")
          {
            continue;
          }
          var t = kv.Value?.AdvancedTargets;
          var parts = 0;
          var names = new List<string>();
          for (var i = 0; t != null && i < t.Count; i++)
          {
            var cnt = t[i]?.TargetList?.Count ?? 0;
            parts += cnt;
            names.Add($"{t[i]?.MaterialIdentifier}x{cnt}");
          }
          lines.Add($"{kv.Key}: {t?.Count ?? -1} style targets, {parts} parts: {string.Join(" ", names.Take(16))}");
        }
        return string.Join("\n", lines);
      }
      case "parttable":
      {
        // parttable: the shown unit's parts with every base target and style that lists them (in order), and the layers
        // the game makes from the scheme for the baker
        var w = Palette.Scheme;
        var unit = Studio.Scene?._archetype?.Identifier ?? "";
        if (w == null || !w.TryGetArchetypeData(unit, out var data) || data == null)
        {
          return "no scheme being edited, or no data for " + unit;
        }
        var listed = new SortedDictionary<(int, int), List<string>>();
        void Put(UnityEngine.Vector2Int v, string what)
        {
          if (!listed.TryGetValue((v.x, v.y), out var l)) { listed[(v.x, v.y)] = l = new(); }
          l.Add(what);
        }
        for (var i = 0; data.BaseMaterialTargets != null && i < data.BaseMaterialTargets.Count; i++)
        {
          var b = data.BaseMaterialTargets[i];
          for (var k = 0; b?.MaterialTargets != null && k < b.MaterialTargets.Count; k++) { Put(b.MaterialTargets[k], $"base{i}:{b.AssignedMaterialIdentifier}"); }
        }
        for (var i = 0; data.AdvancedTargets != null && i < data.AdvancedTargets.Count; i++)
        {
          var b = data.AdvancedTargets[i];
          for (var k = 0; b?.TargetList != null && k < b.TargetList.Count; k++) { Put(b.TargetList[k], $"style{i}:{b.Source}:{b.MaterialIdentifier}"); }
        }
        var lines = new List<string> { $"'{w.Title}' {unit}: advanced mode {w.EditedInAdvancedMode}, based on {w.BasedOnScheme}, base targets {data.BaseMaterialTargets?.Count}, style targets {data.AdvancedTargets?.Count}, styles {w.AdvancedStyles?.Count}, gradient box {data.GradientBounds}, corpse {data.CorpseData != null}" };
        lines.AddRange(listed.Select(kv => $"  {kv.Key.Item1}/{kv.Key.Item2} {string.Join(" + ", kv.Value)}{(kv.Value.Count > 1 ? "  <-- listed " + kv.Value.Count + " times" : "")}"));
        if (arg == "layers")
        {
          var e = w.GetModifierList(unit)?.Cast<Il2CppSystem.Collections.IEnumerable>().GetEnumerator();
          for (var i = 0; e != null && i < 400 && e.MoveNext(); i++)
          {
            var o = e.Current;
            var layer = o?.TryCast<KingArt.Dow.ArmyPainter.ArmyPainterBrushLayer>();
            var regs = new List<string>();
            for (var k = 0; layer?._regions != null && k < layer._regions.Count; k++) { regs.Add($"{layer._regions[k].x}/{layer._regions[k].y}"); }
            lines.Add(layer == null ? $"  layer {i}: {o?.GetIl2CppType().Name}" : $"  layer {i}: {layer.color} tint {layer.tint} ignore {layer.ignore} pattern '{layer.pattern}' gradient {layer.gradient?.start} {layer.gradient?.end} '{layer.gradient?.pattern}' {layer.gradient?.strength} {layer.gradient?.alpha} {layer.gradient?.shape} colours {layer.color0} {layer.color1} body {(int)layer.bodyPartMask:X8} material {(int)layer.materialTypeMask:X8} regions [{string.Join(" ", regs)}]");
          }
        }
        var file = Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", "parttable.txt");
        File.WriteAllText(file, string.Join("\n", lines));
        return lines[0] + $" ({lines.Count} lines in parttable.txt)";
      }
      case "blackscheme":
        // blackscheme make <army> <title> | share | code: a plain black scheme of an army, its scheme code
        return arg == "share" ? BlackScheme.Share() : arg == "code" ? BlackScheme.Code() : arg.StartsWith("show ") ? BlackScheme.Show(arg[5..])
          : arg.StartsWith("make ") && arg[5..].Split(' ', 2) is { Length: 2 } bs && Enum.TryParse<KingArt.BattleLib.Config.Faction>(bs[0], out var army) ? BlackScheme.Make(army, bs[1])
          : "blackscheme make <army> <title> | share | code";
      case "schemeinfo":
      {
        // schemeinfo [clearmap]: the shown scheme's data (styles, mode), and with clearmap the service's dynamic scheme
        // mapping cleared and the lists refreshed (a redeem preview that stuck to a game scheme)
        var vm = Studio.Painter;
        var svc = vm?.ArmyPainterSchemeService;
        var d = vm?.SelectedPreset?.SchemeData;
        var before = d == null ? "none" : $"'{d.Title}' id {d.Identifier} advanced {d.EditedInAdvancedMode} styles {d.AdvancedStyles?.Count ?? 0} based on '{d.BasedOnScheme}'";
        if (arg == "clearmap" && svc != null)
        {
          svc.ClearSchemeDynamicMapping();
          svc.RefreshDynamicSchemesNoRead();
          vm!.RefreshSchemes();
        }
        return before + (arg == "clearmap" ? " | mapping cleared" : "");
      }
      case "rva":
      {
        // rva <type-name regex>: every method of the matching interop types with its address in GameAssembly.dll
        // (relative), for decompiling those functions alone; written to rva.txt next to dev-out.txt
        var re = new System.Text.RegularExpressions.Regex(arg);
        var module = System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>()
          .FirstOrDefault(m => m.ModuleName.Equals("GameAssembly.dll", StringComparison.OrdinalIgnoreCase));
        if (module == null)
        {
          return "GameAssembly.dll not found";
        }
        var lines = new List<string>();
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
          Type[] types;
          try
          {
            types = asm.GetTypes();
          }
          catch (System.Reflection.ReflectionTypeLoadException e)
          {
            types = e.Types.Where(t => t != null).ToArray()!;
          }
          foreach (var t in types.Where(t => t.FullName != null && !t.ContainsGenericParameters && re.IsMatch(t.FullName)))
          {
            foreach (var f in t.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
            {
              if (!f.Name.StartsWith("NativeMethodInfoPtr_") || f.FieldType != typeof(IntPtr))
              {
                continue;
              }
              var info = (IntPtr)f.GetValue(null)!;
              if (info == IntPtr.Zero)
              {
                continue;
              }
              // Il2CppMethodInfo starts with the method's code pointer.
              var code = System.Runtime.InteropServices.Marshal.ReadIntPtr(info);
              var rva = code == IntPtr.Zero ? 0 : code.ToInt64() - module.BaseAddress.ToInt64();
              lines.Add($"{t.FullName}\t{f.Name["NativeMethodInfoPtr_".Length..]}\t0x{rva:x}");
            }
          }
        }
        File.WriteAllLines(Path.Combine(Dir, "rva.txt"), lines);
        return $"{lines.Count} methods written to rva.txt";
      }
      case "runshot":
      {
        // runshot <file>: the screenshot run's model picture (no UI, the run's framing) saved next to dev-out.txt
        var png = BrowserPanel.RunPicture();
        if (png == null)
        {
          return "no picture";
        }
        File.WriteAllBytes(Path.Combine(BepInEx.Paths.ConfigPath, "DoW4Painter", arg == "" ? "runshot.png" : arg), png);
        return $"saved ({png.Length / 1024} KB)";
      }
      case "browse":
        // browse <url>: the in-game browser panel opens the page
        BrowserPanel.Show(arg == "" ? null : arg);
        return "showing " + arg;
      case "browsejs":
        // browsejs <script>: runs in the panel's page; the result as JSON (e.g. a screenshot run's status line)
        return BrowserPanel.Script(arg);
      case "unitpal":
      {
        // unitpal list | save [name] | add <id> | delete <id>: the unit palette of the unit on show
        var w = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        switch (w.Length > 0 ? w[0] : "list")
        {
          case "save":
            UnitPalette.SaveSelected(w.Length > 1 ? w[1] : null);
            break;
          case "savestyle":
          {
            // savestyle <n>: the open scheme's Custom Style n saved for the unit (as "+" does with a selected style)
            var styles = Studio.Painter?._workingScheme?.AdvancedStyles;
            var si = w.Length > 1 ? int.Parse(w[1]) : 0;
            if (styles == null || si >= styles.Count || UnitPalette.Archetype is not { } ua)
            {
              return $"no custom style {si} ({styles?.Count ?? 0} in the scheme)";
            }
            UnitPalette.SaveMaterial(ua, styles[si], null);
            break;
          }
          case "add":
            UnitPalette.Add(w.Length > 1 ? w[1] : "");
            break;
          case "delete":
            UnitPalette.Delete(w.Length > 1 ? w[1] : "");
            break;
        }
        return $"{UnitPalette.Title} ({UnitPalette.Archetype}): " + string.Join(", ", UnitPalette.Items.Select(e => $"{e.Id} {e.Name}"));
      }
      case "styleslots":
      {
        // styleslots [hover N]: the Custom Styles slots and their edit pen (visible / interactable); hover N: as the mouse would
        var slots = Palette.Module?.AdvancedSlots?.Slots;
        if (slots == null)
        {
          return "no custom styles module";
        }
        var w = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (w.Length == 2 && w[0] == "hover" && int.TryParse(w[1], out var hi) && hi >= 0 && hi < slots.Count)
        {
          slots[hi]?.TryCast<Assets.Code.UI.com.kingart.dow.ui.ViewModels.AbstractStyleSlotViewModel>()?.OnHovered(true);
        }
        var rows = new List<string> { $"edit mode {Studio.Painter?.InEditMode} scheme '{Studio.Painter?._workingScheme?.Title}'" };
        for (var i = 0; i < slots.Count; i++)
        {
          var b = slots[i];
          var st = b?.TryCast<Assets.Code.UI.com.kingart.dow.ui.ViewModels.AbstractStyleSlotViewModel>();
          var e = st?.EditButton;
          rows.Add($"  {i} {b?.GetIl2CppType().Name} {st?.ArmyPainterMaterial?.DisplayName} id {st?.Identifier} slot vis {b?._isVisible} int {b?._isInteractable} "
            + $"pen {(e == null ? "none" : $"vis {e._isVisible} int {e._isInteractable}")}");
        }
        return string.Join("\n", rows);
      }
      case "copyinfo":
      {
        // copyinfo [identifier]: the shown (or named) scheme's identity, sharing code and custom styles' flags
        var svc = Studio.Painter?.ArmyPainterSchemeService;
        if (arg == "list")
        {
          // copyinfo list: your schemes with custom styles
          var all = svc?._customSchemes;
          var rows = new List<string>();
          for (var i = 0; all != null && i < all.Count; i++)
          {
            if (all[i]?.AdvancedStyles?.Count > 0)
            {
              rows.Add($"{all[i].Identifier} '{all[i].Title}' {all[i].Faction} styles {all[i].AdvancedStyles.Count} short '{all[i].ShortId}'");
            }
          }
          return string.Join("\n", rows);
        }
        var d = arg != "" ? svc?.GetCustomScheme(arg) : Studio.Painter?.SelectedPreset?.SchemeData;
        if (d == null)
        {
          return "no scheme";
        }
        var sum = Assets.Code.ArmyPainter.ArmyPainterSchemeService.GetSchemeContentChecksum(d);
        var known = svc?._schemeContentChecksums;
        var lines = new List<string> { $"'{d.Title}' id {d.Identifier} short '{d.ShortId}' type {d.SchemeType} root {d.IsRoot} based on '{d.BasedOnScheme}' custom {svc?.GetCustomScheme(d.Identifier) != null} "
          + $"checksum {sum} known {(known != null && known.ContainsKey(sum) ? known[sum] : "-")} (checksums {known?.Count ?? 0})" };
        var styles = d.AdvancedStyles;
        for (var i = 0; styles != null && i < styles.Count; i++)
        {
          lines.Add($"  {styles[i]?.DisplayName} id {styles[i]?.Identifier} built-in {styles[i]?.IsBuiltIn}");
        }
        return string.Join("\n", lines);
      }
      case "basecolours":
      {
        // basecolours [part of an id]: the shown scheme's base colours (type, colour, H/S/L, glow) and, for God Machines'
        // units, which base colour holds how many parts and how many advanced styles sit on them
        var d = Studio.Painter?.InEditMode == true ? Studio.Painter._workingScheme : Studio.Painter?.SelectedPreset?.SchemeData;
        if (d?.BaseValues?._baseMaterialMapping is not { } map)
        {
          return "no scheme shown";
        }
        var lines = new List<string> { $"'{d.Title}' {d.Identifier} {d.Faction} based on {d.BasedOnScheme} edit {Studio.Painter?.InEditMode}" };
        foreach (var kv in map)
        {
          if (kv.Key.Contains(arg, StringComparison.OrdinalIgnoreCase) && kv.Value is { } bm)
          {
            lines.Add($"{kv.Key}: {bm.MaterialType} #{ColorUtility.ToHtmlStringRGB(bm.Color)} hsl {bm.HueValue:0.00}/{bm.SaturationValue:0.00}/{bm.LightnessValue:0.00} glow {bm.EmissionValue:0.00}");
          }
        }
        foreach (var t in Studio.Titans.All)
        {
          if (d.ArchetypeDataDictionary?.ContainsKey(t.Id) == true && d.ArchetypeDataDictionary[t.Id] is { } u)
          {
            var bases = new List<string>();
            for (var i = 0; u.BaseMaterialTargets != null && i < u.BaseMaterialTargets.Count; i++)
            {
              bases.Add($"{u.BaseMaterialTargets[i].AssignedMaterialIdentifier} {u.BaseMaterialTargets[i].MaterialTargets?.Count}");
            }
            var styles = new List<string>();
            for (var i = 0; u.AdvancedTargets != null && i < u.AdvancedTargets.Count; i++)
            {
              styles.Add($"{u.AdvancedTargets[i].MaterialIdentifier} {u.AdvancedTargets[i].TargetList?.Count}");
            }
            lines.Add($"{t.Id}: {string.Join(", ", bases)} | styles: {string.Join(", ", styles)}");
          }
        }
        return string.Join("\n", lines);
      }
      case "copyscheme":
      {
        // copyscheme: the shown scheme copied as the tile's Copy box does
        var data = Studio.Painter?.SelectedPreset?.SchemeData;
        return data == null ? "no scheme shown" : SchemeCopy.Copy(data);
      }
      case "styletools":
      {
        // styletools: the style under the cursor, the effect layer titles and the Adjust state
        var slot = Studio.StyleTools.Hovered(out var part);
        var titles = Studio.SchemeAdjust.LayerTitles();
        return $"pivots {Studio.StyleTools.PivotsInstalled} part {part} slot {(slot == null ? "-" : slot.ArmyPainterMaterial.DisplayName + " " + slot.Identifier + " targets " + (slot.TargetList?.Count ?? 0))} "
          + $"layers [{string.Join("|", titles)}] module active {Palette.Module?.IsActive} state {Studio.Painter?.AdvancedModule?.CurrentState} scheme edit {Studio.Painter?._inEditMode} "
          + $"revert {Assets.Code.ArmyPainter.ArmyPainterRevertUtil.REVERT_ENABLED} snapshots {Studio.Painter?.RevertUtil?._schemeSnapshots?.Count} "
          + $"adjust {Studio.SchemeAdjust.Offset(Studio.SchemeAdjust.Kind.Dirt):0.00}/{Studio.SchemeAdjust.Offset(Studio.SchemeAdjust.Kind.Gloss):0.00}/{Studio.SchemeAdjust.Offset(Studio.SchemeAdjust.Kind.Metallic):0.00}/{Studio.SchemeAdjust.Offset(Studio.SchemeAdjust.Kind.Glow):0.00}";
      }
      case "cfg":
      {
        // cfg <section (_ for space)> <key> [value]: a setting of this plugin, read or changed (saved to its .cfg)
        var a = arg.Trim().Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        var def = a.Length >= 2 ? new BepInEx.Configuration.ConfigDefinition(a[0].Replace('_', ' '), a[1]) : null;
        if (def == null || !Plugin.ConfigFile.ContainsKey(def))
        {
          return "cfg <section (_ for space)> <key> [value]";
        }
        var entry = Plugin.ConfigFile[def];
        if (a.Length == 3)
        {
          entry.SetSerializedValue(a[2]);
        }
        return $"{def.Section}.{def.Key} = {entry.GetSerializedValue()}";
      }
      case "record":
      {
        // record <seconds> [fps] [name]: frames at a fixed game-time rate to Videos\DoW4 Painter\<name>
        var ra = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (ra.Length == 0)
        {
          return "recorder: " + Studio.Recorder.Status;
        }
        return Studio.Recorder.Record(float.Parse(ra[0], System.Globalization.CultureInfo.InvariantCulture), ra.Length > 1 ? int.Parse(ra[1]) : 30, ra.Length > 2 ? ra[2] : "shot");
      }
      case "orbit":
      {
        // orbit cx,cy,cz radius height a0 a1 seconds [lookUp]
        var oa = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var c = oa[0].Split(',').Select(x => float.Parse(x, inv)).ToArray();
        float O(int i, float d) => oa.Length > i ? float.Parse(oa[i], inv) : d;
        return Studio.Recorder.Orbit(new Vector3(c[0], c[1], c[2]), O(1, 20f), O(2, 6f), O(3, -30f), O(4, 30f), O(5, 6f), O(6, 3f));
      }
      case "dolly":
      {
        // dolly ax,ay,az bx,by,bz lookAx,lookAy,lookAz lookBx,lookBy,lookBz seconds
        var da = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Vector3 V(string s) { var p = s.Split(',').Select(x => float.Parse(x, inv)).ToArray(); return new Vector3(p[0], p[1], p[2]); }
        return Studio.Recorder.Dolly(V(da[0]), V(da[1]), V(da[2]), V(da[3]), float.Parse(da[4], inv));
      }
      case "photostudio":
      {
        // photostudio light|spot|remove|next|bg|painter|camera|colour | set strength|turn|height|distance <value>
        var ps = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (ps.FirstOrDefault())
        {
          case "light": Studio.PhotoStudio.Add(false); break;
          case "spot": Studio.PhotoStudio.Add(true); break;
          case "remove": Studio.PhotoStudio.Remove(); break;
          case "next": Studio.PhotoStudio.Pick(1); break;
          case "bg": Studio.PhotoStudio.NextBackground(); break;
          case "painter": Studio.PhotoStudio.TogglePainterLights(); break;
          case "camera": Studio.PhotoStudio.FromCamera(); break;
          case "colour": Studio.PhotoStudio.NextColour(); break;
          case "set" when ps.Length >= 3 && Studio.PhotoStudio.Picked is { } lamp:
          {
            var v = float.Parse(ps[2], System.Globalization.CultureInfo.InvariantCulture);
            switch (ps[1])
            {
              case "strength": lamp.Strength = v; break;
              case "turn": lamp.Turn = v; break;
              case "height": lamp.Height = v; break;
              case "distance": lamp.Distance = v; break;
            }
            Studio.PhotoStudio.Adjusted();
            break;
          }
        }
        var pl = Studio.PhotoStudio.Picked;
        return $"{Studio.PhotoStudio.BackgroundText}; {Studio.PhotoStudio.PickedText}; {Studio.PhotoStudio.ColourText}; {Studio.PhotoStudio.PainterLightsText}"
          + (pl != null ? $"; strength {pl.Strength:0.##} turn {pl.Turn:0} height {pl.Height:0} distance {pl.Distance:0.0} at {pl.Go.transform.position} intensity {pl.Light.intensity:0}" : "");
      }
      case "anime":
      {
        // anime | anime set <property> <value>: the Anime look on/off, or one of its shader settings
        var a = arg.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (a.Length >= 1 && a[0] == "comic")
        {
          return Studio.Anime.ToggleComic();
        }
        if (a.Length >= 1 && a[0] == "rim")
        {
          return Studio.Anime.ToggleRim();
        }
        if (a.Length >= 1 && a[0] == "scope")
        {
          return Studio.Anime.ToggleScope();
        }
        if (a.Length >= 1 && a[0] == "point")
        {
          return Studio.Anime.SetPoint(a.Length > 1 ? a[1] : "");
        }
        if (a.Length >= 3 && a[0] == "set")
        {
          return Studio.Anime.Set(a[1], float.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture));
        }
        return Studio.Anime.Toggle();
      }
      case "styletip":
        Studio.StyleTools.Tick(Native.CursorInGame());
        return $"cursor {Native.CursorInGame()}, the game's mouse {UnityEngine.InputSystem.Mouse.current?.position.ReadValue()}, window {Native.ClientSize(Native.GameWindow())}, screen {Screen.width}x{Screen.height} {Screen.fullScreenMode} " + StudioPanel.TipState();
      case "history": return Studio.History.State();
      case "historycopy": return Studio.History.CopyDiff();
      case "historylook": return Studio.History.LookNow();
      case "undo": return Studio.History.Undo() + "\n" + Studio.History.State();
      case "undopart": return Studio.History.UndoParts() + "\n" + Studio.History.State();
      case "redo": return Studio.History.Redo() + "\n" + Studio.History.State();
      case "snaptake":
        Studio.Undo.After();
        return Studio.Undo.Describe();
      case "snaplist":
        return Studio.Undo.Describe();
      case "tryrevert":
        // tryrevert: the game's Ctrl+Z
        Studio.Painter?.RevertUtil?.TryRevert();
        return Studio.Undo.Describe();
      case "ctrlz":
        // ctrlz: Ctrl+Z as the game's input hands it on
        Studio.Scene?.ArmyPainterInputSystem?.RevertChanges(true, false);
        return Studio.Undo.Describe();
      case "revert":
        Studio.Painter?.RevertScheme();
        return $"reverted; snapshots {Studio.Painter?.RevertUtil?._schemeSnapshots?.Count}";
      case "styleedit":
        return Studio.StyleTools.Edit() ?? "edit sent";
      case "stylecopy":
        return Studio.StyleTools.Copy() ?? "nothing copied";
      case "stylepaste":
        return Studio.StyleTools.Paste(arg == "values") ?? "pasted";
      case "layerlook":
      {
        // layerlook <1-4> <r> <g> <b> <opacity> <strength> <contrast>, each 0-1: that effect layer of every style in scope
        var v = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return v.Length == 7 ? Studio.SchemeAdjust.LayerLook((int)v[0], new Color(v[1], v[2], v[3]), v[4], v[5], v[6]) : "layerlook <1-4> r g b opacity strength contrast";
      }
      case "adjust":
      {
        // adjust <dirt|gloss|metallic|glow> <offset -1..1> | adjust reset | adjust scope
        var a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (a.Length > 0 && a[0] == "reset")
        {
          return Studio.SchemeAdjust.Reset();
        }
        if (a.Length > 0 && a[0] == "scope")
        {
          Studio.SchemeAdjust.ToggleScope();
          return Studio.SchemeAdjust.ScopeText;
        }
        if (a.Length < 2 || !Enum.TryParse<Studio.SchemeAdjust.Kind>(a[0], true, out var kind))
        {
          return "adjust <dirt|gloss|metallic|glow> <offset> | reset | scope";
        }
        Studio.SchemeAdjust.Set(kind, float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture));
        Studio.SchemeAdjust.Tick(false);
        return $"{kind} {Studio.SchemeAdjust.Offset(kind):0.00}";
      }
      case "modextras":
      {
        // modextras toggle <mod> <label> | flip <mod> | set <mod> <text> | get <mod> | export: SchemeExtras on the shown scheme
        var w = arg.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        var sub = w.Length > 0 ? w[0] : "";
        var mod = w.Length > 1 ? w[1] : "";
        var scheme = SchemeExtras.Current;
        switch (sub)
        {
          case "toggle":
            SchemeExtras.AddToggle(mod, w.Length > 2 ? w[2] : mod);
            return $"{SchemeExtras.Toggles.Count} toggle(s)";
          case "flip":
            SchemeExtras.Flip(mod);
            return $"{mod} on {scheme}: {(scheme != null && SchemeExtras.IsOn(mod, scheme) ? "on" : "off")}";
          case "set":
            return scheme == null ? "no custom scheme on show" : $"{SchemeExtras.Set(mod, scheme, w.Length > 2 ? w[2] : null)}";
          case "get":
            return scheme == null ? "no custom scheme on show" : $"{scheme}: {SchemeExtras.Get(mod, scheme) ?? "(none)"}";
          case "export":
            return scheme == null ? "no custom scheme on show" : $"{scheme}: {SchemeExtras.Export(scheme) ?? "(none)"}";
          case "setid":
          {
            // modextras setid <mod> <scheme id> [text]: a test value on any scheme (not kept for game schemes)
            var rest = (w.Length > 2 ? w[2] : "").Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            return rest.Length == 0 ? "modextras setid <mod> <scheme> [text]" : $"{SchemeExtras.Set(mod, rest[0], rest.Length > 1 ? rest[1] : null)} {rest[0]}";
          }
          case "battle":
            return string.Join("; ", SchemeExtras.BattleArmies());
        }
        return "modextras toggle <mod> <label> | flip <mod> | set <mod> <text> | get <mod> | export";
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
      case "decalexport":
        // decalexport [folder]: every decal picture (all armies) as a PNG, default BepInEx/config/DoW4Painter/decal-export
        return Studio.Decals.ExportIcons(arg != "" ? arg : Path.Combine(Dir, "decal-export"));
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
      case "symlib":
        // symlib <picture name>: which resource libraries have a decal picture; symlib share: share them now
        return arg == "share" ? SymbolLibrary.Share(true) : SymbolLibrary.Describe(arg);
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
      case "decalprobe":
        // decalprobe: what the depth fit sees under the picked decal (the place is left as it is)
        return Studio.Decals.PickedPlace is { } tp ? Studio.DecalPlace.Probe(tp) : "no decal picked";
      case "decalbox":
      {
        // decalbox <move cm> [depth cm]: the picked decal's box moved along its facing and given a depth, no fit
        if (Studio.Decals.PickedPlace is not { } tb)
        {
          return "no decal picked";
        }
        var o = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        tb.Position += tb.Rotation * new Vector3(0, 0, float.Parse(o[0], System.Globalization.CultureInfo.InvariantCulture) / 100f);
        if (o.Length > 1)
        {
          tb.Scale = new Vector3(tb.Scale.x, tb.Scale.y, float.Parse(o[1], System.Globalization.CultureInfo.InvariantCulture) / 100f);
        }
        Studio.Painter?.SetPreviewDirty();
        return $"box at {tb.Position}, scale {tb.Scale}";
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
        // The game asks first (Delete Scheme: Confirm at 1378, 840 on 2560 x 1440); unconfirmed, the scheme stays (Dec 10:
        // three test schemes from the morning were still there in the evening).
        return $"asked to delete '{data.Title}' ({arg}): confirm the game's dialog (click 1378 840)";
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
      case "pickfaction":
      {
        // pickfaction <index>: the Painter's faction dropdown entry (4: Astra Militarum when the Guard is added)
        var entries = Studio.Painter?.AvailableFactions;
        if (entries == null || !int.TryParse(arg, out var fi) || fi < 0 || fi >= entries.Count)
        {
          return $"no faction {arg} of {entries?.Count}";
        }
        Studio.Painter!.SelectedFaction = entries[fi];
        return "faction " + entries[fi].Text;
      }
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
      case "bindings":
      {
        // bindings <path end>: what the show/hide bindings under the first active object with that path end are bound to
        Transform? root = null;
        foreach (var o in Object.FindObjectsByType(Il2CppType.Of<RectTransform>(), FindObjectsSortMode.None))
        {
          var t = o.Cast<RectTransform>();
          if (t.gameObject.activeInHierarchy && PathOf(t).EndsWith(arg, StringComparison.OrdinalIgnoreCase))
          {
            root = t;
            break;
          }
        }
        if (root == null)
        {
          return "not found: " + arg;
        }
        var bl = new List<string>();
        foreach (var c in root.GetComponentsInChildren(Il2CppType.Of<KingArt.Ui.Public.MVVM.GameObjectActivationBinding>(), true))
        {
          var b = c.Cast<KingArt.Ui.Public.MVVM.GameObjectActivationBinding>();
          string target;
          try
          {
            target = b.Target?.GetIl2CppType().Name ?? "-";
          }
          catch (Exception e)
          {
            target = "? " + e.Message;
          }
          bl.Add($"{b.gameObject.name}{(b.gameObject.activeSelf ? "" : " (off)")}: {b.PropertyName}{(b.Invert ? " inverted" : "")} on {target}");
        }
        return string.Join("\n", bl);
      }
      case "tree":
      {
        // tree <name part> [depth]: the first active object whose path has the text, and its children: components, size, layout
        var ta = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var depth = ta.Length > 1 && int.TryParse(ta[^1], out var dd) ? dd : 3;
        var want = ta.Length > 1 && int.TryParse(ta[^1], out _) ? string.Join(" ", ta[..^1]) : arg;
        Transform? root = null;
        foreach (var o in Object.FindObjectsByType(Il2CppType.Of<RectTransform>(), FindObjectsSortMode.None))
        {
          var t = o.Cast<RectTransform>();
          if (t.gameObject.activeInHierarchy && PathOf(t).EndsWith(want, StringComparison.OrdinalIgnoreCase))
          {
            root = t;
            break;
          }
        }
        if (root == null)
        {
          return "not found: " + want;
        }
        var tl = new List<string>();
        void Walk(Transform t, int level)
        {
          var rt = t.TryCast<RectTransform>();
          var comps = new List<string>();
          foreach (var c in t.GetComponents(Il2CppType.Of<Component>()))
          {
            var n = c.GetIl2CppType().Name;
            if (n != "RectTransform" && n != "CanvasRenderer")
            {
              comps.Add(n);
            }
          }
          var txt = t.GetComponent(Il2CppType.Of<TMPro.TMP_Text>())?.Cast<TMPro.TMP_Text>()?.text;
          tl.Add($"{new string(' ', level * 2)}{t.name}{(t.gameObject.activeSelf ? "" : " (off)")} [{string.Join(",", comps)}] size {(rt != null ? rt.rect.size.ToString() : "-")} pos {(rt != null ? rt.anchoredPosition.ToString() : "-")}{(string.IsNullOrEmpty(txt) ? "" : " text '" + txt + "'")}");
          if (level < depth)
          {
            for (var i = 0; i < t.childCount; i++)
            {
              Walk(t.GetChild(i), level + 1);
            }
          }
        }
        Walk(root, 0);
        return PathOf(root) + "\n" + string.Join("\n", tl.Take(120));
      }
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
        return c == null ? "no camera" : $"{c.name} at {c.transform.position} looking {c.transform.eulerAngles} fov {c.fieldOfView} {WideScreen.State()}";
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

  /// <summary>Bridge "floortile": lists the active terrains (name, position, size), or sets one terrain's realm colour
  /// (_ScarabEmissiveColor) in its splat property block, "clear" to drop it.</summary>
  static string FloorTile(string arg)
  {
    var parts = (arg ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var lines = new List<string> { $"player slot {(int)KingArt.Application.LoadingManager.DEFAULT_PLAYER_BATTLESLOTID}" };
    foreach (var t in Terrain.activeTerrains)
    {
      if (t == null)
      {
        continue;
      }
      var size = t.terrainData != null ? t.terrainData.size : Vector3.zero;
      var mpb = new MaterialPropertyBlock();
      t.GetSplatMaterialPropertyBlock(mpb);
      var has = mpb.HasVector("_ScarabEmissiveColor") ? mpb.GetVector("_ScarabEmissiveColor").ToString() : "-";
      lines.Add($"{t.name} at {t.transform.position} size {size} template {t.materialTemplate?.name} #{t.materialTemplate?.GetInstanceID()} block empty {mpb.isEmpty} realm {has}");
      if (parts.Length >= 2 && t.name == parts[0])
      {
        if (parts[1] == "clear")
        {
          mpb.Clear();
        }
        else if (ColorUtility.TryParseHtmlString(parts[1], out var c))
        {
          mpb.SetVector("_ScarabEmissiveColor", new Vector4(c.r, c.g, c.b, 1f));
        }
        t.SetSplatMaterialPropertyBlock(mpb);
        lines.Add("  set " + parts[1]);
      }
    }
    return string.Join("\n", lines);
  }

  /// <summary>Bridge "realmmap": the ScarabifiedRealmVolume's outputs copied to a readable texture: the values found
  /// and how many texels hold each, saved as PNGs in BepInEx/cache/realmmap-N.png.</summary>
  static string RealmMap()
  {
    var go = GameObject.Find("---VOLUMES---/ScarabifiedRealmVolume");
    var vol = go?.GetComponent<KingArt.Rendering.RenderVolume.RenderTextureVolume>();
    if (vol == null)
    {
      return "no realm volume";
    }
    var lines = new List<string>();
    for (var i = 0; i < vol.Count; i++)
    {
      var src = vol[i];
      if (src == null)
      {
        continue;
      }
      var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
      var prev = RenderTexture.active;
      Graphics.Blit(src, rt);
      RenderTexture.active = rt;
      var tex = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, true);
      tex.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
      tex.Apply();
      RenderTexture.active = prev;
      RenderTexture.ReleaseTemporary(rt);
      var px = tex.GetPixels32();
      var counts = new Dictionary<int, int>();
      foreach (var c in px)
      {
        var v = c.r;
        counts[v] = counts.TryGetValue(v, out var n) ? n + 1 : 1;
      }
      var top = string.Join(" ", counts.OrderByDescending(kv => kv.Value).Take(16).Select(kv => $"{kv.Key}:{kv.Value}"));
      var file = Path.Combine(Paths.CachePath, $"realmmap-{i}.png");
      File.WriteAllBytes(file, ImageConversion.EncodeToPNG(tex).ToArray());
      Object.Destroy(tex);
      lines.Add($"output {i} {src.name}: {counts.Count} values, red {top} -> {file}");
    }
    var text = string.Join("\n", lines);
    Plugin.Logger.LogInfo("Realm map:\n" + text);
    return text;
  }

  /// <summary>Bridge "terrainprobe": every material with the Necron realm colour (_ScarabEmissiveColor) or a shader
  /// whose name has the filter (default "terrain"): shader, keywords, its floats, vectors and textures; a texture
  /// property the material leaves empty is read as a global (the realm's map may be one).</summary>
  static string TerrainProbe(string filter)
  {
    filter = filter == "" ? "terrain" : filter.ToLowerInvariant();
    var realm = Shader.PropertyToID("_ScarabEmissiveColor");
    var seen = new HashSet<IntPtr>();
    var lines = new List<string>();
    void Probe(Material? m, string where)
    {
      if (m == null || m.WasCollected || !seen.Add(m.Pointer))
      {
        return;
      }
      var sh = m.shader;
      var name = sh != null ? sh.name : "?";
      if (!m.HasProperty(realm) && !name.ToLowerInvariant().Contains(filter) && !where.ToLowerInvariant().Contains(filter) && !m.name.ToLowerInvariant().Contains(filter))
      {
        return;
      }
      lines.Add($"== {m.name} on {where}: shader {name}; keywords [{string.Join(" ", m.shaderKeywords ?? new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStringArray(0))}]");
      string Names(int type) => string.Join(" ", m.GetPropertyNamesImpl(type) ?? new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStringArray(0));
      var floats = m.GetPropertyNamesImpl(0);
      if (floats != null)
      {
        lines.Add("floats: " + string.Join(" ", floats.Select(f => $"{f}={m.GetFloat(f):0.###}")));
      }
      var vectors = m.GetPropertyNamesImpl(2);
      if (vectors != null)
      {
        lines.Add("vectors: " + string.Join(" ", vectors.Select(v => { var c = m.GetVector(v); return $"{v}=({c.x:0.###},{c.y:0.###},{c.z:0.###},{c.w:0.###})"; })));
      }
      lines.Add("ints: " + Names(1));
      foreach (var t in m.GetTexturePropertyNames())
      {
        var tex = m.GetTexture(t);
        var g = tex == null ? Shader.GetGlobalTexture(t) : null;
        lines.Add(tex != null ? $"tex {t}: {tex.name} {tex.width}x{tex.height} {tex.dimension}"
          : g != null ? $"tex {t}: (global) {g.name} {g.width}x{g.height} {g.dimension}" : $"tex {t}: none");
      }
    }
    foreach (var t in Terrain.activeTerrains)
    {
      if (t != null)
      {
        Probe(t.materialTemplate, "terrain " + t.name);
      }
    }
    foreach (var obj in Object.FindObjectsByType(Il2CppType.Of<Renderer>(), FindObjectsSortMode.None))
    {
      var r = obj.TryCast<Renderer>();
      var mats = r?.sharedMaterials;
      for (var i = 0; mats != null && i < mats.Length; i++)
      {
        Probe(mats[i], r!.name);
      }
    }
    // globals the floor might read the realm from (names guessed: The Vegetation Engine's volumes, realm masks)
    foreach (var g in new[] { "TVE_ExtrasTex", "TVE_ColorsTex", "TVE_MotionTex", "TVE_VertexTex", "TVE_ExtrasCoords", "_ScarabMask", "_ScarabificationMask",
      "_ScarabifiedRealmTexture", "_ScarabMap", "_RealmMask", "_RealmTexture", "_NecronRealmMap", "_ScarabifiedMask", "_ScarabTex", "_FogOfWarTexture", "_FowTexture" })
    {
      var tex = Shader.GetGlobalTexture(g);
      if (tex != null)
      {
        lines.Add($"global {g}: {tex.name} {tex.width}x{tex.height} {tex.dimension}");
      }
    }
    // objects named like the realm's spots: their components and materials
    var named = 0;
    foreach (var obj in Object.FindObjectsByType(Il2CppType.Of<Transform>(), FindObjectsSortMode.None))
    {
      var tr = obj.TryCast<Transform>();
      var n = tr?.name ?? "";
      if (tr == null || named >= 30 || !(n.Contains("carab", StringComparison.OrdinalIgnoreCase) || n.Contains("realm", StringComparison.OrdinalIgnoreCase)))
      {
        continue;
      }
      named++;
      var comps = tr.GetComponents<Component>();
      var what = string.Join(", ", comps.Select(c => c.GetIl2CppType().Name));
      var mats = string.Join(", ", (tr.GetComponent<Renderer>()?.sharedMaterials ?? new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(0)).Where(m => m != null).Select(m => $"{m.name} ({m.shader?.name})"));
      lines.Add($"object {PathOf(tr)} active {tr.gameObject.activeInHierarchy} at {tr.position}: {what}{(mats != "" ? " | " + mats : "")}");
      // the realm's render volume: what it draws (its layers) into which textures
      var vol = tr.GetComponent<KingArt.Rendering.RenderVolume.RenderTextureVolume>();
      if (vol != null)
      {
        int layers = vol._layerMask.value;
        lines.Add($"  volume: layers 0x{layers:X} rendering layers {vol._renderingLayerMask.value} resolution {vol.Resolution} outputs {vol.Count} snap {vol._snapGridSize}");
        for (var i = 0; i < vol.Count; i++)
        {
          var tex = vol[i];
          lines.Add($"  output {i}: {tex?.name} {tex?.width}x{tex?.height} {(tex?.TryCast<RenderTexture>() is { } rt ? rt.format.ToString() : "")}");
        }
        var drawn = 0;
        foreach (var o in Object.FindObjectsByType(Il2CppType.Of<Renderer>(), FindObjectsSortMode.None))
        {
          var r = o.TryCast<Renderer>();
          if (r == null || (layers & (1 << r.gameObject.layer)) == 0 || drawn >= 25)
          {
            continue;
          }
          drawn++;
          var m = r.sharedMaterial;
          var cols = m == null ? "" : string.Join(" ", (m.GetPropertyNamesImpl(2) ?? new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStringArray(0))
            .Where(v => !v.EndsWith("_ST") && !v.EndsWith("_HDR") && !v.EndsWith("_TexelSize")).Select(v => { var c = m.GetVector(v); return $"{v}=({c.x:0.##},{c.y:0.##},{c.z:0.##},{c.w:0.##})"; }));
          lines.Add($"  drawn: {PathOf(r.transform)} layer {r.gameObject.layer} at {r.transform.position} scale {r.transform.lossyScale} | {m?.name} ({m?.shader?.name}) {cols}");
        }
      }
    }
    var text = lines.Count == 0 ? "no material with the realm colour or a shader named *" + filter + "*" : string.Join("\n", lines);
    Plugin.Logger.LogInfo("Terrain probe:\n" + text);
    return text;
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

  static GameObject? _uiHovered;

  static string UiDrag(float[] v)
  {
    var es = EventSystem.current;
    if (es == null || v.Length < 4)
    {
      return "no EventSystem, or not x1,y1,x2,y2";
    }
    var from = new Vector2(v[0], Screen.height - v[1]);
    var to = new Vector2(v[2], Screen.height - v[3]);
    var data = new PointerEventData(es) { button = PointerEventData.InputButton.Left, position = from, pressPosition = from };
    var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
    es.RaycastAll(data, hits);
    if (hits.Count == 0)
    {
      return "nothing there";
    }
    var go = hits[0].gameObject;
    data.pointerCurrentRaycast = hits[0];
    data.pointerPressRaycast = hits[0];
    var target = ExecuteEvents.GetEventHandler<IDragHandler>(go);
    if (target == null)
    {
      return $"no drag handler over {PathOf(go.transform)}";
    }
    data.pointerDrag = target;
    data.dragging = true;
    ExecuteEvents.Execute(target, data, ExecuteEvents.beginDragHandler);
    var last = from;
    for (var i = 1; i <= 10; i++)
    {
      var p = Vector2.Lerp(from, to, i / 10f);
      data.delta = p - last;
      data.position = p;
      last = p;
      ExecuteEvents.Execute(target, data, ExecuteEvents.dragHandler);
    }
    ExecuteEvents.Execute(target, data, ExecuteEvents.endDragHandler);
    return $"dragged {PathOf(target.transform)} from {from} to {to}";
  }

  static string UiHover(Vector2? at)
  {
    var es = EventSystem.current;
    if (es == null)
    {
      return "no EventSystem";
    }
    var data = new PointerEventData(es) { position = at ?? Vector2.zero };
    if (_uiHovered != null && !_uiHovered.WasCollected)
    {
      ExecuteEvents.ExecuteHierarchy(_uiHovered, data, ExecuteEvents.pointerExitHandler);
    }
    _uiHovered = null;
    if (at == null)
    {
      return "hover off";
    }
    var hits = new Il2CppSystem.Collections.Generic.List<RaycastResult>();
    es.RaycastAll(data, hits);
    if (hits.Count == 0)
    {
      return "nothing there";
    }
    var go = hits[0].gameObject;
    data.pointerCurrentRaycast = hits[0];
    data.pointerEnter = go;
    var handler = ExecuteEvents.ExecuteHierarchy(go, data, ExecuteEvents.pointerEnterHandler);
    _uiHovered = handler ?? go;
    return $"hover {PathOf(go.transform)} -> {(handler != null ? PathOf(handler.transform) : "no handler")}";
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
