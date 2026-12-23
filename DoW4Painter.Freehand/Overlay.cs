using KingArt.Dow.ArmyPainter;
using KingArt.Rendering.DecalBaker;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DoW4Painter.Freehand;

/// <summary>
/// Route a3 of the study: after the bake's stack has drawn (end of ArmyPainterModelBaker.RenderCallback, before the
/// game's dilation, mipmaps and compression), each colour's mask is drawn as one quad over the whole colour target. The
/// target is the model's UV0 space, so a mask texel lands on exactly the texel the hit test found. A stock alpha-blended
/// shader (UI/Default: texture x _Color x vertex colour) draws it; the mask texture is white with coverage in alpha.
/// Colour only: smoothness and metallic stay as the scheme has them.
/// </summary>
internal static class Overlay
{
  static Mesh? _quad;
  static Material? _material;
  /// <summary>The same shader writing red only: the mask map's metallic channel.</summary>
  static Material? _metal;
  /// <summary>Writing one colour channel each (tints: black with alpha (1 - channel) x coverage multiplies the target
  /// by the paint colour) and alpha only (gloss: the mask map's smoothness).</summary>
  static Material? _tintR, _tintG, _tintB, _gloss;
  /// <summary>Write masks (ColorWriteMask: R 8, G 4, B 2, A 1) of the mask map target's metallic and smoothness. The
  /// bake's render target isn't in the stored order: measured 2026-12-09 by reading the baked mask map back, render G
  /// ends up in the stored R (metallic) and render R in the stored A (smoothness); B and A showed nowhere. Dev bridge
  /// "chmask" changes them for tests.</summary>
  internal static float MetalMask = 4, GlossMask = 8;

  /// <summary>Smoothness of each coat (0 matte .. 1 mirror): acrylic paint, metallic paint, primer, gloss varnish.</summary>
  internal const float PaintSmooth = 0.3f, MetalSmooth = 0.65f, PrimerSmooth = 0.25f, GlossSmooth = 0.95f;

  /// <summary>A value for a mask map channel: colours are converted to linear on the way in, the mask map is linear.</summary>
  static Color Raw(float v) => new(Mathf.LinearToGammaSpace(v), Mathf.LinearToGammaSpace(v), Mathf.LinearToGammaSpace(v), 1f);

  internal static void Remask()
  {
    if (_metal != null && !_metal.WasCollected)
    {
      _metal.SetFloat("_ColorMask", MetalMask);
    }
    if (_gloss != null && !_gloss.WasCollected)
    {
      _gloss.SetFloat("_ColorMask", GlossMask);
    }
  }
  static MaterialPropertyBlock? _props;
  /// <summary>Which bake target holds the mask map (HDRP: R metallic, G occlusion, B detail, A smoothness).</summary>
  internal static int MaskTarget = 2;
  /// <summary>Unpainted grey plastic (sRGB).</summary>
  internal static readonly Color Plastic = new(0.55f, 0.56f, 0.57f, 1f);
  internal static string ShaderName = "";
  /// <summary>The layers' textures: "A8" (one byte a texel, coverage in alpha; UI/Default adds white through
  /// _TextureSampleAdd, as Unity's UI does for alpha-only font textures) or "WA" (RGBA32: white, coverage in alpha; four
  /// times the memory). A8 only with UI/Default. Dev bridge "overlayfmt" switches it.</summary>
  internal static string Format = "A8";
  internal static string FormatNow => Format == "A8" && ShaderName == "UI/Default" ? "A8" : "WA";
  internal static bool FlipV;
  internal static string Last = "";
  /// <summary>What Draw draws: everything (after the stack), the colour inside the stack before the decals, or after the
  /// stack the paint on decals and the mask map for paint whose colour went in before the decals.</summary>
  internal enum Part { All, ColourInStack, AfterDecals }
  internal static Part Drawing = Part.All;

  static readonly string[] Shaders = { "UI/Default", "Sprites/Default", "Unlit/Transparent" };

  static bool Ready()
  {
    if (_material == null || _material.WasCollected)
    {
      foreach (var name in Shaders)
      {
        var sh = Shader.Find(name);
        if (sh != null && sh.isSupported)
        {
          _material = new Material(sh) { name = "DoW4Freehand_overlay" };
          Keep.Asset(_material);
          _metal = new Material(sh) { name = "DoW4Freehand_metal" };
          // ColorWriteMask: Red = 8.
          _metal.SetFloat("_ColorMask", MetalMask);
          Keep.Asset(_metal);
          Material Masked(string n, float mask)
          {
            var m = new Material(sh) { name = n };
            m.SetFloat("_ColorMask", mask);
            Keep.Asset(m);
            return m;
          }
          // ColorWriteMask: R 8, G 4, B 2, A 1.
          _tintR = Masked("DoW4Freehand_tintR", 8);
          _tintG = Masked("DoW4Freehand_tintG", 4);
          _tintB = Masked("DoW4Freehand_tintB", 2);
          _gloss = Masked("DoW4Freehand_gloss", GlossMask);
          ShaderName = name;
          Plugin.Logger.LogInfo("Freehand: overlay shader " + name);
          break;
        }
      }
      if (_material == null)
      {
        Last = "no alpha-blended shader found";
        return false;
      }
    }
    if (_quad == null || _quad.WasCollected || _quadFlip != FlipV)
    {
      _quadFlip = FlipV;
      _quad = new Mesh { name = "DoW4Freehand_quad" };
      _quad.vertices = new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0) };
      float v0 = FlipV ? 1 : 0, v1 = FlipV ? 0 : 1;
      _quad.uv = new[] { new Vector2(0, v0), new Vector2(1, v0), new Vector2(1, v1), new Vector2(0, v1) };
      _quad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
      // Both windings: no culling surprises whichever way the target is flipped.
      _quad.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
      _quad.bounds = new Bounds(Vector3.zero, Vector3.one * 4);
      Keep.Asset(_quad);
    }
    _props ??= new MaterialPropertyBlock();
    return true;
  }

  static bool _quadFlip;

  /// <summary>Draws the paint over the colour target the stack drew into; false when it can't.</summary>
  internal static bool Draw(CommandBuffer cmd, ModelPaint mp)
  {
    if (mp.Empty || !Ready())
    {
      return false;
    }
    foreach (var l in mp.Layers)
    {
      if (l.Dirty || l.Tex == null || l.Tex.WasCollected || l.TexFormat != FormatNow)
      {
        BakeHook.Upload(l, mp.Size, FormatNow);
      }
    }
    var primer = PrimerOf(mp.Primer, mp.PrimerKind);
    Texture? shades = null;
    if (mp.Primer && mp.PrimerCov != null && mp.PrimerKind is "zenithal" or "slapchop")
    {
      if (mp.PrimerDirty || mp.PrimerTex == null || mp.PrimerTex.WasCollected)
      {
        mp.PrimerTex = PrimerMap.Texture(mp.PrimerTex, mp.PrimerCov, mp.Size, mp.Size);
        mp.PrimerDirty = false;
      }
      shades = mp.PrimerTex;
    }
    var coats = mp.Layers.Select(l => new Coat(l.Tex!, new Color(l.R / 255f, l.G / 255f, l.B / 255f, 1f), l.Metal, l.Kind, l.OnDecal, l.Smooth)).ToList();
    // The selected stamp or fill: its outline over everything (drawn after the decals), not saved.
    if (StampRecords.OutlineFor(mp) is { } hl)
    {
      if (hl.Dirty || hl.Tex == null || hl.Tex.WasCollected || hl.TexFormat != FormatNow)
      {
        BakeHook.Upload(hl, mp.Size, FormatNow);
      }
      coats.Add(new Coat(hl.Tex!, new Color(hl.R / 255f, hl.G / 255f, hl.B / 255f, 1f), false, LayerKind.Paint, true));
    }
    return Draw(cmd, coats, primer, shades);
  }

  /// <summary>Paint redrawn in another level of detail's layout (battles).</summary>
  internal static bool Draw(CommandBuffer cmd, LodPaint lp) =>
    (lp.Layers.Count > 0 || lp.Primer != null) && Draw(cmd, lp.Layers, lp.Primer, lp.PrimerShades);

  /// <summary>One layer to draw: its coverage texture (white, coverage in alpha), colour, metal and kind.</summary>
  /// <summary>One coat to draw; Smooth -1: the coat's own sheen.</summary>
  internal readonly record struct Coat(Texture Tex, Color Colour, bool Metal, LayerKind Kind, bool OnDecal = false, float Smooth = -1);

  /// <summary>The primer's base colour (null: no primer). Zenithal and slapchop start black; their shades go on top.</summary>
  internal static Color? PrimerOf(bool on, string kind) => !on ? null : kind switch
  {
    "black" or "zenithal" or "slapchop" => new Color(0.035f, 0.035f, 0.04f, 1f),
    "white" => new Color(0.86f, 0.86f, 0.84f, 1f),
    _ => Plastic,
  };

  /// <summary>Primer, then each layer in painting order over the colour target (paint: an alpha-blended coat; tint:
  /// three channel passes that multiply; gloss: nothing), then the mask map: metal per paint layer, smoothness per
  /// gloss layer.</summary>
  static bool Draw(CommandBuffer cmd, List<Coat> layers, Color? primer, Texture? primerShades)
  {
    if (!Ready())
    {
      return false;
    }
    var targets = ModelRenderTexture._renderTargets;
    if (targets == null || targets.Length == 0)
    {
      Last = "no render targets";
      return false;
    }
    // The colour target only (the stack had all of them bound), with clip space = the target.
    // Inside the bake's stack (decals on top) the colour goes into the targets the stack has bound: binding others there
    // left the decals after it undrawn (Dec 10). The mask map follows after the stack (MaskOnly).
    var colour = true;
    var mask = Drawing != Part.ColourInStack;
    if (Drawing != Part.ColourInStack)
    {
      cmd.SetRenderTarget(targets[0]);
    }
    cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
    void Quad(Material m, Texture t, Color c)
    {
      _props!.Clear();
      _props.SetTexture("_MainTex", t);
      _props.SetColor("_Color", c);
      // An alpha-only texture samples black: white added, as Unity's UI does for font textures.
      var alphaOnly = t.TryCast<Texture2D>() is { } t2 && t2.format == TextureFormat.Alpha8;
      _props.SetVector("_TextureSampleAdd", alphaOnly ? new Vector4(1, 1, 1, 0) : Vector4.zero);
      cmd.DrawMesh(_quad!, Matrix4x4.identity, m, 0, 0, _props);
    }
    if (Drawing != Part.AfterDecals && primer is { } pc)
    {
      // The primer over the whole scheme (styles, decals, effects); the paint goes on top.
      Quad(_material!, Texture2D.whiteTexture, pc);
      if (primerShades != null)
      {
        // Zenithal and slapchop: white where light falls from above (and on edges), in the shades' alpha.
        Quad(_material!, primerShades, new Color(0.9f, 0.9f, 0.88f, 1f));
      }
    }
    int tints = 0, glosses = 0;
    // A texture the game destroyed anyway is left out rather than stopping the bake.
    layers = layers.Where(l => l.Tex != null).ToList();
    if (primerShades == null)
    {
      // Unity's == also says null for a destroyed texture: from here on it is a plain null.
      primerShades = null;
    }
    // Paint on decals after the decals (or last of all when the stack drew no decals of its own); the rest before them.
    var colourCoats = Drawing switch
    {
      Part.ColourInStack => layers.Where(l => !l.OnDecal).ToList(),
      Part.AfterDecals => layers.Where(l => l.OnDecal).ToList(),
      _ => layers.Where(l => !l.OnDecal).Concat(layers.Where(l => l.OnDecal)).ToList(),
    };
    foreach (var l in colour ? colourCoats : new List<Coat>())
    {
      switch (l.Kind)
      {
        case LayerKind.Paint:
          Quad(_material!, l.Tex, l.Colour);
          break;
        case LayerKind.Tint:
          // Black with alpha (1 - channel): under x (1 - (1 - channel) x coverage), a multiply by the colour. The
          // target blends in linear space, so the channels are taken linear (sRGB values tinted too weakly).
          Quad(_tintR!, l.Tex, new Color(0, 0, 0, 1 - Mathf.GammaToLinearSpace(l.Colour.r)));
          Quad(_tintG!, l.Tex, new Color(0, 0, 0, 1 - Mathf.GammaToLinearSpace(l.Colour.g)));
          Quad(_tintB!, l.Tex, new Color(0, 0, 0, 1 - Mathf.GammaToLinearSpace(l.Colour.b)));
          tints++;
          break;
        case LayerKind.Gloss:
          glosses++;
          break;
      }
    }
    if (mask && MaskTarget < targets.Length && _metal != null && _gloss != null)
    {
      // Mask map: metallic (plastic and acrylic paint aren't metal, metallic paints are) and smoothness (each coat has
      // its own sheen; gloss varnish makes it shiny). Tints change neither.
      cmd.SetRenderTarget(targets[MaskTarget]);
      if (primer != null)
      {
        Quad(_metal, Texture2D.whiteTexture, Color.black);
        Quad(_gloss, Texture2D.whiteTexture, Raw(PrimerSmooth));
      }
      foreach (var l in layers)
      {
        if (l.Kind == LayerKind.Paint)
        {
          Quad(_metal, l.Tex, l.Metal ? Color.white : Color.black);
          Quad(_gloss, l.Tex, Raw(l.Smooth >= 0 ? l.Smooth : l.Metal ? MetalSmooth : PaintSmooth));
        }
        else if (l.Kind == LayerKind.Gloss)
        {
          // Varnish: gloss, satin or matte (alpha blending sets any value, so matte lowers it too).
          Quad(_gloss, l.Tex, Raw(l.Smooth >= 0 ? l.Smooth : GlossSmooth));
        }
      }
    }
    // Every target bound again for whatever the bake does next.
    if (Drawing != Part.ColourInStack)
    {
      cmd.SetRenderTarget(targets, new RenderTargetIdentifier(BuiltinRenderTextureType.None));
    }
    Last = $"{layers.Count} layers ({tints} tint, {glosses} gloss) drawn with {ShaderName} on {targets.Length} targets{(primer != null ? ", primer" : "")}";
    return true;
  }
}
