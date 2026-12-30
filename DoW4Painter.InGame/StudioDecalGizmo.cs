using Assets.Code.ArmyPainter.Serialization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static DoW4Painter.InGame.Ui;

namespace DoW4Painter.InGame;

/// <summary>
/// Handles to grab on the picked decal (Dan [RC] and DblArchangel, Dec 28: "no need for in and out and left, right, up down
/// buttons"): three arrows, X across the decal, Z up it, Y out of the surface, as DblArchangel drew them. On each the square moves
/// along it, the bar tilts round it and the tip stretches (Y's tip: the whole decal, as its depth is fitted to the surface
/// anyway). A dot at the top of the gold ring turns the decal, as Dan drew it. The arrows lie on the decal's
/// surface but stay upright when the decal turns, only the dot goes round (Dan, Dec 29: "gizmo shouldnt rotate lmao, only the
/// dot"). All of it goes through the same steps as the buttons, one drag is one undo step.
/// </summary>
internal static class DecalGizmo
{
  internal enum Do { Move, Tilt, Size, Turn, Flip }

  sealed class Handle
  {
    internal int Axis;
    internal Do Does;
    internal string Name = "", Hint = "";
    internal RectTransform? Box;
    internal Image? Img;
    /// <summary>Screen pixels from the bottom left.</summary>
    internal Vector2 At;
  }

  static readonly Color[] Colours = { new(0.93f, 0.27f, 0.24f), new(0.36f, 0.86f, 0.30f), new(0.32f, 0.56f, 1f) };
  static readonly Handle[] Handles =
  {
    new() { Axis = 0, Does = Do.Move, Name = "movex", Hint = "Move left and right" },
    new() { Axis = 1, Does = Do.Move, Name = "movey", Hint = "Move in and out" },
    new() { Axis = 2, Does = Do.Move, Name = "movez", Hint = "Move up and down" },
    new() { Axis = 0, Does = Do.Tilt, Name = "rotx", Hint = "Tilt forward and back" },
    new() { Axis = 1, Does = Do.Turn, Name = "roty", Hint = "Turn" },
    new() { Axis = 2, Does = Do.Tilt, Name = "rotz", Hint = "Tilt sideways" },
    new() { Axis = 0, Does = Do.Size, Name = "sizex", Hint = "Wider or narrower" },
    new() { Axis = 1, Does = Do.Size, Name = "sizey", Hint = "Bigger or smaller" },
    new() { Axis = 2, Does = Do.Size, Name = "sizez", Hint = "Taller or shorter" },
    new() { Axis = -1, Does = Do.Turn, Name = "ring", Hint = "Turn" },
    new() { Axis = -2, Does = Do.Flip, Name = "flipx", Hint = "Flip left-right" },
    new() { Axis = -3, Does = Do.Flip, Name = "flipy", Hint = "Flip upside down" },
  };

  // Along an arrow, in panel units from the edge of the gold ring.
  const float SquareAt = 26f, BarAt = 48f, TipAt = 72f, Reach = 11f, FlipOut = 20f;

  static RectTransform? _root;
  static readonly RectTransform?[] Lines = new RectTransform?[3];
  static readonly TextMeshProUGUI?[] Letters = new TextMeshProUGUI?[3];
  static RectTransform? _note;
  static TextMeshProUGUI? _noteText;

  static Handle? _hover, _grip;
  static bool _shown;
  static Vector2 _centre, _last, _owed;
  static float _ringPx, _nextStep, _total;
  /// <summary>Each arrow's direction on screen as it is drawn, and how many pixels a metre along it is.</summary>
  static readonly Vector2[] Dirs = new Vector2[3];
  static readonly float[] PerMetre = new float[3];
  static readonly float[] Side = { -0.87f, -0.87f, -0.87f, -0.87f };
  /// <summary>Where the decal's own top is on screen: the dot's direction.</summary>
  static Vector2 _top;
  /// <summary>The arrows' axes in the decal's own (it is turned under them), and whether the surface is a flat top (then up is the
  /// model's front).</summary>
  static Quaternion _under = Quaternion.identity;
  static bool _flat;

  /// <summary>The decal's own side an arrow stretches: turned by more than 45 degrees, the arrow across is its height.</summary>
  static bool Swapped => Mathf.Abs((_under * Vector3.right).x) < 0.7071f;

  internal static bool Dragging => _grip != null;

  internal static void Build(RectTransform parent)
  {
    _root = Node("DecalGizmo", parent);
    _root.anchorMin = Vector2.zero;
    _root.anchorMax = Vector2.zero;
    _root.pivot = Vector2.zero;
    _root.sizeDelta = Vector2.zero;
    for (var i = 0; i < 3; i++)
    {
      Lines[i] = Piece("Line", 4f, 4f, null, Colours[i]).Box;
    }
    foreach (var h in Handles)
    {
      var c = h.Axis < 0 ? Color.white : Colours[h.Axis];
      (h.Box, h.Img) = h.Does switch
      {
        Do.Move => Piece(h.Name, 15f, 15f, SquareSprite(), c),
        Do.Size => Piece(h.Name, 20f, 20f, TipSprite(), c),
        Do.Flip => Piece(h.Name, 20f, 20f, FlipSprite(), c),
        _ when h.Axis < 0 => Piece(h.Name, 17f, 17f, DotSprite(), c),
        _ => Piece(h.Name, 6f, 20f, null, c),
      };
    }
    for (var i = 0; i < 3; i++)
    {
      var l = Letters[i] = Label(_root, "XYZ"[i].ToString(), 15, Colours[i], TextAlignmentOptions.Center);
      l.fontStyle = FontStyles.Bold;
      l.raycastTarget = false;
      Corner(l.rectTransform, 20f, 20f);
    }
    _note = Node("Note", _root);
    Corner(_note, 170f, 22f);
    var back = Add<Image>(_note.gameObject);
    back.color = new Color(0.05f, 0.05f, 0.06f, 0.88f);
    back.raycastTarget = false;
    _noteText = Label(_note, "", 13, Color.white, TextAlignmentOptions.Center);
    _noteText.raycastTarget = false;
    _noteText.enableWordWrapping = false;
    Corner(_noteText.rectTransform, 170f, 22f);
    _noteText.rectTransform.anchorMin = _noteText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
    _root.gameObject.SetActive(false);
    _hover = _grip = null;
    _shown = false;
  }

  static void Corner(RectTransform r, float w, float h)
  {
    r.anchorMin = r.anchorMax = Vector2.zero;
    r.pivot = new Vector2(0.5f, 0.5f);
    r.sizeDelta = new Vector2(w, h);
  }

  static (RectTransform Box, Image Img) Piece(string name, float w, float h, Sprite? sprite, Color c)
  {
    var r = Node(name, _root!);
    Corner(r, w, h);
    var img = Add<Image>(r.gameObject);
    img.sprite = sprite;
    img.color = c;
    img.raycastTarget = false;
    if (sprite == null)
    {
      Frame(r.gameObject, new Color(0f, 0f, 0f, 0.65f));
    }
    return (r, img);
  }

  internal static void Hide()
  {
    if (_shown && _root != null && !_root.WasCollected)
    {
      _root.gameObject.SetActive(false);
    }
    _shown = false;
    _hover = null;
    if (_grip != null)
    {
      Release();
    }
  }

  /// <summary>Every frame the picked decal is on screen: the arrows round its ring (centre and radius in pixels, from the bottom left).</summary>
  internal static void Show(Vector2 centre, float radius, float unitsPerPixel)
  {
    var cam = Studio.DecalPlace.Eye;
    if (_root == null || _root.WasCollected || cam == null || Studio.DecalPlace.Frame is not { } f || Studio.Decals.Hidden(Studio.Decals.Picked))
    {
      Hide();
      return;
    }
    var k = unitsPerPixel;
    _centre = centre;
    _ringPx = Mathf.Clamp(radius + 6f, 14f / k, 170f / k);
    // Across the surface, out of it, and up it as the model stands, whichever way the decal is turned; last the decal's own up.
    var into = f.Facing * Vector3.forward;
    var stands = Studio.Model is { } model ? model.rotation : Quaternion.identity;
    if (_grip == null)
    {
      _flat = Mathf.Abs(Vector3.Dot(into, stands * Vector3.up)) > 0.95f;
    }
    var level = Quaternion.LookRotation(into, stands * (_flat ? Vector3.forward : Vector3.up));
    _under = Quaternion.Inverse(f.Facing) * level;
    var axes = new[] { level * Vector3.right, level * Vector3.back, level * Vector3.up, f.Facing * Vector3.up };
    for (var i = 0; i < 4; i++)
    {
      var a = cam.WorldToScreenPoint(f.At);
      var b = cam.WorldToScreenPoint(f.At + axes[i] * 0.1f);
      var way = new Vector2(b.x - a.x, b.y - a.y) * 10f / f.Scale;
      // What a metre is on screen seen from the side at that distance; an arrow that points at the camera has almost no length there.
      var side = cam.WorldToScreenPoint(f.At + cam.transform.right * 0.1f);
      var full = Mathf.Max(1f, Vector2.Distance(a, side) * 10f / f.Scale);
      var part = way / full;
      // Then it leans to the lower left (or right), as a drawing shows it, and a pixel counts as seen from the side.
      if (_grip == null)
      {
        Side[i] = part.x > 0.05f ? 0.87f : -0.87f;
      }
      var lean = new Vector2(Side[i], i >= 2 ? 0.5f : -0.5f);
      part += lean * Mathf.Clamp01(1f - part.magnitude / 0.5f);
      var to = part.sqrMagnitude > 1e-6f ? part.normalized : lean;
      if (i == 3)
      {
        _top = to;
        break;
      }
      Dirs[i] = to;
      PerMetre[i] = full * Mathf.Clamp(way.magnitude / full, 0.5f, 1f);
    }
    foreach (var h in Handles)
    {
      // The two flips are clicked, not dragged: where no arrow points, on the free side below the ring.
      var dir = h.Does == Do.Flip ? FlipAt(h.Axis == -2) : h.Axis < 0 ? _top : Dirs[h.Axis];
      var far = _ringPx + (h.Does == Do.Flip ? FlipOut : h.Axis < 0 ? 0f : h.Does switch { Do.Move => SquareAt, Do.Size => TipAt, _ => BarAt }) / k;
      h.At = centre + dir * far;
      h.Box!.anchoredPosition = h.At * k;
      h.Box.localRotation = Quaternion.Euler(0, 0, h.Does == Do.Flip ? h.Axis == -2 ? 0f : 90f : Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
      var hot = (_grip ?? _hover) == h;
      h.Img!.color = hot ? Color.white : h.Axis < 0 ? new Color(1f, 0.86f, 0.45f) : Colours[h.Axis];
      h.Box.localScale = Vector3.one * (hot ? 1.3f : 1f);
    }
    for (var i = 0; i < 3; i++)
    {
      var line = Lines[i]!;
      line.sizeDelta = new Vector2(TipAt, 4f);
      line.anchoredPosition = (centre + Dirs[i] * _ringPx) * k + Dirs[i] * (0.5f * TipAt);
      line.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(Dirs[i].y, Dirs[i].x) * Mathf.Rad2Deg);
      Letters[i]!.rectTransform.anchoredPosition = (centre + Dirs[i] * _ringPx) * k + Dirs[i] * (TipAt + 20f);
    }
    var on = _grip ?? _hover;
    _note!.gameObject.SetActive(on != null);
    if (on != null)
    {
      _noteText!.text = _grip == null ? on.Hint : Said(on);
      _note.anchoredPosition = on.At * k + new Vector2(0f, on.At.y >= centre.y ? 26f : -26f);
    }
    if (!_shown)
    {
      _root.gameObject.SetActive(true);
      _shown = true;
    }
  }

  /// <summary>Where the flips sit: the direction with the most room between the three arrows, one a little to each side of it.</summary>
  static Vector2 FlipAt(bool first)
  {
    if (_grip == null)
    {
      var best = -1f;
      for (var d = 0; d < 360; d += 15)
      {
        var room = 180f;
        for (var i = 0; i < 3; i++)
        {
          room = Mathf.Min(room, Mathf.Abs(Mathf.DeltaAngle(d, Mathf.Atan2(Dirs[i].y, Dirs[i].x) * Mathf.Rad2Deg)));
        }
        room = Mathf.Min(room, Mathf.Abs(Mathf.DeltaAngle(d, Mathf.Atan2(_top.y, _top.x) * Mathf.Rad2Deg)) + 20f);
        // stays where it was until another gap is clearly wider
        if (Mathf.Abs(Mathf.DeltaAngle(d, _flipAngle)) < 8f)
        {
          room += 20f;
        }
        if (room > best)
        {
          best = room;
          _flipNext = d;
        }
      }
      _flipAngle = _flipNext;
    }
    // a fixed distance apart, whatever the ring's size
    var apart = Mathf.Rad2Deg * 13f / Mathf.Max(20f, _ringPx * StudioPanel.UnitsPerPixel + FlipOut);
    var a = (_flipAngle + (first ? apart : -apart)) * Mathf.Deg2Rad;
    return new Vector2(Mathf.Cos(a), Mathf.Sin(a));
  }

  static float _flipAngle = 315f, _flipNext;

  static string Said(Handle h) => h.Does switch
  {
    Do.Move => h.Axis == 1 ? $"{(_total >= 0 ? "Out" : "In")} {Mathf.Abs(_total) * 100f:0.0} cm" : $"{(h.Axis == 0 ? _total >= 0 ? "Right" : "Left" : _total >= 0 ? "Up" : "Down")} {Mathf.Abs(_total) * 100f:0.0} cm",
    Do.Size => Studio.Decals.SizeText,
    _ => $"{(h.Does == Do.Turn ? "Turned" : "Tilted")} {_total:0}°",
  };

  static Handle? Under(Vector2 at)
  {
    if (!_shown || _root == null || _root.WasCollected || StudioPanel.Over(at))
    {
      return null;
    }
    var near = Reach / StudioPanel.UnitsPerPixel;
    Handle? best = null;
    foreach (var h in Handles)
    {
      var d = Vector2.Distance(at, h.At);
      if (d <= near)
      {
        near = d;
        best = h;
      }
    }
    return best;
  }

  /// <summary>Every frame, before the ring's own drag. True: the pointer is on a handle or holds one.</summary>
  internal static bool Pointer(bool left, bool pressed, Vector2 at)
  {
    if (_grip != null)
    {
      if (!left || !_shown)
      {
        Step(at, true);
        Release();
      }
      else
      {
        Step(at, false);
      }
      return true;
    }
    _hover = Under(at);
    if (_hover == null)
    {
      return false;
    }
    if (pressed && _hover.Does == Do.Flip)
    {
      StudioPanel.SayDecal(Studio.Decals.Flip(_hover.Axis == -2));
    }
    else if (pressed)
    {
      Grab(_hover, at);
    }
    return true;
  }

  static void Grab(Handle h, Vector2 at)
  {
    _grip = h;
    _last = at;
    _owed = Vector2.zero;
    _total = 0f;
    _nextStep = 0f;
    Studio.Decals.BeginHold();
  }

  static void Release()
  {
    _grip = null;
    Studio.Decals.EndHold();
  }

  /// <summary>The way since the last step, about ten times a second (each one paints the unit again).</summary>
  static void Step(Vector2 at, bool now)
  {
    var h = _grip!;
    if (at == _last || !now && Time.unscaledTime < _nextStep)
    {
      return;
    }
    _nextStep = Time.unscaledTime + 0.1f;
    var by = at - _last;
    switch (h.Does)
    {
      case Do.Move:
      {
        // In and out goes four times slower: a centimetre decides whether the decal reaches the plate behind.
        var metres = Vector2.Dot(by, Dirs[h.Axis]) / PerMetre[h.Axis] * (h.Axis == 1 ? 0.25f : 1f);
        _total += metres;
        if (h.Axis == 1)
        {
          Studio.Decals.SinkBy(-metres);
        }
        else
        {
          var way = _under * (h.Axis == 0 ? new Vector3(metres, 0, 0) : new Vector3(0, metres, 0));
          Studio.Decals.Slide(way.x, way.y);
        }
        break;
      }
      case Do.Size:
      {
        var factor = Mathf.Exp(Vector2.Dot(by, Dirs[h.Axis]) * StudioPanel.UnitsPerPixel / 120f);
        var across = h.Axis == 0 != Swapped;
        Studio.Decals.Stretch(h.Axis == 1 || across ? factor : 1f, h.Axis == 1 || !across ? factor : 1f);
        break;
      }
      case Do.Turn:
      {
        // Round the ring's centre; seen from behind the decal turns the other way.
        Vector2 a = _last - _centre, b = at - _centre;
        if (a.sqrMagnitude < 9f || b.sqrMagnitude < 9f)
        {
          return;
        }
        var degrees = Vector2.SignedAngle(a, b);
        _total += degrees;
        Studio.Decals.TiltBy(Vector3.forward, Studio.DecalPlace.Behind ? -degrees : degrees);
        break;
      }
      case Do.Tilt:
      {
        // As if a ball round the decal were rolled: the side that faces the camera goes with the mouse.
        var axis = _under * (h.Axis == 0 ? Vector3.right : Vector3.up);
        var roll = Studio.DecalPlace.Roll(axis);
        if (roll.sqrMagnitude < 1e-6f)
        {
          return;
        }
        var degrees = Mathf.Clamp(Vector2.Dot(by, roll.normalized) * StudioPanel.UnitsPerPixel * 0.5f, -20f, 20f);
        _total += degrees;
        Studio.Decals.TiltBy(axis, degrees);
        break;
      }
    }
    _last = at;
  }

  /// <summary>Dev bridge: where the handles are, or a drag of one by some pixels (x right, y up) through the same steps as the mouse's.</summary>
  internal static string Dev(string arg)
  {
    var a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (!_shown)
    {
      return "no handles on screen";
    }
    if (a.Length < 3)
    {
      return $"centre {_centre.x:0}, {Screen.height - _centre.y:0}, ring {_ringPx:0} px, facing {(Studio.DecalPlace.Behind ? "away" : "the camera")}\n"
        + string.Join("\n", Handles.Select(h => $"{h.Name}: {h.At.x:0}, {Screen.height - h.At.y:0} ({h.Hint})"));
    }
    if (Handles.FirstOrDefault(h => h.Name == a[0]) is not { } grab)
    {
      return "handles: " + string.Join(" ", Handles.Select(h => h.Name));
    }
    if (grab.Does == Do.Flip)
    {
      return Studio.Decals.Flip(grab.Axis == -2);
    }
    var inv = System.Globalization.CultureInfo.InvariantCulture;
    var by = new Vector2(float.Parse(a[1], inv), float.Parse(a[2], inv));
    Grab(grab, grab.At);
    for (var i = 1; i <= 4; i++)
    {
      Step(grab.At * 0f + _last + by / 4f, true);
    }
    var said = Said(grab);
    Release();
    return $"{grab.Name}: {said}";
  }

  // ---- pictures ----

  static Sprite Draw(string name, Func<float, float, float> inside)
  {
    // inside: how far a point (-1 to 1) is inside the shape; a dark rim keeps it visible on light paint
    const int n = 48;
    var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "DoW4Painter_" + name, hideFlags = HideFlags.DontUnloadUnusedAsset };
    for (var y = 0; y < n; y++)
    {
      for (var x = 0; x < n; x++)
      {
        var d = inside((x + 0.5f) / n * 2f - 1f, (y + 0.5f) / n * 2f - 1f) * n / 2f;
        var fill = Mathf.Clamp01(d - 3.5f);
        tex.SetPixel(x, y, new Color(fill, fill, fill, Mathf.Clamp01(d) * Mathf.Lerp(0.75f, 1f, fill)));
      }
    }
    tex.Apply(false, true);
    var s = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
    s.hideFlags = HideFlags.DontUnloadUnusedAsset;
    return s;
  }

  static Sprite SquareSprite() => Draw("gizmo_square", (x, y) => 0.96f - Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)));
  static Sprite DotSprite() => Draw("gizmo_dot", (x, y) => 0.96f - Mathf.Sqrt(x * x + y * y));
  // Two triangles that point away from each other.
  static Sprite FlipSprite() => Draw("gizmo_flip", (x, y) => Mathf.Min(Mathf.Abs(x) - 0.06f, (0.98f - Mathf.Abs(x) - 1.1f * Mathf.Abs(y)) / 1.487f));
  // A triangle that points along +x.
  static Sprite TipSprite() => Draw("gizmo_tip", (x, y) => Mathf.Min(x + 0.9f, (0.95f - x - 2f * Mathf.Abs(y)) / 2.236f));
}
