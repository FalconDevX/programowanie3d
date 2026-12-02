// Screen-space light shafts (full-screen pass before post-processing): a glow around the sun's screen position
// is smeared radially from it, and only sky pixels (no depth written) feed it - so every asteroid in front of the sun
// casts a real dark shadow streak and the rays come only through the gaps between the rocks.
// Sun position / strength / colour come from Atmosphere (_GodRaySun = viewport xy, strength, decay).
Shader "Lab6/GodRays"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always
        Pass
        {
            Name "GodRays"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            float4 _GodRaySun;     // xy sun in viewport, z strength (0 = off), w decay per sample
            float4 _GodRayColor;

            #define SAMPLES 40

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half3 scene = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                if (_GodRaySun.z <= 0.001) return half4(scene, 1);

                float2 delta = (uv - _GodRaySun.xy) * (0.85 / SAMPLES);
                // per-pixel jitter hides the sample steps
                float jitter = frac(sin(dot(uv * _ScreenParams.xy, float2(12.9898, 78.233))) * 43758.5453);
                float2 p = uv - delta * jitter;
                float weight = 1;
                float acc = 0;
                [loop]
                for (int i = 0; i < SAMPLES; i++)
                {
                    p -= delta;
                    float raw = SampleSceneDepth(p);
                    float sky = Linear01Depth(raw, _ZBufferParams) > 0.995 ? 1 : 0;
                    // the source is the sun disc itself, not the picture: only solid things (rocks, ships - they
                    // write depth) block it, lasers and other glows pass through freely
                    float2 ds = (p - _GodRaySun.xy) * float2(_ScreenParams.x / _ScreenParams.y, 1);
                    float sun = exp(-dot(ds, ds) * 110) + exp(-dot(ds, ds) * 25) * 0.12;
                    acc += sun * sky * weight;
                    weight *= _GodRaySun.w;
                }
                acc /= SAMPLES;
                float2 d = (uv - _GodRaySun.xy) * float2(_ScreenParams.x / _ScreenParams.y, 1);
                float fall = saturate(1.2 - length(d));
                return half4(scene + _GodRayColor.rgb * acc * _GodRaySun.z * fall, 1);
            }
            ENDHLSL
        }
    }
}
