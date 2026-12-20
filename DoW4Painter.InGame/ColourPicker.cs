using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static DoW4Painter.InGame.Ui;

namespace DoW4Painter.InGame;

/// <summary>
/// Any colour for a colour row of the Studio's Mods section (Dec 20: beam and shot colours beyond the nine swatches of
/// DoW4 Beam Colours). "Any colour" opens hue, saturation and brightness sliders over their own colour ramps and a
/// preview with its #RRGGBB; Use saves it for the scheme on show exactly as a swatch click does (SchemeExtras.Pick: the
/// row's mod text for that scheme, "#RRGGBB", kept in mod-extras.json and sent with the scheme's code). Paste takes a
/// #RRGGBB from the clipboard and saves it at once; Copy puts the colour on the clipboard. No text field: the Studio
/// leaves the keyboard to the free camera. Unity thread only.
/// </summary>
internal sealed class ColourPicker
{
  const int RampSize = 64;
  static Sprite? _hueRamp;

  readonly string _mod, _label;
  readonly string[] _swatches;
  readonly GameObject _box;
  readonly Image _button;
  readonly Outline? _frame;
  readonly TextMeshProUGUI _buttonLabel;
  readonly Slider _hue, _sat, _val;
  readonly Texture2D _satTex, _valTex;
  readonly Image _preview;
  readonly TextMeshProUGUI _hex;
  float _h, _s = 1f, _v = 1f;
  bool _setting;

  /// <summary>The "Any colour" button goes on <paramref name="line"/> (the row's last line of swatches), the picker
  /// under it in <paramref name="box"/>, closed.</summary>
  internal ColourPicker(RectTransform box, RectTransform line, string mod, string label, string[] swatches)
  {
    _mod = mod;
    _label = label;
    _swatches = swatches;
    if (swatches.Length > 0 && ColorUtility.TryParseHtmlString(swatches[0], out var first))
    {
      Color.RGBToHSV(first, out _h, out _s, out _v);
    }
    (_button, _buttonLabel) = Btn(line, "Any colour", Toggle, 0, Look.Normal);
    _frame = _button.gameObject.GetComponent<Outline>();

    var column = Column(box, "Any colour");
    column.GetComponent<VerticalLayoutGroup>().spacing = 4;
    _box = column.gameObject;
    _satTex = RampTexture("sat");
    _valTex = RampTexture("val");
    _hue = Ramp(column, "Hue", _hueRamp ??= HueRamp(), f =>
    {
      _h = f;
      Redraw();
    });
    _sat = Ramp(column, "Saturation", RampSprite(_satTex), f =>
    {
      _s = f;
      Redraw();
    });
    _val = Ramp(column, "Brightness", RampSprite(_valTex), f =>
    {
      _v = f;
      Redraw();
    });
    var row = Row(column, 26);
    var swatch = Node("Preview", row);
    _preview = Add<Image>(swatch.gameObject);
    _preview.raycastTarget = false;
    Frame(swatch.gameObject, FrameColor);
    Width(swatch.gameObject, 30);
    _hex = Label(row, "", 14, TextColor);
    Flex(_hex.gameObject, true);
    Btn(row, "Use", Use, 54, Look.Normal);
    Btn(row, "Paste", Paste, 62, Look.Normal);
    Btn(row, "Copy", Copy, 58, Look.Normal);
    var hint = Label(column, "Use saves it with this scheme, as a swatch does. Paste takes a #RRGGBB from the clipboard.", 11, Muted);
    hint.enableWordWrapping = true;
    Height(hint.gameObject, 28);
    Show(_h, _s, _v);
    _box.SetActive(false);
  }

  internal bool Open => _box != null && !_box.WasCollected && _box.activeSelf;

  /// <summary>Opens the sliders now (the Styles tab's building colour box shows them from the start).</summary>
  internal void OpenPicker()
  {
    if (!Open)
    {
      Toggle();
    }
  }

  /// <summary>The colour on the sliders, "#RRGGBB".</summary>
  internal string Hex => "#" + ColorUtility.ToHtmlStringRGB(Color.HSVToRGB(_h, _s, _v));

  /// <summary>Twice a second (StudioPanel.RefreshMods): "Any colour" framed gold and filled with the scheme's colour
  /// while that is none of the swatches.</summary>
  internal void Refresh(string? now)
  {
    if (_button == null || _button.WasCollected)
    {
      return;
    }
    var custom = now != null && !_swatches.Any(s => string.Equals(s, now, StringComparison.OrdinalIgnoreCase))
      && ColorUtility.TryParseHtmlString(now, out _);
    var colour = custom && ColorUtility.TryParseHtmlString(now, out var c) ? c : ButtonColor;
    _button.color = colour;
    _buttonLabel.color = custom && colour.r * 0.3f + colour.g * 0.59f + colour.b * 0.11f > 0.55f ? Dark : TextColor;
    _buttonLabel.text = Open ? "Any colour –" : "Any colour +";
    if (_frame != null && !_frame.WasCollected)
    {
      _frame.effectColor = custom ? Gold : LineColor;
      _frame.effectDistance = custom ? new Vector2(3, -3) : new Vector2(1, -1);
    }
  }

  /// <summary>Opens the picker on the scheme's colour (or the one last on it), or closes it.</summary>
  void Toggle()
  {
    var open = !_box.activeSelf;
    if (open && SchemeExtras.Current is { } scheme && SchemeExtras.Get(_mod, scheme) is { } now
      && ColorUtility.TryParseHtmlString(now, out var c))
    {
      Color.RGBToHSV(c, out var h, out var s, out var v);
      Show(h, s, v);
    }
    _box.SetActive(open);
    _buttonLabel.text = open ? "Any colour –" : "Any colour +";
  }

  void Use()
  {
    var scheme = SchemeExtras.Current;
    // As a swatch click: without a saved scheme of the player's the Painter says why.
    SchemeExtras.Pick(_mod, Hex);
    if (scheme != null)
    {
      StudioPanel.Say($"{_label}: {Hex} for this scheme");
    }
  }

  void Paste()
  {
    var m = Regex.Match(Native.PasteText(), "(?<![0-9A-Fa-f])#?([0-9A-Fa-f]{6})(?![0-9A-Fa-f])");
    if (!m.Success || !ColorUtility.TryParseHtmlString("#" + m.Groups[1].Value, out var c))
    {
      StudioPanel.Say("The clipboard holds no colour: copy one as #RRGGBB first");
      return;
    }
    Color.RGBToHSV(c, out var h, out var s, out var v);
    Show(h, s, v);
    Use();
  }

  void Copy() => StudioPanel.Say(Native.CopyText(Hex) ? $"Copied {Hex}" : "The clipboard is busy: try again");

  /// <summary>Puts a colour on the sliders without it counting as a slider move.</summary>
  void Show(float h, float s, float v)
  {
    _h = h;
    _s = s;
    _v = v;
    _setting = true;
    _hue.SetValueWithoutNotify(h);
    _sat.SetValueWithoutNotify(s);
    _val.SetValueWithoutNotify(v);
    _setting = false;
    Redraw();
  }

  /// <summary>The saturation and brightness ramps for the hue on the sliders, and the preview.</summary>
  void Redraw()
  {
    for (var i = 0; i < RampSize; i++)
    {
      var t = i / (RampSize - 1f);
      _satTex.SetPixel(i, 0, Color.HSVToRGB(_h, t, _v));
      _valTex.SetPixel(i, 0, Color.HSVToRGB(_h, _s, t));
    }
    _satTex.Apply(false, false);
    _valTex.Apply(false, false);
    _preview.color = Color.HSVToRGB(_h, _s, _v);
    _hex.text = Hex;
  }

  /// <summary>A slider row: its name, then a 0-to-1 slider whose track is the colour ramp and whose knob is white.</summary>
  Slider Ramp(RectTransform parent, string name, Sprite ramp, Action<float> changed)
  {
    var row = Row(parent, 20);
    var caption = Label(row, name, 12, Muted, TextAlignmentOptions.MidlineLeft);
    Width(caption.gameObject, 76);
    var slider = Slide(row, f =>
    {
      if (!_setting)
      {
        changed(f);
      }
    });
    var track = slider.gameObject.GetComponent<Image>();
    track.sprite = ramp;
    track.color = Color.white;
    if (slider.fillRect != null && slider.fillRect.gameObject.GetComponent<Image>() is { } fill)
    {
      fill.color = Clear;
    }
    if (slider.handleRect != null && slider.handleRect.gameObject.GetComponent<Image>() is { } knob)
    {
      knob.color = Color.white;
      Frame(knob.gameObject, new Color(0, 0, 0, 0.85f));
    }
    return slider;
  }

  static Texture2D RampTexture(string name) =>
    new(RampSize, 1, TextureFormat.RGBA32, false)
    {
      name = "DoW4Painter_ramp_" + name,
      wrapMode = TextureWrapMode.Clamp,
      filterMode = FilterMode.Bilinear,
      hideFlags = HideFlags.DontUnloadUnusedAsset,
    };

  static Sprite RampSprite(Texture2D tex)
  {
    var s = Sprite.Create(tex, new Rect(0, 0, RampSize, 1), new Vector2(0.5f, 0.5f));
    s.hideFlags = HideFlags.DontUnloadUnusedAsset;
    return s;
  }

  static Sprite HueRamp()
  {
    var tex = RampTexture("hue");
    for (var i = 0; i < RampSize; i++)
    {
      tex.SetPixel(i, 0, Color.HSVToRGB(i / (RampSize - 1f), 1f, 1f));
    }
    tex.Apply(false, false);
    return RampSprite(tex);
  }
}
