// The level's distance haze for HDRP (full-screen custom pass before the transparent objects).
// Same look as the URP exponential-squared fog the game was tuned with: solid things fade into the haze
// colour with distance, the sky and the background planets (stencil user bit 0, see Planet.shader) stay clear.
// Colour / density: _Lab6FogColor (set by Lab6Render.SetFog).
Shader "Hidden/Lab6/Fog"
{
    HLSLINCLUDE
    #pragma vertex Vert
    #pragma target 4.5
    #include "Packages/com.unity.render-pipelines.high-definition/Runtime/RenderPipeline/RenderPass/CustomPass/CustomPassCommon.hlsl"

    float4 _Lab6FogColor;   // rgb colour, a = density

    float4 FullScreenPass(Varyings varyings) : SV_Target
    {
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(varyings);
        float depth = LoadCameraDepth(varyings.positionCS.xy);
        if (depth == UNITY_RAW_FAR_CLIP_VALUE || _Lab6FogColor.a <= 0) discard;   // sky / no haze
        float eye = LinearEyeDepth(depth, _ZBufferParams);
        float d = _Lab6FogColor.a * eye;
        float haze = 1 - exp(-d * d);
        return float4(_Lab6FogColor.rgb * GetCurrentExposureMultiplier(), haze);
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
            Blend SrcAlpha OneMinusSrcAlpha
            Stencil { Ref 0 ReadMask 64 Comp Equal }
            HLSLPROGRAM
            #pragma fragment FullScreenPass
            ENDHLSL
        }
    }
    Fallback Off
}
