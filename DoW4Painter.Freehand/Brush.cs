using Assets.Code.ArmyPainter;
using Assets.Code.ArmyPainter.Input;
using Assets.Code.UI.com.kingart.dow.ui.DataBindingItems.ArmyPainter;
using Assets.Code.UI.com.kingart.dow.ui.ViewModels;
using HarmonyLib;
using KingArt.Dow.ArmyPainter;
using UnityEngine;
using Object = UnityEngine.Object;
using V3 = System.Numerics.Vector3;

namespace DoW4Painter.Freehand;

/// <summary>
/// The brush: on with the toggle key (F10) or the bar. Left mouse on the model paints. Keys while it is on: 1-8 recent
/// colours, E eraser, [ ] size, - = opacity, Ctrl+Z undo, Alt+click eyedropper, Shift+click a straight line from the
/// last point. While it is on, the model's animation is paused and the Painter's part picking and camera drag ignore
/// the left mouse.
/// </summary>
internal static partial class Brush
{
  internal static bool On { get; private set; }

  // The model stood still when the brush came on (paused by the player).
  static bool _wasStill;
  internal static float Size = 24f;
  internal static float Opacity = 1f;
  internal static float Hardness = 0.6f;
  internal static float Flow = 1f;
  internal static bool Eraser;
  internal static Color32 Color = new(154, 17, 21, 255);
  internal static string ColorName = "Red";
  internal static bool Metal;
  /// <summary>The paint's sheen, 0 matte .. 1 mirror; -1: the paint's own (acrylic satin-ish, metallic shinier).</summary>
  internal static float Sheen = -1;
  /// <summary>The last colours used, newest first (keys 1-8, the bar's swatches).</summary>
  internal static readonly List<(string Name, Color32 Color, bool Metal)> Recent = new();
  /// <summary>Strokes stay inside the Painter's selected parts, else the part where they start.</summary>
  internal static bool StayInPart = true;
  /// <summary>Strokes leave texels with another colour alone (masking fluid).</summary>
  internal static bool Protect;
  /// <summary>The next left click on the model picks its colour instead of painting.</summary>
  internal static bool Picking;
  /// <summary>The next left click fills: the selected parts, else the part under the cursor; with Shift the whole unit.</summary>
  internal static bool Filling;
  /// <summary>Stroke stabiliser (lazy mouse): the brush follows the cursor at this distance in screen pixels (0: off).</summary>
  internal static float Steady;
  internal const float SteadyOn = 30f;
  /// <summary>Symmetry: every dab also lands mirrored across the unit's left-right plane.</summary>
  internal static bool Mirror;
  /// <summary>Where the stabilised brush is while a stroke goes on (screen pixels, origin bottom left).</summary>
  static Vector2 _brushAt;
  internal static Vector2? LazyPoint => Stroking && Steady > 0 ? _brushAt : null;
  internal static string Preset = "Base coat";

  /// <summary>The left button went down on the 3D view with the brush on: the Painter's own mouse use waits.</summary>
  internal static bool Captured { get; private set; }
  internal static bool Stroking { get; private set; }
  static Vector2 _last;
  static Vector2? _lineFrom;
  static readonly List<ModelPaint> Touched = new();
  static StrokeStyle _style = new();
  static bool _partsPending;
  // A Text stamp: the Text panel's zone decides what the first hit keeps to, not Stay in part; a Stencil stamp likewise
  // keeps to the Stencil panel's zone. _maskZone is that zone for both (null for brush strokes).
  static bool _textStroke;
  static bool _stencilStroke;
  static TextTool.TextZone? _maskZone;
  static bool ZoneFirst => _maskZone is { } z ? z != TextTool.TextZone.Unit : StayInPart;
  /// <summary>The decal the current stroke keeps to ("" when none), for the status line.</summary>
  internal static string LastDecal = "";
  static bool _bakePending;
  // The Armoury piece painted since the last bake.
  static string? PieceDabbed;
  static float _nextBake;
  static bool _leftWas;
  static readonly Dictionary<int, bool> KeysWas = new();
  internal static string LastStamp = "";
  internal static string LastLow = "";

  internal static void Init()
  {
    Size = Plugin.Cfg.Size.Value;
    Opacity = Math.Clamp(Plugin.Cfg.Opacity.Value, 0.05f, 1f);
    Hardness = Math.Clamp(Plugin.Cfg.Hardness.Value, 0f, 1f);
    Recent.Clear();
    foreach (var part in Plugin.Cfg.Colors.Value.Split(',', StringSplitOptions.RemoveEmptyEntries))
    {
      var kv = part.Split('=');
      if (kv.Length == 2)
      {
        Recent.Add((kv[0].Trim(), Store.ParseHex(kv[1]), IsMetalName(kv[0])));
      }
    }
    if (Recent.Count > 0)
    {
      (ColorName, Color, Metal) = Recent[0];
    }
  }

  internal static void SetOn(bool on)
  {
    if (on == On)
    {
      return;
    }
    if (Stroking)
    {
      EndStroke();
    }
    On = on;
    Captured = false;
    Picking = false;
    if (!on)
    {
      // The Text and Stencil tools are ways of using the brush: they go off with it.
      TextTool.SetOn(false);
      Stencil.SetOn(false);
    }
    try
    {
      // Paused while painting; turned off, the brush leaves the animation as it found it (Garessta, Dec 10: turning the
      // brush on and off "also switches animation state").
      var animator = Game.Scene?._animation?._wrappedAnimator?._animator;
      if (on)
      {
        _wasStill = animator != null && animator.speed == 0f;
      }
      Game.Scene?.SetAnimationPaused(on || _wasStill);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogInfo("Freehand: animation pause: " + e.Message);
    }
    if (on)
    {
      // The model's part and effect masks now (two read-backs), not at the first dab.
      foreach (var b in Game.Bakers())
      {
        ModelMaps.For(b, Store.Get(Game.SchemeId, b.AssetGUID ?? "", false)?.Size ?? Plugin.PaintSize);
        if (Plugin.Cfg.BattlePaint.Value)
        {
          LodMap.EnsureLod0(b);
        }
      }
    }
    Plugin.Logger.LogInfo("Freehand: brush " + (on ? "on" : "off"));
  }

  // --- Colours ---

  /// <summary>Gold, silver, steel... in a colour's name: painted as metal.</summary>
  internal static bool IsMetalName(string name)
  {
    var n = name.ToLowerInvariant();
    return new[] { "metal", "gold", "silver", "steel", "bronze", "brass", "iron", "alloy", "copper", "chrome", "leadbelcher", "retributor", "runefang", "stormhost", "ironbreaker", "warplock" }.Any(n.Contains);
  }

  /// <summary>The current colour; it also goes to the front of the recent colours.</summary>
  internal static void SetColor(Color32 c, string name, bool? metal = null)
  {
    Color = new Color32(c.r, c.g, c.b, 255);
    ColorName = name;
    Metal = metal ?? IsMetalName(name);
    Eraser = false;
    Picking = false;
    Recent.RemoveAll(x => x.Color.r == c.r && x.Color.g == c.g && x.Color.b == c.b);
    Recent.Insert(0, (name, Color, Metal));
    while (Recent.Count > 8)
    {
      Recent.RemoveAt(Recent.Count - 1);
    }
  }

  static List<(string Id, Color32 Color)>? _gameColors;
  static int _gameColorCount = -1;

  /// <summary>The Painter's colour list as the game shows it (its own colours, plus the Citadel colours the painter
  /// mod adds to it), read at runtime.</summary>
  internal static List<(string Id, Color32 Color)> GameColors()
  {
    var list = Game.Painter?.ArmyPainterSchemeService?._colorLibrary?.Colors;
    if (list == null)
    {
      return _gameColors ?? new List<(string, Color32)>();
    }
    if (_gameColors == null || list.Count != _gameColorCount)
    {
      _gameColors = new List<(string, Color32)>();
      for (var i = 0; i < list.Count; i++)
      {
        var e = list[i];
        if (e != null)
        {
          var c = e.Color;
          _gameColors.Add((e.Identifier ?? "", new Color32((byte)(Mathf.Clamp01(c.r) * 255 + 0.5f), (byte)(Mathf.Clamp01(c.g) * 255 + 0.5f), (byte)(Mathf.Clamp01(c.b) * 255 + 0.5f), 255)));
        }
      }
      _gameColorCount = list.Count;
    }
    return _gameColors;
  }

  /// <summary>A readable name from a colour list identifier ("averland_sunset" -> "Averland Sunset").</summary>
  internal static string Pretty(string id) =>
    string.Join(" ", id.Replace("_custom", "").Replace("_metal", "").Split('_', ' ').Where(w => w != "").Select(w => char.ToUpperInvariant(w[0]) + w[1..]));

  /// <summary>Picks a colour: a recent slot (1-8), #RRGGBB, or a name from the Painter's colour list.</summary>
  internal static string PickColor(string what)
  {
    if (int.TryParse(what, out var n) && n >= 1 && n <= Recent.Count)
    {
      var r = Recent[n - 1];
      SetColor(r.Color, r.Name, r.Metal);
    }
    else if (what.StartsWith('#'))
    {
      SetColor(Store.ParseHex(what), what.ToUpperInvariant());
    }
    else
    {
      var key = what.Replace(" ", "_");
      var hit = GameColors().FirstOrDefault(x => x.Id.Equals(what, StringComparison.OrdinalIgnoreCase) || x.Id.Equals(key, StringComparison.OrdinalIgnoreCase));
      if (hit.Id == null)
      {
        hit = GameColors().FirstOrDefault(x => x.Id.Contains(what, StringComparison.OrdinalIgnoreCase) || x.Id.Contains(key, StringComparison.OrdinalIgnoreCase));
      }
      if (hit.Id == null)
      {
        var rec = Recent.FindIndex(x => x.Name.Equals(what, StringComparison.OrdinalIgnoreCase));
        if (rec < 0)
        {
          return "no colour " + what;
        }
        SetColor(Recent[rec].Color, Recent[rec].Name, Recent[rec].Metal);
      }
      else
      {
        SetColor(hit.Color, Pretty(hit.Id), IsMetalName(hit.Id));
      }
    }
    return $"colour {ColorName} #{Color.r:X2}{Color.g:X2}{Color.b:X2}{(Metal ? " metal" : "")}";
  }

  // --- Techniques ---

  /// <summary>Presets after the Citadel paint system and common techniques (README: sources): opacity, hardness, flow,
  /// which of the model's masks shapes the paint, and stipple.</summary>
  internal static (string Name, float Opacity, float Hardness, float Flow, MaskKind Mask, float Lo, float Hi, float Floor, float Stipple, float MaxSize)[] Presets =
  {
    ("Base coat", 1f, 0.8f, 1f, MaskKind.None, 0, 1, 0, 0, 0),
    ("Layer", 0.8f, 0.6f, 1f, MaskKind.None, 0, 1, 0, 0, 0),
    ("Shade", 0.8f, 0.3f, 1f, MaskKind.Recesses, 0.12f, 0.6f, 0.1f, 0, 0),
    // A transparent stain: full strength in recesses, most of it on flat areas (it thins on raised ones).
    ("Contrast", 1f, 0.5f, 1f, MaskKind.Recesses, 0f, 0.6f, 0.75f, 0, 0),
    // Edge mask values on an Intercessor (2026-12-09): median 32 of 255, 75 % below 76, 10 % above 138; the first
    // thresholds (0.3 and 0.45) painted almost nothing.
    ("Drybrush", 0.9f, 0.3f, 0.5f, MaskKind.Edges, 0.12f, 0.45f, 0f, 0, 0),
    ("Edge highlight", 1f, 0.85f, 1f, MaskKind.Edges, 0.2f, 0.5f, 0f, 0, 12),
    ("Glaze", 0.2f, 0.3f, 1f, MaskKind.None, 0, 1, 0, 0, 0),
    ("Stipple", 1f, 0.9f, 1f, MaskKind.None, 0, 1, 0, 0.3f, 0),
    ("Airbrush", 1f, 0f, 0.08f, MaskKind.None, 0, 1, 0, 0, 0),
    ("Gloss", 1f, 0.6f, 1f, MaskKind.None, 0, 1, 0, 0, 0),
    // Fine lines: hard, at most 3 px. Dot: one hard dab per click (eyes, lenses, rivets, spot highlights).
    ("Detail", 1f, 0.95f, 1f, MaskKind.None, 0, 1, 0, 0, 3),
    ("Dot", 1f, 1f, 1f, MaskKind.None, 0, 1, 0, 0, 0),
    // Varnishes beside Gloss (the bar's Varnish button steps through Gloss, Satin, Matte).
    ("Satin", 1f, 0.6f, 1f, MaskKind.None, 0, 1, 0, 0, 0),
    ("Matte", 1f, 0.6f, 1f, MaskKind.None, 0, 1, 0, 0, 0),
    // Weathering: sponge chips on raised edges (pick a dark brown or a metal), and dust or pigment low on the model.
    ("Chipping", 1f, 0.9f, 1f, MaskKind.Edges, 0.1f, 0.35f, 0f, 0, 0),
    ("Dust", 0.75f, 0.3f, 0.6f, MaskKind.Low, 0.05f, 0.7f, 0f, 0, 0),
  };

  internal static readonly string[] Varnishes = { "Gloss", "Satin", "Matte" };

  /// <summary>The smoothness a varnish leaves.</summary>
  internal static float SmoothOf(string preset) => preset switch { "Satin" => 0.5f, "Matte" => 0.08f, _ => 0.95f };

  static string _varnish = "Gloss";

  /// <summary>The bar's Varnish button: the next varnish when one is on, else the last one used.</summary>
  internal static string NextVarnish()
  {
    if (Varnishes.Contains(Preset))
    {
      _varnish = Varnishes[(Array.IndexOf(Varnishes, Preset) + 1) % Varnishes.Length];
    }
    return UsePreset(_varnish);
  }

  /// <summary>The bar's Sheen button: the paint's own, matte, satin, gloss.</summary>
  internal static readonly (string Name, float Value)[] Sheens = { ("own", -1f), ("matte", 0.08f), ("satin", 0.5f), ("gloss", 0.95f) };

  internal static string SheenName => Sheens.FirstOrDefault(x => MathF.Abs(x.Value - Sheen) < 0.01f).Name ?? $"{Sheen:0.00}";

  internal static string NextSheen()
  {
    var i = Array.FindIndex(Sheens, x => MathF.Abs(x.Value - Sheen) < 0.01f);
    Sheen = Sheens[(i + 1) % Sheens.Length].Value;
    return "sheen " + SheenName;
  }

  /// <summary>The style last clicked in the Advanced painter's lists (InputBlock.StyleClicked): name, colour, metallic,
  /// smoothness.</summary>
  internal static (string Name, Color32 Color, float Metallic, float Smoothness)? PainterStyle;

  /// <summary>The bar's "Use Painter style": the brush paints the last clicked style's colour, metal and sheen.</summary>
  internal static string UsePainterStyle()
  {
    if (PainterStyle is not { } st)
    {
      return "Click a style in the Painter's lists first.";
    }
    SetColor(st.Color, st.Name, st.Metallic >= 0.5f);
    Sheen = Math.Clamp(st.Smoothness, 0f, 1f);
    if (KindOf(Preset) == LayerKind.Gloss)
    {
      UsePreset("Base coat");
    }
    return $"style {st.Name}: #{st.Color.r:X2}{st.Color.g:X2}{st.Color.b:X2}{(Metal ? " metal" : "")} sheen {Sheen:0.00}";
  }

  /// <summary>Shade, Contrast and Glaze are transparent: they multiply what is under them by their colour (primer,
  /// scheme or earlier paint shows through). Gloss is varnish: smoothness only, no colour.</summary>
  internal static LayerKind KindOf(string preset) => preset switch
  {
    "Shade" or "Contrast" or "Glaze" => LayerKind.Tint,
    "Gloss" or "Satin" or "Matte" => LayerKind.Gloss,
    _ => LayerKind.Paint,
  };

  /// <summary>Dev bridge: changes a preset's mask range, floor and flow for this session ("tune NAME LO HI FLOOR FLOW").</summary>
  internal static string Tune(string name, float lo, float hi, float floor, float flow)
  {
    var i = Array.FindIndex(Presets, x => x.Name.Replace(" ", "").Equals(name, StringComparison.OrdinalIgnoreCase));
    if (i < 0)
    {
      return "no preset " + name;
    }
    var p = Presets[i];
    Presets[i] = (p.Name, p.Opacity, p.Hardness, flow, p.Mask, lo, hi, floor, p.Stipple, p.MaxSize);
    return UsePreset(p.Name) + $" mask {lo}-{hi} floor {floor}";
  }

  internal static string UsePreset(string name)
  {
    var p = Presets.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || x.Name.Replace(" ", "").Equals(name, StringComparison.OrdinalIgnoreCase));
    if (p.Name == null)
    {
      return "no preset " + name;
    }
    Preset = p.Name;
    Opacity = p.Opacity;
    Hardness = p.Hardness;
    Flow = p.Flow;
    if (p.MaxSize > 0)
    {
      Size = MathF.Min(Size, p.MaxSize);
    }
    Eraser = false;
    return $"preset {Preset}: opacity {Opacity} hardness {Hardness} flow {Flow} size {Size}";
  }

  internal static StrokeStyle MakeStyle()
  {
    var p = Presets.FirstOrDefault(x => x.Name == Preset);
    return new StrokeStyle
    {
      Opacity = Opacity,
      Flow = Eraser ? 1f : Flow,
      Mask = Eraser || p.Name == null ? MaskKind.None : p.Mask,
      Lo = p.Lo,
      Hi = p.Hi,
      Floor = p.Floor,
      Stipple = Eraser ? 0 : p.Stipple,
      Seed = Environment.TickCount,
      Protect = Protect && !Eraser,
      Kind = Eraser ? LayerKind.Paint : KindOf(Preset),
      Technique = Eraser ? "" : Preset,
      ColourName = ColorName,
      Smooth = Eraser ? -1 : KindOf(Preset) == LayerKind.Gloss ? SmoothOf(Preset) : Sheen,
      // Chips: the noise above this stays bare (about a third of the edges).
      Chips = !Eraser && Preset == "Chipping" ? 0.58f : 0f,
    };
  }

  // --- Strokes ---

  /// <summary>The paint of the model a mesh belongs to, in the scheme on show; the stroke starts there on first touch.</summary>
  /// <summary>Paint made finer by the stroke under way (lettering), for its result line.</summary>
  internal static readonly List<string> Resized = new();

  static ModelPaint? PaintFor(Part p)
  {
    var guid = p.Key;
    if (string.IsNullOrEmpty(guid) || p.AnyBaker is not { } baker)
    {
      return null;
    }
    // Unity's == sees model data destroyed under the stroke (an Armoury piece baked again on the same click; Andreas's
    // log Dec 16: NullReferenceException in get_name here); ?. doesn't. That dab is skipped.
    var md = baker._modelData;
    if (md == null)
    {
      return null;
    }
    var mp = Store.Get(Game.SchemeId, guid, true);
    if (mp == null)
    {
      return null;
    }
    if (mp.ModelName == "")
    {
      mp.ModelName = md.name ?? "";
      mp.VertexCount = baker.Mesh?.vertexCount ?? 0;
    }
    // Lettering on coarse paint: the model's paint is made finer first (TextPaintSize; Andreas, Dec 16: stamped text
    // "super pixely" at 2048, half the game's 4096 texels across).
    var fine = Math.Clamp(Plugin.Cfg.TextPaintSize.Value, 256, 4096);
    if (mp.Current == null && (_style.Technique == "Lettering" || _stencilStroke) && mp.Size < fine)
    {
      var was = mp.Size;
      if (mp.Resize(fine))
      {
        Resized.Add($"{mp.ModelName} {was} -> {fine}");
        Plugin.Logger.LogInfo($"Freehand: paint of {mp.ModelName} ({mp.Scheme}) made finer for {(_stencilStroke ? "a stencil" : "lettering")}: {was} -> {fine} texels per side");
      }
    }
    mp.Maps ??= ModelMaps.For(guid, md, mp.Size);
    if (_style.Mask == MaskKind.Low && mp.Maps is { Low.Length: 0 } lm)
    {
      LastLow = PrimerMap.Low(lm, baker);
    }
    if (mp.Current == null)
    {
      mp.Begin(Eraser ? null : Color, _style, Metal);
      Touched.Add(mp);
    }
    return mp;
  }

  /// <summary>Starts a stroke (copies the posed model once); false when the scheme or model isn't known. A text stamp
  /// (<paramref name="text"/>) is one stroke too: full strength per texel, no stipple, chips or technique masks (they
  /// would eat the letters), recorded as lettering. A stencil stamp (<paramref name="stencil"/>) keeps the technique
  /// (masks, stipple, opacity) at full flow; both keep to their panel's zone instead of Stay in part.</summary>
  internal static bool BeginStroke(bool text = false, bool stencil = false, TextTool.TextZone? zone = null)
  {
    // Only in the scheme edit, which keeps the paint as it found it for Discard Changes (EditGuard).
    if (!EditGuard.MayPaint(out var why))
    {
      LastStamp = why;
      return false;
    }
    if (Game.SchemeId == "" || Mesh3D.Build() == 0)
    {
      LastStamp = Game.SchemeId == "" ? "no scheme on show" : "no model meshes";
      return false;
    }
    Stroking = true;
    Touched.Clear();
    if (!BakeHook.Show)
    {
      BakeHook.Show = true;
      RequestBake();
    }
    _style = MakeStyle();
    if (text)
    {
      _style.Flow = 1;
      _style.Mask = MaskKind.None;
      _style.Stipple = 0;
      _style.Chips = 0;
      if (!Eraser)
      {
        _style.Technique = "Lettering";
      }
    }
    else if (stencil)
    {
      // One stamp is one dab: a build-up technique (airbrush, drybrush) would leave a faint shape.
      _style.Flow = 1;
    }
    _textStroke = text;
    _stencilStroke = stencil && !text;
    _maskZone = text ? TextTool.Zone : stencil ? zone ?? TextTool.TextZone.Part : null;
    _partsPending = ZoneFirst;
    // An Armoury piece picked for painting: the stroke goes on it alone (hit test and dabs), never on the unit under it.
    // Else the first dab decides: a stroke stays on the piece or on the unit it starts on.
    StrokeOn = null;
    Mesh3D.Only = Mesh3D.DabOnly = null;
    _picked = null;
    if (PickedPiece() is { } picked && Mesh3D.Current.Any(p => p.Piece == picked))
    {
      OnPiece(picked);
      _picked = picked;
    }
    // A stamp or fill selected (Stencil's Edit): with Stay in part the brush paints inside it only, on its model, and
    // Protect leaves it open (Andreas, Dec 22: the brush with Stay in part and Protect "pointing at the stencil didn't
    // work").
    if (_maskZone == null && StayInPart && StampRecords.Selected is { } inStamp && StampRecords.SelPaint is { } selMp && StampRecords.AreaOfSelected() is { } area)
    {
      _style.Zone = area;
      _style.ZoneModel = selMp.Model;
      _style.SpareRecord = inStamp.Id;
      _style.Parts = null;
      _partsPending = false;
    }
    else if (_maskZone == null && StayInPart && StrokeOn == null)
    {
      // The Painter's selected parts, else (at the first dab) the part under the cursor. Text keeps to the part under
      // the click (its zone).
      try
      {
        var sel = Game.Scene?.GetSelectedBodyParts();
        if (sel != null && sel.Count > 0)
        {
          _style.Parts = new HashSet<ushort>();
          for (var i = 0; i < sel.Count; i++)
          {
            _style.Parts.Add(ModelMaps.Key(sel[i].x, sel[i].y));
          }
          _partsPending = false;
        }
      }
      catch (Exception e)
      {
        Plugin.Logger.LogInfo("Freehand: selected parts: " + e.Message);
      }
    }
    return true;
  }

  /// <summary>What the stroke paints: null until its first dab, "" the unit, else an Armoury piece's pack id.</summary>
  internal static string? StrokeOn;

  // The piece picked for painting alone that this stroke started on (until its first dab lands), and the pick the
  // player let go of by clicking outside it.
  static string? _picked, _released;

  /// <summary>A line for the status bar, said once (Hud reads and clears it).</summary>
  internal static string Note = "";

  /// <summary>The Armoury piece picked for painting alone, unless the player clicked outside it since: then the unit
  /// paints again until the Armoury's pick changes (Andreas, Dec 16: text "wouldn't paint anymore" on a chainsword while
  /// a belt tabard was still picked; the status line said so at its far end).</summary>
  internal static string? PickedPiece()
  {
    var p = Pieces.Selected();
    if (p == null || (_released != null && p != _released))
    {
      _released = null;
    }
    return p == null || p == _released ? null : p;
  }

  /// <summary>The Armoury's pick switched off (ApiVersion 3) or let go of here; what the status line says.</summary>
  static string LetGoNote(string pack)
  {
    var off = Pieces.Unpick();
    return $"Painting the whole unit again: {Pieces.NameOf(pack)} was set to take paint alone"
      + (off ? " (switched off in the Armoury panel)" : "; set it again in the Armoury panel to paint only it");
  }

  /// <summary>A stroke's first click missed the picked piece: with the unit (or another piece) under the cursor, the
  /// pick is let go of and the click paints what is there; null (the pick stays) when nothing else is there either.</summary>
  static Hit? LetGoOfPick(Vector2 screen, out float radius)
  {
    radius = 0;
    if (_picked == null || StrokeOn != _picked)
    {
      return null;
    }
    var pack = _picked;
    Mesh3D.Only = Mesh3D.DabOnly = null;
    var h = HitAt(screen, out radius);
    if (h == null || h.Value.Part.Piece == pack)
    {
      OnPiece(pack);
      return null;
    }
    StrokeOn = null;
    _picked = null;
    _released = pack;
    _style.Parts = null;
    _partsPending = ZoneFirst;
    Note = LetGoNote(pack);
    Plugin.Logger.LogInfo("Freehand: " + Note);
    return h;
  }

  /// <summary>The stroke on one Armoury piece: hit test and dabs on its mesh alone; "In part" takes the piece's part under
  /// the first dab (the Painter's selected parts are the unit's).</summary>
  static void OnPiece(string pack)
  {
    StrokeOn = pack;
    Mesh3D.Only = Mesh3D.DabOnly = p => p.Piece == pack;
    _style.Parts = null;
    _partsPending = ZoneFirst;
  }

  internal static Hit? HitAt(Vector2 screen, out float radius)
  {
    radius = 0;
    var cam = Game.Cam;
    if (cam == null)
    {
      return null;
    }
    var ray = cam.ScreenPointToRay(new UnityEngine.Vector3(screen.x, screen.y, 0));
    var o = new V3(ray.origin.x, ray.origin.y, ray.origin.z);
    var d = V3.Normalize(new V3(ray.direction.x, ray.direction.y, ray.direction.z));
    var hit = Mesh3D.Raycast(o, d);
    if (hit is { } h)
    {
      // Brush radius: screen pixels at the hit's depth, in world units.
      var f = cam.transform.forward;
      var depth = V3.Dot(h.Pos - o, new V3(f.x, f.y, f.z));
      var perPixel = 2f * depth * MathF.Tan(cam.fieldOfView * MathF.PI / 360f) / Screen.height;
      radius = Math.Max(1f, Size) * perPixel;
    }
    return hit;
  }

  /// <summary>The stroke's parts for the status: body part:colour zone, or a whole body part.</summary>
  static string PartsText()
  {
    var ps = _style.Parts;
    if (ps == null)
    {
      return "any part";
    }
    if (ps.Count == 32 && ps.Select(k => k / 32).Distinct().Count() == 1)
    {
      return $"part {ps.First() / 32} (all its colour zones)";
    }
    return string.Join(",", ps.Select(k => $"{k / 32}:{k % 32}"));
  }

  /// <summary>The part key (body part * 32 + colour zone) under a hit without starting paint there (the Text tool's
  /// preview); null where the model's masks aren't known.</summary>
  internal static ushort? KeyAt(Hit h)
  {
    var p = h.Part;
    if (string.IsNullOrEmpty(p.Key) || p.AnyBaker is not { } baker)
    {
      return null;
    }
    var md = baker._modelData;
    if (md == null)
    {
      return null;
    }
    var maps = Store.Get(Game.SchemeId, p.Key, false)?.Maps ?? ModelMaps.Cached(p.Key) ?? ModelMaps.For(p.Key, md, Plugin.PaintSize);
    return maps == null ? null : PartAt(h, maps);
  }

  /// <summary>The part at a hit (nearest texel with one), for "stay in part" when nothing is selected.</summary>
  static void PartsFromHit(Hit h)
  {
    _partsPending = false;
    var mp = PaintFor(h.Part);
    var maps = mp?.Maps;
    if (maps == null)
    {
      return;
    }
    int size = maps.Size, cx = (int)((h.Uv0.X - MathF.Floor(h.Uv0.X)) * size), cy = (int)((h.Uv0.Y - MathF.Floor(h.Uv0.Y)) * size);
    // On a decal: the stroke keeps to the decal's colour zone there and goes over the decals (Andreas, Dec 10: "lock
    // the underlying part and then be able to paint the decal"). Not for Text: its zone is the part or colour zone
    // under the click, decal or not (a pauldron's chapter icon made the letters keep to the icon's zone).
    if (!Eraser && _maskZone == null && DecalMask.ZoneAt(mp!, Math.Clamp(cy, 0, size - 1) * size + Math.Clamp(cx, 0, size - 1), out var what) is { } zone)
    {
      _style.Zone = zone;
      _style.OnDecal = true;
      _style.Parts = null;
      LastDecal = what;
      // The stroke began (PaintFor) before it knew it is on a decal: it begins again, on a layer for paint on decals.
      if (mp!.Current is { } begun && begun.Target >= 0 && !mp.Layers[begun.Target].OnDecal)
      {
        while (mp.Layers.Count > begun.LayersBefore)
        {
          mp.Layers.RemoveAt(mp.Layers.Count - 1);
        }
        mp.Current = null;
        mp.Begin(Eraser ? null : Color, _style, Metal);
      }
      return;
    }
    LastDecal = "";
    for (var r = 0; r <= 3; r++)
    {
      for (var dy = -r; dy <= r; dy++)
      {
        for (var dx = -r; dx <= r; dx++)
        {
          var x = Math.Clamp(cx + dx, 0, size - 1);
          var y = Math.Clamp(cy + dy, 0, size - 1);
          var part = maps.Part[y * size + x];
          if (part != ushort.MaxValue)
          {
            // Text with the zone "this part": every colour zone of the body part (the pauldron with its trim).
            _style.Parts = _maskZone == TextTool.TextZone.Part
              ? Enumerable.Range(0, 32).Select(m => ModelMaps.Key(part / 32, m)).ToHashSet()
              : new HashSet<ushort> { part };
            return;
          }
        }
      }
    }
  }

  /// <summary>One dab where a click at this screen point (Unity pixels, origin bottom left) lands on the model.</summary>
  internal static string StampAt(Vector2 screen)
  {
    if (!Stroking)
    {
      // Dabs belong to a stroke (BeginStroke): none after it ended or when it couldn't start.
      return LastStamp;
    }
    var watch = System.Diagnostics.Stopwatch.StartNew();
    try
    {
      return StampAtTimed(screen);
    }
    finally
    {
      WorstDabMs = Math.Max(WorstDabMs, watch.Elapsed.TotalMilliseconds);
      FrameLog.Add("dab", watch.Elapsed.TotalMilliseconds);
    }
  }

  // The parts painted since the last part bake: only those bake again (a stroke across three of the Titan's parts
  // baked all three on every step).
  static readonly HashSet<string> DabModels = new();

  static ModelPaint? PaintForDab(Part p)
  {
    var mp = PaintFor(p);
    if (mp != null)
    {
      DabModels.Add(mp.Model);
    }
    return mp;
  }

  // The slowest dab (hit test and stamp) and the slowest hit test alone, since the dev bridge's "time reset".
  internal static double WorstDabMs;
  internal static double WorstHitMs;

  static string StampAtTimed(Vector2 screen)
  {
    var hitWatch = System.Diagnostics.Stopwatch.StartNew();
    var hit = HitAt(screen, out var radius);
    hit ??= LetGoOfPick(screen, out radius);
    WorstHitMs = Math.Max(WorstHitMs, hitWatch.Elapsed.TotalMilliseconds);
    if (hit is not { } h)
    {
      return LastStamp = $"miss at {screen.x:0},{screen.y:0}" + (_picked != null ? $" (only the Armoury piece {_picked} takes paint)" : "");
    }
    _picked = null;
    if (StrokeOn == null)
    {
      if (h.Part.Piece is { } piece)
      {
        OnPiece(piece);
      }
      else
      {
        // On the unit: the pieces still hide what's behind them, but take no paint.
        StrokeOn = "";
        Mesh3D.DabOnly = p => p.Piece == null;
      }
    }
    if (StrokeOn == "" && h.Part.Piece != null)
    {
      return LastStamp = $"on an Armoury piece at {screen.x:0},{screen.y:0} (the stroke started on the unit)";
    }
    if (StrokeOn is { Length: > 0 } && h.Part.AnyBaker == null)
    {
      return LastStamp = "the Armoury piece isn't painted by the Painter yet (no bake of it seen)";
    }
    var mirror = Mirror ? MirrorHit(h, radius) : null;
    if (_partsPending)
    {
      PartsFromHit(h);
      // The mirrored side is another part (left and right knee): it may be painted too.
      if (mirror is { } m0 && _style.Parts != null && PaintFor(m0.Part)?.Maps is { } mm && PartAt(m0, mm) is { } mpart)
      {
        _style.Parts.Add(mpart);
      }
    }
    ModelPaint.Dab++;
    var n = Mesh3D.Stamp(h, radius, Hardness, PaintForDab);
    var mirrored = 0;
    if (mirror is { } m)
    {
      // Same dab number: a texel both dabs reach builds up once.
      mirrored = Mesh3D.Stamp(m, radius, Hardness, PaintForDab);
      n += mirrored;
    }
    foreach (var mp in Touched)
    {
      mp.MarkDirty();
    }
    _bakePending = true;
    var parts = PartsText();
    if (StrokeOn is { Length: > 0 })
    {
      PieceDabbed = StrokeOn;
    }
    return LastStamp = $"hit {h.Part.Name} uv {h.Uv.X:0.0000},{h.Uv.Y:0.0000} radius {radius * 100:0.0} cm, {n} texels{(Mirror ? $" ({mirrored} mirrored{(mirror == null ? ", no mirror point" : "")})" : "")}, {Preset}{(Eraser ? " eraser" : "")}, parts {parts}";
  }

  // --- Text ---

  /// <summary>A text stamp (the Text tool): the letters' coverage on screen onto the surface under them, as one stroke
  /// with the brush's colour, technique, opacity, eraser, "Stay in part" and "Protect" (no mirror: mirrored letters
  /// read backwards). What is under the cursor decides as for a stroke's first dab: the Armoury piece it is on (or the
  /// one picked for painting) alone, else the unit.</summary>
  internal static string StampText(Vector2 at, ScreenMask mask)
  {
    if (Stroking)
    {
      return LastStamp = "text: a stroke is under way";
    }
    Resized.Clear();
    if (!BeginStroke(true))
    {
      return LastStamp = "text: " + LastStamp;
    }
    try
    {
      return LastStamp = StampMasks(at, new List<ScreenMask> { mask }, "text");
    }
    finally
    {
      // One stroke: one undo step, saved like any stroke (the edit's copy covers it for Discard Changes).
      EndStroke();
    }
  }

  /// <summary>Screen coverage stamped onto the surface under it, in the stroke begun (text or stencil): what is under
  /// <paramref name="at"/> decides as for a stroke's first dab (the Armoury piece it is on, or the one picked for
  /// painting, alone; else the unit) and, by the zone, the part. Each mask is one dab; returns the result line.</summary>
  static string StampMasks(Vector2 at, List<ScreenMask> masks, string tool)
  {
    if (StampStart(at, tool, out var fail) is not { } h || Game.Cam is not { } cam)
    {
      return fail;
    }
    var view = View(cam);
    var side = V3.Dot(h.Normal, view.Pos - h.Pos) >= 0 ? 1 : -1;
    var n = 0;
    var info = "";
    var missed = 0;
    for (var m = 0; m < masks.Count; m++)
    {
      var mask = masks[m];
      // How deep the surfaces under the mask's box lie (the cursor's hit and rays across the box), so the grid of a
      // big mesh is asked for that slice of the model only.
      float near = float.MaxValue, far = float.MinValue;
      void Depth(V3 q)
      {
        var z = V3.Dot(q - view.Pos, view.Fwd);
        near = MathF.Min(near, z);
        far = MathF.Max(far, z);
      }
      if (m == 0)
      {
        Depth(h.Pos);
      }
      for (var j = 0; j < 5; j++)
      {
        for (var i = 0; i < 5; i++)
        {
          var (o, d) = view.Ray(mask.X0 + (i + 0.5f) / 5f * mask.W, mask.Y0 + (j + 0.5f) / 5f * mask.H);
          if (Mesh3D.Raycast(o, d) is { } probe)
          {
            Depth(probe.Pos);
          }
        }
      }
      if (near > far)
      {
        // A stamp of a row that lies off the model.
        missed++;
        continue;
      }
      // A surface curving away under the mask can lie deeper than any ray found: the box's size at that depth more.
      var reach = MathF.Max(mask.W, mask.H) * view.PixelAt1 * far;
      ModelPaint.Dab++;
      n += Mesh3D.StampMask(mask, view, near - reach, far + reach, side, PaintForDab, out var said);
      info = masks.Count == 1 ? said : $"{masks.Count} stamps{(missed > 0 ? $", {missed} off the model" : "")}; last: {said}";
    }
    return StampEnd(tool, h, n, info);
  }

  /// <summary>A stamp's first hit, as a stroke's first dab decides (the Armoury piece it is on, or the one picked for
  /// painting, alone; else the unit), and the zone's parts from it; null with the reason when nothing is there.</summary>
  static Hit? StampStart(Vector2 at, string tool, out string fail)
  {
    fail = "";
    var cam = Game.Cam;
    var first = cam == null ? null : HitAt(at, out _);
    first ??= cam == null ? null : LetGoOfPick(at, out _);
    if (cam == null || first is not { } h)
    {
      fail = $"{tool}: nothing under the cursor at {at.x:0},{at.y:0}" + (_picked != null ? $" (only the Armoury piece {_picked} takes paint)" : "");
      return null;
    }
    _picked = null;
    if (StrokeOn == null)
    {
      if (h.Part.Piece is { } piece)
      {
        OnPiece(piece);
      }
      else
      {
        // On the unit: the pieces still hide what's behind them, but take no paint.
        StrokeOn = "";
        Mesh3D.DabOnly = p => p.Piece == null;
      }
    }
    if (StrokeOn is { Length: > 0 } && h.Part.AnyBaker == null)
    {
      fail = $"{tool}: the Armoury piece isn't painted by the Painter yet (no bake of it seen)";
      return null;
    }
    if (_partsPending)
    {
      PartsFromHit(h);
    }
    return h;
  }

  /// <summary>After a stamp's masks: the touched paint marked for saving and baking; the result line.</summary>
  static string StampEnd(string tool, Hit h, int n, string info)
  {
    foreach (var mp in Touched)
    {
      mp.MarkDirty();
    }
    _bakePending = true;
    if (StrokeOn is { Length: > 0 })
    {
      PieceDabbed = StrokeOn;
    }
    var parts = PartsText();
    var finer = Resized.Count > 0 ? $"; paint made finer for {(tool == "text" ? "lettering" : "the stencil")} ({string.Join(", ", Resized)})" : "";
    return n == 0
      ? $"{tool} on {h.Part.Name}: no texel took paint (parts {parts}; {info}){finer}"
      : $"{tool} on {h.Part.Name}: {n} texels, {Preset}{(Eraser ? " eraser" : "")}, parts {parts}; {info}{finer}";
  }

  /// <summary>The camera as plain numbers (Mesh3D.StampMask).</summary>
  static CamView View(Camera cam)
  {
    var m = cam.projectionMatrix * cam.worldToCameraMatrix;
    var view = new CamView();
    var e = view.M;
    e[0] = m.m00;
    e[1] = m.m01;
    e[2] = m.m02;
    e[3] = m.m03;
    e[4] = m.m10;
    e[5] = m.m11;
    e[6] = m.m12;
    e[7] = m.m13;
    e[8] = m.m20;
    e[9] = m.m21;
    e[10] = m.m22;
    e[11] = m.m23;
    e[12] = m.m30;
    e[13] = m.m31;
    e[14] = m.m32;
    e[15] = m.m33;
    var r = cam.pixelRect;
    view.X = r.x;
    view.Y = r.y;
    view.Width = r.width;
    view.Height = r.height;
    var t = cam.transform;
    var p = t.position;
    var f = t.forward;
    view.Pos = new V3(p.x, p.y, p.z);
    view.Fwd = V3.Normalize(new V3(f.x, f.y, f.z));
    view.PixelAt1 = 2f * MathF.Tan(cam.fieldOfView * MathF.PI / 360f) / MathF.Max(1f, r.height);
    view.Ray = (x, y) =>
    {
      var ray = cam.ScreenPointToRay(new UnityEngine.Vector3(x, y, 0));
      return (new V3(ray.origin.x, ray.origin.y, ray.origin.z), V3.Normalize(new V3(ray.direction.x, ray.direction.y, ray.direction.z)));
    };
    return view;
  }

  /// <summary>The surface point mirrored across the unit's left-right plane (the model root's local x), when the
  /// posed model has one within reach; null on the middle plane (the dab covers it already).</summary>
  static Hit? MirrorHit(Hit h, float radius)
  {
    // The rest pose first (symmetric); the posed model below only for meshes the game doesn't let us read.
    var rest = Mesh3D.MirrorInRest(h, radius, out var available);
    if (available)
    {
      return rest;
    }
    var root = Game.Model;
    if (root == null)
    {
      return null;
    }
    // Across the plane through the painted part's centre as it stands now (left and right of the model's root, x = 0,
    // until Dec 10: an idle sway moved the body off it and strokes on one side mirrored only in part, Garessta's report).
    // A gun modelled into the same mesh pulls that centre sideways, so both planes are tried (the root's and the part's)
    // and the one landing closer to a surface wins.
    var right = root.right;
    var n = V3.Normalize(new V3(right.x, right.y, right.z));
    var origin = root.position;
    var byRoot = h.Pos - 2f * V3.Dot(h.Pos - new V3(origin.x, origin.y, origin.z), n) * n;
    var byPart = h.Pos - 2f * V3.Dot(h.Pos - h.Part.Centre, n) * n;
    if (V3.Distance(byRoot, h.Pos) < radius && V3.Distance(byPart, h.Pos) < radius)
    {
      return null;
    }
    // Poses and gear aren't symmetric: the nearest surface within a few centimetres (more on big models), else nothing.
    var reach = MathF.Max(MathF.Max(radius * 3f, 0.08f), V3.Distance(h.Part.Min, h.Part.Max) * 0.02f);
    var a = Mesh3D.Closest(byRoot, reach);
    var b = Mesh3D.Closest(byPart, reach);
    if (a is not { } ha)
    {
      return b;
    }
    if (b is not { } hb)
    {
      return a;
    }
    return V3.DistanceSquared(ha.Pos, byRoot) <= V3.DistanceSquared(hb.Pos, byPart) ? a : b;
  }

  /// <summary>The cursor moved while the left button is down: with the stabiliser the brush follows at its distance.</summary>
  internal static void MoveCursor(Vector2 at)
  {
    if (!Stroking)
    {
      if (Stencil.On && Stencil.Dragging)
      {
        // Edit: the selected stamp follows the cursor.
        Stencil.DragTo(at);
      }
      return;
    }
    if (Steady <= 0)
    {
      DragTo(at);
      return;
    }
    var d = at - _brushAt;
    var len = d.magnitude;
    if (len <= Steady)
    {
      return;
    }
    _brushAt = at - d / len * Steady;
    DragTo(_brushAt);
  }

  /// <summary>Dabs along a line of screen points, a fifth of the radius apart.</summary>
  internal static void StrokeTo(Vector2 to)
  {
    var step = MathF.Max(1f, Size * 0.2f);
    var dist = Vector2.Distance(_last, to);
    var n = (int)MathF.Floor(dist / step);
    for (var i = 1; i <= n; i++)
    {
      StampAt(Vector2.Lerp(_last, to, i * step / dist));
    }
    if (n > 0)
    {
      _last = Vector2.Lerp(_last, to, n * step / dist);
    }
  }

  /// <summary>Left button down at a point: eyedropper (Alt or the Pick button), a straight line from the last point
  /// (Shift), or a new stroke. Returns what happened.</summary>
  internal static string Press(Vector2 at, bool shift, bool alt)
  {
    if (Picking || alt)
    {
      return Eyedrop(at);
    }
    if (Filling)
    {
      return Fill(at, shift);
    }
    if (TextTool.On)
    {
      return TextTool.StampAt(at);
    }
    if (Stencil.On)
    {
      return Stencil.Click(at, shift);
    }
    var begin = System.Diagnostics.Stopwatch.StartNew();
    if (!BeginStroke())
    {
      return LastStamp;
    }
    FrameLog.Add("stroke start", begin.Elapsed.TotalMilliseconds);
    if (shift && _lineFrom is { } from)
    {
      _last = from;
      StampAt(from);
      StrokeTo(at);
      StampAt(at);
      _last = at;
      return "line " + LastStamp;
    }
    _last = at;
    _brushAt = at;
    var r = StampAt(at);
    if (Preset == "Dot")
    {
      // One dab per click.
      Release();
    }
    return r;
  }

  internal static void DragTo(Vector2 at)
  {
    if (Stroking)
    {
      StrokeTo(at);
    }
    else if (Stencil.On && Stencil.Dragging)
    {
      // Edit: the selected stamp follows the cursor.
      Stencil.DragTo(at);
    }
  }

  internal static void Release()
  {
    if (Stroking)
    {
      _lineFrom = _last;
      EndStroke();
    }
    else if (Stencil.Dragging)
    {
      Stencil.Release();
    }
  }

  internal static string Stroke(Vector2 from, Vector2 to)
  {
    Press(from, false, false);
    DragTo(to);
    StampAt(to);
    _last = to;
    Release();
    return LastStamp;
  }

  internal static void EndStroke()
  {
    var watch = System.Diagnostics.Stopwatch.StartNew();
    Stroking = false;
    _textStroke = false;
    _stencilStroke = false;
    _maskZone = null;
    StrokeOn = null;
    Mesh3D.Only = Mesh3D.DabOnly = null;
    var parts = new List<Store.UndoPart>();
    foreach (var mp in Touched)
    {
      if (mp.End() is { } u)
      {
        parts.Add(u);
      }
      if (Plugin.Cfg.AutoSave.Value)
      {
        Store.Save(mp);
      }
    }
    Store.PushUndo(parts);
    var models = Touched.Select(m => m.Model).ToList();
    Touched.Clear();
    DabModels.Clear();
    RequestBake(models);
    FrameLog.Add("stroke end", watch.Elapsed.TotalMilliseconds);
  }

  // --- Paints used ---

  /// <summary>The paints on the unit on show in this scheme, for painting the real model: name (the colour list's,
  /// else the nearest one in it), colour, metal, the techniques used and how much of the unit each covers; the primer.</summary>
  internal static string PaintsUsed()
  {
    var colours = GameColors();
    var lines = new List<string> { $"Paints used: {Game.SchemeTitle} ({Game.SchemeId})" };
    foreach (var b in Game.Bakers())
    {
      var mp = Store.Get(Game.SchemeId, b.AssetGUID ?? "", false);
      if (mp == null || mp.Empty)
      {
        continue;
      }
      var maps = mp.Maps ??= ModelMaps.For(b, mp.Size);
      var surface = maps == null ? mp.Size * mp.Size : maps.Part.Count(p => p != ushort.MaxValue);
      lines.Add($"{Store.BaseName(mp.ModelName)}:");
      if (mp.Primer)
      {
        lines.Add($"  Primer: {mp.PrimerKind}");
      }
      foreach (var l in mp.Layers)
      {
        var n = l.Cov.Count(v => v > 40);
        if (n == 0)
        {
          continue;
        }
        var name = l.Name;
        if (name == "")
        {
          // The nearest colour of the list (RGB distance), marked as near.
          var best = colours.OrderBy(c => Sq(c.Color.r - l.R) + Sq(c.Color.g - l.G) + Sq(c.Color.b - l.B)).FirstOrDefault();
          name = best.Id == null ? l.Hex : (Sq(best.Color.r - l.R) + Sq(best.Color.g - l.G) + Sq(best.Color.b - l.B) == 0 ? Pretty(best.Id) : "near " + Pretty(best.Id));
        }
        var how = l.Kind == LayerKind.Gloss ? (l.Techniques != "" ? l.Techniques : "Gloss") + " varnish" : l.Techniques != "" ? l.Techniques : l.Kind == LayerKind.Tint ? "shade or glaze" : "paint";
        var sheen = l.Kind == LayerKind.Paint && l.Smooth >= 0 ? $", sheen {l.Smooth:0.00}" : "";
        lines.Add($"  {name} ({l.Hex}{(l.Metal ? ", metal" : "")}{sheen}): {how}, {100.0 * n / Math.Max(1, surface):0.##}% of the model");
      }
    }
    return lines.Count == 1 ? "No paint on this unit in this scheme." : string.Join("\n", lines);
  }

  static int Sq(int v) => v * v;

  /// <summary>Saves the list next to the paint (paints-used.txt) and puts it on the clipboard.</summary>
  internal static string SavePaintsUsed()
  {
    var text = PaintsUsed();
    var dir = Path.Combine(Plugin.Folder, "paint", Game.SchemeId);
    Directory.CreateDirectory(dir);
    var path = Path.Combine(dir, "paints-used.txt");
    File.WriteAllText(path, text.Replace("\n", Environment.NewLine));
    var copied = Native.SetClipboard(text.Replace("\n", "\r\n"));
    return $"saved {path}{(copied ? ", copied to the clipboard" : "")}";
  }

  // --- Fill ---

  /// <summary>The part (ModelMaps.Key) at a hit: the nearest texel that has one.</summary>
  static ushort? PartAt(Hit h, ModelMaps maps)
  {
    int size = maps.Size, cx = (int)((h.Uv0.X - MathF.Floor(h.Uv0.X)) * size), cy = (int)((h.Uv0.Y - MathF.Floor(h.Uv0.Y)) * size);
    for (var r = 0; r <= 3; r++)
    {
      for (var dy = -r; dy <= r; dy++)
      {
        for (var dx = -r; dx <= r; dx++)
        {
          var part = maps.Part[Math.Clamp(cy + dy, 0, size - 1) * size + Math.Clamp(cx + dx, 0, size - 1)];
          if (part != ushort.MaxValue)
          {
            return part;
          }
        }
      }
    }
    return null;
  }

  /// <summary>One stroke over whole parts with the current colour, technique, Protect and eraser: the parts selected in
  /// the Painter, else the part under the screen point; wholeUnit: every part of every model on show. One undo step.</summary>
  internal static string Fill(Vector2 at, bool wholeUnit)
  {
    if (!EditGuard.MayPaint(out var why))
    {
      // Fill mode stays on for the click after Edit scheme opens.
      return LastStamp = "fill: " + why;
    }
    Filling = false;
    if (Game.SchemeId == "" || Mesh3D.Build() == 0)
    {
      return LastStamp = "fill: no model";
    }
    var style = MakeStyle();
    HashSet<ushort>? parts = null;
    ArmyPainterModelBakerScope? only = null;
    var what = "the whole unit";
    if (!wholeUnit)
    {
      // An Armoury piece under the click (the piece picked for painting only, while there is one): its part there.
      var picked = PickedPiece();
      Mesh3D.Only = picked != null ? p => p.Piece == picked : null;
      var onPiece = HitAt(at, out _);
      Mesh3D.Only = null;
      if (onPiece == null && picked != null)
      {
        // Outside the picked piece: what is there, and the pick let go of (as a stroke's first click).
        onPiece = HitAt(at, out _);
        if (onPiece == null)
        {
          return LastStamp = $"fill: only the Armoury piece {picked} takes paint; click it";
        }
        _released = picked;
        Note = LetGoNote(picked);
        Plugin.Logger.LogInfo("Freehand: " + Note);
      }
      if (onPiece is { } ph && ph.Part.Piece != null)
      {
        return LastStamp = FillPiece(ph, style);
      }
      var sel = Game.Scene?.GetSelectedBodyParts();
      if (sel != null && sel.Count > 0)
      {
        parts = new HashSet<ushort>();
        for (var i = 0; i < sel.Count; i++)
        {
          parts.Add(ModelMaps.Key(sel[i].x, sel[i].y));
        }
        what = $"{parts.Count} selected part(s)";
      }
      else
      {
        if (HitAt(at, out _) is not { } h || h.Part.Baker == null)
        {
          return LastStamp = "fill: nothing there";
        }
        var maps0 = ModelMaps.For(h.Part.Baker, Store.Get(Game.SchemeId, h.Part.Baker.AssetGUID ?? "", false)?.Size ?? Plugin.PaintSize);
        if (maps0 == null || PartAt(h, maps0) is not { } p)
        {
          return LastStamp = "fill: no part there";
        }
        parts = new HashSet<ushort> { p };
        only = h.Part.Baker;
        what = $"part {p / 32}:{p % 32}";
      }
    }
    style.Parts = parts;
    Touched.Clear();
    ModelPaint.Dab++;
    var texels = 0;
    var models = 0;
    foreach (var b in only != null ? new List<ArmyPainterModelBakerScope> { only } : Game.Bakers())
    {
      var mp = Store.Get(Game.SchemeId, b.AssetGUID ?? "", true);
      if (mp == null)
      {
        continue;
      }
      if (mp.ModelName == "")
      {
        mp.ModelName = b._modelData?.name ?? "";
        mp.VertexCount = b.Mesh?.vertexCount ?? 0;
      }
      var maps = mp.Maps ??= ModelMaps.For(b, mp.Size);
      if (maps == null)
      {
        continue;
      }
      if (style.Mask == MaskKind.Low && maps.Low.Length == 0)
      {
        LastLow = PrimerMap.Low(maps, b);
      }
      mp.Begin(Eraser ? null : Color, style, Metal);
      Touched.Add(mp);
      models++;
      for (var i = 0; i < maps.Part.Length; i++)
      {
        if (maps.Part[i] != ushort.MaxValue)
        {
          mp.Touch(i, 255);
          texels++;
        }
      }
      mp.MarkDirty();
    }
    Stroking = true;
    EndStroke();
    return LastStamp = $"filled {what} on {models} model(s): {texels} texels, {Preset}{(Eraser ? " eraser" : "")}";
  }

  /// <summary>Fill on an Armoury piece: the piece's part under the click, on the piece's own paint.</summary>
  static string FillPiece(Hit h, StrokeStyle style)
  {
    if (h.Part.PieceBaker is not { } baker || h.Part.Key == "" || baker._modelData is not { } md || md == null)
    {
      return "fill: the Armoury piece isn't painted by the Painter yet (no bake of it seen)";
    }
    var mp = Store.Get(Game.SchemeId, h.Part.Key, true);
    if (mp == null)
    {
      return "fill: no paint for the piece";
    }
    if (mp.ModelName == "")
    {
      mp.ModelName = md.name ?? "";
      mp.VertexCount = baker.Mesh?.vertexCount ?? 0;
    }
    var maps = mp.Maps ??= ModelMaps.For(h.Part.Key, md, mp.Size);
    if (maps == null || PartAt(h, maps) is not { } p)
    {
      return "fill: no part of the piece there";
    }
    if (style.Mask == MaskKind.Low && maps.Low.Length == 0)
    {
      LastLow = PrimerMap.Low(maps, baker);
    }
    style.Parts = new HashSet<ushort> { p };
    Touched.Clear();
    ModelPaint.Dab++;
    mp.Begin(Eraser ? null : Color, style, Metal);
    Touched.Add(mp);
    var texels = 0;
    for (var i = 0; i < maps.Part.Length; i++)
    {
      if (maps.Part[i] != ushort.MaxValue)
      {
        mp.Touch(i, 255);
        texels++;
      }
    }
    mp.MarkDirty();
    PieceDabbed = h.Part.Piece;
    Stroking = true;
    EndStroke();
    return $"filled part {p / 32}:{p % 32} of the Armoury piece {h.Part.Piece}: {texels} texels, {Preset}{(Eraser ? " eraser" : "")}";
  }

  // --- Eyedropper ---

  static Texture2D? _albedo;
  static string _albedoKey = "";

  /// <summary>The colour of the model under a screen point, as baked (scheme and paint).</summary>
  internal static string Eyedrop(Vector2 at)
  {
    Picking = false;
    if (Mesh3D.Build() == 0 || HitAt(at, out _) is not { } h || h.Part.Baker?.RenderTexture?._textures is not { } tex || tex.Length == 0 || tex[0] == null)
    {
      return LastStamp = "eyedropper: nothing there";
    }
    // One read-back per bake (a 1024 px copy of the colour map).
    var key = h.Part.Baker.AssetGUID + "|" + BakeHook.PainterBakes;
    if (_albedo == null || _albedo.WasCollected || key != _albedoKey)
    {
      if (_albedo != null && !_albedo.WasCollected)
      {
        Object.Destroy(_albedo);
      }
      const int w = 1024, hh = 512;
      var rt = RenderTexture.GetTemporary(w, hh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
      Graphics.Blit(tex[0], rt);
      var prev = RenderTexture.active;
      RenderTexture.active = rt;
      _albedo = new Texture2D(w, hh, TextureFormat.RGBA32, false, false);
      _albedo.ReadPixels(new Rect(0, 0, w, hh), 0, 0);
      _albedo.Apply(false, false);
      RenderTexture.active = prev;
      RenderTexture.ReleaseTemporary(rt);
      _albedoKey = key;
    }
    var u = h.Uv0.X - MathF.Floor(h.Uv0.X);
    var v = h.Uv0.Y - MathF.Floor(h.Uv0.Y);
    var c = (Color32)_albedo.GetPixel((int)(u * _albedo.width), (int)(v * _albedo.height));
    SetColor(c, $"#{c.r:X2}{c.g:X2}{c.b:X2} (picked)", false);
    return LastStamp = $"eyedropper: #{c.r:X2}{c.g:X2}{c.b:X2} at uv {u:0.000},{v:0.000}";
  }

  // --- Primer ---

  /// <summary>The primers the bar's button steps through (off first). The scheme isn't touched; the primer is saved
  /// with the paint.</summary>
  internal static readonly string[] Primers = { "", "grey", "black", "white", "zenithal", "slapchop" };

  /// <summary>The primer on show (empty: none).</summary>
  internal static string PrimerShown => Game.Bakers().Select(b => Store.Get(Game.SchemeId, b.AssetGUID ?? "", false)).FirstOrDefault(m => m?.Primer == true)?.PrimerKind ?? "";

  /// <summary>The bar's button: the next primer in the list.</summary>
  internal static string NextPrimer()
  {
    var i = Array.IndexOf(Primers, PrimerShown);
    return SetPrimer(Primers[(i + 1) % Primers.Length]);
  }

  /// <summary>A primer by name (grey, black, white, zenithal, slapchop; empty or "off": none) on every model on show.</summary>
  internal static string SetPrimer(string kind)
  {
    kind = kind == "off" ? "" : kind == "on" ? "grey" : kind;
    if (kind != "" && Array.IndexOf(Primers, kind) < 0)
    {
      return "no primer " + kind;
    }
    // The primer is saved with the scheme's paint: changed in the scheme edit only.
    if (!EditGuard.MayPaint(out var why))
    {
      return LastStamp = "primer: " + why;
    }
    var n = 0;
    var info = "";
    foreach (var b in Game.Bakers())
    {
      var mp = Store.Get(Game.SchemeId, b.AssetGUID ?? "", true);
      if (mp == null)
      {
        continue;
      }
      if (mp.ModelName == "")
      {
        mp.ModelName = b._modelData?.name ?? "";
        mp.VertexCount = b.Mesh?.vertexCount ?? 0;
      }
      mp.Primer = kind != "";
      if (kind != "")
      {
        mp.PrimerKind = kind;
      }
      if (kind is "zenithal" or "slapchop")
      {
        info = PrimerMap.Make(mp, b, kind == "slapchop");
      }
      mp.PrimerDirty = true;
      mp.Revision++;
      Store.Save(mp);
      n++;
    }
    RequestBake();
    return $"primer {(kind == "" ? "off" : kind)} on {n} model(s){(info != "" ? "; " + info : "")}";
  }

  internal static string SetPrimer(bool on)
  {
    if (!EditGuard.MayPaint(out var why))
    {
      return LastStamp = "primer: " + why;
    }
    var n = 0;
    foreach (var b in Game.Bakers())
    {
      var mp = Store.Get(Game.SchemeId, b.AssetGUID ?? "", true);
      if (mp == null)
      {
        continue;
      }
      if (mp.ModelName == "")
      {
        mp.ModelName = b._modelData?.name ?? "";
        mp.VertexCount = b.Mesh?.vertexCount ?? 0;
      }
      mp.Primer = on;
      Store.Save(mp);
      n++;
    }
    RequestBake();
    return $"primer {(on ? "on" : "off")} on {n} model(s)";
  }

  internal static bool PrimerOn => PrimerShown != "";

  // --- Every frame ---

  static bool Pressed(int vk)
  {
    var held = Native.KeyHeld(vk);
    KeysWas.TryGetValue(vk, out var was);
    KeysWas[vk] = held;
    return held && !was;
  }

  /// <summary>The keys as they are now, without acting on them (a key typed into the Text tool's box and still held
  /// when it lets go of the keyboard isn't a new press).</summary>
  static void Hush()
  {
    foreach (var vk in KeysWas.Keys.ToList())
    {
      KeysWas[vk] = Native.KeyHeld(vk);
    }
  }

  /// <summary>Over the Painter's menus (the game's own test, as its part picking uses) or the brush bar.</summary>
  static bool OverUi(Vector2 at)
  {
    if (Hud.Over(at))
    {
      return true;
    }
    try
    {
      return Game.Scene?.ArmyPainterInputSystem?._partPickingInputMode?.OverUI(at) ?? false;
    }
    catch (Exception)
    {
      return false;
    }
  }

  internal static void Tick()
  {
    var open = Game.PainterOpen;
    if (!open && On)
    {
      SetOn(false);
    }
    var focused = Native.GameFocused();
    // The Text tool's box has the keyboard (or its keys are still held): typing doesn't work the brush's keys.
    var keysFree = !TextTool.KeysTaken;
    if (!keysFree)
    {
      Hush();
    }
    if (open && focused && keysFree && Pressed(Plugin.Cfg.ToggleVk.Value))
    {
      SetOn(!On);
    }
    var editing = Game.Editing;
    if (Stroking && !editing)
    {
      // The scheme edit closed mid-stroke (Save, Discard Changes, Esc): the stroke ends here as a release ends it, and a
      // held button doesn't start another. A discarded edit then takes it back with the rest (EditGuard).
      BridgeHeld = false;
      Release();
      Captured = false;
    }
    if (BridgeHeld)
    {
      // The dev bridge drives a stroke (press, move, release) without the mouse.
    }
    else if (On && focused)
    {
      if (keysFree)
      {
        Keys();
      }
      var left = Native.KeyHeld(0x01);
      var at = Native.CursorInGame();
      if (left && !_leftWas)
      {
        Captured = !OverUi(at);
        var alt = Native.KeyHeld(0x12);
        if (Captured && !editing && !Picking && !alt)
        {
          // Outside the scheme edit the brush doesn't paint (Andreas, Dec 16: a brush left on could ruin a finished paint
          // job): the click stays the game's (camera), the bar says to open Edit scheme. Pick still works.
          Captured = false;
          LastStamp = EditGuard.NotEditing;
        }
        if (Captured && TextTool.On && TextTool.JustTyped)
        {
          // The click on the model that ends the typing doesn't stamp the text as well (the box's hint: click again).
          LastStamp = TextTool.LastResult = "text: typing done; click again to stamp";
        }
        else if (Captured)
        {
          Press(at, Native.KeyHeld(0x10), alt);
        }
      }
      else if (left && (Stroking || Stencil.Dragging))
      {
        MoveCursor(at);
      }
      else if (!left)
      {
        Release();
        Captured = false;
      }
      _leftWas = left;
    }
    else
    {
      Release();
      Captured = false;
      _leftWas = false;
    }
    // Re-bakes: a few per second while painting, one when the stroke ends.
    if (Stroking)
    {
      WorstStrokeFrame = Math.Max(WorstStrokeFrame, Time.unscaledDeltaTime);
    }
    if (_bakePending && Time.unscaledTime >= _nextBake)
    {
      _bakePending = false;
      _nextBake = Time.unscaledTime + 1f / Math.Max(1f, Plugin.Cfg.RebakesPerSecond.Value);
      // Paint on an Armoury piece: the piece alone bakes again when the Armoury can (ApiVersion 2), else the whole unit
      // (the Armoury bakes its pieces after each Painter bake).
      if (PieceDabbed is { } dabbed)
      {
        PieceDabbed = null;
        if (Pieces.Rebake(dabbed))
        {
          PartRebakes++;
          return;
        }
      }
      // A unit of many parts (God Machines' Titan: 9, Dec 10 "it starts lagging"): while the stroke goes on, only the
      // parts under the brush bake again; the whole unit when it ends.
      if (Stroking && Touched.Count > 0 && Plugin.Cfg.PartBakes.Value && Game.Bakers().Count >= PartBakeFrom
        && Game.RebakeOnly(DabModels.Count > 0 ? DabModels.ToList() : Touched.Select(m => m.Model)) is var n && n > 0)
      {
        DabModels.Clear();
        PartRebakes++;
        PartBakers += n;
        FrameLog.Add($"part bake {n}");
        return;
      }
      // The stroke ended (or an undo): on the Titan, a bake of the whole unit (9 textures of 4096) took 120-400 ms
      // (God Machines 0.1.95, Dec 23); only the models the change touched bake again.
      if (!Stroking && !_bakeAll && _bakeOnly.Count > 0 && EndBakeParts && Plugin.Cfg.PartBakes.Value
        && Game.Bakers().Count >= PartBakeFrom && Game.RebakeOnly(_bakeOnly.ToList()) is var m && m > 0)
      {
        _bakeOnly.Clear();
        PartRebakes++;
        PartBakers += m;
        FrameLog.Add($"end part bake {m}");
        return;
      }
      _bakeOnly.Clear();
      _bakeAll = false;
      FullRebakes++;
      FrameLog.Add("whole bake");
      Game.Rebake();
    }
  }

  static void Keys()
  {
    var ctrl = Native.KeyHeld(0x11);
    for (var i = 0; i < Math.Min(8, Recent.Count); i++)
    {
      if (Pressed(0x31 + i))
      {
        PickColor((i + 1).ToString());
      }
    }
    // X: eraser (E is the free camera's up key, Andreas Dec 13).
    if (Pressed(0x58) && !ctrl)
    {
      Eraser = !Eraser;
    }
    var stencil = Stencil.On && !Stencil.ShowsFill;
    if (Pressed(0xDB))
    {
      if (Stencil.On)
      {
        // The stencil's size, or in Fill the pattern's squares.
        if (stencil)
        {
          Stencil.SetSize(Stencil.Size / 1.15f);
        }
        else
        {
          Stencil.SetCell(Stencil.Cell * 100f / 1.15f);
        }
      }
      else
      {
        Size = MathF.Max(1f, Size / 1.25f);
      }
    }
    // K: the Stencil tool; , and . turn the stencil (or the pattern) 15 degrees (with Shift 5).
    if (Pressed(0x4B) && !ctrl)
    {
      Stencil.SetOn(!Stencil.On);
    }
    if (Pressed(0xBC) && Stencil.On)
    {
      Stencil.SetRotation(Stencil.Rotation + (Native.KeyHeld(0x10) ? 5f : 15f));
    }
    if (Pressed(0xBE) && Stencil.On)
    {
      Stencil.SetRotation(Stencil.Rotation - (Native.KeyHeld(0x10) ? 5f : 15f));
    }
    // L: stabiliser, M: mirror.
    if (Pressed(0x4C) && !ctrl)
    {
      Steady = Steady > 0 ? 0 : SteadyOn;
    }
    if (Pressed(0x4D) && !ctrl)
    {
      Mirror = !Mirror;
    }
    if (Pressed(0xDD))
    {
      if (Stencil.On)
      {
        if (stencil)
        {
          Stencil.SetSize(Stencil.Size * 1.15f);
        }
        else
        {
          Stencil.SetCell(Stencil.Cell * 100f * 1.15f);
        }
      }
      else
      {
        Size = MathF.Min(400f, Size * 1.25f);
      }
    }
    if (Pressed(0xBD))
    {
      Opacity = MathF.Max(0.05f, MathF.Round(Opacity - 0.1f, 2));
    }
    if (Pressed(0xBB))
    {
      Opacity = MathF.Min(1f, MathF.Round(Opacity + 0.1f, 2));
    }
    var shiftHeld = Native.KeyHeld(0x10);
    // Ctrl+Z undo; Ctrl+Y or Ctrl+Shift+Z redo.
    if (Pressed(0x5A) && ctrl)
    {
      if (shiftHeld)
      {
        Redo();
      }
      else
      {
        Undo();
      }
    }
    if (Pressed(0x59) && ctrl)
    {
      Redo();
    }
    if (Pressed(0x46) && !ctrl)
    {
      Filling = !Filling;
      Picking = false;
    }
  }

  internal static string Undo()
  {
    if (Stroking)
    {
      return "painting";
    }
    if (!EditGuard.MayPaint(out var why))
    {
      return LastStamp = "undo: " + why;
    }
    if (StampRecords.Awaited)
    {
      // The last thing done is a stamp, fill or change that waits for its layout: that is what is taken back.
      StampRecords.DropWaiting();
      return Stencil.LastResult;
    }
    if (SharedUndo.Take(false) is { } said)
    {
      return said;
    }
    if (!Store.UndoLast())
    {
      // Older steps can be gone: undo keeps 192 MB of copies, and paint made finer for text or a stencil can't go back.
      return Store.LetGo > 0 ? $"nothing more to undo ({Store.LetGo} older step(s) let go: memory limit)" : "nothing to undo";
    }
    Stencil.Load();
    if (Plugin.Cfg.AutoSave.Value)
    {
      Store.SaveAll();
    }
    RequestBake(Store.LastModels);
    return $"undone ({Store.UndoCount} more)";
  }

  internal static string Redo()
  {
    if (Stroking)
    {
      return "painting";
    }
    if (!EditGuard.MayPaint(out var why))
    {
      return LastStamp = "redo: " + why;
    }
    if (SharedUndo.Take(true) is { } said)
    {
      return said;
    }
    if (!Store.RedoLast())
    {
      return "nothing to redo";
    }
    Stencil.Load();
    if (Plugin.Cfg.AutoSave.Value)
    {
      Store.SaveAll();
    }
    RequestBake(Store.LastModels);
    return $"redone ({Store.RedoCount} more)";
  }

  // For the dev bridge's "time": re-bakes of the whole unit and of painted parts only (and how many parts), and the
  // slowest frame while a stroke was painted.
  internal static int FullRebakes, PartRebakes, PartBakers;
  internal static float WorstStrokeFrame;

  /// <summary>The dev bridge holds a stroke: the real mouse button and window focus don't end it.</summary>
  internal static bool BridgeHeld;

  /// <summary>Units with this many parts (bakers) or more bake only the painted parts during a stroke.</summary>
  internal static int PartBakeFrom = 4;

  /// <summary>The Hide paint button: all freehand paint (and the primer) out of the Painter's picture, or back.
  /// Painting shows it again.</summary>
  internal static string ToggleShown()
  {
    BakeHook.Show = !BakeHook.Show;
    RequestBake();
    return BakeHook.Show ? "Freehand paint shown" : "Freehand paint hidden (the Painter's styles only); painting shows it again";
  }

  /// <summary>The Clear unit button: the freehand paint of every model of the unit on show (and Rem-Forge's helmet)
  /// gone, as one undo step.</summary>
  internal static string ClearUnit()
  {
    if (Stroking)
    {
      return "painting";
    }
    if (!EditGuard.MayPaint(out var why))
    {
      return "Clear unit: " + why;
    }
    var paints = new List<ModelPaint>();
    foreach (var b in Game.Bakers())
    {
      if (Store.Get(Game.SchemeId, b.AssetGUID ?? "", false) is { } mp)
      {
        paints.Add(mp);
      }
    }
    if (Helmet.Live() is { } h && Store.Get(Game.SchemeId, Helmet.Key(h), false) is { } hp)
    {
      paints.Add(hp);
    }
    foreach (var piece in Mesh3D.Current.Where(p => p.Piece != null && p.Key != ""))
    {
      if (Store.Get(Game.SchemeId, piece.Key, false) is { } pp && !paints.Contains(pp))
      {
        paints.Add(pp);
      }
    }
    var n = Store.ClearUndoable(paints);
    if (Plugin.Cfg.AutoSave.Value)
    {
      Store.SaveAll();
    }
    BakeHook.Show = true;
    RequestBake();
    return n == 0 ? "This unit has no freehand paint" : $"Freehand paint cleared from {n} model(s) of this unit (Undo brings it back)";
  }

  internal static void RequestBake()
  {
    _bakeAll = true;
    _bakePending = true;
    _nextBake = 0;
  }

  /// <summary>A bake for a change on these models only (a stroke, stamp or fill that ended, an undo): on a unit of
  /// many parts only they bake again (PartBakes), else the whole unit.</summary>
  internal static void RequestBake(IEnumerable<string> models)
  {
    foreach (var m in models)
    {
      _bakeOnly.Add(m);
    }
    _bakePending = true;
    _nextBake = 0;
  }

  // What the pending bake must cover: the whole unit, or only these models (asset GUIDs).
  static bool _bakeAll;
  static readonly HashSet<string> _bakeOnly = new();

  /// <summary>Dev bridge "endbake whole": the whole unit bakes when a stroke ends, as before 0.8.0 (comparisons).</summary>
  internal static bool EndBakeParts = true;
}

/// <summary>While the brush has the left mouse, the Painter's part picking and camera don't react to it.</summary>
[HarmonyPatch]
internal static class InputBlock
{
  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterPartSelectionInputMode), nameof(ArmyPainterPartSelectionInputMode.LeftMouseButton))]
  static bool PartPick(bool handled, ref bool __result)
  {
    if (!Brush.On)
    {
      return true;
    }
    __result = handled;
    return false;
  }

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterCameraInputMode), nameof(ArmyPainterCameraInputMode.Update))]
  static bool CameraUpdate() => !Brush.Captured;

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.RotateDisplayedPuppet))]
  static bool Rotate() => !Brush.Captured;

  [HarmonyPrefix, HarmonyPatch(typeof(ArmyPainterSceneManager), nameof(ArmyPainterSceneManager.MoveCameraOrbitBy))]
  static bool Orbit() => !Brush.Captured;

  /// <summary>A style clicked in the Advanced painter's lists, for the bar's "Use Painter style".</summary>
  [HarmonyPostfix, HarmonyPatch(typeof(ArmyPainterAdvancedSlotModule), nameof(ArmyPainterAdvancedSlotModule.OnSlotClicked))]
  static void StyleClicked(AbstractStyleSlotViewModel slot)
  {
    try
    {
      var m = slot?.ArmyPainterMaterial;
      if (m == null)
      {
        return;
      }
      var c = m.Color;
      var name = !string.IsNullOrWhiteSpace(slot!.ButtonText) ? slot.ButtonText : slot.Title;
      Brush.PainterStyle = (string.IsNullOrWhiteSpace(name) ? "Painter style" : name, (Color32)new Color(c.r, c.g, c.b, 1f), m.MetallicValue, m.SmoothnessValue);
    }
    catch (Exception e)
    {
      Plugin.Logger.LogWarning("Painter style not read: " + e.Message);
    }
  }

}
