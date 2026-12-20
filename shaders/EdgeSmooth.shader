// Edge smoothing for the Painter's bakes (DoW4Painter.InGame, StudioBake.cs): the one-texel stairs where two parts
// meet. The bake reads part ids point-sampled, so every border between two colours is a staircase one texel tall
// (research 2026-12-20_pixel-bleed). Drawn over one of the bake's DBuffers after the paint layers and before the game
// packs and compresses them, with a copy of that DBuffer in _DoW4EdgeSource and the model's part mask (APid, R and G =
// part and material in steps of 1/31) in _DoW4EdgeMask, both the bake's size.
// Per texel: each part in its 3 x 3 gets a blurred indicator (Gaussian, sigma 0.8, as the research's simulation), the
// texel is split into 4 x 4 samples, each sample goes to the part with the highest blurred value, and the texel becomes
// the mix of those parts' baked colours (each read from the nearest neighbour of that part). Straight borders stay
// as they are; stairs get the in-between shades the smoothed border passes through. Texels with no other part near
// (nearly all) are discarded, so they keep their exact bytes. Id 0 (part 0, material 0) is the empty texture space
// in the game's masks and never mixes.
// Built into the mod's AssetBundle by BuildBundles.cs (material "EdgeSmooth").
Shader "DoW4Painter/EdgeSmooth"
{
  SubShader
  {
    Tags { "RenderPipeline" = "HDRenderPipeline" }
    Pass
    {
      Name "EdgeSmooth"
      ZTest Always
      ZWrite Off
      Cull Off
      Blend Off

      HLSLPROGRAM
      #pragma vertex Vert
      #pragma fragment Frag
      #pragma target 4.5
      #pragma only_renderers d3d11 vulkan

      Texture2D<float4> _DoW4EdgeMask;
      Texture2D<float4> _DoW4EdgeSource;

      // exp(-1 / (2 * 0.8^2)): weight of a side neighbour; corners get its square.
      static const float W1 = 0.45783;
      // Where a part's colour is read from: sides first, then corners.
      static const int2 Near[8] = { int2(-1, 0), int2(1, 0), int2(0, -1), int2(0, 1), int2(-1, -1), int2(1, -1), int2(-1, 1), int2(1, 1) };

      float4 Vert(uint id : SV_VertexID) : SV_Position
      {
        // One triangle over the whole target, no matrices.
        float2 uv = float2((id << 1) & 2, id & 2);
        return float4(uv * 2 - 1, 0, 1);
      }

      int Id(int2 p, int2 size)
      {
        if (p.x < 0 || p.y < 0 || p.x >= size.x || p.y >= size.y)
        {
          return 0;
        }
        float4 m = _DoW4EdgeMask.Load(int3(p, 0));
        if (m.a < 0.5)
        {
          return 0;
        }
        return (int)round(m.r * 31) * 32 + (int)round(m.g * 31);
      }

      float K(int d)
      {
        return d == 0 ? 1 : W1;
      }

      float4 Frag(float4 pos : SV_Position) : SV_Target
      {
        int2 p = int2(pos.xy);
        uint mw, mh;
        _DoW4EdgeMask.GetDimensions(mw, mh);
        int2 size = int2((int)mw, (int)mh);

        // The 5 x 5 ids around the texel (index (dy + 2) * 5 + dx + 2); the 3 x 3 first, most texels stop there.
        int ids[25];
        [unroll] for (int i = 0; i < 25; i++)
        {
          ids[i] = 0;
        }
        [unroll] for (int y3 = -1; y3 <= 1; y3++)
        {
          [unroll] for (int x3 = -1; x3 <= 1; x3++)
          {
            ids[(y3 + 2) * 5 + x3 + 2] = Id(p + int2(x3, y3), size);
          }
        }
        int c = ids[12];
        // Up to three other parts of the 3 x 3, in reading order.
        int4 cand = int4(c, 0, 0, 0);
        [unroll] for (int j = 0; j < 9; j++)
        {
          int v = ids[(j / 3 + 1) * 5 + j % 3 + 1];
          if (v > 0 && v != cand.x && v != cand.y && v != cand.z && v != cand.w)
          {
            if (cand.y == 0)
            {
              cand.y = v;
            }
            else if (cand.z == 0)
            {
              cand.z = v;
            }
            else if (cand.w == 0)
            {
              cand.w = v;
            }
          }
        }
        if (c <= 0 || cand.y == 0)
        {
          discard;
        }
        [unroll] for (int y5 = -2; y5 <= 2; y5++)
        {
          [unroll] for (int x5 = -2; x5 <= 2; x5++)
          {
            if (abs(x5) == 2 || abs(y5) == 2)
            {
              ids[(y5 + 2) * 5 + x5 + 2] = Id(p + int2(x5, y5), size);
            }
          }
        }

        // Blurred indicator of each candidate at the texel and its 8 neighbours (index (qy + 1) * 3 + qx + 1).
        float4 F[9];
        [unroll] for (int qy = -1; qy <= 1; qy++)
        {
          [unroll] for (int qx = -1; qx <= 1; qx++)
          {
            float4 f = 0;
            [unroll] for (int dy = -1; dy <= 1; dy++)
            {
              [unroll] for (int dx = -1; dx <= 1; dx++)
              {
                int v = ids[(qy + dy + 2) * 5 + qx + dx + 2];
                // Empty slots (0) never count, or the empty texture space would win samples near the edges.
                f += K(dx) * K(dy) * float4(v == cand) * float4(cand > 0);
              }
            }
            F[(qy + 1) * 3 + qx + 1] = f;
          }
        }

        // 4 x 4 samples inside the texel, bilinear between texel centres; ties go to the texel's own part.
        float4 wins = 0;
        [unroll] for (int sy = 0; sy < 4; sy++)
        {
          [unroll] for (int sx = 0; sx < 4; sx++)
          {
            float oy = (sy + 0.5) / 4 - 0.5;
            float ox = (sx + 0.5) / 4 - 0.5;
            int iy = oy < 0 ? -1 : 1;
            int ix = ox < 0 ? -1 : 1;
            float ay = abs(oy);
            float ax = abs(ox);
            float4 v = (1 - ax) * (1 - ay) * F[4] + ax * (1 - ay) * F[4 + ix] + (1 - ax) * ay * F[4 + 3 * iy] + ax * ay * F[4 + 3 * iy + ix];
            if (v.x >= v.y && v.x >= v.z && v.x >= v.w)
            {
              wins.x += 1;
            }
            else if (v.y >= v.z && v.y >= v.w)
            {
              wins.y += 1;
            }
            else if (v.z >= v.w)
            {
              wins.z += 1;
            }
            else
            {
              wins.w += 1;
            }
          }
        }
        if (wins.x >= 16)
        {
          discard;
        }

        // Each part's baked colour from its nearest neighbour texel (sides first, then corners).
        float4 own = _DoW4EdgeSource.Load(int3(p, 0));
        float4 col = own * (wins.x / 16);
        [unroll] for (int k = 1; k < 4; k++)
        {
          int want = cand[k];
          float share = wins[k] / 16;
          if (share > 0)
          {
            int2 off = int2(0, 0);
            bool found = false;
            [unroll] for (int n = 0; n < 8; n++)
            {
              if (!found && ids[(Near[n].y + 2) * 5 + Near[n].x + 2] == want)
              {
                off = Near[n];
                found = true;
              }
            }
            col += share * (found ? _DoW4EdgeSource.Load(int3(p + off, 0)) : own);
          }
        }
        return col;
      }
      ENDHLSL
    }
  }
}
