using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DoW4.BeamColours;

/// <summary>
/// Recoloured copies of effect materials and of their small colour ramp textures, one per stock material (or
/// texture) and colour. Renderers of a recoloured instance get the copies; the stock assets are never edited, so other
/// instances, other armies and other players keep their own colours.
/// </summary>
internal static class Clones
{
  const int MaxCopies = 3000;

  sealed class Plan
  {
    internal string Reason = "";
    internal readonly List<(int Id, string Name)> Colours = new();
    internal readonly List<(int Id, string Name)> Ramps = new();
    internal float MaxSat;
  }

  static readonly Dictionary<IntPtr, (Material Mat, Plan Plan)> Plans = new();
  static readonly Dictionary<(IntPtr, string), Material> Made = new();
  static readonly Dictionary<(IntPtr, string), Texture2D?> Ramps = new();
  static readonly Dictionary<IntPtr, (Texture Tex, Color32[]? Pixels)> Pixels = new();
  static readonly List<Object> Owned = new();
  static bool _full;

  internal static int MaterialCopies => Owned.Count(o => o.TryCast<Material>() != null);

  internal static int RampCopies => Owned.Count - MaterialCopies;

  static Plan PlanOf(Material m)
  {
    var p = m.Pointer;
    if (Plans.TryGetValue(p, out var known) && known.Mat == m)
    {
      return known.Plan;
    }
    var plan = new Plan();
    Plans[p] = (m, plan);
    var shader = m.shader;
    var shaderName = shader != null ? shader.name ?? "" : "";
    if (shader == null)
    {
      plan.Reason = "no shader";
      return plan;
    }
    if (Colours.File.SkipShaders.Any(s => s.Length > 0 && shaderName.Contains(s, StringComparison.OrdinalIgnoreCase)))
    {
      plan.Reason = "shader " + shaderName;
      return plan;
    }
    if (Recolour.SkipName(m.name))
    {
      plan.Reason = "name";
      return plan;
    }
    var gradientSwitches = new List<int>();
    var n = shader.GetPropertyCount();
    for (var i = 0; i < n; i++)
    {
      var name = shader.GetPropertyName(i) ?? "";
      var id = shader.GetPropertyNameId(i);
      switch (shader.GetPropertyType(i))
      {
        case ShaderPropertyType.Color:
          plan.Colours.Add((id, name));
          plan.MaxSat = Math.Max(plan.MaxSat, Hue.Saturation(m.GetColor(id)));
          break;
        case ShaderPropertyType.Texture:
          if (name.Contains("Gradient", StringComparison.OrdinalIgnoreCase) || name.Contains("Ramp", StringComparison.OrdinalIgnoreCase))
          {
            plan.Ramps.Add((id, name));
          }
          break;
        case ShaderPropertyType.Float:
        case ShaderPropertyType.Range:
        case ShaderPropertyType.Int:
          // _Gradient_On_Off, _TextureGradient_On_Off: the ramp only counts when its switch is on.
          if (name.Contains("Gradient", StringComparison.OrdinalIgnoreCase) && name.Contains("On", StringComparison.Ordinal))
          {
            gradientSwitches.Add(id);
          }
          break;
      }
    }
    if (gradientSwitches.Count > 0 && gradientSwitches.All(id => m.GetFloat(id) < 0.5f))
    {
      plan.Ramps.Clear();
    }
    return plan;
  }

  /// <summary>True when the material has something colourable (a saturated colour property or a colour ramp).</summary>
  internal static bool MayRecolour(Material m, float sat)
  {
    var plan = PlanOf(m);
    return plan.Reason == "" && (plan.MaxSat >= sat || (Colours.File.RampTextures && plan.Ramps.Count > 0));
  }

  /// <summary>The recoloured copy of a material for a colour (the material itself when nothing in it changes).</summary>
  internal static Material? Get(Material src, Target t, float minSat)
  {
    var key = (src.Pointer, $"{t.Key}/{minSat:0.###}/{(Colours.File.RampTextures ? 1 : 0)}");
    if (Made.TryGetValue(key, out var done) && done != null && !done.WasCollected)
    {
      return done;
    }
    var plan = PlanOf(src);
    if (plan.Reason != "")
    {
      return src;
    }
    if (_full)
    {
      return src;
    }
    Material? copy = null;
    var changed = new List<string>();
    foreach (var (id, name) in plan.Colours)
    {
      var c = src.GetColor(id);
      var n = Hue.Apply(c, t, minSat);
      if (Differs(c, n))
      {
        copy ??= NewCopy(src, t);
        copy.SetColor(id, n);
        changed.Add(name);
      }
    }
    if (Colours.File.RampTextures)
    {
      foreach (var (id, name) in plan.Ramps)
      {
        var tex = src.GetTexture(id);
        var ramp = tex != null ? Ramp(tex, t, minSat) : null;
        if (ramp != null)
        {
          copy ??= NewCopy(src, t);
          copy.SetTexture(id, ramp);
          changed.Add($"{name} ({tex!.name})");
        }
      }
    }
    Made[key] = copy ?? src;
    if (copy != null)
    {
      Host.Logger.LogInfo($"Beam Colours: material copy of {src.name} for {t.Key}: {string.Join(", ", changed)}");
    }
    return copy ?? src;
  }

  static Material NewCopy(Material src, Target t)
  {
    var c = new Material(src) { name = $"{src.name} (Beam Colours {t.Key})" };
    c.hideFlags = HideFlags.DontUnloadUnusedAsset;
    Keep(c);
    return c;
  }

  static void Keep(Object o)
  {
    Owned.Add(o);
    if (Owned.Count >= MaxCopies && !_full)
    {
      _full = true;
      Host.Logger.LogWarning($"Beam Colours: {MaxCopies} material and texture copies made; no more this session (restore or reload frees them)");
    }
  }

  static bool Differs(Color a, Color b) =>
    Math.Abs(a.r - b.r) > 1e-4f || Math.Abs(a.g - b.g) > 1e-4f || Math.Abs(a.b - b.b) > 1e-4f || Math.Abs(a.a - b.a) > 1e-4f;

  /// <summary>A recoloured copy of a small colour ramp texture, or null when it is not one or nothing in it changes.</summary>
  static Texture2D? Ramp(Texture tex, Target t, float minSat)
  {
    var key = (tex.Pointer, $"{t.Key}/{minSat:0.###}");
    if (Ramps.TryGetValue(key, out var done) && (done == null || !done.WasCollected))
    {
      return done;
    }
    Ramps[key] = null;
    var tex2 = tex.TryCast<Texture2D>();
    if (tex2 == null || tex.width > 2048 || tex.height > 64 || Recolour.SkipName(tex.name))
    {
      return null;
    }
    var format = tex2.format.ToString();
    if (format.Contains("Half") || format.Contains("Float") || format.Contains("BC6H"))
    {
      return null; // HDR ramps would lose range through an 8-bit read
    }
    var px = Read(tex);
    if (px == null)
    {
      return null;
    }
    var srgb = tex.isDataSRGB;
    var outPx = new Color32[px.Length];
    var any = false;
    for (var i = 0; i < px.Length; i++)
    {
      var c = px[i];
      var col = new Color(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);
      var n = Hue.Apply(col, t, minSat);
      var o = new Color32(To8(n.r), To8(n.g), To8(n.b), c.a);
      any |= o.r != c.r || o.g != c.g || o.b != c.b;
      outPx[i] = o;
    }
    if (!any)
    {
      return null;
    }
    var copy = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false, !srgb)
    {
      name = $"{tex.name} (Beam Colours {t.Key})",
      wrapMode = tex.wrapMode,
      filterMode = tex.filterMode,
    };
    copy.hideFlags = HideFlags.DontUnloadUnusedAsset;
    copy.SetPixels32(outPx);
    copy.Apply(false, true);
    Keep(copy);
    Ramps[key] = copy;
    Host.Logger.LogInfo($"Beam Colours: ramp texture copy of {tex.name} ({tex.width}x{tex.height}) for {t.Key}");
    return copy;
  }

  static byte To8(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

  /// <summary>The texture's pixels through a GPU copy (stock textures are not CPU readable). Cached per texture.</summary>
  static Color32[]? Read(Texture tex)
  {
    if (Pixels.TryGetValue(tex.Pointer, out var known) && known.Tex == tex)
    {
      return known.Pixels;
    }
    Color32[]? result = null;
    int w = tex.width, h = tex.height;
    var srgb = tex.isDataSRGB;
    var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
    var before = RenderTexture.active;
    Texture2D? read = null;
    try
    {
      Graphics.Blit(tex, rt);
      RenderTexture.active = rt;
      read = new Texture2D(w, h, TextureFormat.RGBA32, false, !srgb);
      read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
      read.Apply(false);
      var px = read.GetPixels32();
      result = new Color32[px.Length];
      for (var i = 0; i < px.Length; i++)
      {
        result[i] = px[i];
      }
    }
    catch (Exception e)
    {
      Host.Logger.LogWarning($"Beam Colours: could not read ramp {tex.name}: {e.Message}");
      result = null;
    }
    finally
    {
      RenderTexture.active = before;
      RenderTexture.ReleaseTemporary(rt);
      if (read != null)
      {
        Object.Destroy(read);
      }
    }
    Pixels[tex.Pointer] = (tex, result);
    return result;
  }

  /// <summary>Destroys every copy. Only call after every tracked instance is back on its stock materials.</summary>
  internal static void Clear()
  {
    foreach (var o in Owned)
    {
      if (o != null && !o.WasCollected)
      {
        Object.Destroy(o);
      }
    }
    Owned.Clear();
    Made.Clear();
    Ramps.Clear();
    Plans.Clear();
    _full = false;
  }

  /// <summary>Material plans depend on the skip lists; drop them after a reload.</summary>
  internal static void ForgetPlans() => Plans.Clear();
}
