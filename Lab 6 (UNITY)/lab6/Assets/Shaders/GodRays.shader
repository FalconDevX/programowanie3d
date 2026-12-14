// Screen-space light shafts (HDRP full-screen custom pass before post-processing, added on top of the picture):
// a glow around the sun's screen position is smeared radially from it, and only sky pixels (no depth written)
// feed it - so every asteroid in front of the sun casts a real dark shadow streak and the rays come only through
// the gaps between the rocks. Sun position / strength / colour come from Atmosphere (_GodRaySun = viewport xy,
// strength, decay).
Shader "Lab6/GodRays"
{
    HLSLINCLUDE
    #pragma vertex Vert
    #pragma target 4.5
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"

    float4 _GodRaySun;     // xy sun in viewport, z strength (0 = off), w decay per sample
    float4 _GodRayColor;

    #define SAMPLES 28

    float4 FullScreenPass(Varyings varyings) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(varyings);
        if (_GodRaySun.z <= 0.001) discard;
        float2 uv = varyings.positionCS.xy * _ScreenSize.zw;
        float aspect = _ScreenSize.x / _ScreenSize.y;
        // viewport position of the sun; HDRP's custom-pass pixel coordinates already match it (checked: flipping
        // y put the shafts' source at the sun's mirror image)
        float2 sunPos = _GodRaySun.xy;

        float2 delta = (uv - sunPos) * (0.85 / SAMPLES);
        // per-pixel jitter hides the sample steps
        float jitter = frac(sin(dot(varyings.positionCS.xy, float2(12.9898, 78.233))) * 43758.5453);
        float2 p = uv - delta * jitter;
        float weight = 1;
        float acc = 0;
        [loop]
        for (int i = 0; i < SAMPLES; i++)
        {
            p -= delta;
            float2 pc = saturate(p);
            float raw = LoadCameraDepth(uint2(pc * (_ScreenSize.xy - 1)));
            float sky = raw == UNITY_RAW_FAR_CLIP_VALUE ? 1 : 0;
            // the source is the sun disc itself, not the picture: only solid things (rocks, ships, planets - they
            // write depth) block it, lasers and other glows pass through freely
            float2 ds = (p - sunPos) * float2(aspect, 1);
            float sun = exp(-dot(ds, ds) * 110) + exp(-dot(ds, ds) * 25) * 0.12;
            acc += sun * sky * weight;
            weight *= _GodRaySun.w;
        }
        acc /= SAMPLES;
        float2 d = (uv - sunPos) * float2(aspect, 1);
        float fall = saturate(1.2 - length(d));
        return float4(_GodRayColor.rgb * acc * _GodRaySun.z * fall * GetCurrentExposureMultiplier(), 1);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderPipeline" = "HDRenderPipeline" }
        Pass
        {
            Name "Custom Pass 0"
            ZWrite Off
            ZTest Always
            Cull Off
            Blend One One
            HLSLPROGRAM
            #pragma fragment FullScreenPass
            ENDHLSL
        }
    }
    Fallback Off
}
