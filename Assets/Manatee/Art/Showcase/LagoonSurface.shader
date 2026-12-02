// Composites the showcase water over URP depth and opaque textures for depth tint and reflections.
Shader "Manatee/Lagoon Surface"
{
    Properties
    {
        _Shallow ("Clear water", Color) = (0.20, 0.65, 0.58, 1)
        _Deep ("Deep water", Color) = (0.04, 0.31, 0.39, 1)
        _ReflectionTint ("Reflection tint", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Pass
        {
            Name "Surface"
            Cull Off
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow, _Deep, _ReflectionTint;
            CBUFFER_END

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            float Wave(float2 position, float2 direction, float frequency, float speed)
            {
                return dot(position, direction) * frequency + _Time.y * speed;
            }

            Varyings Vertex(Attributes input)
            {
                Varyings output;
                float3 p = TransformObjectToWorld(input.positionOS);
                p.y += sin(Wave(p.xz, float2(0.85, 0.53), 2.1, 1.21)) * 0.032;
                p.y += sin(Wave(p.xz, float2(-0.39, 0.92), 3.7, -1.53)) * 0.019;
                output.positionWS = p;
                output.positionCS = TransformWorldToHClip(p);
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                float3 p = input.positionWS;
                float3 view = normalize(_WorldSpaceCameraPos - p);
                float side = _WorldSpaceCameraPos.y > p.y ? 1.0 : -1.0;
                float a = Wave(p.xz, float2(0.85, 0.53), 2.1, 1.21);
                float b = Wave(p.xz, float2(-0.39, 0.92), 3.7, -1.53);
                float c = Wave(p.xz, float2(0.61, -0.79), 9.5, 3.2);
                float d = Wave(p.xz, float2(0.97, 0.24), 16.0, -2.2);
                float2 slope = cos(a) * float2(0.063, 0.039) + cos(b) * float2(-0.026, 0.061) +
                    cos(c) * float2(0.028, -0.036) + cos(d) * float2(0.024, 0.007);
                float3 normal = side * normalize(float3(-slope.x, 1.0, -slope.y));
                float fresnel = 0.035 + 0.965 * pow(1.0 - saturate(dot(view, normal)), 4.4);
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float eyeDepth = -TransformWorldToView(p).z;
                float thickness = max(0, LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams) - eyeDepth);
                float2 refractedUV = saturate(uv + slope * 0.018 * saturate(thickness * 0.45));
                float refractedDepth = LinearEyeDepth(SampleSceneDepth(refractedUV), _ZBufferParams);
                float3 scene = SampleSceneColor(refractedDepth > eyeDepth ? refractedUV : uv);
                float absorption = saturate(1.0 - exp(-thickness * 0.23));
                float3 water = lerp(_Shallow.rgb, _Deep.rgb, absorption);
                float3 transmission = lerp(scene, water, side > 0.0 ? absorption * 0.78 + 0.055 : 0.12);
                float3 reflectionDir = reflect(-view, normal);
                float elevation = smoothstep(0.0, 0.69, abs(reflectionDir.y));
                float3 sky = lerp(float3(0.66, 0.84, 0.87), float3(0.26, 0.53, 0.72), elevation);
                float3 reflection = side > 0.0 ? sky * _ReflectionTint.rgb : lerp(_Deep.rgb, _Shallow.rgb, 0.34);
                float spec = pow(saturate(dot(reflectionDir, GetMainLight().direction)), 108.0) * 0.95;
                float patterns = 0.035 * saturate(sin(a + sin(c) * 0.4) + sin(b) - 1.0);
                float foam = side > 0.0 ? (1.0 - smoothstep(0.045, 0.3, thickness)) *
                    smoothstep(0.48, 0.88, sin(c + sin(a) * 1.4) * 0.5 + 0.5) * 0.52 : 0.0;
                float3 finalColor = lerp(transmission, reflection, fresnel * (side > 0.0 ? 0.80 : 0.73));
                return half4(finalColor + (spec + patterns + foam) * float3(1.0, 0.91, 0.72), 1.0);
            }
            ENDHLSL
        }
    }
}
