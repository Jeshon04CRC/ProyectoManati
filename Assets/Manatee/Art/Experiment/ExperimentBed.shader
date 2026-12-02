// Shades the VR experiment bed using depth tint, sediment variation and animated underwater caustics.
Shader "Manatee/Experiment Bed"
{
    Properties
    {
        _WaterLevel ("Water level", Float) = 5.2
        _SedimentTint ("Sediment tint", Color) = (1, 1, 1, 1)
        _CausticTint ("Caustic tint", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _WaterLevel;
                half4 _SedimentTint, _CausticTint;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half fog : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vertex(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.fog = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 p = input.positionWS;
                float2 uv = p.xz;
                float fleck = 0.5 + 0.5 * sin(uv.x * 87.2 + cos(uv.y * 41.7)) * cos(uv.y * 73.1 + sin(uv.x * 57.2));
                float ripple = sin(uv.x * 4.7 + uv.y * 1.9 + sin(uv.y * 1.41) * 1.2);
                float clouds = sin(p.x * 0.73 + sin(p.z * 0.48)) * cos(p.z * 0.67) * 0.5 + 0.5;
                float3 sand = lerp(float3(0.37, 0.40, 0.28), float3(0.70, 0.65, 0.49), clouds);
                float bank = smoothstep(_WaterLevel + 0.25, _WaterLevel + 2.0, p.y);
                float3 bankColor = lerp(float3(0.17, 0.29, 0.19), float3(0.45, 0.49, 0.27), clouds);
                float3 baseColor = lerp(sand, bankColor, bank) * (0.92 + 0.06 * ripple + 0.10 * fleck) * _SedimentTint.rgb;
                float depth = max(0, _WaterLevel - p.y);
                float2 causticUV = uv * 2.6 + float2(_Time.y * 0.22, _Time.y * -0.12);
                float lattice = sin(causticUV.x + sin(causticUV.y * 1.3) * 1.1) *
                    cos(causticUV.y * 1.2 + sin(causticUV.x * 1.4) * 1.35);
                float glint = exp(-abs(lattice) * 18.0) * exp(-depth * 0.19) * step(0.02, depth);
                Light sun = GetMainLight();
                float lambert = saturate(dot(normalize(input.normalWS), sun.direction));
                float3 lit = baseColor * (0.53 + lambert * sun.color * 0.56);
                lit = lit * lerp(float3(1, 1, 1), float3(0.48, 0.76, 0.77), saturate(depth / 7.0));
                lit += glint * float3(0.21, 0.32, 0.26) * _CausticTint.rgb;
                return half4(MixFog(lit, input.fog), 1.0);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}

