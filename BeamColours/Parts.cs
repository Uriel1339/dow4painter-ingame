using Il2CppInterop.Runtime.InteropTypes.Arrays;
using KingArt.Vfx.Code.Util.AraTrails;
using UnityEngine;
using UnityEngine.VFX;

namespace DoW4.BeamColours;

/// <summary>A managed copy of a Gradient's keys (stock values stay safe whatever happens to the engine object).</summary>
internal sealed class GradSnap
{
  GradientMode _mode;
  ColorSpace _space = ColorSpace.Uninitialized;
  Color[] _cols = Array.Empty<Color>();
  float[] _ctimes = Array.Empty<float>();
  float[] _alphas = Array.Empty<float>();
  float[] _atimes = Array.Empty<float>();

  internal static GradSnap? Read(Gradient? g)
  {
    if (g == null)
    {
      return null;
    }
    var s = new GradSnap { _mode = g.mode };
    try
    {
      s._space = g.colorSpace;
    }
    catch (Exception)
    {
      s._space = ColorSpace.Uninitialized;
    }
    var ck = g.colorKeys;
    var ak = g.alphaKeys;
    var n = ck?.Length ?? 0;
    s._cols = new Color[n];
    s._ctimes = new float[n];
    for (var i = 0; i < n; i++)
    {
      s._cols[i] = ck![i].color;
      s._ctimes[i] = ck[i].time;
    }
    var m = ak?.Length ?? 0;
    s._alphas = new float[m];
    s._atimes = new float[m];
    for (var i = 0; i < m; i++)
    {
      s._alphas[i] = ak![i].alpha;
      s._atimes[i] = ak[i].time;
    }
    return s;
  }

  internal float MaxSaturation() => _cols.Length == 0 ? 0f : _cols.Max(Hue.Saturation);

  /// <summary>A new engine Gradient: the stock keys, recoloured when t is given.</summary>
  internal Gradient Build(Target? t, float minSat)
  {
    var g = new Gradient();
    var ck = new Il2CppStructArray<GradientColorKey>(_cols.Length);
    for (var i = 0; i < _cols.Length; i++)
    {
      ck[i] = new GradientColorKey(t == null ? _cols[i] : Hue.Apply(_cols[i], t, minSat), _ctimes[i]);
    }
    var ak = new Il2CppStructArray<GradientAlphaKey>(_alphas.Length);
    for (var i = 0; i < _alphas.Length; i++)
    {
      ak[i] = new GradientAlphaKey(_alphas[i], _atimes[i]);
    }
    g.SetKeys(ck, ak);
    g.mode = _mode;
    if (_space != ColorSpace.Uninitialized)
    {
      try
      {
        g.colorSpace = _space;
      }
      catch (Exception)
      {
        // older layout without a colour space: keys are enough
      }
    }
    return g;
  }
}

/// <summary>A managed copy of a particle MinMaxGradient.</summary>
internal sealed class Grad
{
  ParticleSystemGradientMode _mode;
  Color _min, _max;
  GradSnap? _gmin, _gmax;

  internal static Grad Read(ParticleSystem.MinMaxGradient m) => new()
  {
    _mode = m.m_Mode,
    _min = m.m_ColorMin,
    _max = m.m_ColorMax,
    _gmin = GradSnap.Read(m.m_GradientMin),
    _gmax = GradSnap.Read(m.m_GradientMax),
  };

  /// <summary>The most saturated colour this uses in its current mode.</summary>
  internal float MaxSaturation() => _mode switch
  {
    ParticleSystemGradientMode.Color => Hue.Saturation(_max),
    ParticleSystemGradientMode.TwoColors => Math.Max(Hue.Saturation(_min), Hue.Saturation(_max)),
    ParticleSystemGradientMode.TwoGradients => Math.Max(_gmin?.MaxSaturation() ?? 0f, _gmax?.MaxSaturation() ?? 0f),
    _ => _gmax?.MaxSaturation() ?? 0f,
  };

  internal ParticleSystem.MinMaxGradient Build(Target? t, float minSat)
  {
    Color C(Color c) => t == null ? c : Hue.Apply(c, t, minSat);
    var m = new ParticleSystem.MinMaxGradient(C(_max));
    m.m_Mode = _mode;
    m.m_ColorMin = C(_min);
    m.m_ColorMax = C(_max);
    m.m_GradientMin = _gmin?.Build(t, minSat);
    m.m_GradientMax = _gmax?.Build(t, minSat);
    return m;
  }
}

/// <summary>One recolourable thing inside an effect instance, with its stock value.</summary>
internal abstract class Part
{
  internal abstract bool Alive { get; }

  /// <summary>Recolour (t not null) or put back the stock value (t null).</summary>
  internal abstract void Set(Target? t, float minSat);

  internal abstract string What { get; }

  protected static bool Live(UnityEngine.Object? o) => o != null && !o.WasCollected;
}

internal sealed class StartColourPart : Part
{
  readonly ParticleSystem _ps;
  readonly Grad _stock;

  internal StartColourPart(ParticleSystem ps, Grad stock)
  {
    _ps = ps;
    _stock = stock;
  }

  internal override bool Alive => Live(_ps);

  internal override string What => "start colour";

  internal override void Set(Target? t, float minSat)
  {
    var main = _ps.main;
    main.startColor = _stock.Build(t, minSat);
  }
}

internal sealed class ModulePart : Part
{
  readonly ParticleSystem _ps;
  readonly Modules.Slot _slot;
  readonly Grad _stock;

  internal ModulePart(ParticleSystem ps, Modules.Slot slot, Grad stock)
  {
    _ps = ps;
    _slot = slot;
    _stock = stock;
  }

  internal override bool Alive => Live(_ps);

  internal override string What => _slot switch
  {
    Modules.Slot.ColourOverLifetime => "colour over lifetime",
    Modules.Slot.ColourBySpeed => "colour by speed",
    Modules.Slot.TrailOverLifetime => "trail colour",
    Modules.Slot.TrailOverTrail => "trail colour over length",
    _ => "custom data colour",
  };

  internal override void Set(Target? t, float minSat)
  {
    if (Colours.File.ModuleColours || t == null)
    {
      Modules.Write(_ps, _slot, _stock.Build(t, minSat));
    }
  }
}

/// <summary>A renderer's materials: swapped for recoloured copies, put back on restore. Shared materials are never edited.</summary>
internal sealed class MaterialPart : Part
{
  readonly Renderer _r;
  readonly Material?[] _stock;

  internal MaterialPart(Renderer r, Material?[] stock)
  {
    _r = r;
    _stock = stock;
  }

  internal override bool Alive => Live(_r);

  internal override string What => "materials";

  internal override void Set(Target? t, float minSat)
  {
    var arr = new Il2CppReferenceArray<Material>(_stock.Length);
    for (var i = 0; i < _stock.Length; i++)
    {
      var m = _stock[i];
      arr[i] = t == null || m == null ? m! : Clones.Get(m, t, minSat) ?? m;
    }
    _r.sharedMaterials = arr;
  }
}

internal sealed class LightPart : Part
{
  readonly Light _l;
  readonly Color _stock;

  internal LightPart(Light l)
  {
    _l = l;
    _stock = l.color;
  }

  internal override bool Alive => Live(_l);

  internal override string What => "light";

  internal override void Set(Target? t, float minSat) =>
    _l.color = t == null || !Colours.File.Lights ? _stock : Hue.Apply(_stock, t, minSat);
}

/// <summary>LineRenderer or TrailRenderer colour gradient.</summary>
internal sealed class LinePart : Part
{
  readonly LineRenderer? _line;
  readonly TrailRenderer? _trail;
  readonly GradSnap _stock;

  internal LinePart(LineRenderer? line, TrailRenderer? trail, GradSnap stock)
  {
    _line = line;
    _trail = trail;
    _stock = stock;
  }

  internal override bool Alive => _line != null ? Live(_line) : Live(_trail);

  internal override string What => _line != null ? "line colour" : "trail renderer colour";

  internal override void Set(Target? t, float minSat)
  {
    var g = _stock.Build(t, minSat);
    if (_line != null)
    {
      _line.colorGradient = g;
    }
    else if (_trail != null)
    {
      _trail.colorGradient = g;
    }
  }
}

/// <summary>KingArt's AraTrail (projectile trails): initial colour and two gradients.</summary>
internal sealed class AraPart : Part
{
  readonly AraTrail _a;
  readonly Color _initial;
  readonly Gradient? _length, _time;
  readonly GradSnap? _lengthSnap, _timeSnap;

  internal AraPart(AraTrail a)
  {
    _a = a;
    _initial = a.initialColor;
    _length = a.colorOverLength;
    _time = a.colorOverTime;
    _lengthSnap = GradSnap.Read(_length);
    _timeSnap = GradSnap.Read(_time);
  }

  internal bool Coloured(float sat) => Hue.Saturation(_initial) >= sat ||
    (_lengthSnap?.MaxSaturation() ?? 0f) >= sat || (_timeSnap?.MaxSaturation() ?? 0f) >= sat;

  internal override bool Alive => Live(_a);

  internal override string What => "AraTrail";

  internal override void Set(Target? t, float minSat)
  {
    if (t == null)
    {
      // The trail's own gradient objects were never edited: put them back.
      _a.initialColor = _initial;
      _a.colorOverLength = _length!;
      _a.colorOverTime = _time!;
      return;
    }
    _a.initialColor = Hue.Apply(_initial, t, minSat);
    if (_lengthSnap != null)
    {
      _a.colorOverLength = _lengthSnap.Build(t, minSat);
    }
    if (_timeSnap != null)
    {
      _a.colorOverTime = _timeSnap.Build(t, minSat);
    }
  }
}

/// <summary>VFX Graph exposed colour properties (Vector4 and Vector3 colours, gradients) of one VisualEffect.</summary>
internal sealed class VfxPart : Part
{
  readonly VisualEffect _ve;
  readonly List<(int Id, Vector4 Stock)> _vectors;
  readonly List<(int Id, Vector3 Stock)> _vectors3;
  readonly List<(int Id, GradSnap Stock)> _gradients;
  // Switches that turn on a glow whose colour is built into the effect (Necron scarab buff: GlowEnabled): off while
  // recoloured, since the glow can't take the colour.
  readonly List<int> _glowOff;
  // Dec 26 (Andreas: "remaining fire after initial shot is still red"): colour textures of a flamer's effect. The burning
  // on targets draws an orange flame sheet (Fire_Texture) times its gradient; flamer colours get a recoloured copy.
  readonly List<(int Id, Texture Stock)> _maps;

  internal VfxPart(VisualEffect ve, List<(int, Vector4)> vectors, List<(int, Vector3)> vectors3, List<(int, GradSnap)> gradients,
    List<int>? glowOff = null, List<(int, Texture)>? maps = null)
  {
    _ve = ve;
    _vectors = vectors;
    _vectors3 = vectors3;
    _gradients = gradients;
    _glowOff = glowOff ?? new List<int>();
    _maps = maps ?? new List<(int, Texture)>();
  }

  internal override bool Alive => Live(_ve);

  internal override string What => _glowOff.Count > 0 && _vectors.Count + _vectors3.Count + _gradients.Count == 0
    ? "VFX Graph (built-in green glow off)"
    : $"VFX Graph ({_vectors.Count + _vectors3.Count} colours, {_gradients.Count} gradients{(_maps.Count > 0 ? $", {_maps.Count} textures" : "")})";

  internal override void Set(Target? t, float minSat)
  {
    var on = t != null && Colours.File.VfxGraph;
    foreach (var (id, stock) in _maps)
    {
      if (stock != null && !stock.WasCollected)
      {
        _ve.SetTexture(id, on && Colours.File.RampTextures && Clones.IsFlame(t!) ? Clones.Map(stock, t!, minSat) ?? stock : stock);
      }
    }
    foreach (var (id, stock) in _vectors)
    {
      var c = new Color(stock.x, stock.y, stock.z, stock.w);
      var n = on ? Hue.Apply(c, t!, minSat) : c;
      _ve.SetVector4(id, new Vector4(n.r, n.g, n.b, n.a));
    }
    foreach (var (id, stock) in _vectors3)
    {
      var c = new Color(stock.x, stock.y, stock.z, 1f);
      var n = on ? Hue.Apply(c, t!, minSat) : c;
      _ve.SetVector3(id, new Vector3(n.r, n.g, n.b));
    }
    foreach (var (id, stock) in _gradients)
    {
      _ve.SetGradient(id, stock.Build(on ? t : null, minSat));
    }
    foreach (var id in _glowOff)
    {
      _ve.SetBool(id, !on);
    }
  }
}
