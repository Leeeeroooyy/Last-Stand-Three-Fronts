// Полноэкранное затемнение тумана войны. Ставится в очередь из LastStand.Vision.FogOfWar (Render Graph).
// Мировая XZ восстанавливается по глубине сцены, яркость клетки берётся из глобальной текстуры _LS_FogTex
// (R8: 0 — не разведано, _LS_FogExploredLevel — разведано, 1 — видно сейчас).
// Лежит в папке Resources, чтобы гарантированно попадать в сборку игры (Shader.Find / Resources.Load).
Shader "Hidden/LastStand/FogOfWar"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        Pass
        {
            Name "FogOfWar"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_LS_FogTex);
            float4 _LS_FogBounds;        // xMin, zMin, 1/width, 1/height
            half4 _LS_FogUnexplored;     // a — сила затемнения
            half4 _LS_FogExplored;
            half _LS_FogExploredLevel;

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = input.texcoord.xy;
                half4 col = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, _BlitMipLevel);

                float depth = SampleSceneDepth(uv);
                // Небо и дальняя плоскость не затемняются.
                #if UNITY_REVERSED_Z
                    if (depth <= 1e-5)
                        return col;
                #else
                    if (depth >= 1.0 - 1e-5)
                        return col;
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1, depth);
                #endif

                float3 positionWS = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                float2 fogUv = (positionWS.xz - _LS_FogBounds.xy) * _LS_FogBounds.zw;
                half light = SAMPLE_TEXTURE2D_LOD(_LS_FogTex, sampler_LinearClamp, fogUv, 0).r;

                half level = clamp(_LS_FogExploredLevel, 0.001, 0.999);
                half toExplored = saturate(light / level);                    // 0 не разведано → 1 разведано
                half toVisible = saturate((light - level) / (1.0 - level));   // разведано → видно
                half4 dark = lerp(_LS_FogUnexplored, _LS_FogExplored, toExplored);
                col.rgb = lerp(col.rgb, dark.rgb, dark.a * (1.0 - toVisible));
                return col;
            }
            ENDHLSL
        }
    }
}
