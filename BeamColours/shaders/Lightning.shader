// Lightning arcs for Beam Colours (NecronGlow.Lightning): the Necron scarab buff's crackles drawn again in an army's
// glow colour. The game's own crackles come from a VFX Graph whose colour is fixed inside the effect, so the mod hides
// their output (blend state) and draws its own arcs as LineRenderers with this material.
// Additive, unlit, no depth write. The LineRenderer gives each arc's colour and fade in its vertex colour (RGB: the
// army colour, A: fade); _Intensity makes it HDR. Across the strip (uv.y) a soft glow with a white-hot core.
// Built into the AssetBundle "dow4-beamcolours" by mod/shaders/BuildBundles.cs with Unity 6000.3.23f1 + HDRP 17.3
// (the game's versions).
Shader "DoW4BeamColours/Lightning"
{
  Properties
  {
    _Intensity ("Glow intensity (HDR)", Float) = 6
    _CoreWhite ("White in the core", Range(0, 1)) = 0.55
    _CoreWidth ("Core width", Range(0.02, 1)) = 0.3
  }

  SubShader
  {
    Tags { "RenderPipeline" = "HDRenderPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" "IgnoreProjector" = "True" }

    Pass
    {
      Name "ForwardOnly"
      Tags { "LightMode" = "ForwardOnly" }
      Blend One One
      ZWrite Off
      ZTest LEqual
      Cull Off

      HLSLPROGRAM
      #pragma vertex Vert
      #pragma fragment Frag
      #pragma target 4.5
      #pragma only_renderers d3d11 vulkan

      #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
      #include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"

      CBUFFER_START(UnityPerMaterial)
      float _Intensity;
      float _CoreWhite;
      float _CoreWidth;
      CBUFFER_END

      struct Attributes
      {
        float3 positionOS : POSITION;
        float2 uv : TEXCOORD0;
        float4 color : COLOR;
      };

      struct Varyings
      {
        float4 positionCS : SV_POSITION;
        float2 uv : TEXCOORD0;
        float4 color : COLOR;
      };

      Varyings Vert(Attributes input)
      {
        Varyings o;
        float3 positionWS = TransformObjectToWorld(input.positionOS);
        o.positionCS = TransformWorldToHClip(positionWS);
        o.uv = input.uv;
        o.color = input.color;
        return o;
      }

      float4 Frag(Varyings input) : SV_Target
      {
        float across = abs(input.uv.y * 2.0 - 1.0);
        float glow = saturate(1.0 - across);
        glow *= glow;
        float core = saturate(1.0 - across / _CoreWidth);
        float3 c = input.color.rgb * glow + lerp(input.color.rgb, float3(1.0, 1.0, 1.0), _CoreWhite) * core;
        c *= _Intensity * input.color.a * GetCurrentExposureMultiplier();
        return float4(c, 1.0);
      }
      ENDHLSL
    }
  }
}
