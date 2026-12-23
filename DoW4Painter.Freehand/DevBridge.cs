using System.Globalization;
using BepInEx;
using UnityEngine;

namespace DoW4Painter.Freehand;

/// <summary>
/// Test bridge (off unless [Dev] Bridge = true): runs commands from BepInEx/config/DoW4Painter.Freehand/dev-cmd.txt
/// and appends "[HH:mm:ss] command" plus the result to dev-out.txt. Screen points are pixels of the game window from
/// the top left, as the painter mod's "click" takes them. Commands:
/// status | paint X Y | stroke X1 Y1 X2 Y2 | hit X Y | clear | undo | save | load | brush on|off | color NAME|N|#hex |
/// size PX | opacity F | hardness F | eraser on|off | rebake [dirty|refresh|preview] | show on|off | channel RGBA|R|G|B|A|R8|A8 |
/// masksize N|config (new paint's texels per side, this session) | overlayfmt A8|WA (layer textures) |
/// recipe [KEY VALUE | default | clear] | bakers | dump [N] | probe | grid [CELLS] | dot U V RADIUS | mesh | time |
/// drag X1 Y1 X2 Y2 [FRAMES] | mclick X Y | key VK [ctrl] | job | release (real input through SendInput, game in front only) |
/// selftest [all|recipes|channels|rebake|hit] (phase 0 by reading the baked textures back; results in selftest.txt) | wait S |
/// hud basic|advanced (the bar's mode; hud alone says which) |
/// text on|off | text set STRING (\n: a new line; spaces kept) | text font ID|NAME|next|prev|group [prev] | text fonts | text size PX | text rot DEG |
/// text stamp X Y (the letters' middle there, as a click with the Text tool) | text focus on|off (the box takes or lets go
/// of the keyboard) | text keys on|off (the game's keyboard switched off while typing) | text png (the letters as PNGs in
/// the Freehand folder) | text status |
/// stencil on|off | stencil shapes | stencil shape ID|next|prev | stencil size PX | stencil rot DEG | stencil stretch X Y |
/// stencil count N | stencil zone unit|part|colour | stencil mode stamp|fill|edit | stencil stamp X Y | stencil row X1 Y1 X2 Y2 |
/// stencil repeat off|around|along|band [COPIES [even|PERCENT]] | stencil repeat X Y (a click with Repeat there) |
/// stencil cell CM | stencil offset X Y | stencil second #hex|NAME|current|none | stencil laid surface|flat|box |
/// stencil fill X Y (a click in Fill mode) | stencil curl|vary F | stencil seed N | stencil height F (flame band) |
/// stencil inner NAME|current|none | stencil decal NAME|next|prev|list [TEXT]|groups|ui open|close|tab N|group N|page N|search TEXT|pick N|info|probe [NAME]|source auto|sprite|raw (the Game decal shape and its list) | stencil colour2 NAME|current|none, colour3 (a decal's second and third colour zones) | stencil select X Y (Edit's click) | stencil drag X1 Y1 X2 Y2 (Edit: move a stamp) |
/// stencil deselect | stencil records | stencil delete|forward|back|recolour (the selected one) | stencil layout [dump] |
/// stencil hash [ID] (checksums of a stamp's or fill's paint) | stencil cursor X Y|off (the preview held there) |
/// stencil sheet (every shape as stencils.png) | stencil status | layers (each model's colours with their coverage)
/// </summary>
internal static class DevBridge
{
  static string Dir => Plugin.Folder;
  static string CmdPath => Path.Combine(Dir, "dev-cmd.txt");
  static string OutPath => Path.Combine(Dir, "dev-out.txt");
  static float _next;
  static float _waitUntil;
  static readonly Queue<string> Pending = new();

  // A held stroke's cursor points, one per frame (hstroke).
  static readonly Queue<Vector2> HeldPath = new();

  internal static void Tick()
  {
    if (!Plugin.Cfg.DevBridge.Value)
    {
      return;
    }
    if (HeldPath.Count > 0)
    {
      Brush.MoveCursor(HeldPath.Dequeue());
      if (HeldPath.Count == 0)
      {
        Brush.BridgeHeld = false;
        Brush.Release();
      }
    }
    if (Time.unscaledTime < _next)
    {
      return;
    }
    _next = Time.unscaledTime + 0.2f;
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
    while (Pending.Count > 0 && Time.unscaledTime >= _waitUntil && HeldPath.Count == 0)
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
      Directory.CreateDirectory(Dir);
      File.AppendAllText(OutPath, $"[{DateTime.Now:HH:mm:ss}] {cmd}\n{result}\n");
    }
  }

  static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

  /// <summary>A game window point from the top left -> Unity screen pixels (origin bottom left). "NN%" is a share of the
  /// model's box on screen instead (left to right, top to bottom), so tests don't depend on the window size.</summary>
  static Vector2 Screen2(string x, string y)
  {
    if (x.EndsWith('%') || y.EndsWith('%'))
    {
      var (min, max) = ModelBox();
      var fx = x.EndsWith('%') ? min.x + (max.x - min.x) * F(x.TrimEnd('%')) / 100f : F(x);
      var fy = y.EndsWith('%') ? max.y - (max.y - min.y) * F(y.TrimEnd('%')) / 100f : Screen.height - F(y);
      return new Vector2(fx, fy);
    }
    return new(F(x), Screen.height - F(y));
  }

  /// <summary>The model's drawn box projected on screen (Unity pixels, origin bottom left): the boxes of the meshes
  /// Unity draws, so a model a mod scaled after loading (God Machines' Titan at 0.25) is measured as it shows. The
  /// model instance's own bounds were the unscaled size there: every "NN%" point fell on the same spot.</summary>
  static (Vector2 Min, Vector2 Max) ModelBox()
  {
    var cam = Game.Cam ?? throw new InvalidOperationException("no camera");
    var model = Game.Model ?? throw new InvalidOperationException("no model");
    Bounds b = default;
    var any = false;
    foreach (var r in Mesh3D.Surfaces(model))
    {
      if (!r.enabled || !r.gameObject.activeInHierarchy || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)
      {
        continue;
      }
      if (any)
      {
        b.Encapsulate(r.bounds);
      }
      else
      {
        b = r.bounds;
        any = true;
      }
    }
    if (!any)
    {
      throw new InvalidOperationException("no drawn mesh");
    }
    var min = new Vector2(float.MaxValue, float.MaxValue);
    var max = new Vector2(float.MinValue, float.MinValue);
    for (var i = 0; i < 8; i++)
    {
      var c = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
      var p = cam.WorldToScreenPoint(c);
      min = Vector2.Min(min, new Vector2(p.x, p.y));
      max = Vector2.Max(max, new Vector2(p.x, p.y));
    }
    return (min, max);
  }

  static string Run(string cmd)
  {
    var p = cmd.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var a = p.Skip(1).ToArray();
    switch (p[0])
    {
      case "wait":
        _waitUntil = Time.unscaledTime + (a.Length > 0 ? F(a[0]) : 1f);
        return "ok";
      case "status":
        return Status();
      case "boxes":
        return Mesh3D.Boxes();
      case "helmet":
        return Helmet.Describe() + " | parts: " + Mesh3D.LastInfo;
      case "edit":
        // The scheme edit as Freehand follows it: copies kept for Discard Changes, paint put back (EditGuard).
        return EditGuard.Describe() + " | " + Brush.LastStamp;
      case "pieces":
        // The Armoury's pieces as Freehand sees them (meshes, bakers, paint keys, the piece picked for painting).
        Mesh3D.Build();
        return Pieces.Describe() + $" | last stroke on {(Brush.StrokeOn == null ? "-" : Brush.StrokeOn == "" ? "the unit" : Brush.StrokeOn)} | {Brush.LastStamp}";
      case "decals":
        // decals [u|v]: the decals recorded from the Painter's bakes (u, v: flip the box's u or v, calibration)
        if (a.Length > 0 && a[0] == "u")
        {
          DecalMask.FlipU = !DecalMask.FlipU;
        }
        if (a.Length > 0 && a[0] == "v")
        {
          DecalMask.FlipV = !DecalMask.FlipV;
        }
        return DecalMask.Describe() + $"\nflip u {DecalMask.FlipU} v {DecalMask.FlipV}";
      case "ontop":
        // ontop: the decals-over-paint counters (decals moved behind the paint, paint drawn inside the stack) and the
        // stack of the last Painter bake
        return $"decals moved {BakeHook.DecalsMoved}, drawn in stack {BakeHook.DrawnInStack}, layer renders {BakeHook.LayerRenders} ({BakeHook.InCallback} while moved), setting {Plugin.Cfg.DecalsOnTop.Value}\n{BakeHook.LastStack}";
      case "where":
      {
        var (min, max) = ModelBox();
        return $"screen {Screen.width}x{Screen.height}; model box from the top left: x {min.x:0}-{max.x:0}, y {Screen.height - max.y:0}-{Screen.height - min.y:0}";
      }
      case "brush":
        Brush.SetOn(a.Length == 0 ? !Brush.On : a[0] == "on");
        return "brush " + (Brush.On ? "on" : "off");
      case "text":
        return TextCommand(cmd, a);
      case "stencil":
        return StencilCommand(a);
      case "layers":
        return Layers();
      case "nativestyle":
      {
        // Dev, comparisons only: a style from its description (JSON as the painter mod's palette entries, e.g. the game's
        // own Pattern) into the open scheme's Custom Styles and onto the parts selected in the Painter, through the
        // painter mod's palette (reflection: Freehand doesn't reference it).
        var type = AppDomain.CurrentDomain.GetAssemblies().Select(x => x.GetType("DoW4Painter.InGame.Palette")).FirstOrDefault(t => t != null);
        var add = type?.GetMethod("AddBuilt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (add == null)
        {
          return "no painter mod palette";
        }
        using var doc = System.Text.Json.JsonDocument.Parse(string.Join(" ", a));
        add.Invoke(null, new object[] { "Native pattern test", doc.RootElement.Clone() });
        return "style sent to the painter mod's palette";
      }
      case "color":
        return Brush.PickColor(string.Join(" ", a));
      case "size":
        Brush.Size = F(a[0]);
        return $"size {Brush.Size} px";
      case "opacity":
        Brush.Opacity = Math.Clamp(F(a[0]), 0.05f, 1f);
        return $"opacity {Brush.Opacity}";
      case "penkey":
        // penkey up|down|reset [ctrl] [alt] [shift]: one press of a bound pen/mouse button (PenKeys).
        return a.Length == 0 ? "penkey up|down|reset [ctrl] [alt] [shift]"
          : PenKeys.Do(a[0] == "up" ? PenKeys.Act.Up : a[0] == "down" ? PenKeys.Act.Down : PenKeys.Act.Reset, a.Contains("ctrl"), a.Contains("alt"), a.Contains("shift"));
      case "hardness":
        Brush.Hardness = Math.Clamp(F(a[0]), 0f, 1f);
        return $"hardness {Brush.Hardness}";
      case "eraser":
        Brush.Eraser = a.Length == 0 ? !Brush.Eraser : a[0] == "on";
        return "eraser " + Brush.Eraser;
      case "paint":
      {
        if (!Brush.BeginStroke())
        {
          return Brush.LastStamp;
        }
        var r = Brush.StampAt(Screen2(a[0], a[1]));
        Brush.EndStroke();
        return r;
      }
      case "stroke":
        return Brush.Stroke(Screen2(a[0], a[1]), Screen2(a[2], a[3]));
      case "hit":
      {
        Mesh3D.Build();
        var cam = Game.Cam ?? throw new InvalidOperationException("no camera");
        var at = Screen2(a[0], a[1]);
        var ray = cam.ScreenPointToRay(new Vector3(at.x, at.y, 0));
        var h = Mesh3D.Raycast(new System.Numerics.Vector3(ray.origin.x, ray.origin.y, ray.origin.z),
          System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(ray.direction.x, ray.direction.y, ray.direction.z)));
        return h is { } x ? $"{x.Part.Name} tri {x.Tri} uv {x.Uv.X:0.0000},{x.Uv.Y:0.0000} pos {x.Pos} normal {x.Normal}\n{Mesh3D.LastInfo}" : "miss\n" + Mesh3D.LastInfo;
      }
      case "mesh":
      {
        Mesh3D.Build();
        var lines = new List<string> { Mesh3D.LastInfo };
        foreach (var part in Mesh3D.Current)
        {
          var umin = new System.Numerics.Vector2(float.MaxValue);
          var umax = new System.Numerics.Vector2(float.MinValue);
          foreach (var uv in part.Uv)
          {
            umin = System.Numerics.Vector2.Min(umin, uv);
            umax = System.Numerics.Vector2.Max(umax, uv);
          }
          lines.Add($"  {part.Name}: {part.V.Length} verts {part.Tri.Length / 3} tris uv {umin} .. {umax} box {part.Min} .. {part.Max}");
        }
        return string.Join("\n", lines);
      }
      case "clear":
      {
        if (!EditGuard.MayPaint(out var why))
        {
          return "clear: " + why;
        }
        var n = 0;
        foreach (var b in Game.Bakers())
        {
          if (Store.Get(Game.SchemeId, b.AssetGUID ?? "", false) is { } mp)
          {
            Store.ClearUndoable(mp);
            Store.Save(mp);
            n++;
          }
        }
        Brush.RequestBake();
        return $"cleared {n} model(s)";
      }
      case "undo":
        return Brush.Undo();
      case "redo":
        return Brush.Redo();
      case "steady":
        Brush.Steady = a.Length == 0 ? (Brush.Steady > 0 ? 0 : Brush.SteadyOn) : F(a[0]);
        return $"stabiliser {Brush.Steady} px";
      case "mirror":
        Brush.Mirror = a.Length == 0 ? !Brush.Mirror : a[0] == "on";
        return "mirror " + Brush.Mirror;
      case "mirrorinfo":
        return "last mirror: " + Mesh3D.LastMirror;
      case "mirrortest":
      {
        // mirrortest X Y [radius cm]: where a dab at the screen point would be mirrored (nothing is painted)
        Mesh3D.Build();
        var cam = Game.Cam ?? throw new InvalidOperationException("no camera");
        var at = Screen2(a[0], a[1]);
        var ray = cam.ScreenPointToRay(new Vector3(at.x, at.y, 0));
        var h = Mesh3D.Raycast(new System.Numerics.Vector3(ray.origin.x, ray.origin.y, ray.origin.z),
          System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(ray.direction.x, ray.direction.y, ray.direction.z)));
        if (h is not { } x)
        {
          return "miss";
        }
        var m = Mesh3D.MirrorInRest(x, a.Length > 2 ? F(a[2]) / 100f : 0.02f, out var available);
        var s = m is { } y ? cam.WorldToScreenPoint(new Vector3(y.Pos.X, y.Pos.Y, y.Pos.Z)) : Vector3.zero;
        return $"hit {x.Part.Name} at {x.Pos}; rest data {available}; {Mesh3D.LastMirror}"
          + (m is { } z ? $" -> {z.Part.Name} at {z.Pos}, screen {s.x:0},{Screen.height - s.y:0} (from the top)" : "");
      }
      case "paints":
        return a.Length > 0 && a[0] == "save" ? Brush.SavePaintsUsed() : Brush.PaintsUsed();
      case "jitter":
      {
        // jitter X1 Y1 X2 Y2 AMP N: a press, N cursor moves along the line shaking AMP px sideways (as a hand on a
        // mouse), a release: the stabiliser test.
        var p0 = Screen2(a[0], a[1]);
        var p1 = Screen2(a[2], a[3]);
        var amp = F(a[4]);
        var steps = int.Parse(a[5]);
        var dir = (p1 - p0).normalized;
        var side = new Vector2(-dir.y, dir.x);
        Brush.Press(p0, false, false);
        for (var i = 1; i <= steps; i++)
        {
          Brush.MoveCursor(Vector2.Lerp(p0, p1, (float)i / steps) + side * (i % 2 == 0 ? amp : -amp));
        }
        Brush.Release();
        return Brush.LastStamp;
      }
      case "fill":
        // fill X Y [shift]: as a click in fill mode (the selected parts, else the part there; shift: the whole unit).
        Brush.Filling = true;
        return Brush.Press(Screen2(a[0], a[1]), a.Contains("shift"), false);
      case "save":
        return $"saved {Store.SaveAll()}";
      case "load":
      {
        var lines = new List<string>();
        foreach (var b in Game.Bakers())
        {
          var mp = Store.Reload(Game.SchemeId, b.AssetGUID ?? "");
          lines.Add($"{b._modelData?.name}: {(mp == null ? "no paint on disk" : mp.Layers.Count + " colours")}");
        }
        Brush.RequestBake();
        return string.Join("\n", lines);
      }
      case "rebake":
        return Game.Rebake(a.Length > 0 ? a[0] : null);
      case "show":
        BakeHook.Show = a.Length == 0 || a[0] == "on";
        Brush.RequestBake();
        return "show " + BakeHook.Show;
      case "overlayfmt":
        // overlayfmt A8|WA: the layers' texture format (A8 a quarter of WA's memory); every layer uploads again.
        Overlay.Format = a.Length > 0 ? a[0] : Overlay.Format;
        foreach (var mp in Store.InMemory)
        {
          mp.MarkDirty();
        }
        Brush.RequestBake();
        return $"overlay textures {Overlay.FormatNow} (asked {Overlay.Format}, shader {Overlay.ShaderName})";
      case "masksize":
        // New paint (a model with none yet) at this size for the session; the config's again with "masksize config".
        Plugin.PaintSizeOverride = a.Length == 0 || a[0] == "config" ? null : Math.Clamp(int.Parse(a[0]), 256, 4096);
        return $"new paint at {Plugin.PaintSize} texels per side{(Plugin.PaintSizeOverride == null ? " (config)" : " (this session)")}";
      case "channel":
        BakeHook.ChannelOverride = a[0];
        foreach (var mp in Store.InMemory)
        {
          mp.MarkDirty();
        }
        Brush.RequestBake();
        return "channel " + a[0];
      case "recipe":
        if (a.Length == 1 && a[0] == "default")
        {
          BakeHook.DefaultRecipe();
        }
        else if (a.Length == 1 && a[0] == "clear")
        {
          BakeHook.Recipe.Clear();
        }
        else if (a.Length >= 2)
        {
          if (a[1] == "-")
          {
            BakeHook.Recipe.Remove(a[0]);
          }
          else
          {
            BakeHook.Recipe[a[0]] = string.Join(" ", a.Skip(1));
          }
        }
        if (a.Length > 0)
        {
          Brush.RequestBake();
        }
        return string.Join(" ", BakeHook.Recipe.Select(kv => kv.Key + "=" + kv.Value));
      case "bakers":
        return BakeHook.Bakers();
      case "dump":
      {
        var bakers = Game.Bakers();
        var i = a.Length > 0 ? int.Parse(a[0]) : 0;
        return i < bakers.Count ? BakeHook.Dump(bakers[i]) : "no baker " + i;
      }
      case "probe":
        return BakeHook.ProbePattern();
      case "grid":
        return Grid(a.Length > 0 ? int.Parse(a[0]) : 8);
      case "dot":
        return Dot(F(a[0]), F(a[1]), F(a[2]));
      case "press":
        // The mouse path without a mouse: press [shift|alt], move, release.
        Brush.BridgeHeld = true;
        return Brush.Press(Screen2(a[0], a[1]), a.Contains("shift"), a.Contains("alt"));
      case "move":
        Brush.DragTo(Screen2(a[0], a[1]));
        return Brush.LastStamp;
      case "release":
        Brush.BridgeHeld = false;
        Brush.Release();
        return "released; " + Brush.LastStamp;
      case "line":
        // A click at the first point, then a Shift+click at the second.
        Brush.Press(Screen2(a[0], a[1]), false, false);
        Brush.Release();
        var line = Brush.Press(Screen2(a[2], a[3]), true, false);
        Brush.Release();
        return line;
      case "pickat":
        return Brush.Eyedrop(Screen2(a[0], a[1]));
      case "chmask":
      {
        // chmask metal N | gloss N: the write mask of the mask map passes (R 8, G 4, B 2, A 1).
        if (a.Length >= 2)
        {
          if (a[0] == "metal")
          {
            Overlay.MetalMask = F(a[1]);
          }
          else if (a[0] == "gloss")
          {
            Overlay.GlossMask = F(a[1]);
          }
          Overlay.Remask();
          Brush.RequestBake();
        }
        return $"metal mask {Overlay.MetalMask}, gloss mask {Overlay.GlossMask}";
      }
      case "pickmask":
        return Probe.TexAt(Screen2(a[0], a[1]), a.Length > 2 ? int.Parse(a[2]) : 2);
      case "preset":
        return Brush.UsePreset(string.Join(" ", a));
      case "tune":
        return Brush.Tune(a[0], F(a[1]), F(a[2]), F(a[3]), F(a[4]));
      case "flow":
        Brush.Flow = Math.Clamp(F(a[0]), 0.05f, 1f);
        return $"flow {Brush.Flow}";
      case "metal":
        Brush.Metal = a.Length == 0 ? !Brush.Metal : a[0] == "on";
        return "metal " + Brush.Metal;
      case "part":
        Brush.StayInPart = a.Length == 0 ? !Brush.StayInPart : a[0] == "on";
        return "stay in part " + Brush.StayInPart;
      case "protect":
        Brush.Protect = a.Length == 0 ? !Brush.Protect : a[0] == "on";
        return "protect " + Brush.Protect;
      case "primer":
        return a.Length == 0 ? Brush.NextPrimer() : Brush.SetPrimer(a[0]);
      case "select":
      {
        // The Painter's part selection, as x:y pairs ("select none" clears it).
        var scene = Game.Scene ?? throw new InvalidOperationException("no Painter");
        var list = new Il2CppSystem.Collections.Generic.List<Vector2Int>();
        foreach (var s in a.Where(s => s.Contains(':')))
        {
          var xy = s.Split(':');
          list.Add(new Vector2Int(int.Parse(xy[0]), int.Parse(xy[1])));
        }
        scene.SetSelectedBodyParts(list);
        var now = scene.GetSelectedBodyParts();
        return $"selected {now?.Count ?? 0} parts";
      }
      case "partat":
      {
        // The part under a screen point, from the model's region mask.
        Mesh3D.Build();
        var cam = Game.Cam ?? throw new InvalidOperationException("no camera");
        var at = Screen2(a[0], a[1]);
        var ray = cam.ScreenPointToRay(new Vector3(at.x, at.y, 0));
        var h = Mesh3D.Raycast(new System.Numerics.Vector3(ray.origin.x, ray.origin.y, ray.origin.z),
          System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(ray.direction.x, ray.direction.y, ray.direction.z)));
        if (h is not { } hit)
        {
          return "miss";
        }
        var maps = ModelMaps.For(hit.Part.Baker, Plugin.PaintSize);
        if (maps == null)
        {
          return "no maps";
        }
        var n = maps.Size;
        var idx = (int)((hit.Uv0.Y - MathF.Floor(hit.Uv0.Y)) * n) * n + (int)((hit.Uv0.X - MathF.Floor(hit.Uv0.X)) * n);
        var part = maps.Part[idx];
        return part == ushort.MaxValue ? "no part" : $"part {part / 32}:{part % 32} edge {maps.Edge[idx]} recess {maps.Cavity[idx]}";
      }
      case "picker":
        return "picker open: " + Hud.TogglePickerForDev();
      case "hud":
        // hud basic|advanced: the bar's mode (as its Mode button); hud: the mode now.
        return a.Length > 0 ? Hud.SetMode(a[0]) : "bar: " + (Hud.Advanced ? "Advanced" : "Basic");
      case "pclick":
      {
        // pclick X Y (window pixels) | pclick sv S V | pclick hue H | pclick list I
        if (a[0] is "sv" or "hue" or "list")
        {
          var pt = Hud.PickerPoint(a[0], F(a[1]), a.Length > 2 ? F(a[2]) : 0);
          return pt is { } q ? $"at {q.x:0},{Screen.height - q.y:0}: " + Hud.DevClick(q) : "picker closed";
        }
        return Hud.DevClick(Screen2(a[0], a[1]));
      }
      case "stats":
        return Stats();
      case "painthash":
        return PaintHash();
      case "undotrim":
        ModelPaint.TrimUndo = a.Length == 0 ? !ModelPaint.TrimUndo : a[0] == "on";
        return ModelPaint.TrimUndo ? "undo copies keep only the changed rows" : "undo copies are whole (as before Dec 23)";
      case "overlap":
        return Overlap(int.Parse(a[0]), int.Parse(a[1]));
      case "battle":
        return BattlePaint.Status();
      case "lodinfo":
        return BattlePaint.LodInfo() + "\nlast LOD paint: " + LodMap.Last;
      case "posmap":
        return string.Join("\n", Game.Bakers().Select(b => LodMap.EnsureLod0(b, a.Contains("force"))));
      case "bmasks":
        return BattlePaint.Seen.TryGetValue(a[0], out var bmd) ? Probe.MasksOf(bmd, a[0] + "-") : "not seen: " + a[0];
      case "tagtest":
        return Probe.TagTest();
      case "bcam":
      {
        // Dev, battles: the RTS camera's zoom (bcam [zoom V]) for close screenshots; view only.
        var cams = UnityEngine.Object.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<KingArt.Cameras.RTS.RTSCamera>(), FindObjectsSortMode.None);
        if (cams.Length == 0)
        {
          return "no RTS camera";
        }
        var rts = cams[0].Cast<KingArt.Cameras.RTS.RTSCamera>();
        if (a.Length >= 2 && a[0] == "zoom")
        {
          rts.SetZoomRaw(F(a[1]));
        }
        else if (a.Length >= 2 && a[0] == "yaw")
        {
          rts.SetRotation(Quaternion.Euler(0, F(a[1]), 0));
        }
        else if (a.Length >= 2 && a[0] == "focus")
        {
          // The first unit model whose object name contains the text (e.g. "infiltrat").
          var mf = KingArt.Dow.Pool.ModelInstance.ModelFactory?.Value?.TryCast<KingArt.Dow.Pool.ModelFactory>();
          var all = mf?._entityIdToModelInstance;
          Vector3? at = null;
          var name = "";
          if (all != null)
          {
            foreach (var kv in all)
            {
              var mi = kv.Value;
              var t = mi?.transform;
              if (t != null && t.name.Contains(a[1], StringComparison.OrdinalIgnoreCase))
              {
                at = t.position;
                name = t.name;
                break;
              }
            }
          }
          if (at == null)
          {
            return "no unit model named like " + a[1] + $" among {all?.Count ?? 0}";
          }
          rts.FocusOnPosition(at.Value, true);
          return $"focus {name} at {at.Value}";
        }
        return $"zoom distance {rts.CurrentZoomDistance:0.0}, camera {Camera.main?.transform.position} yaw {Camera.main?.transform.eulerAngles.y:0}";
      }
      case "copypaint":
      {
        // Dev: copies the paint of scheme FROM to scheme TO on disk (battle tests on the scheme a skirmish uses).
        var from = Path.Combine(Plugin.Folder, "paint", a[0]);
        var to = Path.Combine(Plugin.Folder, "paint", a[1]);
        if (!Directory.Exists(from))
        {
          return "no paint in " + a[0];
        }
        var n = 0;
        foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
          var dst = Path.Combine(to, Path.GetRelativePath(from, f));
          Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
          if (f.EndsWith("paint.json"))
          {
            File.WriteAllText(dst, File.ReadAllText(f).Replace($"\"Scheme\": \"{a[0]}\"", $"\"Scheme\": \"{a[1]}\""));
          }
          else
          {
            File.Copy(f, dst, true);
          }
          n++;
        }
        return $"copied {n} files to {to}";
      }
      case "delpaint":
      {
        // Dev: removes a scheme's paint from disk and memory (test clean-up).
        var dir = Path.Combine(Plugin.Folder, "paint", a[0]);
        var n = Store.Forget(a[0]);
        if (Directory.Exists(dir))
        {
          Directory.Delete(dir, true);
        }
        Brush.RequestBake();
        return $"deleted {dir} ({n} in memory)";
      }
      case "colors":
        return Probe.Colors();
      case "schemes":
        return Probe.Schemes();
      case "masks":
        return Probe.Masks();
      case "route":
        BakeHook.Route = a[0];
        Brush.RequestBake();
        return "route " + BakeHook.Route;
      case "flip":
        Overlay.FlipV = a.Length == 0 ? !Overlay.FlipV : a[0] == "on";
        Brush.RequestBake();
        return "flip " + Overlay.FlipV;
      case "uv":
        Plugin.Cfg.UvChannel.Value = int.Parse(a[0]);
        return "paint UV channel " + Plugin.Cfg.UvChannel.Value;
      case "uvinfo":
        return Mesh3D.UvInfo();
      case "selftest":
        return SelfTest.Start(a.Length > 0 ? a[0] : "all");
      case "trigrid":
        TriGrid.Enabled = a.Length == 0 || a[0] != "off";
        return "grid " + TriGrid.Enabled;
      case "partbakes":
        Plugin.Cfg.PartBakes.Value = a.Length == 0 || a[0] != "off";
        return "part bakes " + Plugin.Cfg.PartBakes.Value;
      case "endbake":
        // endbake parts|whole: what bakes when a stroke ends on a unit of many parts (whole: as before 0.8.0)
        Brush.EndBakeParts = a.Length == 0 || a[0] != "whole";
        return "end of stroke bakes " + (Brush.EndBakeParts ? "the painted parts" : "the whole unit");
      case "frames":
        // frames S: measure frame times for S seconds; frames: the result, with what Freehand did in the slow frames
        if (a.Length > 0)
        {
          FrameLog.Start(F(a[0]));
          return "measuring " + a[0] + " s";
        }
        return FrameLog.Report();
      case "hstroke":
      {
        // hstroke X1 Y1 X2 Y2 [FRAMES]: a held stroke, one cursor step per frame (as a hand moves a mouse), released
        // at the end; the next commands wait for it.
        var p0 = Screen2(a[0], a[1]);
        var p1 = Screen2(a[2], a[3]);
        var frames = a.Length > 4 ? int.Parse(a[4]) : 30;
        Brush.BridgeHeld = true;
        var said = Brush.Press(p0, false, false);
        for (var i = 1; i <= frames; i++)
        {
          HeldPath.Enqueue(Vector2.Lerp(p0, p1, (float)i / frames));
        }
        return said;
      }
      case "copyscale":
        // copyscale auto|parents|none|lossy: how a skinned mesh's copy is scaled (auto: the way that fits the drawn box)
        Mesh3D.ScaleMode = a.Length > 0 ? a[0] : "auto";
        Mesh3D.ForgetCopy();
        Mesh3D.Build();
        return "copy scale " + Mesh3D.ScaleMode + "\n" + Mesh3D.Boxes();
      case "matinfo":
        return Mesh3D.MatInfo();
      case "seen":
        // seen on|off: dabs paint only what the brush sees (on), or every surface in its ball (off, as before 0.8.0)
        Mesh3D.SeenOn = a.Length == 0 || a[0] != "off";
        return "dabs paint " + (Mesh3D.SeenOn ? "only the surface the brush sees" : "every surface in the brush ball");
      case "uvoverlap":
        return Mesh3D.UvOverlap(a.Length > 0 ? int.Parse(a[0]) : 512);
      case "screen":
      {
        // screen X Y: the hit there, and where its surface point is drawn on screen (from the top left)
        Mesh3D.Build();
        var cam = Game.Cam ?? throw new InvalidOperationException("no camera");
        var at = Screen2(a[0], a[1]);
        var ray = cam.ScreenPointToRay(new Vector3(at.x, at.y, 0));
        var h = Mesh3D.Raycast(new System.Numerics.Vector3(ray.origin.x, ray.origin.y, ray.origin.z),
          System.Numerics.Vector3.Normalize(new System.Numerics.Vector3(ray.direction.x, ray.direction.y, ray.direction.z)));
        if (h is not { } x)
        {
          return $"miss at {at.x:0},{Screen.height - at.y:0}";
        }
        var back = cam.WorldToScreenPoint(new Vector3(x.Pos.X, x.Pos.Y, x.Pos.Z));
        return $"at {at.x:0},{Screen.height - at.y:0}: {x.Part.Name} (baker {(x.Part.Key == "" ? "none" : x.Part.Key[..Math.Min(8, x.Part.Key.Length)])}) tri {x.Tri} uv {x.Uv.X:0.0000},{x.Uv.Y:0.0000} dist {x.Dist:0.00} m; the point is drawn at {back.x:0},{Screen.height - back.y:0}";
      }
      case "time":
        if (a.Length > 0 && a[0] == "reset")
        {
          Brush.FullRebakes = Brush.PartRebakes = Brush.PartBakers = 0;
          Brush.WorstStrokeFrame = 0;
          Brush.WorstDabMs = 0;
          Brush.WorstHitMs = 0;
          BakeHook.MaxMs = 0;
        }
        return $"slowest dab {Brush.WorstDabMs:0.0} ms (hit test {Brush.WorstHitMs:0.0} ms), last posed copy {Mesh3D.LastBuildMs:0} ms (reused {Mesh3D.Reused}x), grid {(TriGrid.Enabled ? "on" : "off")} ({string.Join(" ", Mesh3D.Current.Select(p => p.GridState).GroupBy(s => s).Select(g => $"{g.Count()} {g.Key}"))}); rebakes: whole unit {Brush.FullRebakes}, parts only {Brush.PartRebakes} ({Brush.PartBakers} parts); slowest frame while stroking {Brush.WorstStrokeFrame * 1000:0} ms; RenderCallback {BakeHook.Calls} (Painter {BakeHook.PainterBakes}), Bake {BakeHook.BakeCalls}, with paint {BakeHook.Injected}; RenderCallback with paint last {BakeHook.LastMs:0.00} ms, most {BakeHook.MaxMs:0.00} ms on the CPU; {BakeHook.LastRebake}";
    }
    return "unknown command";
  }

  /// <summary>The Text tool without a keyboard or mouse (see the list at the top).</summary>
  static string TextCommand(string cmd, string[] a)
  {
    switch (a.Length > 0 ? a[0] : "status")
    {
      case "on":
      case "off":
        TextTool.SetOn(a[0] == "on");
        return TextTool.Status();
      case "set":
      {
        // Everything after "set" as written, spaces kept.
        var m = System.Text.RegularExpressions.Regex.Match(cmd, @"^\s*text\s+set\s?(.*)$");
        TextTool.Content = (m.Success ? m.Groups[1].Value : "").Replace("\\n", "\n");
        return TextTool.Status();
      }
      case "font":
        // text font next|prev (as the panel's arrows) | group [prev] (as a click on the font's name) | ID|NAME
        return a.Length < 2 ? TextTool.Status()
          : a[1] == "next" ? TextTool.StepFont(1)
          : a[1] == "prev" ? TextTool.StepFont(-1)
          : a[1] == "group" ? TextTool.StepGroup(a.Length > 2 && a[2] == "prev" ? -1 : 1)
          : TextTool.SetFont(string.Join(" ", a.Skip(1)));
      case "fonts":
        return TextTool.FontList();
      case "size":
        TextTool.SetSize(F(a[1]));
        return TextTool.Status();
      case "rot":
        TextTool.SetRotation(F(a[1]));
        return TextTool.Status();
      case "stamp":
        return TextTool.StampAt(Screen2(a[1], a[2]));
      case "focus":
        return Hud.FocusText(a.Length < 2 || a[1] == "on");
      case "keys":
        Plugin.Cfg.TextBlocksKeys.Value = a.Length < 2 || a[1] == "on";
        return TextTool.Status();
      case "zone":
        // text zone unit|part|colour (as the panel's Zone button), or the next one
        return a.Length < 2 ? TextTool.StepZone()
          : TextTool.SetZone(a[1].StartsWith("u") ? TextTool.TextZone.Unit : a[1].StartsWith("c") ? TextTool.TextZone.Colour : TextTool.TextZone.Part);
      case "clip":
        return TextTool.ClipNow(Screen2(a[1], a[2]));
      case "png":
        return TextTool.SavePng();
      case "status":
        return TextTool.Status();
    }
    return "text: on|off | set STRING | font ID | fonts | size PX | rot DEG | stamp X Y | zone unit|part|colour | clip X Y | focus on|off | keys on|off | png | status";
  }

  /// <summary>The Stencil tool without a keyboard or mouse (see the list at the top).</summary>
  static string StencilCommand(string[] a)
  {
    switch (a.Length > 0 ? a[0] : "status")
    {
      case "on":
      case "off":
        Stencil.SetOn(a[0] == "on");
        return Stencil.Status();
      case "shapes":
        return Stencil.ShapeList();
      case "shape":
        return a.Length < 2 ? Stencil.Status() : a[1] == "next" ? Stencil.StepShape(1) : a[1] == "prev" ? Stencil.StepShape(-1) : Stencil.SetShape(string.Join(" ", a.Skip(1)));
      case "size":
        Stencil.SetSize(F(a[1]));
        return Stencil.Status();
      case "rot":
      case "angle":
        Stencil.SetRotation(F(a[1]));
        return Stencil.Status();
      case "stretch":
        Stencil.SetStretch(F(a[1]), a.Length > 2 ? F(a[2]) : Stencil.StretchY);
        return Stencil.Status();
      case "count":
        Stencil.SetCount(int.Parse(a[1]));
        return Stencil.Status();
      case "zone":
        return a.Length < 2 ? Stencil.StepZone()
          : Stencil.SetZone(a[1].StartsWith("u") ? TextTool.TextZone.Unit : a[1].StartsWith("c") ? TextTool.TextZone.Colour : TextTool.TextZone.Part);
      case "mode":
        return Stencil.SetMode(a.Length < 2 ? Stencil.ToolMode.Stamp : a[1] == "fill" ? Stencil.ToolMode.Fill : a[1] == "edit" ? Stencil.ToolMode.Edit : Stencil.ToolMode.Stamp);
      case "select":
        // select X Y: Edit's click there
        Stencil.SetMode(Stencil.ToolMode.Edit);
        var picked = Stencil.Pick(Screen2(a[1], a[2]));
        Stencil.Release();
        return picked;
      case "drag":
        // drag X1 Y1 X2 Y2: Edit's press on a stamp, a drag in 8 steps, let go
      {
        Stencil.SetMode(Stencil.ToolMode.Edit);
        var from = Screen2(a[1], a[2]);
        var to = Screen2(a[3], a[4]);
        var said = Stencil.Pick(from);
        for (var i = 1; i <= 8; i++)
        {
          Stencil.DragNow(Vector2.Lerp(from, to, i / 8f));
        }
        return said + " | " + Stencil.Release();
      }
      case "deselect":
        return Stencil.Deselect();
      case "records":
        return RecordsText();
      case "delete":
        return Stencil.DeleteSelected();
      case "forward":
        return Stencil.ReorderSelected(1);
      case "back":
        return Stencil.ReorderSelected(-1);
      case "recolour":
      case "recolor":
        return Stencil.BrushOnSelected();
      case "decal":
      {
        // decal NAME|next|prev|list [TEXT]|info: the Game decal shape's decal
        var what = a.Length > 1 ? string.Join(" ", a.Skip(1)) : "next";
        if (what.StartsWith("list"))
        {
          var filter = what.Length > 4 ? what[4..].Trim() : "";
          return string.Join("\n", GameDecals.List().Where(x => filter == "" || x.Pattern.Contains(filter, StringComparison.OrdinalIgnoreCase)).Select(x => $"{x.Pattern} | {x.Name}"));
        }
        if (what.StartsWith("ui"))
        {
          // decal ui open|close|tab N|group N|page N|search TEXT|pick N|state: the decal list on the Stencil panel
          return Hud.DecalListDev(what.Length > 2 ? what[2..].Trim() : "state");
        }
        if (what == "groups")
        {
          return string.Join("\n", GameDecals.Tabs.Select((t, i) => $"{t}: " + string.Join(", ", GameDecals.Groups(i).Select(g => $"{g.Name} {g.Patterns.Count}"))));
        }
        if (what == "info")
        {
          return Stencil.DecalPattern == "" ? "no decal picked" : GameDecals.Describe(Stencil.DecalPattern);
        }
        if (what.StartsWith("probe"))
        {
          // decal probe [NAME]: the decal bake's texture slots, what each decal on the Painter's models has bound, and
          // every copy of the picture
          return GameDecals.Probe(what.Length > 5 ? what[5..].Trim() : Stencil.DecalPattern);
        }
        if (what.StartsWith("source"))
        {
          // decal source auto|sprite|raw: the largest copy of the picture, or the UI sprite (raw: unsharpened; comparisons)
          GameDecals.SourceMode = what.EndsWith("sprite") ? "sprite" : what.EndsWith("raw") ? "raw" : "auto";
          return "decal pictures from: " + GameDecals.SourceMode;
        }
        return what == "next" ? Stencil.StepDecal(1) : what == "prev" ? Stencil.StepDecal(-1) : Stencil.SetDecal(what);
      }
      case "curl":
        Stencil.SetFlame(curl: F(a[1]));
        return Stencil.Status();
      case "vary":
        Stencil.SetFlame(variation: F(a[1]));
        return Stencil.Status();
      case "seed":
        Stencil.SetFlame(seed: int.Parse(a[1]));
        return Stencil.Status();
      case "height":
        Stencil.SetFlame(height: F(a[1]));
        return Stencil.Status();
      case "inner":
        return Stencil.SetInner(a.Length < 2 ? "none" : string.Join(" ", a.Skip(1)));
      case "colour2":
      case "color2":
        // colour2 NAME|#hex|current|none: a game decal's second colour zone (none: as colour 1)
        return Stencil.SetZoneColour(2, a.Length < 2 ? "none" : string.Join(" ", a.Skip(1)));
      case "colour3":
      case "color3":
        return Stencil.SetZoneColour(3, a.Length < 2 ? "none" : string.Join(" ", a.Skip(1)));
      case "laid":
        return Stencil.SetLaid(a.Length < 2 ? Stencil.LaidKind.Surface : a[1] == "flat" ? Stencil.LaidKind.Flat : a[1] == "box" ? Stencil.LaidKind.Box : Stencil.LaidKind.Surface);
      case "layout":
        return StampRecords.Selected is { } ls && StampRecords.SelPaint is { } lm ? a.Length > 1 && a[1] == "dump" ? StampRecords.LayoutDump(lm, ls) : StampRecords.LayoutInfo(lm, ls) : "select a stamp or fill first";
      case "hash":
        return RecordHash(a.Length > 1 ? int.Parse(a[1]) : 0);
      case "stamp":
        return Stencil.StampAt(Screen2(a[1], a[2]));
      case "row":
        return Stencil.StampRow(Screen2(a[1], a[2]), Screen2(a[3], a[4]));
      case "repeat":
        // repeat off|around|along [COPIES [even|PERCENT]]: the panel's Repeat; repeat X Y: a click with it there
        if (a.Length >= 3 && float.TryParse(a[1], System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out _) && float.TryParse(a[2], System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out _))
        {
          return Stencil.StampRepeat(Screen2(a[1], a[2]));
        }
        Stencil.Repeat = a.Length < 2 ? Stencil.Repeat : a[1].StartsWith("ar") ? Stencil.RepeatKind.Around : a[1].StartsWith("al") ? Stencil.RepeatKind.Along : a[1].StartsWith("b") && Stencil.Shape.Flame ? Stencil.RepeatKind.Band : Stencil.RepeatKind.Off;
        if (a.Length > 2)
        {
          Stencil.SetCopies(int.Parse(a[2]));
        }
        if (a.Length > 3)
        {
          Stencil.SetSpacing(a[3] == "even" ? null : F(a[3].TrimEnd('%')) / 100f);
        }
        return Stencil.Status();
      case "cell":
        Stencil.SetCell(F(a[1]));
        return Stencil.Status();
      case "offset":
        Stencil.SetOffset(F(a[1]), a.Length > 2 ? F(a[2]) : Stencil.OffsetY);
        return Stencil.Status();
      case "second":
        return Stencil.SetSecond(a.Length < 2 ? "none" : string.Join(" ", a.Skip(1)));
      case "proj":
        return Stencil.SetLaid(a.Length > 1 && a[1] == "box" ? Stencil.LaidKind.Box : a.Length > 1 && a[1] == "flat" ? Stencil.LaidKind.Flat : Stencil.LaidKind.Surface);
      case "fill":
        return Stencil.Fill(Screen2(a[1], a[2]));
      case "cursor":
        Stencil.DevCursor = a.Length < 3 || a[1] == "off" ? null : Screen2(a[1], a[2]);
        return "preview at " + (Stencil.DevCursor is { } c ? $"{c.x:0},{Screen.height - c.y:0} from the top left" : "the mouse");
      case "sheet":
        return Stencil.SaveSheet();
      case "status":
        return Stencil.Status();
    }
    return "stencil: on|off | shapes | shape ID|next|prev | size PX | rot DEG | stretch X Y | count N | zone unit|part|colour | mode stamp|fill|edit | stamp X Y | row X1 Y1 X2 Y2 | repeat off|around|along|band [COPIES [even|PCT]] | repeat X Y | cell CM | offset X Y | second #hex|NAME|current|none | laid surface|flat|box | fill X Y | curl V | vary V | seed N | height V | inner NAME|current|none | colour2 NAME|none | colour3 NAME|none | decal NAME|ui ...|groups | select X Y | drag X1 Y1 X2 Y2 | deselect | records | delete | forward | back | recolour | layout | hash [ID] | cursor X Y|off | sheet | status";
  }

  /// <summary>One hash of the paint of the scheme on show (each model's colours that hold paint, their coverage, its
  /// stamps and fills), to check that undo all puts the paint back; colours left empty are not counted. Also the undo
  /// and redo steps and the memory the undo copies take.</summary>
  static string PaintHash()
  {
    using var sha = System.Security.Cryptography.SHA256.Create();
    var models = 0;
    long texels = 0;
    void Add(string t)
    {
      var b = System.Text.Encoding.UTF8.GetBytes(t + "\n");
      sha.TransformBlock(b, 0, b.Length, null, 0);
    }
    var lines = new List<string>();
    foreach (var mp in Store.InMemory.Where(m => m.Scheme == Game.SchemeId).OrderBy(m => m.Model, StringComparer.Ordinal))
    {
      var layers = mp.Layers.Where(l => Store.AnyPaint(l.Cov)).ToList();
      if (layers.Count == 0 && mp.Records.Count == 0)
      {
        continue;
      }
      models++;
      Add($"{mp.Model} {mp.Size} {mp.Records.Count}");
      long n = 0;
      foreach (var l in layers)
      {
        Add($"{l.R},{l.G},{l.B} {l.Metal} {l.Kind} {l.Record}");
        sha.TransformBlock(l.Cov, 0, l.Cov.Length, null, 0);
        foreach (var v in l.Cov)
        {
          if (v != 0)
          {
            n++;
          }
        }
      }
      texels += n;
      lines.Add($"  {mp.ModelName}: {layers.Count} colour(s) with paint, {n} texels, {mp.Records.Count} stamp(s)/fill(s), size {mp.Size}");
    }
    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
    var hex = string.Concat(sha.Hash!.Take(8).Select(x => x.ToString("x2")));
    lines.Insert(0, $"paint hash {(models == 0 ? "none" : hex)}: {models} model(s) with paint, {texels} texels; undo {Store.UndoCount} steps ({Store.UndoBytes / 1048576.0:0.0} MB), redo {Store.RedoCount}, let go {Store.LetGo}");
    return string.Join("\n", lines);
  }

  /// <summary>The stamps and fills of every model on show: id, what, colours, zone and layers (* eroded by the brush).</summary>
  static string RecordsText()
  {
    var lines = new List<string>();
    foreach (var mp in Store.InMemory.Where(m => m.Scheme == Game.SchemeId && m.Records.Count > 0))
    {
      lines.Add($"{mp.ModelName} ({mp.Model}), size {mp.Size}, {mp.Layers.Count} layers:");
      lines.Add(StampRecords.Describe(mp));
    }
    return lines.Count == 0 ? "no stamps or fills in this scheme" : string.Join("\n", lines);
  }

  /// <summary>A checksum of a record's paint (the selected one, or #ID on the selected model or the last placed one's
  /// model): the same fill made from other camera angles must give the same numbers.</summary>
  static string RecordHash(int id)
  {
    var mp = StampRecords.SelPaint ?? StampRecords.LastPlaced.Mp;
    if (mp == null)
    {
      return "no model: select or place a stamp or fill first";
    }
    // After a load or Discard the model's paint is a new object: the live one by its scheme and model.
    mp = Store.Get(mp.Scheme, mp.Model, false) ?? mp;
    if (id == 0)
    {
      id = StampRecords.Selected?.Id ?? StampRecords.LastPlaced.Id;
    }
    var lines = new List<string>();
    foreach (var l in mp.Layers.Where(l => l.Record == id))
    {
      ulong h = 1469598103934665603;
      long sum = 0;
      var n = 0;
      foreach (var v in l.Cov)
      {
        h = (h ^ v) * 1099511628211;
        if (v > 0)
        {
          n++;
          sum += v;
        }
      }
      lines.Add($"#{id} part {l.RecordPart} {l.Hex}: hash {h:X16}, {n} texels, mean {(n > 0 ? sum / (double)n : 0):0.0}");
    }
    return lines.Count == 0 ? $"no layers of #{id} on {mp.ModelName}" : string.Join("\n", lines);
  }

  /// <summary>Per model on show: its colours in layer order, with kind, metal, techniques and the texels each covers.</summary>
  static string Layers()
  {
    var lines = new List<string>();
    foreach (var b in Game.Bakers())
    {
      var mp = Store.Get(Game.SchemeId, b.AssetGUID ?? "", false);
      if (mp == null)
      {
        lines.Add($"{b._modelData?.name}: no paint");
        continue;
      }
      lines.Add($"{b._modelData?.name}: size {mp.Size}, {mp.Layers.Count} colours{(mp.Unsaved ? ", unsaved" : "")}");
      for (var k = 0; k < mp.Layers.Count; k++)
      {
        var l = mp.Layers[k];
        long sum = 0;
        var n = 0;
        foreach (var v in l.Cov)
        {
          if (v > 0)
          {
            n++;
            sum += v;
          }
        }
        lines.Add($"  [{k}] {l.Hex} {l.Kind.ToString().ToLowerInvariant()}{(l.Metal ? " metal" : "")} '{l.Name}' ({l.Techniques}): {n} texels, coverage sum {sum / 255}");
      }
    }
    return string.Join("\n", lines);
  }

  static string Status()
  {
    var lines = new List<string>
    {
      $"Freehand {Plugin.Version}: Painter open {Game.PainterOpen}, view model {(Game.Painter != null)}, scheme '{Game.SchemeTitle}' id {Game.SchemeId}",
      $"brush {(Brush.On ? "on" : "off")} colour {Brush.ColorName} #{Brush.Color.r:X2}{Brush.Color.g:X2}{Brush.Color.b:X2} metal {Brush.Metal} preset {Brush.Preset} flow {Brush.Flow} part {Brush.StayInPart} protect {Brush.Protect} eraser {Brush.Eraser} size {Brush.Size} px opacity {Brush.Opacity} hardness {Brush.Hardness}; undo {Store.UndoCount}",
      $"route {BakeHook.Route} (overlay: {Overlay.Last}); channel {BakeHook.Channel}; recipe {string.Join(" ", BakeHook.Recipe.Select(kv => kv.Key + "=" + kv.Value))}; show {BakeHook.Show}",
      $"model {Game.Model?.name}; camera {Game.Cam?.transform.position}",
      $"RenderCallback {BakeHook.Calls} (Painter {BakeHook.PainterBakes}), Bake {BakeHook.BakeCalls}, with paint {BakeHook.Injected}; last: {BakeHook.LastInject}; saves running {Store.Saving}",
      $"last stamp: {Brush.LastStamp}",
    };
    foreach (var b in Game.Bakers())
    {
      var mp = Store.Get(Game.SchemeId, b.AssetGUID ?? "", false);
      lines.Add($"  baker {b._modelData?.name} {b.AssetGUID}: {(mp == null ? "no paint" : $"{mp.Layers.Count} colours [{string.Join(" ", mp.Layers.Select(l => l.Hex))}] size {mp.Size}{(mp.Unsaved ? " unsaved" : "")}")}");
    }
    return string.Join("\n", lines);
  }

  /// <summary>Per model on show: each colour's painted texels (coverage over 40) and the body parts they lie on.</summary>
  static string Stats()
  {
    var lines = new List<string>();
    foreach (var b in Game.Bakers())
    {
      var mp = Store.Get(Game.SchemeId, b.AssetGUID ?? "", false);
      if (mp == null)
      {
        lines.Add($"{b._modelData?.name}: no paint");
        continue;
      }
      var maps = ModelMaps.For(b, mp.Size);
      lines.Add($"{b._modelData?.name}: {mp.Layers.Count} colours, primer {(mp.Primer ? mp.PrimerKind : "off")}, size {mp.Size}");
      for (var k = 0; k < mp.Layers.Count; k++)
      {
        var l = mp.Layers[k];
        var parts = new Dictionary<ushort, int>();
        var n = 0;
        for (var i = 0; i < l.Cov.Length; i++)
        {
          if (l.Cov[i] > 40)
          {
            n++;
            var p = maps?.Part[i] ?? ushort.MaxValue;
            parts[p] = parts.GetValueOrDefault(p) + 1;
          }
        }
        var top = parts.OrderByDescending(kv => kv.Value).Take(8).Select(kv => (kv.Key == ushort.MaxValue ? "none" : $"{kv.Key / 32}:{kv.Key % 32}") + "=" + kv.Value);
        lines.Add($"  [{k}] {l.Hex} {l.Kind.ToString().ToLowerInvariant()}{(l.Metal ? " metal" : "")}: {n} texels; parts {string.Join(" ", top)}");
      }
    }
    return string.Join("\n", lines);
  }

  /// <summary>Texels where colour I is painted (over 40) and colour J has any paint: protect leaves this at 0.</summary>
  static string Overlap(int i, int j)
  {
    var lines = new List<string>();
    foreach (var b in Game.Bakers())
    {
      var mp = Store.Get(Game.SchemeId, b.AssetGUID ?? "", false);
      if (mp == null || i >= mp.Layers.Count || j >= mp.Layers.Count)
      {
        continue;
      }
      int both = 0, onlyJ = 0;
      var ci = mp.Layers[i].Cov;
      var cj = mp.Layers[j].Cov;
      for (var t = 0; t < ci.Length; t++)
      {
        if (cj[t] > 0)
        {
          if (ci[t] > 40)
          {
            both++;
          }
          else
          {
            onlyJ++;
          }
        }
      }
      lines.Add($"{b._modelData?.name}: [{j}] {mp.Layers[j].Hex} on texels of [{i}] {mp.Layers[i].Hex}: {both}; elsewhere: {onlyJ}");
    }
    return lines.Count == 0 ? "no such colours" : string.Join("\n", lines);
  }

  /// <summary>Phase 0 test 2: a UV grid (lines every 1/cells of the texture, 6 texels wide) plus a solid square at
  /// u 0.25-0.30, v 0.25-0.30, in the current colour, on every model on show.</summary>
  static string Grid(int cells)
  {
    var lines = new List<string>();
    foreach (var b in Game.Bakers())
    {
      var mp = Store.Get(Game.SchemeId, b.AssetGUID ?? "", true);
      if (mp == null)
      {
        continue;
      }
      var c = Brush.Color;
      var li = mp.FindOrAdd(c.r, c.g, c.b);
      var cov = mp.Layers[li].Cov;
      var n = mp.Size;
      var cell = n / cells;
      for (var y = 0; y < n; y++)
      {
        for (var x = 0; x < n; x++)
        {
          var line = x % cell < 6 || y % cell < 6;
          var square = x >= n / 4 && x < n * 3 / 10 && y >= n / 4 && y < n * 3 / 10;
          if (line || square)
          {
            cov[y * n + x] = 255;
          }
        }
      }
      mp.ModelName = b._modelData?.name ?? "";
      mp.MarkDirty();
      lines.Add($"grid on {mp.ModelName}");
    }
    Brush.RequestBake();
    return string.Join("\n", lines);
  }

  /// <summary>A disc straight in UV space (u, v in 0..1, radius in texels), current colour, on every model on show.</summary>
  static string Dot(float u, float v, float radius)
  {
    var lines = new List<string>();
    foreach (var b in Game.Bakers())
    {
      var mp = Store.Get(Game.SchemeId, b.AssetGUID ?? "", true);
      if (mp == null)
      {
        continue;
      }
      var c = Brush.Color;
      var cov = mp.Layers[mp.FindOrAdd(c.r, c.g, c.b)].Cov;
      var n = mp.Size;
      int cx = (int)(u * n), cy = (int)(v * n), r = (int)radius;
      for (var y = cy - r; y <= cy + r; y++)
      {
        for (var x = cx - r; x <= cx + r; x++)
        {
          if ((x - cx) * (x - cx) + (y - cy) * (y - cy) <= r * r)
          {
            cov[((y % n + n) % n) * n + (x % n + n) % n] = 255;
          }
        }
      }
      mp.MarkDirty();
      lines.Add($"dot on {b._modelData?.name}");
    }
    Brush.RequestBake();
    return string.Join("\n", lines);
  }
}
