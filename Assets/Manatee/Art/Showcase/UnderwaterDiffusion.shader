// Samples opaque color and depth before the water pass to add underwater blur and suspended sediment.
Shader "Manatee/Underwater Diffusion"
{
    Properties
    {
        _WaterLevel ("Water level", Float) = 5.2
        _Softness ("Blur at 1080p (pixels)", Range(0, 16)) = 10
        _Distortion ("Refraction at 1080p (pixels)", Range(0, 8)) = 0
        _Veil ("Suspended sediment", Range(0, 0.70)) = 0.32
        _HazeTint ("Sediment color", Color) = (0.27, 0.36, 0.24, 1)
    }
    SubShader
    {
        // Read the already drawn opaque objects; the water surface still composites over this pass.
        Tags
        {
            "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-30"
            "RenderType"="Transparent" "DisableBatching"="True"
        }
        Pass
        {
            Name "Underwater Diffusion"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _WaterLevel, _Softness, _Veil, _Distortion;
                half4 _HazeTint;
            CBUFFER_END

            float4 Vertex(float3 positionOS : POSITION) : SV_POSITION
            {
                return float4(positionOS.xy * 2.0, 0.5, 1.0);
            }

            half4 Fragment(float4 positionCS : SV_POSITION) : SV_Target
            {
                // Place the mesh near the recording camera's near plane.
                float3 emitter = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
                clip(0.42 - distance(_WorldSpaceCameraPos, emitter));
                float submerged = 1.0 - smoothstep(_WaterLevel - 0.75, _WaterLevel - 0.05, _WorldSpaceCameraPos.y);
                clip(submerged - 0.001);
                float2 uv = GetNormalizedScreenSpaceUV(positionCS);
                float depth = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                float waterPath = smoothstep(1.0, 11.5, depth);
                float2 stepSize = float2(_ScaledScreenParams.y / _ScaledScreenParams.x, 1.0) *
                    (submerged * waterPath / 1080.0);
                if (_Distortion > 0.0)
                {
                    float phase = _Time.y;
                    float2 ripple = float2(sin(uv.y * 26.0 + phase * 1.2 + sin(uv.x * 9.0 - phase * 0.65)),
                        sin(uv.x * 19.0 - phase * 0.9 + sin(uv.y * 8.0 + phase * 0.7)));
                    uv = saturate(uv + stepSize * _Distortion * ripple);
                }
                float2 delta = stepSize * _Softness;
                float2 x = float2(delta.x, 0.0);
                float2 y = float2(0.0, delta.y);
                float3 color = SampleSceneColor(uv) * 0.32;
                color += (SampleSceneColor(saturate(uv + x)) + SampleSceneColor(saturate(uv - x)) +
                    SampleSceneColor(saturate(uv + y)) + SampleSceneColor(saturate(uv - y))) * 0.13;
                color += (SampleSceneColor(saturate(uv + delta)) + SampleSceneColor(saturate(uv - delta)) +
                    SampleSceneColor(saturate(uv + x - y)) + SampleSceneColor(saturate(uv - x + y))) * 0.04;
                return half4(lerp(color, _HazeTint.rgb, _Veil * submerged * waterPath), 1.0);
            }
            ENDHLSL
        }
    }
}
