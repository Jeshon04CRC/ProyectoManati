// Draws the translucent VR water surface. The breathing controller updates the ripple origin.
Shader "Manatee/Experiment Surface"
{
    Properties
    {
        _Shallow ("Foam and sky", Color) = (0.56, 0.91, 0.81, 1)
        _Deep ("Water reflection", Color) = (0.09, 0.43, 0.46, 1)
        _RippleOrigin ("Breathing ripple", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-40" "RenderType"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow, _Deep;
                float4 _RippleOrigin;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 p = TransformObjectToWorld(input.positionOS);
                p.y += 0.045 * sin(dot(p.xz, float2(1.3, 1.0)) + _Time.y * 1.3);
                p.y += 0.019 * sin(dot(p.xz, float2(2.0, -2.9)) - _Time.y * 1.8);
                output.positionWS = p;
                output.positionCS = TransformWorldToHClip(p);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 p = input.positionWS;
                float3 view = normalize(GetCameraPositionWS() - p);
                float a = dot(p.xz, float2(1.3, 1.0)) + _Time.y * 1.3;
                float b = dot(p.xz, float2(2.0, -2.9)) - _Time.y * 1.8;
                float c = dot(p.xz, float2(7.3, 4.9)) + _Time.y * 2.1;
                float d = dot(p.xz, float2(-2.9, 10.2)) - _Time.y * 1.9;
                float2 slope = cos(a) * float2(0.068, 0.047) + cos(b) * float2(0.024, -0.045) +
                    cos(c) * float2(0.036, 0.024) + cos(d) * float2(-0.018, 0.044);
                float3 normal = normalize(float3(-slope.x, 1.0, -slope.y)) * (view.y >= 0 ? 1.0 : -1.0);
                float grazing = pow(1.0 - saturate(dot(normal, view)), 2.8);
                float bend = 0.64 * sin(p.x * 0.49 - p.z * 0.71 + _Time.y * 0.32);
                float crests = smoothstep(0.71, 0.93,
                    sin(a + bend + 0.23 * sin(c)) * cos(b * 0.71 - bend + 0.18 * sin(d)));
                float sun = pow(saturate(dot(reflect(-view, normal), normalize(float3(-0.35, -0.83, 0.25)))), 85.0);
                float age = max(0.0, _Time.y - _RippleOrigin.z);
                float radius = distance(p.xz, _RippleOrigin.xy);
                float ring = exp(-54.0 * abs(radius - age * 0.9)) +
                    0.65 * exp(-46.0 * abs(radius - age * 0.9 + 0.26));
                ring *= _RippleOrigin.w * smoothstep(0.05, 0.34, age) * (1.0 - smoothstep(1.0, 2.8, age));
                half3 color = lerp(_Shallow.rgb, _Deep.rgb, 0.20 + 0.66 * grazing);
                color += 0.18 * crests + 0.52 * sun + ring * half3(0.57, 0.74, 0.58);
                float alpha = saturate(0.20 + 0.65 * grazing + 0.15 * crests + sun * 0.43 + ring * 0.54);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
