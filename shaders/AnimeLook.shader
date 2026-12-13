// Cel-shaded "anime" looks for the Painter (Studio, Light section): full-screen HDRP custom passes that blend onto the
// picture instead of reading it (in this game a custom pass reads the camera colour as black at every injection point
// tried, Dec 11; depth and normals read fine).
// - Pass "AnimeLook" (multiply): the key light's shading in bands (normal buffer . _LightDir, set by the mod from the
//   scene's main directional light; each pixel times banded / smooth, so the paint keeps its colours), dark ink
//   outlines where depth or surface direction jumps, and with _Halftone comic dots in the shadow bands.
// - Pass "AnimeRim" (add): a rim of light along the silhouette (surface turned away from the camera).
// Both act only inside the boxes the mod sends (the unit on show and parade copies, world space), so the ground and
// sky stay as they are; _BoxCount 0 means the whole picture.
// - Pass "Backdrop" (replace, after post-processing): the photo studio's plain background. Where nothing was drawn
//   (sky depth) the picture becomes _FillColor, untouched by exposure, colour grading or vignette, for keying out.
// Built into the mod's AssetBundle by BuildBundles.cs with Unity 6000.3.23f1 + HDRP (the game's versions); loaded by
// DoW4Painter.InGame's Studio.Anime.
Shader "DoW4Painter/AnimeLook"
{
  Properties
  {
    _Bands ("Light bands", Float) = 3
    _BandSoftness ("Band edge softness", Range(0, 0.5)) = 0.06
    _Ambient ("Light in shadow", Range(0, 1)) = 0.45
    _Ink ("Outline darkness (multiplier)", Range(0, 1)) = 0.15
    _OutlineWidth ("Outline width (pixels)", Float) = 1.5
    _DepthEdge ("Depth edge (relative)", Float) = 0.015
    _NormalEdge ("Normal edge", Float) = 0.35
    _LightDir ("Direction to the key light (world)", Vector) = (0.3, 0.8, 0.5, 0)
    _Halftone ("Comic dots in shadow", Range(0, 1)) = 0
    _DotSize ("Comic dot grid (pixels)", Float) = 7
    _RimColor ("Rim light colour", Color) = (1, 0.85, 0.6, 1)
    _RimStrength ("Rim light", Float) = 0
    _RimPower ("Rim light tightness", Float) = 4
    _Strength ("Strength", Range(0, 1)) = 1
    _FillColor ("Backdrop colour", Color) = (0, 0.69, 0.25, 1)
  }

  HLSLINCLUDE

  #pragma vertex Vert
  #pragma target 4.5
  #pragma only_renderers d3d11 vulkan

  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"
  #include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/NormalBuffer.hlsl"

  float _Bands;
  float _BandSoftness;
  float _Ambient;
  float _Ink;
  float _OutlineWidth;
  float _DepthEdge;
  float _NormalEdge;
  float4 _LightDir;
  float _Halftone;
  float _DotSize;
  float4 _RimColor;
  float _RimStrength;
  float _RimPower;
  float _Strength;
  float4 _BoxMin[128];
  float4 _BoxMax[128];
  float _BoxCount;
  float _ScreenBoxes;
  float _ScreenFlipY;
  float4x4 _ModInvViewProj;
  float4 _FillColor;

  float EyeDepth(float2 px)
  {
    return LinearEyeDepth(LoadCameraDepth(px), _ZBufferParams);
  }

  float3 Normal(float2 px)
  {
    NormalData n;
    DecodeFromNormalBuffer(px, n);
    return n.normalWS;
  }

  // The pixel's surface lies on one of the models (inside one of the boxes), or there are no boxes.
  // With _ScreenBoxes the boxes are screen rectangles in pixels (x, y) with a range of eye depth (z), made by the mod
  // each frame from the world boxes (battles, Dec 13: the world position rebuilt from the depth didn't match the
  // battle camera's models); _ScreenFlipY counts y from the other edge.
  bool OnModel(float3 positionAbsWS, float2 px)
  {
    if (_BoxCount < 0.5)
    {
      return true;
    }
    float3 p = positionAbsWS;
    if (_ScreenBoxes > 1.5)
    {
      // The world position from the mod's own inverse view-projection of the camera (battles).
      float2 ndc = float2(px.x / _ScreenSize.x * 2 - 1, _ScreenFlipY > 0.5 ? 1 - px.y / _ScreenSize.y * 2 : px.y / _ScreenSize.y * 2 - 1);
      float4 w = mul(_ModInvViewProj, float4(ndc, LoadCameraDepth(px), 1));
      p = w.xyz / w.w;
    }
    else if (_ScreenBoxes > 0.5)
    {
      p = float3(px.x, _ScreenFlipY > 0.5 ? _ScreenSize.y - px.y : px.y, EyeDepth(px));
    }
    [loop]
    for (int i = 0; i < 128; i++)
    {
      if (i >= (int)_BoxCount)
      {
        break;
      }
      if (all(p >= _BoxMin[i].xyz) && all(p <= _BoxMax[i].xyz))
      {
        return true;
      }
    }
    return false;
  }

  // 0 inside a surface, 1 on an edge: the four neighbours' depth (relative to this pixel's) and surface direction.
  float Edge(float2 px, float d, float3 n)
  {
    float w = _OutlineWidth;
    float2 o[4] = { float2(w, 0), float2(-w, 0), float2(0, w), float2(0, -w) };
    float depthJump = 0;
    float normalJump = 0;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
      float2 q = clamp(px + o[i], float2(0, 0), _ScreenSize.xy - 1);
      depthJump = max(depthJump, abs(EyeDepth(q) - d) / max(d, 0.01));
      normalJump = max(normalJump, 1 - saturate(dot(Normal(q), n)));
    }
    return saturate(max(step(_DepthEdge, depthJump), step(_NormalEdge, normalJump)));
  }

  // The pixel's place in the world; false for the sky.
  bool Surface(float2 px, out PositionInputs pos)
  {
    float raw = LoadCameraDepth(px);
    pos = GetPositionInput(px, _ScreenSize.zw, raw, UNITY_MATRIX_I_VP, UNITY_MATRIX_V);
    return raw > 0.0000001;
  }

  float4 Shade(Varyings varyings) : SV_Target
  {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(varyings);
    float2 px = varyings.positionCS.xy;
    PositionInputs pos;
    if (!Surface(px, pos) || !OnModel(GetAbsolutePositionWS(pos.positionWS), px))
    {
      return float4(1, 1, 1, 1);
    }
    float d = EyeDepth(px);
    float3 n = Normal(px);
    // Smooth light as the scene roughly has it (ambient + direct), and the same rounded into bands.
    float s = saturate(dot(n, normalize(_LightDir.xyz)));
    float bands = max(_Bands, 1);
    float scaled = s * bands;
    float t = smoothstep(0.5 - _BandSoftness, 0.5 + _BandSoftness, frac(scaled));
    float q = saturate((floor(scaled) + t) / bands);
    float smooth = lerp(_Ambient, 1, s);
    float banded = lerp(_Ambient, 1, q);
    float f = clamp(banded / max(smooth, 0.05), 0.4, 1.6);
    // Comic dots: a grid of dots, bigger the deeper the shadow band.
    if (_Halftone > 0)
    {
      float2 cell = frac(px / max(_DotSize, 2)) - 0.5;
      float radius = 0.5 * saturate(1 - q) * 1.2;
      float dotMask = 1 - smoothstep(radius - 0.08, radius + 0.08, length(cell));
      f *= lerp(1, 0.55, dotMask * _Halftone);
    }
    // Outlines: a dark ink of the colour under them.
    f = lerp(f, _Ink, Edge(px, d, n));
    f = lerp(1, f, _Strength);
    return float4(f, f, f, 1);
  }

  float4 Rim(Varyings varyings) : SV_Target
  {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(varyings);
    float2 px = varyings.positionCS.xy;
    PositionInputs pos;
    if (_RimStrength <= 0 || !Surface(px, pos) || !OnModel(GetAbsolutePositionWS(pos.positionWS), px))
    {
      return float4(0, 0, 0, 0);
    }
    float3 n = Normal(px);
    float3 v = GetWorldSpaceNormalizeViewDir(pos.positionWS);
    float rim = pow(1 - saturate(dot(n, v)), max(_RimPower, 0.5));
    // Not scaled by GetCurrentExposureMultiplier(): it reads 0 in this pass (Dec 11, no rim at any strength).
    return float4(_RimColor.rgb * rim * _RimStrength * _Strength, 0);
  }

  // The studio background: only where no surface was drawn.
  float4 Backdrop(Varyings varyings) : SV_Target
  {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(varyings);
    if (LoadCameraDepth(varyings.positionCS.xy) > 0.0000001)
    {
      discard;
    }
    return float4(_FillColor.rgb, 1);
  }

  ENDHLSL

  SubShader
  {
    Tags { "RenderPipeline" = "HDRenderPipeline" }
    Pass
    {
      Name "AnimeLook"
      ZWrite Off
      ZTest Always
      Blend DstColor Zero
      Cull Off

      HLSLPROGRAM
      #pragma fragment Shade
      ENDHLSL
    }
    Pass
    {
      Name "AnimeRim"
      ZWrite Off
      ZTest Always
      Blend One One
      Cull Off

      HLSLPROGRAM
      #pragma fragment Rim
      ENDHLSL
    }
    Pass
    {
      Name "Backdrop"
      ZWrite Off
      ZTest Always
      Blend Off
      Cull Off

      HLSLPROGRAM
      #pragma fragment Backdrop
      ENDHLSL
    }
  }
  Fallback Off
}
