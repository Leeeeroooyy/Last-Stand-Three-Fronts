// Стилизованная вода для URP: волны из процедурного шума, преломление (Opaque Texture),
// цвет по глубине (Depth Texture), пена у берега, размытое отражение окружения
// с ограничением яркости (нет «наклеенного» диска солнца), блики солнца на волнах и тени.
// Требует в URP Asset включённых Depth Texture и Opaque Texture.
Shader "LastStand/StylizedWater"
{
    Properties
    {
        [Header(Color)]
        _ShallowColor ("Shallow Color", Color) = (0.27, 0.55, 0.6, 1)
        _DeepColor ("Deep Color", Color) = (0.06, 0.24, 0.36, 1)
        _DepthMax ("Depth To Full Color (m)", Float) = 1.2
        _Clarity ("Clarity (shallow see-through)", Range(0, 1)) = 0.55

        [Header(Waves)]
        _WaveScale ("Wave Scale", Float) = 0.35
        _WaveSpeed ("Wave Speed", Float) = 0.45
        _WaveStrength ("Wave Normal Strength", Range(0, 2)) = 0.55
        _FlowDirection ("Flow Direction (XZ)", Vector) = (0.7, -0.7, 0, 0)

        [Header(Reflection)]
        _ReflectionStrength ("Reflection Strength", Range(0, 1)) = 0.4
        _ReflectionRoughness ("Reflection Blur", Range(0, 1)) = 0.5
        _ReflectionMax ("Reflection Max Brightness", Float) = 0.65
        _FresnelPower ("Fresnel Power", Float) = 4

        [Header(Sun Glints)]
        _SpecularPower ("Glint Sharpness", Float) = 420
        _SpecularIntensity ("Glint Intensity", Float) = 0.9

        [Header(Refraction)]
        _RefractionStrength ("Refraction Strength", Range(0, 0.1)) = 0.025

        [Header(Foam)]
        _FoamColor ("Foam Color", Color) = (0.92, 0.96, 0.95, 0.85)
        _FoamDepth ("Foam Depth (m)", Float) = 0.15
        _FoamScale ("Foam Noise Scale", Float) = 2.2

        [Header(Shadows)]
        _ShadowStrength ("Shadow Strength on Water", Range(0, 1)) = 0.55
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "Water"
            Tags { "LightMode" = "UniversalForward" }

            // Цвет под водой берётся из Opaque Texture и смешивается в шейдере сам.
            Blend One Zero
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            // Вода прозрачная: тени берём из карты теней, а не из screen-space текстуры.
            #define _SURFACE_TYPE_TRANSPARENT 1

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                float _DepthMax;
                half _Clarity;
                float _WaveScale;
                float _WaveSpeed;
                half _WaveStrength;
                float4 _FlowDirection;
                half _ReflectionStrength;
                half _ReflectionRoughness;
                half _ReflectionMax;
                half _FresnelPower;
                half _SpecularPower;
                half _SpecularIntensity;
                half _RefractionStrength;
                half4 _FoamColor;
                float _FoamDepth;
                float _FoamScale;
                half _ShadowStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
                half fogFactor : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.screenPos = ComputeScreenPos(pos.positionCS);
                o.fogFactor = ComputeFogFactor(pos.positionCS.z);
                return o;
            }

            // Хеш без sin (Dave Hoskins) — стабилен на больших координатах.
            float2 Hash22(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return -1.0 + 2.0 * frac((p3.xx + p3.yz) * p3.zy);
            }

            // Градиентный шум, значения примерно в [-0.7, 0.7].
            float GradientNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = dot(Hash22(i), f);
                float b = dot(Hash22(i + float2(1, 0)), f - float2(1, 0));
                float c = dot(Hash22(i + float2(0, 1)), f - float2(0, 1));
                float d = dot(Hash22(i + float2(1, 1)), f - float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float WaveHeight(float2 p, float t)
            {
                float2 flow = _FlowDirection.xy;
                float h = GradientNoise(p * _WaveScale + flow * (t * _WaveSpeed));
                h += 0.55 * GradientNoise(p * (_WaveScale * 2.3) - flow.yx * (t * _WaveSpeed * 1.3) + 17.3);
                h += 0.25 * GradientNoise(p * (_WaveScale * 5.1) + flow * (t * _WaveSpeed * 2.1) - 41.7);
                return h;
            }

            float3 WaveNormal(float2 p, float t)
            {
                const float e = 0.08;
                float hx = WaveHeight(p + float2(e, 0), t) - WaveHeight(p - float2(e, 0), t);
                float hz = WaveHeight(p + float2(0, e), t) - WaveHeight(p - float2(0, e), t);
                float k = _WaveStrength / (2.0 * e) * 0.1;
                return normalize(float3(-hx * k, 1.0, -hz * k));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float t = _Time.y;
                float3 positionWS = input.positionWS;
                float3 normalWS = WaveNormal(positionWS.xz, t);
                float3 viewDirWS = normalize(GetWorldSpaceViewDir(positionWS));

                // Глубина воды под пикселем.
                float2 screenUV = input.screenPos.xy / input.screenPos.w;
                float surfaceEye = input.screenPos.w;
                float sceneEye = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float waterDepth = max(0.0, sceneEye - surfaceEye);

                // Преломление; если под смещённой точкой предмет ближе поверхности — без смещения.
                float2 refrUV = screenUV + normalWS.xz * _RefractionStrength * saturate(waterDepth);
                float refrEye = LinearEyeDepth(SampleSceneDepth(refrUV), _ZBufferParams);
                if (refrEye < surfaceEye) refrUV = screenUV;
                else waterDepth = max(0.0, refrEye - surfaceEye);
                half3 refraction = SampleSceneColor(refrUV);

                half depth01 = saturate(waterDepth / max(0.01, _DepthMax));
                half3 waterColor = lerp(_ShallowColor.rgb, _DeepColor.rgb, depth01);
                // На мелководье сквозь воду видно дно, на глубине — только цвет воды.
                half seeThrough = _Clarity * (1.0 - depth01);
                half3 body = lerp(waterColor, refraction * _ShallowColor.rgb * 1.4, seeThrough);

                // Солнце и тени.
                float4 shadowCoord = TransformWorldToShadowCoord(positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half shadow = lerp(1.0, mainLight.shadowAttenuation, _ShadowStrength);
                half3 ambient = SampleSH(normalWS);
                half ndl = saturate(dot(normalWS, mainLight.direction));
                body *= (ambient + mainLight.color * (0.35 + 0.65 * ndl)) * shadow;

                // Размытое отражение окружения, яркость ограничена — без чёткого диска солнца.
                half3 reflDir = reflect(-viewDirWS, normalWS);
                half3 reflection = GlossyEnvironmentReflection(reflDir, _ReflectionRoughness, 1.0);
                reflection = min(reflection, _ReflectionMax.xxx);
                half fresnel = pow(1.0 - saturate(dot(normalWS, viewDirWS)), _FresnelPower);
                half reflAmount = saturate(_ReflectionStrength * (0.15 + 0.85 * fresnel));
                half3 color = lerp(body, reflection * lerp(0.6, 1.0, shadow), reflAmount);

                // Блики солнца на гребнях волн (в тени гаснут).
                half3 halfDir = normalize(mainLight.direction + viewDirWS);
                half glint = pow(saturate(dot(normalWS, halfDir)), _SpecularPower) * _SpecularIntensity;
                color += glint * mainLight.color * mainLight.shadowAttenuation;

                // Пена у берега и камней.
                float foamNoise = GradientNoise(positionWS.xz * _FoamScale + _FlowDirection.xy * t * 0.3) * 0.5 + 0.5;
                half foamEdge = 1.0 - saturate(waterDepth / max(0.01, _FoamDepth));
                half foam = smoothstep(foamNoise - 0.08, foamNoise + 0.08, foamEdge);
                color = lerp(color, _FoamColor.rgb * (ambient + mainLight.color * shadow), foam * _FoamColor.a);

                color = MixFog(color, input.fogFactor);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
