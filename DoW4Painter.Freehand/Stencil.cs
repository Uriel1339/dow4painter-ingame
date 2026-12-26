using System.Diagnostics;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.Freehand;

/// <summary>
/// The Stencil tool (Andreas, Dec 22: painted shapes such as gold flames on a grey greave; a Lamenters pad with black
/// and white checks, a red heart and a blood drop; harlequin diamonds). Three modes on one panel:
/// - Stamp: one of our own shapes (Shapes) at a size, turn and stretch, previewed at the cursor; a click puts it on the
///   surface under it in the brush's colour and technique. Shift+click: a row from the last stamp. Repeat: copies round
///   the part clicked (teeth round a pad's rim) or along it; for flames also a flame band rising from the part's lower
///   edge all round (a greave from the boot, a pad from its rim).
/// - Fill: a click fills the zone under it with a pattern (checks, diagonal checks, stripes, hazard, harlequin) in the
///   brush's colour and a second colour, its squares in world units on the zone's own surface laid flat (SurfaceLayout:
///   the same from every camera, upright with the part, no seams over a dome), or as before from the camera (flat, box).
/// - Edit: a click selects a stamp or fill (outlined); the panel then changes it (colour from the brush, second colour,
///   size, turn, stretch, shape, count, flames, squares, angle, shift, zone), drag moves a stamp, and it can be brought
///   forward, sent back or deleted. With Stay in part the brush paints inside the selected stamp only.
/// Stamps are laid on the surface of the piece clicked, or flat from the camera across separate pieces (Laid; auto takes
/// flat for titans and other very broken up parts, StampLaidKind).
/// Stamps and fills stay objects (StampRecords): their paint is made from them, so all of this works after placing;
/// each change is one undo step, only in Edit scheme, saved with the paint (Discard Changes and scheme codes carry
/// them). The eraser still stamps and fills straight into the paint (Brush.StampStencil, Brush.FillPattern).
/// Zone: "this part" (the colour zone clicked, the default), "part, all colours", "whole unit"; Stay in part keeps every
/// stamp and fill to the part clicked whatever the zone says (Andreas, Dec 22: stripes spilt onto the chest with Stay in
/// part on).
/// </summary>
internal static class Stencil
{
  internal static bool On { get; private set; }
  internal enum ToolMode { Stamp, Fill, Edit }
  internal static ToolMode Mode;
  internal static bool FillMode => Mode == ToolMode.Fill;
  internal static bool EditMode => Mode == ToolMode.Edit;
  /// <summary>The panel shows Fill's settings: in Fill, or editing a fill.</summary>
  internal static bool ShowsFill => Mode == ToolMode.Fill || (Mode == ToolMode.Edit && StampRecords.Selected is { Kind: "fill" });
  static int _shape;
  /// <summary>The shape's height on screen in pixels (at stretch 1).</summary>
  internal static float Size = 140f;
  /// <summary>Degrees, counter-clockwise on screen: the stamp's turn, and the pattern's angle in Fill.</summary>
  internal static float Rotation;
  internal static float StretchX = 1f, StretchY = 1f;
  static readonly Dictionary<string, int> Counts = new();
  internal static TextTool.TextZone Zone = TextTool.TextZone.Colour;

  // Flames.
  internal static float FlameVariation = 0.5f, FlameCurl = 0.6f;
  internal static int FlameSeed = 1;
  /// <summary>A flame band's height, a share of the part's.</summary>
  internal static float FlameHeight = 0.6f;
  /// <summary>The flames' inner colour (their core); null: none.</summary>
  internal static Color32? Inner;
  internal static string InnerName = "";
  internal static bool InnerMetal;

  // Fill with pattern.
  /// <summary>A square's side (stripe width, diamond width) in world units (metres).</summary>
  internal static float Cell = 0.03f;
  /// <summary>The pattern moved along its own axes, in cells.</summary>
  internal static float OffsetX, OffsetY;
  /// <summary>The pattern's second colour (the squares between the brush colour's); null: none, the paint under shows.</summary>
  internal static Color32? Second = new Color32(237, 237, 230, 255);
  internal static string SecondName = "White";
  internal static bool SecondMetal;
  /// <summary>How a pattern is laid. Surface: on the zone's own surface laid flat (the same from every view). Flat: from
  /// the camera (surfaces seen edge-on stretch it). Box: from the camera, its sides and above (seams where they meet).</summary>
  internal enum LaidKind { Surface, Flat, Box }
  internal static LaidKind Laid;
  /// <summary>How a stamp is laid. Surface: on the one connected piece clicked, unfolded. Flat: from the camera onto
  /// everything of the zone that shows under it, across separate pieces. Auto: flat where the zone is very broken up or
  /// huge (titans, the Gargant), else on the surface. Repeat, rows and flame bands are always on the surface.</summary>
  internal enum StampLaidKind { Auto, Surface, Flat }
  internal static StampLaidKind StampLaid;
  // What auto took last, and for which model.
  static (int Model, bool Flat)? _autoTook;

  /// <summary>Repeat: a click runs the shape round the part clicked or along it instead of stamping it once; Band: flames
  /// rising from the part's lower edge all round.</summary>
  internal enum RepeatKind { Off, Around, Along, Band }
  internal static RepeatKind Repeat;
  /// <summary>Repeat's copies (1 to 60).</summary>
  internal static int Copies = 8;
  /// <summary>A flame band's tongues all round (2 to 60).</summary>
  internal static int Tongues = 10;
  /// <summary>What the panel's copies setting shows: a flame band's tongues, else Repeat's copies.</summary>
  internal static int RepeatCount => Repeat == RepeatKind.Band ? Tongues : Copies;
  /// <summary>Repeat's gap between copies as a share of the shape's width (-0.5 to 3); null: spread evenly (all round,
  /// or over the part's length).</summary>
  internal static float? Spacing;

  internal static string LastResult = "";
  internal static double LastMs;
  /// <summary>Dev bridge: the preview shows here instead of at the mouse (screenshots without moving the real mouse).</summary>
  internal static Vector2? DevCursor;

  internal static StencilShape Shape => Shapes.All[Math.Clamp(_shape, 0, Shapes.All.Count - 1)];

  internal static int Count
  {
    get
    {
      var s = Shape;
      return s.DefaultCount <= 0 ? 0 : Counts.TryGetValue(s.Id, out var n) ? n : s.DefaultCount;
    }
  }

  internal static FlameLook Look => new(Math.Max(1, Count), FlameVariation, FlameCurl, FlameSeed);

  /// <summary>On: the brush comes on with it and the Text tool goes off. Off keeps the selected stamp (the brush paints
  /// inside it with Stay in part).</summary>
  internal static void SetOn(bool on)
  {
    if (on == On)
    {
      return;
    }
    On = on;
    if (on)
    {
      TextTool.SetOn(false);
      Brush.SetOn(true);
      Brush.Filling = false;
      Brush.Picking = false;
    }
    else
    {
      EndDrag();
      StampRecords.DropWaiting();
    }
  }

  // --- Zone ---

  /// <summary>The zone a click keeps to: Stay in part keeps it to the part clicked (its colour zone).</summary>
  internal static TextTool.TextZone EffectiveZone => Brush.StayInPart && !EditMode ? TextTool.TextZone.Colour : Zone;

  static string NameOf(TextTool.TextZone z) => z switch { TextTool.TextZone.Unit => "whole unit", TextTool.TextZone.Part => "part, all colours", _ => "this part" };

  internal static string ZoneName => EffectiveZone != Zone ? "this part (Stay in part)" : NameOf(Zone);

  internal static string ZoneId(TextTool.TextZone z) => z switch { TextTool.TextZone.Unit => "unit", TextTool.TextZone.Part => "part", _ => "colour" };

  static TextTool.TextZone ZoneFrom(string id) => id == "unit" ? TextTool.TextZone.Unit : id == "part" ? TextTool.TextZone.Part : TextTool.TextZone.Colour;

  internal static string SetZone(TextTool.TextZone z)
  {
    Zone = z;
    return Edited("stencil zone: " + ZoneName);
  }

  /// <summary>this part, part (all colours), whole unit, round.</summary>
  internal static string StepZone() => SetZone(Zone switch { TextTool.TextZone.Colour => TextTool.TextZone.Part, TextTool.TextZone.Part => TextTool.TextZone.Unit, _ => TextTool.TextZone.Colour });

  // --- Modes and settings ---

  internal static string ModeName => Mode switch { ToolMode.Fill => "Fill zone", ToolMode.Edit => "Edit", _ => "Stamp" };

  internal static string SetMode(bool fill) => SetMode(fill ? ToolMode.Fill : ToolMode.Stamp);

  internal static string SetMode(ToolMode m)
  {
    EndDrag();
    StampRecords.DropWaiting();
    Mode = m;
    if (m != ToolMode.Edit)
    {
      StampRecords.Deselect();
    }
    if (m == ToolMode.Fill && Shape.Pattern == null)
    {
      // Fill lays patterns only: the first one.
      _shape = Shapes.All.FindIndex(s => s.Pattern != null && !s.Hidden);
    }
    if (m != ToolMode.Fill && Repeat == RepeatKind.Band && !Shape.Flame)
    {
      Repeat = RepeatKind.Off;
    }
    return Status();
  }

  /// <summary>Stamp, Fill, Edit, round.</summary>
  internal static string StepMode(int by) => SetMode((ToolMode)((((int)Mode + by) % 3 + 3) % 3));

  internal static string SetShape(string what)
  {
    var s = Shapes.Find(what);
    if (s == null)
    {
      return "no shape " + what;
    }
    if (ShowsFill && s.Pattern == null)
    {
      return $"{s.Name} is a stamp only; Fill lays {string.Join(", ", Shapes.All.Where(x => x.Pattern != null && !x.Hidden).Select(x => x.Name))}";
    }
    _shape = Shapes.All.IndexOf(s);
    if (Repeat == RepeatKind.Band && !s.Flame)
    {
      Repeat = RepeatKind.Off;
    }
    return Edited("shape " + s.Name);
  }

  /// <summary>The next or previous shape (in Fill: pattern), round the end; hidden ones are skipped.</summary>
  internal static string StepShape(int by)
  {
    var n = Shapes.All.Count;
    var i = _shape;
    for (var k = 0; k < n; k++)
    {
      i = ((i + by) % n + n) % n;
      var s = Shapes.All[i];
      if (!s.Hidden && (!ShowsFill || s.Pattern != null))
      {
        break;
      }
    }
    _shape = i;
    if (Repeat == RepeatKind.Band && !Shape.Flame)
    {
      Repeat = RepeatKind.Off;
    }
    return Edited("shape " + Shape.Name);
  }

  internal static void SetSize(float px)
  {
    Size = MathF.Round(Math.Clamp(px, 8f, 900f), 1);
    Edited("");
  }

  internal static void SetRotation(float degrees)
  {
    var r = degrees % 360f;
    Rotation = r > 180f ? r - 360f : r <= -180f ? r + 360f : r;
    Edited("");
  }

  internal static void SetStretch(float x, float y)
  {
    StretchX = MathF.Round(Math.Clamp(x, 0.2f, 5f), 3);
    StretchY = MathF.Round(Math.Clamp(y, 0.2f, 5f), 3);
    Edited("");
  }

  internal static void SetCount(int n)
  {
    var s = Shape;
    if (s.DefaultCount > 0)
    {
      Counts[s.Id] = Math.Clamp(n, s.MinCount, s.MaxCount);
      Edited("");
    }
  }

  internal static string StepRepeat(int by)
  {
    var kinds = Shape.Flame ? 4 : 3;
    var i = Math.Min((int)Repeat, kinds - 1);
    Repeat = (RepeatKind)(((i + by) % kinds + kinds) % kinds);
    return Edited("repeat " + RepeatName + (Repeat != RepeatKind.Off && StampLaid != StampLaidKind.Surface ? " (on the surface: flat isn't available with Repeat)" : ""));
  }

  internal static string RepeatName => Repeat switch { RepeatKind.Around => "around the part", RepeatKind.Along => "along the part", RepeatKind.Band => "flame band", _ => "off" };

  internal static void SetCopies(int n)
  {
    if (Repeat == RepeatKind.Band)
    {
      Tongues = Math.Clamp(n, 2, 60);
    }
    else
    {
      Copies = Math.Clamp(n, 1, 60);
    }
    Edited("");
  }

  /// <summary>The gap between copies (a share of the shape's width), or null: even.</summary>
  internal static void SetSpacing(float? gap)
  {
    Spacing = gap is { } g ? MathF.Round(Math.Clamp(g, -0.5f, 3f), 2) : null;
    Edited("");
  }

  internal static string SpacingText => Spacing is { } g ? $"{g * 100:0}%" : "even";

  /// <summary>Square size in centimetres (0.3 to 50).</summary>
  internal static void SetCell(float cm)
  {
    Cell = MathF.Round(Math.Clamp(cm, 0.3f, 50f), 2) / 100f;
    Edited("");
  }

  internal static void SetOffset(float x, float y)
  {
    static float Wrap(float v) => MathF.Round(((v % 2f) + 2f) % 2f, 3);
    OffsetX = Wrap(x);
    OffsetY = Wrap(y);
    Edited("");
  }

  internal static string SetLaid(LaidKind k)
  {
    Laid = k;
    return Edited("pattern laid " + LaidName);
  }

  internal static string StepLaid() => SetLaid((LaidKind)(((int)Laid + 1) % 3));

  /// <summary>Stamps: auto, surface, flat, round; in Edit the selected stamp from one to the other.</summary>
  internal static string StepStampLaid() => SetStampLaid(EditMode
    ? StampRecords.Selected is { FromCamera: true } ? StampLaidKind.Surface : StampLaidKind.Flat
    : (StampLaidKind)(((int)StampLaid + 1) % 3));

  internal static string SetStampLaid(StampLaidKind k)
  {
    if (!EditMode)
    {
      StampLaid = k;
      _autoTook = null;
      return LastResult = "stamps laid " + k switch
      {
        StampLaidKind.Flat => "flat: from the camera, across separate pieces" + (Repeat != RepeatKind.Off ? " (not with Repeat: that stays on the surface)" : ""),
        StampLaidKind.Surface => "on the surface of the piece clicked",
        _ => "auto: on the surface, flat where a zone is very broken up or huge",
      };
    }
    if (StampRecords.Selected is not { Kind: "stamp" } sel || StampRecords.SelPaint is not { } mp)
    {
      return LastResult = "edit: select a stamp first (fills have their own Laid; a flame band is always on the surface)";
    }
    var flat = k == StampLaidKind.Auto && StampRecords.MeshOf(mp, sel.Mesh) is { } p ? StampRecords.AutoFlat(mp, p, sel.Zone == "part" ? "part" : "colour", sel.ZoneKey).Flat : k == StampLaidKind.Flat;
    if (flat == sel.FromCamera)
    {
      return LastResult = "already laid " + (flat ? "flat" : "on the surface");
    }
    return LastResult = flat ? Flatten(mp, sel) : Unflatten(mp, sel);
  }

  /// <summary>The Laid button's text for stamps.</summary>
  internal static string StampLaidText => EditMode ? StampRecords.Selected is { FromCamera: true } ? "Laid: flat" : "Laid: surface"
    : StampLaid switch
    {
      StampLaidKind.Flat => "Laid: flat",
      StampLaidKind.Surface => "Laid: surface",
      _ => _autoTook is { } a && a.Model == Game.Model?.GetInstanceID() ? $"Laid: auto ({(a.Flat ? "flat" : "surface")})" : "Laid: auto",
    };

  /// <summary>The camera as a record keeps it, with the point its paint is laid through.</summary>
  static bool FromHere(StampRecord r, V3 at)
  {
    if (Game.Cam is not { } cam)
    {
      return false;
    }
    var t = cam.transform;
    r.Plane = new[] { t.right.x, t.right.y, t.right.z, t.up.x, t.up.y, t.up.z, t.forward.x, t.forward.y, t.forward.z };
    r.Eye = new[] { t.position.x, t.position.y, t.position.z };
    r.Origin = new[] { at.X, at.Y, at.Z };
    r.Stood = null;
    r.Held = null;
    r.HeldBy = null;
    return true;
  }

  /// <summary>A record made a flat stamp seen from the camera now, through a point of a mesh; the side seen is painted.</summary>
  static bool FlatHere(StampRecord r, Part p, int tri, V3 at)
  {
    if (!FromHere(r, at))
    {
      return false;
    }
    V3 a = p.V[p.Tri[3 * tri]], n = V3.Cross(p.V[p.Tri[3 * tri + 1]] - a, p.V[p.Tri[3 * tri + 2]] - a);
    r.Side = V3.Dot(n, new V3(r.Eye![0], r.Eye[1], r.Eye[2]) - at) >= 0 ? 1 : -1;
    r.Laid = "flat";
    r.Flip = false;
    return true;
  }

  static V3? PointOf(Part p, StampRecord r)
  {
    if (r.Tri < 0 || r.Tri >= p.Tri.Length / 3)
    {
      return null;
    }
    return p.V[p.Tri[3 * r.Tri]] * (1 - r.B1 - r.B2) + p.V[p.Tri[3 * r.Tri + 1]] * r.B1 + p.V[p.Tri[3 * r.Tri + 2]] * r.B2;
  }

  static (V3 Right, V3 Up)? ViewNow() => Game.Cam?.transform is { } t ? (new V3(t.right.x, t.right.y, t.right.z), new V3(t.up.x, t.up.y, t.up.z)) : null;

  /// <summary>Edit: the selected stamp from the surface to flat, as it is seen from the camera now.</summary>
  static string Flatten(ModelPaint mp, StampRecord sel)
  {
    if (sel.Repeat != "")
    {
      return "copies and rows stay on the surface (Repeat: off for flat)";
    }
    if (StampRecords.MeshOf(mp, sel.Mesh) is not { } p || PointOf(p, sel) is not { } at)
    {
      return "its place isn't on show";
    }
    // Its turn on the surface as a turn on screen (the surface's own up may lie any way there).
    var (zero, flip) = TurnOn(mp, sel, ViewNow(), 0);
    var turn = zero == 0 && !flip ? sel.Rot : flip ? zero - sel.Rot : sel.Rot - zero;
    turn -= MathF.Round(turn / 360f) * 360f;
    return Change(mp, sel.Id, r =>
    {
      if (FlatHere(r, p, r.Tri, at))
      {
        r.Rot = turn;
      }
    });
  }

  /// <summary>Edit: the selected flat stamp onto the surface of the piece at its middle, its up as it was seen.</summary>
  static string Unflatten(ModelPaint mp, StampRecord sel)
  {
    var n = StampRecords.GroupOf(mp, sel).Count;
    if (n > 1 || sel.Tri < 0)
    {
      return $"it lies over {n} models of the unit; for the surface delete it and place it again with Laid: surface";
    }
    var pl = sel.Plane!;
    (V3, V3) view = (new V3(pl[0], pl[1], pl[2]), new V3(pl[3], pl[4], pl[5]));
    var turn = sel.Rot;
    if (StampRecords.Edited(mp, sel.Id, r => r.ToSurface(), out var why) is not { } list)
    {
      return why;
    }
    return OrWhenReady(() =>
    {
      foreach (var (m, r) in list)
      {
        (r.Rot, r.Flip) = TurnOn(m, r, view, turn);
      }
      var said = StampRecords.Change(sel.Id, list);
      if (said != StampRecords.Working)
      {
        Load();
      }
      return said;
    }, NotNow(list), true);
  }

  internal static string LaidName => Laid switch { LaidKind.Flat => "flat (from the camera)", LaidKind.Box => "box (camera, sides, above)", _ => "on the surface" };

  internal static void SetFlame(float? curl = null, float? variation = null, int? seed = null, float? height = null)
  {
    if (curl is { } c)
    {
      FlameCurl = MathF.Round(Math.Clamp(c, 0f, 1f), 2);
    }
    if (variation is { } v)
    {
      FlameVariation = MathF.Round(Math.Clamp(v, 0f, 1f), 2);
    }
    if (seed is { } s)
    {
      FlameSeed = Math.Clamp(s, 1, 999);
    }
    if (height is { } h)
    {
      FlameHeight = MathF.Round(Math.Clamp(h, 0.05f, 1.5f), 2);
    }
    Edited("");
  }

  /// <summary>A colour by name or #hex through the brush's own lookup (the brush colour put back as it was), or the
  /// brush's colour now ("current"); null with the reason when unknown.</summary>
  static (Color32 C, string Name, bool Metal)? Lookup(string what, out string why)
  {
    why = "";
    if (what == "current")
    {
      return (Brush.Color, Brush.ColorName, Brush.Metal);
    }
    var (c, name, metal) = (Brush.Color, Brush.ColorName, Brush.Metal);
    var recent = Brush.Recent.ToList();
    var said = Brush.PickColor(what);
    var got = (Brush.Color, Brush.ColorName, Brush.Metal);
    Brush.Color = c;
    Brush.ColorName = name;
    Brush.Metal = metal;
    Brush.Recent.Clear();
    Brush.Recent.AddRange(recent);
    if (said.StartsWith("no colour"))
    {
      why = said;
      return null;
    }
    return got;
  }

  /// <summary>The second colour: the brush's now (the panel's 2nd button), a colour by name or #hex, or none.</summary>
  internal static string SetSecond(string what)
  {
    if (what is "none" or "off" or "")
    {
      Second = null;
      return Edited("second colour: none (the paint under shows between)");
    }
    if (Lookup(what, out var why) is not { } got)
    {
      return why;
    }
    (Second, SecondName, SecondMetal) = (got.C, got.Name, got.Metal);
    var s = got.C;
    return Edited($"second colour {SecondName} #{s.r:X2}{s.g:X2}{s.b:X2}{(SecondMetal ? " metal" : "")}");
  }

  internal static string SecondText => Second is { } ? $"{SecondName}" : "none";

  /// <summary>The flames' inner colour: the brush's now, a colour by name or #hex, or none.</summary>
  internal static string SetInner(string what)
  {
    if (what is "none" or "off" or "")
    {
      Inner = null;
      return Edited("inner colour: none");
    }
    if (Lookup(what, out var why) is not { } got)
    {
      return why;
    }
    (Inner, InnerName, InnerMetal) = (got.C, got.Name, got.Metal);
    return Edited($"inner colour {InnerName}");
  }

  internal static string InnerText => Inner is { } ? InnerName : "none";

  // --- A game decal as the shape ---

  /// <summary>The game decal the "Game decal" shape stamps (its picture's name in the Painter's libraries).</summary>
  internal static string DecalPattern = "";

  /// <summary>The decal shown, and its shape's width : height from its picture.</summary>
  static void UseDecal(string pattern)
  {
    DecalPattern = pattern;
    if (Shapes.All.FirstOrDefault(s => s.Decal) is { } ds && pattern != "")
    {
      ds.Aspect = GameDecals.Aspect(pattern);
    }
  }

  /// <summary>The next or previous game decal (flames and fire first).</summary>
  internal static string StepDecal(int by)
  {
    var list = GameDecals.List();
    if (list.Count == 0)
    {
      return LastResult = "no game decals found (open the Painter's decals once)";
    }
    var i = list.FindIndex(x => x.Pattern == DecalPattern);
    i = i < 0 ? 0 : ((i + by) % list.Count + list.Count) % list.Count;
    UseDecal(list[i].Pattern);
    return Edited($"decal {list[i].Name} ({i + 1} of {list.Count})");
  }

  /// <summary>A game decal by (part of) its name.</summary>
  internal static string SetDecal(string text)
  {
    if (GameDecals.Find(text) is not { } pattern)
    {
      return LastResult = "no game decal like " + text;
    }
    UseDecal(pattern);
    if (!Shape.Decal)
    {
      _shape = Shapes.All.FindIndex(s => s.Decal);
    }
    return Edited($"decal {GameDecals.NameOf(pattern)}");
  }

  internal static string DecalText => DecalPattern == "" ? "pick one" : GameDecals.NameOf(DecalPattern);

  /// <summary>A game decal from the decal list (the Stencil panel's Decal button): the Game decal shape with it.</summary>
  internal static string UseDecalFromList(string pattern)
  {
    UseDecal(pattern);
    if (!Shape.Decal)
    {
      _shape = Shapes.All.FindIndex(s => s.Decal);
    }
    var zones = GameDecals.Zones(pattern);
    return Edited($"decal {GameDecals.NameOf(pattern)}{(zones > 1 ? $" ({zones} colour zones: the brush colour, then Colour 2{(zones > 2 ? " and 3" : "")} on the panel)" : "")}");
  }

  // A game decal's second and third colour zones (Andreas, Dec 22: "some stamps/decals in stamp mode need 2nd zone,
  // e.g. celestial guard symbol bookflame"): a colour of their own, or null: the first colour (the brush's), so a decal
  // stamps in one colour until they are set.
  internal static Color32? Colour2, Colour3;
  internal static string Colour2Name = "", Colour3Name = "";
  internal static bool Colour2Metal, Colour3Metal;

  /// <summary>How many colour zones the decal shown has (0: not a decal).</summary>
  internal static int DecalZones => Shape.Decal && DecalPattern != "" ? GameDecals.Zones(DecalPattern) : 0;

  /// <summary>The decal stamps all its zones (part "all"), so its zones can take colours of their own.</summary>
  internal static bool DecalAllZones => Shape.Decal && Count <= 1;

  /// <summary>A decal zone's colour (2 or 3): the brush's now, a colour by name or #hex, or none (the first colour).</summary>
  internal static string SetZoneColour(int zone, string what)
  {
    if (what is "none" or "off" or "" or "same")
    {
      if (zone == 3)
      {
        Colour3 = null;
      }
      else
      {
        Colour2 = null;
      }
      return Edited($"decal colour {zone}: as colour 1 (the brush's)");
    }
    if (Lookup(what, out var why) is not { } got)
    {
      return LastResult = why;
    }
    if (zone == 3)
    {
      (Colour3, Colour3Name, Colour3Metal) = (got.C, got.Name, got.Metal);
    }
    else
    {
      (Colour2, Colour2Name, Colour2Metal) = (got.C, got.Name, got.Metal);
    }
    var c = got.C;
    return Edited($"decal colour {zone}: {got.Name} #{c.r:X2}{c.g:X2}{c.b:X2}{(got.Metal ? " metal" : "")}");
  }

  internal static string ZoneColourText(int zone) => (zone == 3 ? Colour3 : Colour2) is { } ? (zone == 3 ? Colour3Name : Colour2Name) : "as colour 1";

  /// <summary>A decal record's zone colours from the panel (only while it stamps all its zones and has them).</summary>
  static void ZonesTo(StampRecord r)
  {
    var zones = GameDecals.Zones(r.Decal);
    var all = r.Count <= 1;
    SecondTo(r, all && zones >= 2 ? Colour2 : null, Colour2Name, Colour2Metal);
    r.ColourC = all && zones >= 3 && Colour3 is { } c ? $"#{c.r:X2}{c.g:X2}{c.b:X2}" : null;
    r.NameC = r.ColourC != null ? Colour3Name : "";
    r.MetalC = r.ColourC != null && Colour3Metal;
  }

  // --- The shape as coverage ---

  static string _laidOut = "";
  static TextBitmap? _bitmap;

  /// <summary>The shape at its size and stretch (unturned), made again when they change.</summary>
  internal static TextBitmap Bitmap()
  {
    var s = Shape;
    var h = Math.Max(4, (int)MathF.Round(Size * StretchY));
    var w = Math.Max(4, (int)MathF.Round(Size * (s.Flame ? Shapes.FlameAspect(Count) : s.Aspect) * StretchX));
    // Fonts.Place turns at most this many pixels a side.
    var k = MathF.Min(1f, (Fonts.MaxSide - 8) / (float)Math.Max(w, h) / 1.42f);
    w = Math.Max(4, (int)(w * k));
    h = Math.Max(4, (int)(h * k));
    if (s.Decal && DecalPattern == "" && GameDecals.List() is { Count: > 0 } decals)
    {
      UseDecal(decals[0].Pattern);
    }
    var key = s.Flame ? $"{s.Id}|{Look}|{w}|{h}" : s.Decal ? $"{s.Id}|{DecalPattern}|{GameDecals.SourceMode}|{Count}|{w}|{h}" : $"{s.Id}|{Count}|{w}|{h}";
    if (key != _laidOut || _bitmap == null)
    {
      _laidOut = key;
      _bitmap = s.Flame ? Shapes.FlameBox(Look, w, h, false).Outer
        : s.Decal ? GameDecals.Bitmap(DecalPattern, Count, w, h) ?? new TextBitmap { W = w, H = h, Cov = new float[w * h], OriginX = w / 2f, OriginY = h / 2f }
        : Shapes.Rasterize(s.Outline(Count), w, h);
    }
    return _bitmap;
  }

  // --- Clicks ---

  /// <summary>A click with the Stencil tool at a screen point (Unity pixels, origin bottom left): in Edit a pick (and
  /// the start of a drag); else a stamp, a row from the last one (Shift), copies, a flame band, or the pattern.</summary>
  internal static string Click(Vector2 at, bool shift)
  {
    if (Mode == ToolMode.Edit)
    {
      return Pick(at);
    }
    if (Mode == ToolMode.Fill)
    {
      return Fill(at);
    }
    if (shift && !Brush.Eraser && StampRecords.Awaited)
    {
      // The last stamp isn't placed yet, so there is nothing to make a row from.
      return StampRecords.Working;
    }
    if (shift && !Brush.Eraser && StampRecords.LastPlaced is ({ } mp, var id) && mp.Records.Any(r => r.Id == id && r.Kind == "stamp"))
    {
      return RowTo(mp, id, at);
    }
    if (shift && Brush.Eraser && _lastAt is { } from)
    {
      return StampRow(from, at);
    }
    return Repeat != RepeatKind.Off ? StampRepeat(at) : StampAt(at);
  }

  static string Done(string said, Stopwatch watch)
  {
    LastMs = watch.Elapsed.TotalMilliseconds;
    return LastResult = Brush.LastStamp = said == StampRecords.Working ? said : $"{said} ({LastMs:0} ms)";
  }

  // --- Waiting for a big zone's layout ---

  /// <summary>What <paramref name="go"/> says; when it says Working (nothing done, StampRecords) it goes again once the
  /// layout is there, unless <paramref name="notNow"/> says why not by then.</summary>
  static string OrWhenReady(Func<string> go, Func<string?> notNow, bool alone = false)
  {
    var said = go();
    if (said == StampRecords.Working)
    {
      StampRecords.WhenReady(() =>
      {
        var watch = Stopwatch.StartNew();
        Done(notNow() is { } why ? "stencil: not done, " + why : OrWhenReady(go, notNow, alone), watch);
      }, alone);
    }
    return said;
  }

  /// <summary>Why something that waited for its layout isn't done any more: the tool, its mode or zone, the scheme's paint
  /// or the mesh isn't what it was. Null: all as it was.</summary>
  static Func<string?> NotNow(List<(ModelPaint Mp, StampRecord Rec)> list)
  {
    var mode = Mode;
    var zone = EffectiveZone;
    var selected = StampRecords.SelId;
    return () =>
    {
      if (!On || Brush.Eraser || Mode != mode || EffectiveZone != zone || (mode == ToolMode.Edit && StampRecords.SelId != selected))
      {
        return "the tool, its zone or the selection changed meanwhile";
      }
      foreach (var (mp, rec) in list)
      {
        if (mp.Scheme != Game.SchemeId || mp.Current != null || Store.Get(mp.Scheme, mp.Model, false) != mp || StampRecords.MeshOf(mp, rec.Mesh)?.Name != rec.Mesh)
        {
          return "the scheme's paint or the unit changed meanwhile";
        }
      }
      return null;
    };
  }

  /// <summary>A record changed now, or once its layout is there; in Edit its settings are back in the panel after it.</summary>
  static string Change(ModelPaint mp, int id, Action<StampRecord> edit)
  {
    void Shown()
    {
      if (Mode == ToolMode.Edit)
      {
        Load();
      }
    }
    if (StampRecords.Edited(mp, id, edit, out var why) is not { } list)
    {
      Shown();
      return why;
    }
    return OrWhenReady(() =>
    {
      var said = StampRecords.Change(id, list);
      if (said != StampRecords.Working)
      {
        Shown();
      }
      return said;
    }, NotNow(list), true);
  }

  /// <summary>The surface under a screen point (on the Armoury piece picked to paint alone while there is one) and a
  /// screen pixel's size there in world units.</summary>
  static Hit? HitFor(Vector2 at, out float wpp, out string why)
  {
    wpp = 0;
    why = "";
    if (Game.SchemeId == "" || Mesh3D.Build() == 0 || Game.Cam == null)
    {
      why = "no model";
      return null;
    }
    var picked = Brush.PickedPiece();
    Mesh3D.Only = picked != null ? p => p.Piece == picked : null;
    var h = Brush.HitAt(at, out var radius);
    Mesh3D.Only = null;
    if (h == null)
    {
      why = picked != null ? $"only the Armoury piece {picked} takes paint; click it" : $"nothing under the cursor at {at.x:0},{at.y:0}";
      return null;
    }
    wpp = radius / MathF.Max(1f, Brush.Size);
    return h;
  }

  /// <summary>The brush's colour and technique on a record (placing it, or Edit's "Brush colour").</summary>
  static void FromBrush(StampRecord r)
  {
    var st = Brush.MakeStyle();
    var c = Brush.Color;
    r.ColourA = $"#{c.r:X2}{c.g:X2}{c.b:X2}";
    r.MetalA = Brush.Metal;
    r.NameA = Brush.ColorName;
    r.Preset = Brush.Preset;
    r.Opacity = st.Opacity;
    r.Mask = st.Mask.ToString();
    r.Lo = st.Lo;
    r.Hi = st.Hi;
    r.Floor = st.Floor;
    r.Stipple = st.Stipple;
    r.StyleSeed = st.Seed;
    r.Chips = st.Chips;
    r.LayerKind = st.Kind.ToString().ToLowerInvariant();
    r.Smooth = st.Smooth;
    r.Protect = st.Protect;
  }

  static void SecondTo(StampRecord r, Color32? c, string name, bool metal)
  {
    r.ColourB = c is { } s ? $"#{s.r:X2}{s.g:X2}{s.b:X2}" : null;
    r.NameB = c != null ? name : "";
    r.MetalB = c != null && metal;
  }

  static StampRecord NewRecord(string kind, TextTool.TextZone zone, ushort? key)
  {
    var s = Shape;
    var r = new StampRecord
    {
      Kind = kind,
      Shape = s.Id,
      Count = kind == "band" ? Tongues : Count,
      Variation = FlameVariation,
      Curl = FlameCurl,
      Seed = FlameSeed,
      FlameHeight = FlameHeight,
      Decal = s.Decal ? DecalPattern : "",
      Zone = ZoneId(zone),
      ZoneKey = key ?? -1,
    };
    FromBrush(r);
    if (kind == "fill")
    {
      SecondTo(r, Second, SecondName, SecondMetal);
    }
    else if (s.Flame || s.Core != null)
    {
      SecondTo(r, Inner, InnerName, InnerMetal);
    }
    else if (s.Decal)
    {
      ZonesTo(r);
    }
    return r;
  }

  /// <summary>How the shape is turned on the surface's layout at a hit (its up as on screen, turned by Rotation), and
  /// whether it must be mirrored there (the surface seen from behind); view: the camera's right and up at the click.</summary>
  static (float Rot, bool Flip) TurnOn(ModelPaint mp, StampRecord rec, (V3 Right, V3 Up)? view, float turn)
  {
    if (view is not var (right, up))
    {
      return (turn, false);
    }
    var a = turn * MathF.PI / 180f;
    var shapeUp = up * MathF.Cos(a) - right * MathF.Sin(a);
    var shapeRight = right * MathF.Cos(a) + up * MathF.Sin(a);
    if (StampRecords.LayoutAngleOf(mp, rec, shapeUp) is not { } fu)
    {
      return (turn, false);
    }
    var flip = false;
    if (StampRecords.LayoutAngleOf(mp, rec, shapeRight) is { } fr)
    {
      var d = fr - fu;
      d -= MathF.Round(d / (2 * MathF.PI)) * 2 * MathF.PI;
      // Seen as placed, right lies a quarter turn clockwise of up; counter-clockwise means the layout is mirrored here.
      flip = d > 0;
    }
    var rot = (fu - MathF.PI / 2) * 180f / MathF.PI;
    rot -= MathF.Round(rot / 360f) * 360f;
    return (rot, flip);
  }

  /// <summary>A stamp (or with Repeat: copies round or along the part, or a flame band) where the click lands.</summary>
  internal static string StampAt(Vector2 at)
  {
    if (Brush.Eraser)
    {
      return OldStampAt(at);
    }
    var watch = Stopwatch.StartNew();
    if (HitFor(at, out var wpp, out var why) is not { } h)
    {
      return Done("stencil: " + why, watch);
    }
    if (StampRecords.Prepare(h.Part, out why) is not { } mp)
    {
      return Done("stencil: " + why, watch);
    }
    var zone = EffectiveZone;
    // A huge unit (titans, the Gargant) on auto: one colour there is scattered bits of plate, so a stamp kept to it came
    // out in shreds with Stay in part on, as it is by default (Dec 26 in game). The stamp goes over all it covers; Laid
    // set to flat or surface by hand keeps to the zone.
    var huge = StampLaid == StampLaidKind.Auto && Repeat == RepeatKind.Off && zone == TextTool.TextZone.Colour
      && Mesh3D.Current.Sum(x => x.Tri.Length / 3) > FlatPaint.HugeUnit;
    if (huge)
    {
      zone = TextTool.TextZone.Unit;
    }
    ushort? key = null;
    if (zone != TextTool.TextZone.Unit && (key = Brush.KeyAt(h)) == null)
    {
      return Done("stencil: no part there", watch);
    }
    var b = Bitmap();
    var band = Repeat == RepeatKind.Band && Shape.Flame;
    var rec = NewRecord(band ? "band" : "stamp", zone, key);
    (rec.Mesh, rec.Tri, rec.B1, rec.B2) = StampRecords.PlaceOf(h);
    rec.Width = b.W * wpp;
    rec.Height = b.H * wpp;
    rec.Repeat = band ? "" : Repeat switch { RepeatKind.Around => "around", RepeatKind.Along => "along", _ => "" };
    rec.Copies = Copies;
    rec.Spacing = Spacing;
    var auto = "";
    if (rec.Kind == "stamp" && rec.Repeat == "")
    {
      var flat = StampLaid == StampLaidKind.Flat;
      if (huge)
      {
        flat = true;
        _autoTook = (Game.Model?.GetInstanceID() ?? 0, true);
        auto = " (auto: laid flat over all it covers on a unit this big; Laid: flat or surface keeps it to one colour)";
      }
      else if (StampLaid == StampLaidKind.Auto)
      {
        // The whole unit goes by the colour zone clicked.
        var (broken, triangles, pieces) = StampRecords.AutoFlat(mp, h.Part, rec.Zone == "part" ? "part" : "colour", Brush.KeyAt(h) ?? -1);
        flat = broken;
        _autoTook = (Game.Model?.GetInstanceID() ?? 0, flat);
        auto = flat ? $" (auto: this part has {triangles} triangles in {pieces} pieces)" : "";
      }
      if (flat && FlatHere(rec, h.Part, h.Tri, h.Pos))
      {
        rec.Rot = Rotation;
        _lastAt = at;
        StampRecords.Hold(mp, rec);
        var all = new List<(ModelPaint, StampRecord)> { (mp, rec) };
        all.AddRange(StampRecords.Others(mp, rec));
        return Done(StampRecords.Place(all) + auto + (rec.Zone == "colour" ? "; only this colour takes it (Zone: whole unit for all that shows)" : ""), watch);
      }
    }
    // As seen at the click, also when it is placed later (its layout wasn't ready).
    var view = ViewNow();
    var turn = Rotation;
    _lastAt = at;
    return Done(OrWhenReady(() =>
    {
      (rec.Rot, rec.Flip) = TurnOn(mp, rec, view, turn);
      return StampRecords.Place(mp, rec);
    }, NotNow(new() { (mp, rec) })), watch);
  }

  /// <summary>Repeat: the shape round the part clicked or along it, or a flame band (StampAt with the panel's Repeat).</summary>
  internal static string StampRepeat(Vector2 at) => Brush.Eraser ? OldStampRepeat(at) : StampAt(at);

  /// <summary>Shift+click: the last stamp made a row from where it is to here, its shape's extent apart.</summary>
  static string RowTo(ModelPaint mp, int id, Vector2 at)
  {
    var watch = Stopwatch.StartNew();
    if (HitFor(at, out _, out var why) is not { } h)
    {
      return Done("stencil row: " + why, watch);
    }
    var rec = mp.Records.First(r => r.Id == id);
    if (h.Part.Key != mp.Model || h.Part.Name != rec.Mesh)
    {
      return Done("stencil row: the end is on another mesh than the last stamp", watch);
    }
    if (rec.FromCamera)
    {
      return Done("stencil row: the last stamp is laid flat, and rows follow the surface; set Laid: surface and stamp again for a row", watch);
    }
    var (_, tri, b1, b2) = StampRecords.PlaceOf(h);
    _lastAt = at;
    return Done(Change(mp, id, r =>
    {
      r.Repeat = "row";
      r.EndTri = tri;
      r.EndB1 = b1;
      r.EndB2 = b2;
    }), watch);
  }

  /// <summary>Dev bridge: a stamp at one point, then Shift+click at the other.</summary>
  internal static string StampRow(Vector2 from, Vector2 to)
  {
    if (Brush.Eraser)
    {
      return OldStampRow(from, to);
    }
    var first = StampAt(from);
    if (first == StampRecords.Working)
    {
      return first;
    }
    return StampRecords.LastPlaced is ({ } mp, var id) && id != 0 ? RowTo(mp, id, to) : first;
  }

  /// <summary>Fill: the zone clicked (Stay in part: the part clicked) with the pattern, one record per model (the whole
  /// unit: every model of it, one group).</summary>
  internal static string Fill(Vector2 at)
  {
    var watch = Stopwatch.StartNew();
    if (Shape.Pattern is not { } kind)
    {
      return Done($"pattern: {Shape.Name} is a stamp only", watch);
    }
    if (Brush.Eraser)
    {
      return OldFill(at);
    }
    if (HitFor(at, out _, out var why) is not { } h)
    {
      return Done("pattern: " + why, watch);
    }
    var zone = EffectiveZone;
    ushort? key = null;
    if (zone != TextTool.TextZone.Unit && (key = Brush.KeyAt(h)) == null)
    {
      return Done("pattern: no part there", watch);
    }
    var piece = h.Part.Piece;
    var meshes = zone == TextTool.TextZone.Unit
      ? Mesh3D.Current.Where(p => p.Piece == piece && p.Key != "" && p.AnyBaker != null).GroupBy(p => p.Key).Select(g => g.First()).ToList()
      : new List<Part> { h.Part };
    var list = new List<(ModelPaint, StampRecord)>();
    float[]? plane = null, origin = null;
    if (Laid != LaidKind.Surface && Game.Cam is { } cam)
    {
      var t = cam.transform;
      plane = new[] { t.right.x, t.right.y, t.right.z, t.up.x, t.up.y, t.up.z, t.forward.x, t.forward.y, t.forward.z };
      origin = new[] { h.Pos.X, h.Pos.Y, h.Pos.Z };
    }
    var skipped = new List<string>();
    foreach (var p in meshes)
    {
      if (StampRecords.Prepare(p, out why) is not { } mp)
      {
        skipped.Add($"{p.Name}: {why}");
        continue;
      }
      var rec = NewRecord("fill", zone, key);
      rec.Shape = Shape.Id;
      rec.Pattern = kind.ToString();
      rec.Cell = Cell;
      rec.Angle = Rotation;
      rec.OffX = OffsetX;
      rec.OffY = OffsetY;
      rec.Laid = Laid.ToString().ToLowerInvariant();
      rec.Plane = plane;
      rec.Origin = origin;
      rec.Mesh = p.Name;
      if (p == h.Part)
      {
        (_, rec.Tri, rec.B1, rec.B2) = StampRecords.PlaceOf(h);
      }
      StampRecords.Hold(mp, rec);
      list.Add((mp, rec));
    }
    if (list.Count == 0)
    {
      return Done("pattern: " + string.Join("; ", skipped), watch);
    }
    return Done(OrWhenReady(() =>
    {
      var said = StampRecords.Place(list);
      return said + (skipped.Count > 0 && said != StampRecords.Working ? " (" + string.Join("; ", skipped) + ")" : "");
    }, NotNow(list)), watch);
  }

  // --- Edit ---

  // While a stamp is dragged: where the press was, and when it last moved.
  static Vector2 _dragFrom;
  static bool _pressed;
  static float _dragNext;

  internal static bool Dragging => _pressed;

  /// <summary>Edit: the stamp or fill on top where the click lands selected (its settings in the panel); a stamp can be
  /// dragged from there. Nothing there: none selected.</summary>
  internal static string Pick(Vector2 at)
  {
    var watch = Stopwatch.StartNew();
    if (HitFor(at, out _, out var why) is not { } h)
    {
      StampRecords.Deselect();
      return Done("edit: " + why, watch);
    }
    if (StampRecords.PickAt(h) is not { } got)
    {
      StampRecords.Deselect();
      return Done("edit: no stamp or fill there (paint from before stamps were kept as objects can't be selected)", watch);
    }
    StampRecords.Select(got.Mp, got.Rec.Id);
    Load();
    if (got.Rec.Kind == "stamp")
    {
      _pressed = true;
      _dragFrom = at;
      _dragNext = 0;
    }
    return Done($"selected #{got.Rec.Id} {got.Rec.Title} on {got.Mp.ModelName} ({got.Rec.ColourA}{(got.Rec.HasSecond ? " + " + got.Rec.ColourB : "")}{(got.Rec.HasThird ? " + " + got.Rec.ColourC : "")}, zone {got.Rec.Zone}){(got.Rec.Kind == "stamp" ? "; drag to move it" : "")}", watch);
  }

  /// <summary>Edit: the selected stamp follows the cursor (made again at most ten times a second; one undo step when
  /// the button is let go).</summary>
  internal static void DragTo(Vector2 at)
  {
    if (!_pressed || (at - _dragFrom).sqrMagnitude < 16f || Time.unscaledTime < _dragNext)
    {
      return;
    }
    if (StampRecords.Selected is not { } rec || StampRecords.SelPaint is not { } mp)
    {
      _pressed = false;
      return;
    }
    if (!StampRecords.Dragging && StampRecords.BeginDrag(mp, rec.Id) is { Length: > 0 } why)
    {
      LastResult = "move: " + why;
      _pressed = false;
      return;
    }
    _dragNext = Time.unscaledTime + 0.1f;
    Mesh3D.Build();
    // A flat one moves over every mesh it can lie on, seen from the camera now.
    var over = rec.FromCamera;
    var piece = over ? StampRecords.MeshOf(mp, rec.Mesh)?.Piece : null;
    Mesh3D.Only = p => over && rec.Zone == "unit" ? p.Piece == piece && p.Key != "" && p.AnyBaker != null : p.Key == mp.Model && (over || p.Name == rec.Mesh);
    var h = Brush.HitAt(at, out _);
    Mesh3D.Only = null;
    if (h is not { } hit)
    {
      return;
    }
    var (_, tri, b1, b2) = StampRecords.PlaceOf(hit);
    var said = StampRecords.DragTo(r =>
    {
      if (over)
      {
        FlatHere(r, hit.Part, hit.Tri, hit.Pos);
        if (hit.Part.Key != mp.Model || (r.Mesh != hit.Part.Name && StampRecords.GroupOf(mp, rec).Count > 1))
        {
          // Its middle is on another model: this one keeps its own mesh, held by its nearest triangle.
          r.Tri = -1;
          return;
        }
        r.Mesh = hit.Part.Name;
      }
      r.Tri = tri;
      r.B1 = b1;
      r.B2 = b2;
    });
    LastResult = $"moving #{rec.Id}: {said}";
  }

  /// <summary>Dev bridge: a drag step now (no wait between steps).</summary>
  internal static void DragNow(Vector2 at)
  {
    _dragNext = 0;
    DragTo(at);
  }

  internal static string Release()
  {
    _pressed = false;
    return EndDrag();
  }

  static string EndDrag()
  {
    _pressed = false;
    var said = StampRecords.EndDrag(out var late);
    if (said != "")
    {
      LastResult = said;
      Load();
    }
    if (late is { } l)
    {
      // Let go before the layout at the last place was ready: it moves there once it is.
      said = LastResult = Change(l.Mp, l.Id, l.Edit);
    }
    return said;
  }

  // The selected record's size when its settings came into the panel (the panel's size and stretch scale it from there).
  static (float Size, float Sx, float Sy, float W, float H, float Fh)? _base;

  /// <summary>The selected record's settings into the panel's (Edit), so its controls show and change them; again after
  /// undo and redo. A change that still waits for its layout is let go (the panel no longer shows it).</summary>
  internal static void Load()
  {
    StampRecords.DropWaiting();
    _base = null;
    if (Mode != ToolMode.Edit || StampRecords.Selected is not { } r)
    {
      return;
    }
    var shape = r.Kind == "fill"
      ? Shapes.All.FindIndex(s => s.Pattern?.ToString() == r.Pattern)
      : Shapes.All.FindIndex(s => s.Id == r.Shape);
    if (shape >= 0)
    {
      _shape = shape;
    }
    var sh = Shape;
    if (sh.DefaultCount > 0 && r.Kind != "band")
    {
      Counts[sh.Id] = Math.Clamp(r.Count, sh.MinCount, sh.MaxCount);
    }
    if (sh.Decal && r.Decal != "")
    {
      UseDecal(r.Decal);
    }
    Zone = ZoneFrom(r.Zone);
    FlameVariation = r.Variation;
    FlameCurl = r.Curl;
    FlameSeed = r.Seed;
    FlameHeight = r.FlameHeight;
    StretchX = StretchY = 1;
    if (r.Kind == "fill")
    {
      Cell = r.Cell;
      Rotation = r.Angle;
      OffsetX = r.OffX;
      OffsetY = r.OffY;
      Laid = r.Laid == "flat" ? LaidKind.Flat : r.Laid == "box" ? LaidKind.Box : LaidKind.Surface;
      Second = r.ColourB is { } b ? Store.ParseHex(b) : null;
      SecondName = r.NameB;
      SecondMetal = r.MetalB;
    }
    else
    {
      Rotation = r.Rot;
      Repeat = r.Kind == "band" ? RepeatKind.Band : r.Repeat switch { "around" => RepeatKind.Around, "along" => RepeatKind.Along, _ => RepeatKind.Off };
      if (r.Kind == "band")
      {
        Tongues = Math.Clamp(r.Count, 2, 60);
      }
      else
      {
        Copies = r.Copies;
      }
      Spacing = r.Spacing;
      if (sh.Decal)
      {
        Colour2 = r.ColourB is { } b2 ? Store.ParseHex(b2) : null;
        Colour2Name = r.NameB;
        Colour2Metal = r.MetalB;
        Colour3 = r.ColourC is { } b3 ? Store.ParseHex(b3) : null;
        Colour3Name = r.NameC;
        Colour3Metal = r.MetalC;
      }
      else
      {
        Inner = r.ColourB is { } b ? Store.ParseHex(b) : null;
        InnerName = r.NameB;
        InnerMetal = r.MetalB;
      }
    }
    _base = (Size, 1, 1, r.Width, r.Height, r.FlameHeight);
  }

  /// <summary>Edit: the panel's settings onto the selected record (one undo step); elsewhere what was said.</summary>
  static string Edited(string said)
  {
    if (Mode != ToolMode.Edit || StampRecords.Selected is not { } sel || StampRecords.SelPaint is not { } mp || _base is not { } b)
    {
      return said;
    }
    var shape = Shape;
    if (sel.Kind == "stamp" && sel.FromCamera && Repeat != RepeatKind.Off)
    {
      Repeat = RepeatKind.Off;
      return LastResult = "Repeat and flame bands lie on the surface; this stamp is laid flat (Laid: surface first)";
    }
    // A fill turned from the surface to flat or box: from the camera now, through the point it was clicked at.
    V3? through = null;
    if (sel.Kind == "fill" && Laid != LaidKind.Surface && !sel.FromCamera)
    {
      through = StampRecords.GroupOf(mp, sel).Select(x => StampRecords.MeshOf(x.Mp, x.Rec.Mesh) is { } p ? PointOf(p, x.Rec) : null).FirstOrDefault(x => x != null)
        ?? StampRecords.MeshOf(mp, sel.Mesh)?.Centre;
    }
    return LastResult = Change(mp, sel.Id, r =>
    {
      r.Zone = ZoneId(Zone);
      r.Variation = FlameVariation;
      r.Curl = FlameCurl;
      r.Seed = FlameSeed;
      if (r.Kind == "fill")
      {
        if (shape.Pattern is { } k)
        {
          r.Pattern = k.ToString();
          r.Shape = shape.Id;
        }
        r.Cell = Cell;
        r.Angle = Rotation;
        r.OffX = OffsetX;
        r.OffY = OffsetY;
        if (Laid == LaidKind.Surface)
        {
          r.ToSurface();
        }
        else
        {
          if (through is { } q)
          {
            FromHere(r, q);
          }
          r.Laid = Laid.ToString().ToLowerInvariant();
        }
        SecondTo(r, Second, SecondName, SecondMetal);
        return;
      }
      r.Shape = shape.Id;
      r.Decal = shape.Decal ? DecalPattern : "";
      var k2 = Size / MathF.Max(1f, b.Size);
      r.Width = b.W * k2 * StretchX / b.Sx;
      r.Height = b.H * k2 * StretchY / b.Sy;
      r.Rot = Rotation;
      if (Repeat == RepeatKind.Band && shape.Flame)
      {
        r.Kind = "band";
        r.Count = Tongues;
        r.FlameHeight = FlameHeight;
        r.Repeat = "";
      }
      else
      {
        r.Kind = "stamp";
        r.Count = Count;
        r.Repeat = Repeat switch { RepeatKind.Around => "around", RepeatKind.Along => "along", _ => r.Repeat == "row" ? "row" : "" };
        r.Copies = Copies;
        r.Spacing = Spacing;
      }
      if (shape.Decal)
      {
        ZonesTo(r);
      }
      else
      {
        SecondTo(r, shape.Flame || shape.Core != null ? Inner : null, InnerName, InnerMetal);
        r.ColourC = null;
        r.NameC = "";
        r.MetalC = false;
      }
    });
  }

  /// <summary>Edit: the brush's colour and technique onto the selected record.</summary>
  internal static string BrushOnSelected()
  {
    if (StampRecords.Selected is not { } sel || StampRecords.SelPaint is not { } mp)
    {
      return LastResult = "edit: select a stamp or fill first (Mode: Edit, click it)";
    }
    return LastResult = Change(mp, sel.Id, FromBrush);
  }

  internal static string DeleteSelected()
  {
    if (StampRecords.Selected is not { } sel || StampRecords.SelPaint is not { } mp)
    {
      return LastResult = "edit: nothing selected";
    }
    return LastResult = StampRecords.Delete(mp, sel.Id);
  }

  internal static string ReorderSelected(int by)
  {
    if (StampRecords.Selected is not { } sel || StampRecords.SelPaint is not { } mp)
    {
      return LastResult = "edit: nothing selected";
    }
    return LastResult = StampRecords.Reorder(mp, sel.Id, by);
  }

  internal static string Deselect()
  {
    StampRecords.Deselect();
    _base = null;
    return LastResult = "nothing selected";
  }

  // --- The eraser: straight into the paint, seen from the camera (as before stamps were kept as objects) ---

  // Where the last eraser stamp landed (screen pixels), for Shift+click rows.
  static Vector2? _lastAt;

  static string OldStampRepeat(Vector2 at)
  {
    var watch = Stopwatch.StartNew();
    var b = Bitmap();
    var what = $"{Shape.Name} x{Copies} {(Repeat == RepeatKind.Along ? "along" : "around")}";
    var said = Repeat == RepeatKind.Along
      ? Brush.StampAlong(at, b, Rotation, Copies, Spacing, EffectiveZone, what)
      : Brush.StampAround(at, b, Rotation, Copies, Spacing, EffectiveZone, what);
    _lastAt = at;
    return Done(said, watch);
  }

  static string OldStampAt(Vector2 at)
  {
    var watch = Stopwatch.StartNew();
    var b = Bitmap();
    var said = Brush.StampStencil(new List<ScreenMask> { Fonts.Place(b, at.x, at.y, Rotation) }, EffectiveZone, Shape.Name);
    _lastAt = at;
    return Done(said, watch);
  }

  static string OldStampRow(Vector2 from, Vector2 to)
  {
    var watch = Stopwatch.StartNew();
    var b = Bitmap();
    var d = to - from;
    var len = d.magnitude;
    // The shape's extent along the line, turned as it is stamped.
    var a = Rotation * MathF.PI / 180f;
    var dir = len > 0.5f ? d / len : Vector2.right;
    var along = MathF.Abs(dir.x * MathF.Cos(a) + dir.y * MathF.Sin(a)) * b.W + MathF.Abs(-dir.x * MathF.Sin(a) + dir.y * MathF.Cos(a)) * b.H;
    var n = Math.Clamp((int)MathF.Round(len / MathF.Max(4f, along * 0.98f)), 1, 40);
    var masks = new List<ScreenMask>();
    for (var i = 0; i <= n; i++)
    {
      var p = Vector2.Lerp(from, to, i / (float)n);
      masks.Add(Fonts.Place(b, p.x, p.y, Rotation));
    }
    var said = Brush.StampStencil(masks, EffectiveZone, $"{Shape.Name} x{masks.Count}");
    _lastAt = to;
    return Done(said, watch);
  }

  static string OldFill(Vector2 at)
  {
    var watch = Stopwatch.StartNew();
    var said = Brush.FillPattern(at, Shape.Pattern!.Value, Cell, Rotation, OffsetX, OffsetY, Second, SecondName, SecondMetal, EffectiveZone, Laid == LaidKind.Box);
    return Done(said, watch);
  }

  // --- Preview ---

  static Texture2D? _preview;
  static string _previewOf = "";

  /// <summary>Stamp: the shape in the brush's colour with a rim in a contrasting shade, for the preview at the cursor.</summary>
  internal static Texture2D? ShapePreview(out TextBitmap b)
  {
    b = Bitmap();
    if ((long)b.W * b.H > 4_000_000)
    {
      return null;
    }
    var c = Brush.Eraser ? new Color32(235, 235, 235, 255) : Brush.Color;
    // A decal's second and third zones in their own colours (all its zones stamped, colours set, not the eraser).
    var zones = !Brush.Eraser && DecalAllZones ? DecalZones : 0;
    var c2 = zones >= 2 ? Colour2 : null;
    var c3 = zones >= 3 ? Colour3 : null;
    var key = $"shape|{_laidOut}|{c.r},{c.g},{c.b}|{c2}|{c3}";
    if (key == _previewOf && Alive(_preview))
    {
      return _preview;
    }
    _previewOf = key;
    var z2 = c2 != null ? GameDecals.Bitmap(DecalPattern, 3, b.W, b.H) : null;
    var z3 = c3 != null ? GameDecals.Bitmap(DecalPattern, 4, b.W, b.H) : null;
    var tex = Canvas(b.W, b.H);
    var rim = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f > 110 ? 0f : 210f;
    var px = new Color32[b.W * b.H];
    for (var y = 0; y < b.H; y++)
    {
      for (var x = 0; x < b.W; x++)
      {
        var cov = b.At(x, y);
        float near = 0;
        for (var dy = -1; dy <= 1; dy++)
        {
          for (var dx = -1; dx <= 1; dx++)
          {
            near = MathF.Max(near, b.At(x + dx, y + dy));
          }
        }
        var edge = near * 0.6f * (1 - cov);
        var a = cov + edge;
        var k = a > 0 ? cov / a : 0;
        float cr = c.r, cg = c.g, cb = c.b;
        if (cov > 0.001f && (z2 != null || z3 != null))
        {
          // The zones over the first colour, as their layers go on (StampRecords.Order).
          var k2 = z2 != null ? Math.Clamp(z2.At(x, y) / cov, 0f, 1f) : 0f;
          var k3 = z3 != null ? Math.Clamp(z3.At(x, y) / cov, 0f, 1f) : 0f;
          if (c2 is { } q2)
          {
            cr += (q2.r - cr) * k2;
            cg += (q2.g - cg) * k2;
            cb += (q2.b - cb) * k2;
          }
          if (c3 is { } q3)
          {
            cr += (q3.r - cr) * k3;
            cg += (q3.g - cg) * k3;
            cb += (q3.b - cb) * k3;
          }
        }
        // Texture rows go bottom up.
        px[(b.H - 1 - y) * b.W + x] = new Color32((byte)(cr * k + rim * (1 - k)), (byte)(cg * k + rim * (1 - k)), (byte)(cb * k + rim * (1 - k)), (byte)MathF.Min(255, a * 255 + 0.5f));
      }
    }
    tex.SetPixels32((Il2CppStructArray<Color32>)px);
    tex.Apply(false, false);
    return tex;
  }

  // The pattern's scale at the cursor: screen pixels per world unit there, looked up when the cursor rests.
  static float _pxPerUnit;
  static Vector2 _scaleAt = new(-1, -1);
  static float _scaleNext;
  const int Disc = 160;

  /// <summary>Fill: a disc of the pattern in its two colours, at the size its squares will have on the surface under
  /// the cursor (when one is there), turned and shifted as set; its diameter on screen in pixels.</summary>
  internal static Texture2D? PatternPreview(Vector2 at, out float diameter)
  {
    diameter = 0;
    if (Shape.Pattern is not { } kind)
    {
      return null;
    }
    if ((at - _scaleAt).sqrMagnitude > 4f && Time.unscaledTime >= _scaleNext)
    {
      _scaleNext = Time.unscaledTime + 0.12f;
      _scaleAt = at;
      if (Game.Cam != null && Mesh3D.Build() > 0 && Brush.HitAt(at, out var radius) is { } && radius > 0)
      {
        _pxPerUnit = MathF.Max(1f, Brush.Size) / radius;
      }
    }
    if (_pxPerUnit <= 0)
    {
      return null;
    }
    var cellPx = Cell * _pxPerUnit;
    diameter = Math.Clamp(cellPx * 5f, 90f, 420f);
    var a = Brush.Eraser ? new Color32(235, 235, 235, 255) : Brush.Color;
    var b = Second ?? new Color32(0, 0, 0, 0);
    var key = $"pattern|{kind}|{cellPx:0.0}|{diameter:0}|{Rotation}|{OffsetX},{OffsetY}|{a.r},{a.g},{a.b}|{b.r},{b.g},{b.b},{b.a}";
    if (key == _previewOf && Alive(_preview))
    {
      return _preview;
    }
    _previewOf = key;
    var tex = Canvas(Disc, Disc);
    var px = new Color32[Disc * Disc];
    var turn = Rotation * MathF.PI / 180f;
    float c = MathF.Cos(turn), s = MathF.Sin(turn);
    var perTexel = diameter / Disc / cellPx;
    for (var y = 0; y < Disc; y++)
    {
      for (var x = 0; x < Disc; x++)
      {
        var dx = (x + 0.5f) / Disc - 0.5f;
        var dy = (y + 0.5f) / Disc - 0.5f;
        var r = MathF.Sqrt(dx * dx + dy * dy) * 2;
        if (r > 1)
        {
          continue;
        }
        // Screen offset in cells, turned into the pattern's axes.
        var sx = dx * diameter / cellPx;
        var sy = dy * diameter / cellPx;
        var u = sx * c + sy * s + OffsetX;
        var v = -sx * s + sy * c + OffsetY;
        var w = Shapes.Pattern(kind, u, v, perTexel);
        var alpha = MathF.Min(1f, (1 - r) * Disc * 0.5f) * 0.9f;
        var col = new Color32((byte)(a.r * w + b.r * (1 - w)), (byte)(a.g * w + b.g * (1 - w)), (byte)(a.b * w + b.b * (1 - w)), 255);
        var aa = Second == null ? alpha * w : alpha;
        // A thin dark ring at the rim, so the disc reads on any paint.
        if (r > 1 - 3f / Disc)
        {
          col = new Color32(20, 20, 20, 255);
          aa = alpha;
        }
        col.a = (byte)MathF.Min(255, aa * 255 + 0.5f);
        px[y * Disc + x] = col;
      }
    }
    tex.SetPixels32((Il2CppStructArray<Color32>)px);
    tex.Apply(false, false);
    return tex;
  }

  static bool Alive(Object? o) => o != null && !o.WasCollected;

  static Texture2D Canvas(int w, int h)
  {
    if (!Alive(_preview) || _preview!.width != w || _preview.height != h)
    {
      if (Alive(_preview))
      {
        Object.Destroy(_preview);
      }
      _preview = new Texture2D(w, h, TextureFormat.RGBA32, false) { name = "DoW4Freehand_stencil", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
      Keep.Asset(_preview);
    }
    return _preview!;
  }

  // --- Dev bridge ---

  internal static string Status()
  {
    var s = Shape;
    var b = Bitmap();
    var inner = s.Core != null ? $", inner {InnerText}" : "";
    var flames = s.Flame ? $", flames curl {FlameCurl:0.##} vary {FlameVariation:0.##} seed {FlameSeed}, inner {InnerText}{(Repeat == RepeatKind.Band ? $", band {FlameHeight * 100:0}% high, {Tongues} tongues" : "")}" : "";
    var mode = Mode switch
    {
      ToolMode.Fill => $"Fill: {(s.Pattern is { } k ? Shapes.PatternName(k) : "-")}, squares {Cell * 100:0.##} cm, angle {Rotation:0.#} deg, shift {OffsetX:0.##},{OffsetY:0.##}, second {(Second is { } c2 ? $"{SecondName} #{c2.r:X2}{c2.g:X2}{c2.b:X2}{(SecondMetal ? " metal" : "")}" : "none")}, laid {LaidName}",
      ToolMode.Edit => StampRecords.Selected is { } sel ? $"Edit: #{sel.Id} {sel.Title} selected on {StampRecords.SelPaint?.ModelName}" : "Edit: nothing selected",
      _ => $"Stamp: {s.Name}{(Count > 0 ? $" x{Count}" : "")}, size {Size:0.#} px, turn {Rotation:0.#} deg, stretch {StretchX:0.##} x {StretchY:0.##} ({b.W}x{b.H} px), {StampLaidText.ToLowerInvariant()}, repeat {RepeatName}{(Repeat is RepeatKind.Around or RepeatKind.Along ? $" ({Copies} copies, spacing {SpacingText})" : "")}{flames}{inner}",
    };
    return $"stencil {(On ? "on" : "off")} (brush {(Brush.On ? "on" : "off")}{(Brush.Eraser ? ", eraser" : "")}), zone {ZoneName}; {mode}; last: {LastResult}";
  }

  internal static string ShapeList() =>
    string.Join("\n", Shapes.All.Select((s, i) => $"{i}: {s.Id} | {s.Name} | aspect {s.Aspect:0.##}{(s.DefaultCount > 0 ? $" | count {s.DefaultCount} ({s.MinCount}-{s.MaxCount})" : "")}{(s.Pattern is { } k ? " | fills: " + Shapes.PatternName(k) : "")}{(s.Flame ? " | flames" : "")}{(s.Hidden ? " | hidden" : "")}{(s == Shape ? " (in use)" : "")}"));

  /// <summary>Every shape as a PNG in the Freehand folder (stencils.png, 5 per row), for checking their look.</summary>
  internal static string SaveSheet()
  {
    const int cell = 256;
    var cols = 5;
    var rows = (Shapes.All.Count + cols - 1) / cols;
    var sheet = new byte[cols * cell * rows * cell];
    for (var i = 0; i < Shapes.All.Count; i++)
    {
      var s = Shapes.All[i];
      var w = s.Aspect >= 1 ? cell - 16 : (int)((cell - 16) * s.Aspect);
      var h = s.Aspect >= 1 ? (int)((cell - 16) / s.Aspect) : cell - 16;
      var b = s.Flame ? Shapes.FlameBox(new FlameLook(s.DefaultCount, 0.5f, 0.6f, 1), w, h, false).Outer : Shapes.Rasterize(s.Outline(s.DefaultCount), w, h);
      int ox = i % cols * cell + (cell - w) / 2, oy = i / cols * cell + (cell - h) / 2;
      for (var y = 0; y < h; y++)
      {
        for (var x = 0; x < w; x++)
        {
          sheet[(oy + y) * cols * cell + ox + x] = (byte)Math.Clamp(b.Cov[y * w + x] * 255 + 0.5f, 0, 255);
        }
      }
    }
    Directory.CreateDirectory(Plugin.Folder);
    var path = Path.Combine(Plugin.Folder, "stencils.png");
    Png.WriteGray(path, sheet, cols * cell, rows * cell);
    return "saved " + path;
  }
}
