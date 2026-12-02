// Shades submerged obstacles with procedural bark and water-worn wood variation in the VR experiment.
Shader "Manatee/Experiment Driftwood"
{
    Properties
    {
        _Bark ("Bark", Color) = (0.26, 0.17, 0.10, 1)
        _Worn ("Water-worn wood", Color) = (0.50, 0.39, 0.26, 1)
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Bark, _Worn;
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
                float3 local : TEXCOORD2;
                float fog : TEXCOORD3;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.local = input.positionOS;
                output.fog = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 p = input.local;
                float knot = sin(p.x * 4.2 + sin(p.z * 9.7)) * sin(p.y * 6.8 - p.x * 2.7);
                float fibres = (sin(p.z * 69.0 + p.y * 17.0 + 1.3 * knot) +
                    0.62 * sin(p.y * 37.0 - p.z * 57.0 + p.x * 2.1) + 0.51 * sin(p.z * 143.0 + p.x * 4.3));
                float fissures = smoothstep(0.6, 1.6, fibres);
                float worn = smoothstep(-0.6, 0.95, knot + fibres * 0.34);
                float3 n = normalize(input.normalWS);
                Light sun = GetMainLight();
                float diffuse = saturate(dot(n, sun.direction));
                float3 pWorld = input.positionWS;
                float filaments = sin(pWorld.x * 5.3 + sin(pWorld.z * 4.2) - _Time.y) *
                    sin(pWorld.z * 5.2 - pWorld.x * 2.4 + _Time.y);
                float caustic = exp(-18.0 * abs(filaments)) * saturate(n.y) * 0.12;
                float3 wood = lerp(_Bark.rgb, _Worn.rgb, worn) * (1.0 - fissures * 0.37);
                float3 light = 0.50 + 0.55 * diffuse * sun.color;
                return half4(MixFog(wood * light + caustic * half3(0.43, 0.69, 0.61), input.fog), 1.0);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
    }
}
